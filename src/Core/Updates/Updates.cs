using App.Core.Diagnostics;

namespace App.Core.Updates;

/// <summary>What the user chose about looking for new versions. "Ask" means they have not been asked yet.</summary>
public enum UpdateChoice { Ask, On, Off }

/// <param name="Supported">False for a copy that was not installed, such as a build from source. It never updates itself.</param>
/// <param name="Available">A newer version that was found. Null when there is none, or nobody looked.</param>
/// <param name="Ready">The newer version is downloaded and checked. It is installed when the program ends.</param>
/// <param name="Problem">Why the last look failed: check-failed, download-failed or not-newer.</param>
public sealed record UpdateStatus(bool Supported, UpdateChoice Choice, string Current, string? Available = null, bool Ready = false, string? Problem = null);

/// <summary>The part that knows where versions come from and how one is installed. The rules are not in here.</summary>
public interface IUpdateBackend
{
    /// <summary>True only for an installed copy.</summary>
    bool Installed { get; }
    string CurrentVersion { get; }
    /// <summary>Asks for the newest version. This is the only moment anything is sent over the network.</summary>
    Task<string?> FindNewerAsync(CancellationToken ct);
    /// <summary>Downloads what was found and compares it with the checksum the release names. Throws when they differ.</summary>
    Task DownloadAsync(CancellationToken ct);
    /// <summary>Installs the downloaded version once this program has ended. Never restarts anything.</summary>
    void InstallAfterExit();
}

/// <summary>
/// The rules of updating. Nothing is asked of the network until the user said yes; a version is only taken when it
/// is newer; and it is only installed after the program has ended, never during a session.
/// </summary>
public sealed class Updater(IUpdateBackend backend, Func<UpdateChoice> load, Action<UpdateChoice> save, ILog log)
{
    private readonly Lock _gate = new();
    private UpdateStatus _status = new(backend.Installed, backend.Installed ? load() : UpdateChoice.Off, backend.CurrentVersion);
    private Task? _looking;

    public UpdateStatus Status { get { lock (_gate) return _status; } }
    public event Action<UpdateStatus>? Changed;

    /// <summary>Looks for a newer version now if the user agreed to that earlier. Returns at once.</summary>
    public void Start(CancellationToken stop)
    {
        lock (_gate)
        {
            if (!_status.Supported || _status.Choice != UpdateChoice.On || _looking is not null) return;
            _looking = Task.Run(() => LookAsync(stop), CancellationToken.None);
        }
    }

    /// <summary>Stores the user's answer. A yes also looks for a newer version right away.</summary>
    public void Choose(bool automatic, CancellationToken stop)
    {
        if (!Status.Supported) return;
        var choice = automatic ? UpdateChoice.On : UpdateChoice.Off;
        try { save(choice); }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException) { log.Warn("update.choice-not-saved", ("error", e)); }
        Set(s => s with { Choice = choice });
        log.Info("update.choice", ("automatic", automatic));
        if (automatic) Start(stop);
    }

    /// <summary>Waits for a running look to end. For the moment the program stops, and for tests.</summary>
    public Task Settled { get { lock (_gate) return _looking ?? Task.CompletedTask; } }

    /// <summary>
    /// Call when the program is about to end and the desktop is back. Hands a downloaded version over for
    /// installation. Returns whether it did.
    /// </summary>
    public bool InstallOnExit()
    {
        var status = Status;
        if (!status.Ready || status.Choice != UpdateChoice.On) return false;
        try
        {
            backend.InstallAfterExit();
            log.Info("update.install-on-exit", ("version", status.Available));
            return true;
        }
        catch (Exception e) when (e is not OutOfMemoryException)
        {
            log.Warn("update.install-failed", ("error", e));
            return false;
        }
    }

    private async Task LookAsync(CancellationToken stop)
    {
        string? found;
        try { found = await backend.FindNewerAsync(stop); }
        catch (OperationCanceledException) { return; }
        catch (Exception e) when (e is not OutOfMemoryException)
        {
            // No network, or the release site did not answer. Not worth a word to the user; the next start looks again.
            log.Warn("update.check-failed", ("error", e));
            Set(s => s with { Problem = "check-failed" });
            return;
        }
        if (found is null)
        {
            log.Info("update.none");
            return;
        }
        // Whatever the release site says, an older or equal version is never installed.
        if (!IsNewer(found, backend.CurrentVersion))
        {
            log.Warn("update.not-newer", ("offered", found), ("current", backend.CurrentVersion));
            Set(s => s with { Problem = "not-newer" });
            return;
        }
        Set(s => s with { Available = found, Problem = null });
        log.Info("update.found", ("version", found));
        try { await backend.DownloadAsync(stop); }
        catch (OperationCanceledException) { return; }
        catch (Exception e) when (e is not OutOfMemoryException)
        {
            log.Warn("update.download-failed", ("error", e));
            Set(s => s with { Problem = "download-failed" });
            return;
        }
        Set(s => s with { Ready = true });
        log.Info("update.ready", ("version", found));
    }

    private void Set(Func<UpdateStatus, UpdateStatus> change)
    {
        UpdateStatus next;
        lock (_gate)
        {
            next = change(_status);
            if (next == _status) return;
            _status = next;
        }
        Changed?.Invoke(next);
    }

    /// <summary>Compares the numeric parts. A preview suffix such as "-beta" is ignored, so 1.2.0 is not newer than 1.2.0-beta.</summary>
    public static bool IsNewer(string offered, string current) =>
        Parse(offered) is { } a && Parse(current) is { } b && a > b;

    private static Version? Parse(string text)
    {
        var numbers = text.Split('-', '+')[0];
        return Version.TryParse(numbers.Contains('.') ? numbers : numbers + ".0", out var version)
            ? new Version(version.Major, version.Minor, Math.Max(version.Build, 0), Math.Max(version.Revision, 0)) : null;
    }
}

/// <summary>For a copy that can't update itself.</summary>
public sealed class NoUpdates(string version) : IUpdateBackend
{
    public bool Installed => false;
    public string CurrentVersion => version;
    public Task<string?> FindNewerAsync(CancellationToken ct) => Task.FromResult<string?>(null);
    public Task DownloadAsync(CancellationToken ct) => Task.CompletedTask;
    public void InstallAfterExit() { }
}
