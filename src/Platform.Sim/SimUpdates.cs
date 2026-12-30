using App.Core.Updates;

namespace App.Platform.Sim;

/// <summary>Pretends to be an installed copy that finds a newer version, so the UI's update moments can be seen without a release.</summary>
public sealed class SimUpdates(string current, TimeSpan findAfter, TimeSpan downloadFor) : IUpdateBackend
{
    public bool Installed => true;
    public string CurrentVersion => current;
    public bool InstallRequested { get; private set; }

    public async Task<string?> FindNewerAsync(CancellationToken ct)
    {
        await Task.Delay(findAfter, ct);
        var version = Version.Parse(current);
        return $"{version.Major}.{version.Minor + 1}.0";
    }

    public Task DownloadAsync(CancellationToken ct) => Task.Delay(downloadFor, ct);

    public void InstallAfterExit() => InstallRequested = true;
}
