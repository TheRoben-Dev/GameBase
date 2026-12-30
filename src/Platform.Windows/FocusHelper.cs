using System.ComponentModel;
using System.Diagnostics;
using System.IO.Pipes;
using System.Text;
using App.Core;
using App.Core.Focus;
using Windows.Win32;
using Windows.Win32.Foundation;
using Windows.Win32.Security;

namespace App.Platform.Windows;

/// <summary>The helper's side: runs inside the program that has uiAccess.</summary>
public static class FocusHelperService
{
    public const int ExitClean = 0, ExitBadArguments = 2, ExitNoHost = 3;

    public static int Run(string? pipeName)
    {
        if (!FocusHelperProtocol.IsPipeName(pipeName)) return ExitBadArguments;
        // CurrentUserOnly also checks that the pipe's other end belongs to this user.
        using var pipe = new NamedPipeClientStream(".", pipeName!, PipeDirection.InOut, PipeOptions.CurrentUserOnly);
        try { pipe.Connect(TimeSpan.FromSeconds(5)); }
        catch (Exception e) when (e is TimeoutException or IOException or UnauthorizedAccessException) { return ExitNoHost; }

        var encoding = new UTF8Encoding(false);
        using var reader = new StreamReader(pipe, encoding, false, 256, leaveOpen: true);
        using var writer = new StreamWriter(pipe, encoding, 256, leaveOpen: true);
        try { FocusHelperProtocol.Serve(reader, writer, HasUiAccess(), Focus); }
        catch (IOException) { } // The Host is gone, and with it the reason to run.
        return ExitClean;
    }

    private static bool Focus(nint handle)
    {
        var window = new HWND(handle);
        if (!PInvoke.IsWindow(window)) return false;
        PInvoke.SetForegroundWindow(window);
        // The change of foreground window is not instant, even when Windows accepts it.
        for (var i = 0; i < 20; i++)
        {
            if (PInvoke.GetForegroundWindow() == window) return true;
            Thread.Sleep(5);
        }
        return false;
    }

    /// <summary>Whether Windows really gave this process uiAccess, whatever its manifest asks for.</summary>
    public static unsafe bool HasUiAccess()
    {
        if (!PInvoke.OpenProcessToken(PInvoke.GetCurrentProcess_SafeHandle(), TOKEN_ACCESS_MASK.TOKEN_QUERY, out var token)) return false;
        using (token)
        {
            uint flag;
            return PInvoke.GetTokenInformation(token, TOKEN_INFORMATION_CLASS.TokenUIAccess, &flag, sizeof(uint), out _) && flag != 0;
        }
    }
}

/// <summary>
/// The Host's side. Starts the helper when asked and passes focus requests to it. Every failure ends in "not
/// available", never in an exception or a wait: the focus guard then goes on to its next method.
/// </summary>
public sealed class FocusHelperClient(string path, bool requireUiAccess = true) : IDisposable
{
    private static readonly TimeSpan StartTimeout = TimeSpan.FromSeconds(5), AnswerTimeout = TimeSpan.FromMilliseconds(500);
    private readonly Lock _gate = new();
    private NamedPipeServerStream? _pipe;
    private StreamReader? _reader;
    private StreamWriter? _writer;

    public static string DefaultPath => Path.Combine(AppContext.BaseDirectory, $"{AppInfo.Name}.FocusHelper.exe");

    /// <summary>"not-started", "starting", "ready", "missing", "no-uiaccess", "lost", or "failed: " plus what Windows said.</summary>
    public string State { get => _state; private set => _state = value; }
    private volatile string _state = "not-started";
    public bool Ready => State == "ready";
    /// <summary>What the helper said about itself at its last start: whether Windows really gave it uiAccess.</summary>
    public bool? UiAccess { get; private set; }

    private volatile bool _stop;

    /// <summary>Starts the helper without making the caller wait for Windows.</summary>
    public void StartInBackground()
    {
        if (Ready) return;
        _stop = false;
        State = "starting";
        Task.Run(Start);
    }

    /// <summary>Starts the helper unless it runs already. Takes up to a few seconds, so not for the engine's thread.</summary>
    public void Start()
    {
        lock (_gate)
        {
            if (Ready) return;
            StartLocked();
            // The session ended while Windows was still starting the helper.
            if (_stop) { Close(); State = "not-started"; }
        }
    }

    private void StartLocked()
    {
        {
            Close();
            if (!File.Exists(path)) { State = "missing"; return; }

            var name = FocusHelperProtocol.NewPipeName();
            try
            {
                _pipe = new(name, PipeDirection.InOut, 1, PipeTransmissionMode.Byte, PipeOptions.Asynchronous | PipeOptions.CurrentUserOnly);
                // A program with uiAccess can only be started through the shell: CreateProcess answers ERROR_ELEVATION_REQUIRED.
                // If the program isn't signed or isn't in a protected folder, Windows refuses here, and that is the normal case
                // for a portable copy.
                using var process = Process.Start(new ProcessStartInfo(path, $"--pipe {name}") { UseShellExecute = true, ErrorDialog = false, WindowStyle = ProcessWindowStyle.Hidden });
                if (!_pipe.WaitForConnectionAsync().Wait(StartTimeout)) { Fail("the helper did not connect"); return; }
                var encoding = new UTF8Encoding(false);
                _reader = new(_pipe, encoding, false, 256, leaveOpen: true);
                _writer = new(_pipe, encoding, 256, leaveOpen: true);
                switch (UiAccess = FocusHelperProtocol.ReadPong(Ask(FocusHelperProtocol.Ping)))
                {
                    case null: Fail("the helper did not answer"); break;
                    // Started, but without the one right it exists for. It could do no more than the Host itself.
                    case false when requireUiAccess: Close(); State = "no-uiaccess"; break;
                    default: State = "ready"; break;
                }
            }
            // 8235 is what Windows answers for a uiAccess program that is unsigned or outside a protected folder.
            // The exception's own text holds full paths, which don't belong in a state that is logged and shown.
            catch (Win32Exception e) { Fail($"Windows did not start it (error {e.NativeErrorCode}{(e.NativeErrorCode == 8235 ? ": not signed, or not in a protected folder" : "")})"); }
            catch (Exception e) when (e is IOException or InvalidOperationException or UnauthorizedAccessException) { Fail(e.Message); }
        }
    }

    /// <summary>True when the helper says the window is now in front.</summary>
    public bool Focus(nint window)
    {
        // Checked before the lock: while the helper is still starting, the caller must not wait for it.
        if (!Ready) return false;
        lock (_gate)
        {
            if (!Ready) return false;
            var answer = Ask(FocusHelperProtocol.Focus(window));
            if (answer is FocusHelperProtocol.Ok or FocusHelperProtocol.No) return answer == FocusHelperProtocol.Ok;
            // Silence or nonsense. Don't ask this helper again; the next session starts a new one.
            Close();
            State = "lost";
            return false;
        }
    }

    private string? Ask(string request)
    {
        try
        {
            _writer!.WriteLine(request);
            _writer.Flush();
            using var timeout = new CancellationTokenSource(AnswerTimeout);
            return _reader!.ReadLineAsync(timeout.Token).AsTask().GetAwaiter().GetResult();
        }
        catch (Exception e) when (e is IOException or OperationCanceledException or ObjectDisposedException) { return null; }
    }

    private void Fail(string reason)
    {
        Close();
        State = "failed: " + reason;
    }

    /// <summary>Closing the pipe is what ends the helper.</summary>
    private void Close()
    {
        try { _writer?.Dispose(); } catch (IOException) { }
        _reader?.Dispose();
        _pipe?.Dispose();
        (_pipe, _reader, _writer) = (null, null, null);
    }

    /// <summary>Ends the helper. Never waits: leaving a session must not depend on it.</summary>
    public void Dispose()
    {
        _stop = true;
        if (!_gate.TryEnter()) return; // A start is under way. It sees the flag and cleans up itself.
        try
        {
            Close();
            State = "not-started";
        }
        finally { _gate.Exit(); }
    }
}
