using System.Diagnostics;
using App.Core;
using App.Core.Diagnostics;
using App.Core.Platform;

namespace App.Platform.Windows;

/// <summary>
/// Frame rates through PresentMon (Intel, MIT license), run as a separate program that this one neither ships nor
/// changes. PresentMon listens to Windows' event tracing for the moments a process presents a frame; the game is
/// not touched. It writes one line per frame to its output, which is read here.
///
/// Windows lets only administrators and members of the group "Performance Log Users" listen to those events. This
/// program never asks for more rights, so without them there is simply no frame rate, and <see cref="Problem"/> says why.
/// </summary>
public sealed class PresentMonMeter(string? tool, ILog log) : IFrameMeter, IDisposable
{
    /// <summary>One trace session for this program, so that a leftover from a crash is found and ended by the next start.</summary>
    public static string SessionName => AppInfo.Name + ".Frames";

    private readonly Lock _gate = new();
    private readonly Lock _work = new();
    private readonly FrameWindow _window = new(TimeProvider.System);
    private Process? _running;
    private int? _pid;
    private volatile string? _problem = tool is null ? "no-tool" : null;

    private int _lines, _frames;
    private volatile string? _columns, _said, _ended;

    public string? Problem => _problem;
    /// <summary>How far PresentMon got: whether it named its columns, how many lines it wrote, how many were frames of the process, and what else it said.</summary>
    public string? Detail => tool is null ? null
        : $"PresentMon named its columns: {(_columns is null ? "no" : "yes")}; lines: {_lines}; frames of the process: {_frames}; {_ended ?? "still running"}"
          + (_columns is { } c ? $"; columns: {c}" : "") + (_said is { Length: > 0 } s ? $"; it said: {s}" : "");
    public FrameStats? Read() => _window.Read();

    /// <summary>
    /// Where PresentMon is, by the flag: off, a path, or auto, which takes the newest PresentMon*.exe from this
    /// program's own tools folder. It is looked for nowhere else, so that nothing runs that the user did not put there.
    /// </summary>
    public static string? Find(string flag, string toolsFolder)
    {
        try
        {
            if (flag == "off") return null;
            if (flag != "auto") return flag.EndsWith(".exe", StringComparison.OrdinalIgnoreCase) && File.Exists(flag) ? Path.GetFullPath(flag) : null;
            return Directory.Exists(toolsFolder)
                ? Directory.EnumerateFiles(toolsFolder, "PresentMon*.exe").OrderByDescending(Path.GetFileName, StringComparer.OrdinalIgnoreCase).FirstOrDefault()
                : null;
        }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException or ArgumentException) { return null; }
    }

    public void Watch(int? pid)
    {
        Process? old;
        lock (_gate)
        {
            if (pid == _pid) return;
            (_pid, old, _running) = (pid, _running, null);
            _window.Clear();
        }
        if (tool is null) return;
        // Starting and stopping a program takes a moment, and the caller is the session's own thread.
        _ = Task.Run(() => Switch(old, pid));
    }

    private void Switch(Process? old, int? pid)
    {
        lock (_work)
        {
            try
            {
                if (old is not null) Stop(old);
                // Asked for something else in the meantime: that request does its own work.
                lock (_gate) if (_pid != pid) return;
                if (pid is { } target) Start(target);
            }
            catch (Exception e) when (e is not OutOfMemoryException)
            {
                _problem = "failed";
                log.Warn("frames.failed", ("error", e.Message));
            }
        }
    }

    private void Start(int pid)
    {
        var info = new ProcessStartInfo(tool!) { UseShellExecute = false, CreateNoWindow = true, RedirectStandardOutput = true, RedirectStandardError = true };
        foreach (var argument in new[]
                 {
                     "--process_id", pid.ToString(System.Globalization.CultureInfo.InvariantCulture), "--output_stdout", "--no_console_stats", "--v1_metrics",
                     "--session_name", SessionName, "--stop_existing_session", "--terminate_on_proc_exit",
                 })
            info.ArgumentList.Add(argument);
        var csv = new PresentMonCsv();
        var said = new System.Text.StringBuilder();
        (_lines, _frames, _columns, _said, _ended) = (0, 0, null, null, null);
        var process = new Process { StartInfo = info, EnableRaisingEvents = true };
        process.OutputDataReceived += (_, e) =>
        {
            if (e.Data is not { } line) return;
            Interlocked.Increment(ref _lines);
            var had = csv.HasHeader;
            if (csv.Line(line, pid) is { } ms)
            {
                Interlocked.Increment(ref _frames);
                _window.Add(ms);
            }
            else if (!had && csv.HasHeader) _columns = line.Length > 400 ? line[..400] : line;
            else if (!csv.HasHeader) Note(line);
        };
        process.ErrorDataReceived += (_, e) => { if (e.Data is { Length: > 0 } line) Note(line); };
        void Note(string line)
        {
            lock (said)
            {
                if (said.Length < 600) said.Append(line.Trim()).Append(" | ");
                _said = said.ToString();
            }
        }
        process.Exited += (_, _) =>
        {
            try { _ended = $"ended with code {process.ExitCode}"; }
            catch (InvalidOperationException) { _ended = "ended"; }
            // It ends by itself when the game ends. Ending before it ever named its columns means it could not listen.
            if (csv.HasHeader) return;
            string text;
            lock (said) text = said.ToString().Trim();
            _problem = text.Contains("access", StringComparison.OrdinalIgnoreCase) || text.Contains("privilege", StringComparison.OrdinalIgnoreCase)
                || text.Contains("administrator", StringComparison.OrdinalIgnoreCase) || text.Contains("elevat", StringComparison.OrdinalIgnoreCase) ? "no-access" : "failed";
            log.Warn("frames.ended-early", ("problem", _problem), ("said", text));
        };
        process.Start();
        process.BeginOutputReadLine();
        process.BeginErrorReadLine();
        _problem = null;
        log.Info("frames.started", ("pid", pid), ("tool", Path.GetFileName(tool)));
        lock (_gate)
        {
            if (_pid == pid) { _running = process; return; }
        }
        // Superseded while it started.
        Stop(process);
    }

    /// <summary>Ends our own PresentMon, then asks a second one to end the trace session the first may have left running.</summary>
    private void Stop(Process process)
    {
        try
        {
            if (!process.HasExited)
            {
                process.Kill();
                process.WaitForExit(3000);
            }
        }
        catch (Exception e) when (e is InvalidOperationException or System.ComponentModel.Win32Exception) { }
        finally { process.Dispose(); }
        try
        {
            var info = new ProcessStartInfo(tool!) { UseShellExecute = false, CreateNoWindow = true };
            foreach (var argument in new[] { "--session_name", SessionName, "--terminate_existing_session" }) info.ArgumentList.Add(argument);
            using var end = Process.Start(info);
            if (end is not null && !end.WaitForExit(5000)) end.Kill();
        }
        catch (Exception e) when (e is InvalidOperationException or System.ComponentModel.Win32Exception or IOException) { }
    }

    public void Dispose()
    {
        Process? old;
        lock (_gate) (_pid, old, _running) = (null, _running, null);
        if (old is not null && tool is not null) lock (_work) Stop(old);
    }
}
