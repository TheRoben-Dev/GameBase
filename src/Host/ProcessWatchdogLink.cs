using System.Collections.Concurrent;
using System.Diagnostics;
using System.Text;
using App.Core;
using App.Core.Safety;

namespace App.Host;

/// <summary>Runs the Watchdog as a child process and talks to it over its standard input and output.</summary>
internal sealed class ProcessWatchdogLink : IWatchdogLink
{
    private readonly Process _process;
    private readonly BlockingCollection<string> _answers = new();

    public static string DefaultPath => Path.Combine(AppContext.BaseDirectory, $"{AppInfo.Name}.Watchdog.exe");

    public ProcessWatchdogLink(string path, string sessionId)
    {
        var info = new ProcessStartInfo(path)
        {
            UseShellExecute = false, CreateNoWindow = true,
            RedirectStandardInput = true, RedirectStandardOutput = true,
            // Without a byte order mark, which the Watchdog would read as part of the first command.
            StandardInputEncoding = new UTF8Encoding(false), StandardOutputEncoding = new UTF8Encoding(false),
            ArgumentList = { "--session", sessionId, "--host-pid", Environment.ProcessId.ToString() },
        };
        _process = Process.Start(info) ?? throw new InvalidOperationException("The Watchdog did not start");
        _process.OutputDataReceived += (_, e) => { if (e.Data is not null) _answers.Add(e.Data); };
        _process.BeginOutputReadLine();
    }

    public bool Alive => !_process.HasExited;

    public void Send(string line)
    {
        _process.StandardInput.WriteLine(line);
        _process.StandardInput.Flush();
    }

    public string? Receive(TimeSpan timeout) => _answers.TryTake(out var line, timeout) ? line : null;

    public void Kill()
    {
        if (!_process.HasExited) _process.Kill();
    }

    /// <summary>Closes the pipe. A Watchdog that still owes a restore takes that as the Host being gone, and restores.</summary>
    public void Dispose()
    {
        try { _process.StandardInput.Close(); } catch (IOException) { }
        _process.Dispose();
    }
}
