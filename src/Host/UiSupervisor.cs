using App.Core.Diagnostics;
using App.Core.Session;
using System.ComponentModel;
using System.Diagnostics;

namespace App.Host;

/// <summary>How the UI's program is started: the program, and what comes before the Host's own arguments.</summary>
public sealed record UiCommand(string Program, IReadOnlyList<string> Arguments)
{
    /// <summary>
    /// The UI that was installed with this Host: in the folder "ui" next to it, or right beside it. Null when
    /// there is none, as in a build from source, where the UI is started by hand.
    /// </summary>
    public static UiCommand? Installed(string hostFolder, string product)
    {
        var name = product + ".Ui";
        string[] candidates =
        [
            Path.Combine(hostFolder, "ui", name + ".exe"), Path.Combine(hostFolder, name + ".exe"),
            // macOS: the program inside the application bundle, which Godot names after the product.
            Path.Combine(hostFolder, "ui", product + ".app", "Contents", "MacOS", product),
            Path.Combine(hostFolder, "ui", name + ".app", "Contents", "MacOS", name),
            Path.Combine(hostFolder, "ui", name + ".x86_64"), Path.Combine(hostFolder, "ui", name + ".arm64"), Path.Combine(hostFolder, "ui", name),
        ];
        // The Windows program is only a candidate on Windows, and the others only elsewhere.
        return candidates.Where(c => OperatingSystem.IsWindows() == c.EndsWith(".exe", StringComparison.OrdinalIgnoreCase))
            .FirstOrDefault(File.Exists) is { } found ? new(found, []) : null;
    }
}

public enum UiEnd
{
    /// <summary>The UI ended and was no longer needed, or the Host is stopping.</summary>
    Done,
    /// <summary>The UI kept ending, or could not be started at all. The caller puts the desktop back.</summary>
    GaveUp,
}

/// <summary>
/// Starts the UI's program and keeps it running for as long as it is needed. Kept apart from the session thread:
/// whatever the UI's program does, the session and the way back to the desktop go on without it.
/// </summary>
public sealed class UiSupervisor(UiCommand command, IReadOnlyList<string> arguments, UiRestartPolicy policy, ILog log, TimeProvider time)
{
    /// <summary>Starts counted since the Host began. The first one is 1.</summary>
    public int Starts { get; private set; }

    /// <summary>
    /// The code the UI ended with when it ended for good, by itself. Not 0 means it crashed on its way out, or a
    /// scripted run in it failed: nothing the user sees, since the session was over, but nothing to pass over either.
    /// </summary>
    public int? LastCode { get; private set; }

    /// <param name="needed">Asked with the exit code when the UI ended: false when that was expected, for example after the session.</param>
    public async Task<UiEnd> RunAsync(Func<int, bool> needed, CancellationToken stop)
    {
        while (!stop.IsCancellationRequested)
        {
            int? code = null;
            string? error = null;
            try
            {
                using var process = Start();
                Starts++;
                log.Info("ui.started", ("pid", process.Id), ("start", Starts));
                try { await process.WaitForExitAsync(stop); }
                catch (OperationCanceledException)
                {
                    // The Host is stopping. The UI closes by itself when the connection ends; this is for one that hangs.
                    await CloseAsync(process);
                    return UiEnd.Done;
                }
                code = process.ExitCode;
            }
            catch (Exception e) when (e is Win32Exception or InvalidOperationException or IOException)
            {
                error = e.Message;
            }

            if (code is { } ended && !needed(ended))
            {
                LastCode = ended;
                if (ended == 0) log.Info("ui.ended", ("code", code));
                else log.Warn("ui.ended-badly", ("code", code));
                return UiEnd.Done;
            }
            var wait = policy.AfterEnd();
            log.Warn(error is null ? "ui.ended-early" : "ui.start-failed", ("code", code), ("error", error), ("recent", policy.Recent), ("retryMs", wait?.TotalMilliseconds));
            if (wait is not { } delay) return UiEnd.GaveUp;
            try { await Task.Delay(delay, time, stop); }
            catch (OperationCanceledException) { return UiEnd.Done; }
            // The session may have ended while we waited. Then nothing needs a screen any more.
            if (!needed(code ?? -1)) return UiEnd.Done;
        }
        return UiEnd.Done;
    }

    private Process Start()
    {
        var info = new ProcessStartInfo(command.Program) { UseShellExecute = false };
        // An installed UI runs from its own folder. A program found through PATH keeps the Host's folder.
        if (Path.IsPathRooted(command.Program) && Path.GetDirectoryName(command.Program) is { Length: > 0 } folder) info.WorkingDirectory = folder;
        foreach (var argument in command.Arguments) info.ArgumentList.Add(argument);
        // Godot hands everything after the first "--" to the UI's own code. The command may have begun that part already.
        if (!command.Arguments.Contains("--")) info.ArgumentList.Add("--");
        foreach (var argument in arguments) info.ArgumentList.Add(argument);
        return Process.Start(info) ?? throw new InvalidOperationException("The program did not start.");
    }

    private async Task CloseAsync(Process process)
    {
        try
        {
            using var patience = new CancellationTokenSource(TimeSpan.FromSeconds(3));
            try { await process.WaitForExitAsync(patience.Token); }
            catch (OperationCanceledException)
            {
                log.Warn("ui.closed-by-force", ("pid", process.Id));
                // Our own child process, and nothing of the system's: ending it directly is safe.
                process.Kill(entireProcessTree: true);
            }
        }
        catch (Exception e) when (e is InvalidOperationException or Win32Exception or NotSupportedException) { }
    }
}
