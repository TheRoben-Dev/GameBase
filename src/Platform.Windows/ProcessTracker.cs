using System.Collections.Concurrent;
using System.ComponentModel;
using System.Diagnostics;
using System.Runtime.InteropServices;
using App.Core.Platform;
using Microsoft.Win32.SafeHandles;
using Windows.Win32;
using Windows.Win32.Foundation;
using Windows.Win32.System.Diagnostics.ToolHelp;
using Windows.Win32.System.JobObjects;
using Windows.Win32.System.Threading;

namespace App.Platform.Windows;

/// <summary>Lists processes and starts games inside job objects, which every descendant joins automatically.</summary>
public sealed class ProcessTracker : IProcessTracker, IDisposable
{
    private readonly ConcurrentDictionary<string, SafeFileHandle> _jobs = new();
    // Paths don't change during a process's life, and opening every process on each poll would be wasteful.
    private Dictionary<ProcessKey, string?> _paths = [];

    public IReadOnlyList<ProcessInfo> Snapshot()
    {
        var jobs = new Dictionary<uint, string>();
        foreach (var (id, job) in _jobs)
            foreach (var pid in ProcessesIn(job)) jobs[pid] = id;

        var result = new List<ProcessInfo>();
        var paths = new Dictionary<ProcessKey, string?>();
        using var snapshot = PInvoke.CreateToolhelp32Snapshot_SafeHandle(CREATE_TOOLHELP_SNAPSHOT_FLAGS.TH32CS_SNAPPROCESS, 0);
        if (snapshot.IsInvalid) throw new Win32Exception();
        var entry = new PROCESSENTRY32W { dwSize = (uint)Marshal.SizeOf<PROCESSENTRY32W>() };
        for (var more = PInvoke.Process32FirstW(snapshot, ref entry); more; more = PInvoke.Process32NextW(snapshot, ref entry))
        {
            var pid = entry.th32ProcessID;
            if (pid == 0) continue;
            var name = System.IO.Path.GetFileNameWithoutExtension(entry.szExeFile.ToString());
            // Protected and elevated processes may refuse. They are still listed, without a path or start time.
            using var process = PInvoke.OpenProcess_SafeHandle(PROCESS_ACCESS_RIGHTS.PROCESS_QUERY_LIMITED_INFORMATION, false, pid);
            var key = new ProcessKey((int)pid, process.IsInvalid ? 0 : StartTime(process));
            if (!_paths.TryGetValue(key, out var path)) path = process.IsInvalid ? null : ImagePath(process);
            paths[key] = path;
            result.Add(new(key, (int)entry.th32ParentProcessID, name, path, jobs.GetValueOrDefault(pid)));
        }
        _paths = paths;
        return result;
    }

    public unsafe (ProcessKey Root, string JobId) StartTracked(ProcessLaunch launch)
    {
        var job = PInvoke.CreateJobObject(null, (string?)null);
        if (job.IsInvalid) throw new Win32Exception();

        var startup = new STARTUPINFOW { cb = (uint)sizeof(STARTUPINFOW) };
        // CreateProcess may write to the command line, so it needs its own zero-terminated buffer.
        var command = (CommandLine.Build(launch.FileName, launch.Arguments) + '\0').ToCharArray().AsSpan();
        // Suspended, so that the process can't start a child before it is in the job.
        if (!PInvoke.CreateProcess(launch.FileName, ref command, null, null, false, PROCESS_CREATION_FLAGS.CREATE_SUSPENDED,
                null, launch.WorkingDirectory ?? System.IO.Path.GetDirectoryName(launch.FileName), startup, out var info))
        {
            var error = new Win32Exception();
            job.Dispose();
            throw error;
        }
        using var process = new SafeFileHandle(info.hProcess, true);
        using var thread = new SafeFileHandle(info.hThread, true);
        if (!PInvoke.AssignProcessToJobObject(job, process))
        {
            // Never leave a suspended process behind. The parent chain still allows tracking without the job.
            job.Dispose();
            PInvoke.ResumeThread(thread);
            return (new((int)info.dwProcessId, StartTime(process)), "");
        }
        var key = new ProcessKey((int)info.dwProcessId, StartTime(process));
        var id = $"job-{info.dwProcessId}-{key.StartedTicks}";
        foreach (var (old, handle) in _jobs)
            if (ProcessesIn(handle).Count == 0 && _jobs.TryRemove(old, out var finished)) finished.Dispose();
        _jobs[id] = job;
        PInvoke.ResumeThread(thread);
        return (key, id);
    }

    public void StartThroughShell(ProcessLaunch launch) => Process.Start(new ProcessStartInfo(launch.FileName)
    {
        UseShellExecute = true, Arguments = CommandLine.Arguments(launch.Arguments),
        WorkingDirectory = launch.WorkingDirectory ?? System.IO.Path.GetDirectoryName(launch.FileName) ?? "",
    })?.Dispose();

    public void OpenUri(string uri) => Process.Start(new ProcessStartInfo(uri) { UseShellExecute = true })?.Dispose();

    public unsafe void RequestClose(IReadOnlyCollection<ProcessKey> processes)
    {
        var pids = processes.Select(p => (uint)p.Pid).ToHashSet();
        PInvoke.EnumWindows((window, _) =>
        {
            uint pid;
            PInvoke.GetWindowThreadProcessId(window, &pid);
            if (pids.Contains(pid) && PInvoke.IsWindowVisible(window)) PInvoke.PostMessage(window, PInvoke.WM_CLOSE, default, default);
            return true;
        }, 0);
    }

    public void Terminate(IReadOnlyCollection<ProcessKey> processes)
    {
        foreach (var key in processes)
        {
            using var process = PInvoke.OpenProcess_SafeHandle(
                PROCESS_ACCESS_RIGHTS.PROCESS_TERMINATE | PROCESS_ACCESS_RIGHTS.PROCESS_QUERY_LIMITED_INFORMATION, false, (uint)key.Pid);
            // The PID may belong to someone else by now.
            if (!process.IsInvalid && StartTime(process) == key.StartedTicks) PInvoke.TerminateProcess(process, 1);
        }
    }

    internal static string NameOf(uint pid)
    {
        using var process = PInvoke.OpenProcess_SafeHandle(PROCESS_ACCESS_RIGHTS.PROCESS_QUERY_LIMITED_INFORMATION, false, pid);
        if (!process.IsInvalid && ImagePath(process) is { } path) return System.IO.Path.GetFileNameWithoutExtension(path);
        try { using var p = Process.GetProcessById((int)pid); return p.ProcessName; }
        catch (Exception e) when (e is ArgumentException or InvalidOperationException or Win32Exception) { return "?"; }
    }

    // Windows counts from the year 1601, .NET from the year 1. Converted here so that Core can compare with its own clock.
    private const long TicksFrom1601 = 504_911_232_000_000_000;

    private static long StartTime(SafeHandle process) =>
        PInvoke.GetProcessTimes(process, out var created, out _, out _, out _)
            ? ((((long)created.dwHighDateTime << 32) | (uint)created.dwLowDateTime) + TicksFrom1601) : 0;

    private static string? ImagePath(SafeHandle process)
    {
        Span<char> buffer = new char[1024];
        var length = (uint)buffer.Length;
        return PInvoke.QueryFullProcessImageName(process, PROCESS_NAME_FORMAT.PROCESS_NAME_WIN32, buffer, ref length)
            ? new string(buffer[..(int)length]) : null;
    }

    internal static string? PathOf(uint pid)
    {
        using var process = PInvoke.OpenProcess_SafeHandle(PROCESS_ACCESS_RIGHTS.PROCESS_QUERY_LIMITED_INFORMATION, false, pid);
        return process.IsInvalid ? null : ImagePath(process);
    }

    internal static unsafe List<uint> ProcessesIn(SafeHandle job)
    {
        // JOBOBJECT_BASIC_PROCESS_ID_LIST: two DWORD counts, then pointer-sized PIDs.
        var buffer = new byte[8 + 1024 * sizeof(nuint)];
        fixed (byte* p = buffer)
        {
            if (!PInvoke.QueryInformationJobObject((HANDLE)job.DangerousGetHandle(), JOBOBJECTINFOCLASS.JobObjectBasicProcessIdList, p, (uint)buffer.Length, null)) return [];
            var count = ((uint*)p)[1];
            var ids = (nuint*)(p + 8);
            var result = new List<uint>((int)count);
            for (var i = 0; i < count; i++) result.Add((uint)ids[i]);
            return result;
        }
    }

    // Closing the handles does not end the games, because the jobs have no kill-on-close limit.
    public void Dispose()
    {
        foreach (var job in _jobs.Values) job.Dispose();
        _jobs.Clear();
    }
}
