using App.Core.Input;

namespace App.Core.Platform;

// Every OS call goes through these interfaces. Platform.Windows holds the real implementations,
// Platform.Sim the simulated ones. Nothing in Core may call the OS directly.

public readonly record struct WindowHandle(long Value)
{
    public static readonly WindowHandle None = new(0);
    public bool IsNone => Value == 0;
    public override string ToString() => $"0x{Value:X}";
}

/// <summary>PIDs are reused, so a process is identified by PID and start time together.</summary>
/// <param name="StartedTicks">The UTC start time in .NET ticks, or 0 when the process does not let us read it.</param>
public readonly record struct ProcessKey(int Pid, long StartedTicks);

public sealed record ProcessInfo(ProcessKey Key, int ParentPid, string Name, string? Path, string? JobId = null)
{
    public int Pid => Key.Pid;
}

public sealed record WindowInfo(
    WindowHandle Handle, int Pid, string ProcessName, string ClassName, string Title,
    bool Visible, bool IsToolWindow = false, bool CoversMonitor = false, int Width = 0, int Height = 0,
    // Minimized, or on no screen at all. Left out of stored timelines while false, so older ones read the same.
    [property: System.Text.Json.Serialization.JsonIgnore(Condition = System.Text.Json.Serialization.JsonIgnoreCondition.WhenWritingDefault)] bool OffScreen = false)
{
    /// <summary>Excludes the invisible and tiny helper windows that most games and launchers create.</summary>
    public bool IsRealWindow => Visible && !IsToolWindow && Width >= 200 && Height >= 150;

    /// <summary>
    /// False for a window nobody could look at or click: hidden, minimized, off every screen, or a few pixels small.
    /// Such a window can hold the keyboard all the same, and then nothing on screen says where the input went.
    /// </summary>
    [System.Text.Json.Serialization.JsonIgnore]
    public bool CanBeSeen => Visible && !OffScreen && Width >= 16 && Height >= 16;
}

public enum WindowEventKind { Foreground, Shown, Destroyed }

public readonly record struct WindowEvent(WindowEventKind Kind, WindowHandle Handle, DateTimeOffset At);

/// <param name="Method">The method that worked, or null when all of them failed.</param>
public sealed record FocusAttempt(bool Success, string? Method, IReadOnlyList<string> Tried);

/// <summary>Observes windows from outside their processes and changes which one has focus. Never injects.</summary>
public interface IForegroundGuard
{
    /// <summary>Raised on an arbitrary thread. Handlers must only enqueue.</summary>
    event Action<WindowEvent>? WindowChanged;
    void Start();
    void Stop();
    WindowHandle Foreground { get; }
    WindowInfo? Describe(WindowHandle handle);
    IReadOnlyList<WindowInfo> EnumerateWindows();
    FocusAttempt TakeFocus(WindowHandle handle, IReadOnlyList<string> methods);
    /// <summary>
    /// The optional helper behind the "uiaccess" method: "none" where there is no such thing, "starting", "ready",
    /// or the reason why it isn't available. For logs and the self-test.
    /// </summary>
    string HelperState { get; }
    /// <summary>Puts a window at the bottom of the z-order without activating, hiding or closing it.</summary>
    bool SendBehind(WindowHandle handle);
    /// <summary>Puts a window directly behind another one, without activating either.</summary>
    bool PlaceBehind(WindowHandle handle, WindowHandle reference);
}

public sealed record ProcessLaunch(string FileName, IReadOnlyList<string> Arguments, string? WorkingDirectory = null);

public interface IProcessTracker
{
    IReadOnlyList<ProcessInfo> Snapshot();
    /// <summary>Starts a process inside a new job, so that every descendant can be followed.</summary>
    (ProcessKey Root, string JobId) StartTracked(ProcessLaunch launch);
    /// <summary>
    /// Starts a program the way a double-click does. The only way for a program that asks for administrator
    /// rights, which Windows then confirms with the user. It is not put into a job.
    /// </summary>
    void StartThroughShell(ProcessLaunch launch);
    /// <summary>Opens a URI or file with its registered handler.</summary>
    void OpenUri(string uri);
    /// <summary>Asks the windows of these processes to close, as if the user had closed them.</summary>
    void RequestClose(IReadOnlyCollection<ProcessKey> processes);
    /// <summary>Ends processes. Only used after the user confirmed a forced close.</summary>
    void Terminate(IReadOnlyCollection<ProcessKey> processes);
}

/// <summary>Steam's own view of the running game (HKCU\Software\Valve\Steam\RunningAppID).</summary>
public interface ISteamRuntime
{
    /// <summary>Zero when Steam reports no running game, null when the value can't be read.</summary>
    uint? RunningAppId { get; }
    /// <summary>The Steam client's folder, or null when Steam is not installed for this user.</summary>
    string? InstallFolder { get; }
    /// <summary>True while a Steam client is running in this user's session.</summary>
    bool ClientRunning { get; }
    /// <summary>Starts the client without showing its window. False when Steam is not installed or did not start.</summary>
    bool StartSilently();
    /// <summary>
    /// Hands one of Steam's own steam:// addresses to the client. Only addresses that <see cref="SteamLinks.IsValid"/>
    /// accepts are passed on. <paramref name="throughShell"/> asks Windows to find the program registered for
    /// steam:// instead of starting the client found in <see cref="InstallFolder"/> with the address.
    /// </summary>
    bool Open(string address, bool throughShell);
}

public enum SteamAction { Run, Install, Uninstall, Validate, StorePage, Workshop, GameHub, Friends, Chat, Downloads }

/// <summary>
/// The addresses of Steam's browser protocol that this program uses, and nothing else.
/// https://developer.valvesoftware.com/wiki/Steam_browser_protocol
/// </summary>
public static partial class SteamLinks
{
    public static string For(SteamAction action, ulong id = 0) => action switch
    {
        SteamAction.Run => $"steam://rungameid/{id}",
        SteamAction.Install => $"steam://install/{id}",
        SteamAction.Uninstall => $"steam://uninstall/{id}",
        SteamAction.Validate => $"steam://validate/{id}",
        SteamAction.StorePage => $"steam://store/{id}",
        SteamAction.Workshop => $"steam://url/SteamWorkshopPage/{id}",
        SteamAction.GameHub => $"steam://url/GameHub/{id}",
        SteamAction.Friends => "steam://open/friends",
        SteamAction.Chat => $"steam://friends/message/{id}",
        SteamAction.Downloads => "steam://open/downloads",
        _ => throw new ArgumentOutOfRangeException(nameof(action)),
    };

    /// <summary>True for exactly the shapes <see cref="For"/> produces. Nothing else is ever handed to a program.</summary>
    public static bool IsValid(string address) => Shape().IsMatch(address);

    [System.Text.RegularExpressions.GeneratedRegex(@"\Asteam://(?:(?:rungameid|install|uninstall|validate|store|friends/message|url/SteamWorkshopPage|url/GameHub)/[0-9]{1,20}|open/friends|open/downloads)\z")]
    private static partial System.Text.RegularExpressions.Regex Shape();
}

public enum ShellState { Running, NotRunning }

public sealed record ShellCloseResult(bool Closed, string Method, string? Error = null);

public interface IShellController
{
    ShellState State { get; }
    ShellCloseResult Close(string method);
    /// <summary>Starts the shell if it isn't running and shows the taskbar. Safe to call repeatedly.</summary>
    bool Restore();
    void SetTaskbarVisible(bool visible);
}

/// <param name="Hdr">Null for a display that has no HDR to switch.</param>
/// <param name="Primary">The display Windows calls the main one, where a game opens unless told otherwise.</param>
public sealed record DisplayState(string Device, int Width, int Height, int RefreshHz, bool? Hdr, bool Primary = false);

public sealed record DisplayMode(int Width, int Height, int RefreshHz);

public interface IDisplayController
{
    IReadOnlyList<DisplayState> Capture();
    bool Apply(DisplayState state);
    /// <summary>The modes Windows lists for a display: what its adapter and the screen itself both say they can do.</summary>
    IReadOnlyList<DisplayMode> Modes(string device);
}

/// <summary>
/// What a single game wants of the display while it runs. Every part that is null is left as it is, and a game
/// without any wish leaves the display alone altogether, which is the default: every change of mode blanks the screen.
/// </summary>
public sealed record GameDisplay(int? Width = null, int? Height = null, int? RefreshHz = null, bool? Hdr = null)
{
    public const int LeastSide = 480, MostSide = 16384, LeastHz = 24, MostHz = 1000;

    public bool Empty => Width is null && Height is null && RefreshHz is null && Hdr is null;

    /// <summary>Resolution comes whole or not at all, and nothing is outside what a display could ever be.</summary>
    public bool Valid => (Width is null) == (Height is null)
        && Width is null or (>= LeastSide and <= MostSide) && Height is null or (>= LeastSide and <= MostSide)
        && RefreshHz is null or (>= LeastHz and <= MostHz);

    /// <summary>The display as this game wants it, starting from how it is now.</summary>
    public DisplayState On(DisplayState now) => now with
    {
        Width = Width ?? now.Width, Height = Height ?? now.Height, RefreshHz = RefreshHz ?? now.RefreshHz,
        // A display without HDR has none to switch.
        Hdr = now.Hdr is null ? null : Hdr ?? now.Hdr,
    };
}

public enum PowerAction { Sleep, Restart, ShutDown }

public sealed record PowerPlan(Guid Id, string Name);

public static class PowerLimit
{
    /// <summary>The one power plan this program ever makes: the limited copy. Its id is ours, so a leftover is always found.</summary>
    public static readonly Guid Plan = new("8dddab0c-5a2c-4794-943a-37b7050e3444");
    /// <summary>Windows' own Balanced plan, the same on every PC.</summary>
    public static readonly Guid Balanced = new("381b4222-f694-41f0-9685-ff5bb260df2e");
    public const int Least = 50;
}

public interface IPowerController
{
    Guid? ActivePlan { get; }
    bool SetActivePlan(Guid plan);
    /// <summary>The power plans this PC has. Many PCs have a single one, and then there is nothing to choose.</summary>
    IReadOnlyList<PowerPlan> Plans();
    /// <summary>
    /// Makes <see cref="PowerLimit.Plan"/> a copy of the given plan in which the processor may run at no more than
    /// the given percent of its speed, on mains and on battery, and makes that copy the active plan.
    /// </summary>
    bool ActivateLimited(Guid basePlan, int maxProcessorPercent);
    /// <summary>Removes that copy, unless it is the active plan.</summary>
    void RemoveLimited();
    void Perform(PowerAction action);
}

/// <summary>
/// One rule for what a secret may be called, for every secret store. A name becomes a file name on Windows, so it
/// is letters, digits, '.', '-' and '_' only, with a letter or digit at both ends and never two dots in a row.
/// Versions up to 1.0.1 had this rule in the Windows store alone, without the dot, while the Steam key was kept
/// under names with a dot: the simulator took them, and Windows refused every key.
/// </summary>
public static class SecretNames
{
    public const int MaxLength = 64;

    public static bool IsValid(string? name) =>
        name is { Length: > 0 and <= MaxLength } && char.IsAsciiLetterOrDigit(name[0]) && char.IsAsciiLetterOrDigit(name[^1])
        && name.All(c => char.IsAsciiLetterOrDigit(c) || c is '.' or '-' or '_') && !name.Contains("..", StringComparison.Ordinal);

    /// <exception cref="ArgumentException">The name is not one a secret may have.</exception>
    public static string Checked(string name) => IsValid(name) ? name : throw new ArgumentException("Invalid secret name", nameof(name));
}

/// <summary>Every implementation takes exactly the names <see cref="SecretNames.IsValid"/> allows and throws <see cref="ArgumentException"/> for others.</summary>
public interface ISecretStore
{
    void Set(string name, string secret);
    string? Get(string name);
    void Delete(string name);
    /// <summary>The names of all stored secrets. The diagnostics export uses them to make sure no stored value leaves the PC.</summary>
    IReadOnlyList<string> Names { get; }
}

/// <param name="Os">Product and version as Windows names itself, such as "Windows 11 Pro 24H2".</param>
/// <param name="OsBuild">Build with its update revision, such as "26100.2314".</param>
public sealed record SystemSummary(string Os, string OsBuild, string Cpu, int LogicalCores, long MemoryMb, IReadOnlyList<string> Gpus);

/// <summary>What a remote diagnosis needs to know about the PC, and nothing that identifies it.</summary>
public interface ISystemInfo
{
    SystemSummary Describe();
}

/// <param name="Level">0 to 1, as the volume slider of the system shows it.</param>
public sealed record AudioLevel(float Level, bool Muted);

/// <summary>The volume of the device that plays sound by default: the one the system's own volume keys change.</summary>
public interface IAudioControl
{
    /// <returns>Null when there is no device that plays sound, or it could not be asked.</returns>
    AudioLevel? Read();
    /// <summary>Sets the level. A level above zero also takes the mute off, as the volume keys do.</summary>
    /// <returns>False when nothing was changed.</returns>
    bool Set(float level);
}

public enum RadioKind { Wifi, Bluetooth }

/// <param name="Brightness">0 to 1, or null where no screen of this PC lets a program set it.</param>
/// <param name="Wifi">On or off, or null where there is none, or a switch on the device holds it off.</param>
public sealed record QuickFacts(double? Brightness, bool? Wifi, bool? Bluetooth)
{
    public static readonly QuickFacts None = new(null, null, null);
}

/// <summary>What the quick menu can change about the PC besides the volume.</summary>
public interface IQuickSettings
{
    /// <summary>What is known right now. Never waits for hardware: asking a monitor can take a moment, so that happens in the background.</summary>
    QuickFacts Read();
    /// <param name="level">0 to 1.</param>
    bool SetBrightness(double level);
    bool SetRadio(RadioKind kind, bool on);
}

public interface INetworkStatus
{
    bool IsOnline { get; }
}

public enum RegistryRoot { CurrentUser, LocalMachine }

/// <summary>
/// Reads the Windows registry, where most launchers note what they installed. Reading only: nothing in this
/// program writes there. Missing keys and keys that may not be read answer with nothing instead of an error.
/// </summary>
public interface IRegistryReader
{
    /// <param name="wow32">Look in the part of the registry that 32-bit programs see (WOW6432Node).</param>
    IReadOnlyList<string> SubKeys(RegistryRoot root, string path, bool wow32 = false);
    /// <summary>A text value, or a number as decimal text. Null when the key or the value is not there.</summary>
    string? Value(RegistryRoot root, string path, string name, bool wow32 = false);
}

/// <summary>Where there is no registry: nothing is ever found.</summary>
public sealed class NoRegistry : IRegistryReader
{
    public static NoRegistry Instance { get; } = new();
    public IReadOnlyList<string> SubKeys(RegistryRoot root, string path, bool wow32 = false) => [];
    public string? Value(RegistryRoot root, string path, string name, bool wow32 = false) => null;
}

/// <summary>Starts apps that Windows installed as packages, such as games from the Xbox app.</summary>
public interface IPackagedApps
{
    /// <summary>
    /// Asks Windows to start the app with this application user model id (package family, "!", app id).
    /// https://learn.microsoft.com/windows/win32/api/shobjidl_core/nf-shobjidl_core-iapplicationactivationmanager-activateapplication
    /// </summary>
    /// <returns>The process Windows started for it, or null when Windows refused.</returns>
    int? Activate(string appUserModelId);
}

/// <summary>A program in the Start menu, as the user would recognize it.</summary>
/// <param name="Shortcut">The shortcut file itself.</param>
/// <param name="Target">The program the shortcut starts.</param>
public sealed record StartMenuProgram(string Name, string Shortcut, string Target, string? Arguments, string? WorkingDirectory);

public interface IProgramList
{
    /// <summary>The programs in the Start menu of this user and of all users. Only shortcuts to programs, no documents or web links.</summary>
    IReadOnlyList<StartMenuProgram> StartMenu();
}

/// <summary>Strict mode's second desktop, as far as it can be tried without a session.</summary>
public interface ISessionDesktopProbe
{
    /// <summary>Makes a desktop and lets it go again.</summary>
    /// <param name="show">Also put it on screen for a moment, and the user's own back.</param>
    (bool Ok, string Detail) Try(bool show);
}

/// <summary>Everything the session engine needs from the operating system.</summary>
public sealed record PlatformServices(
    string Name,
    IForegroundGuard Foreground,
    IProcessTracker Processes,
    ISteamRuntime Steam,
    IShellController Shell,
    IDisplayController Display,
    IPowerController Power,
    ISecretStore Secrets,
    INetworkStatus Network,
    IInputGuard Input,
    ISystemInfo Info)
{
    /// <summary>
    /// True when this process has more rights than the user's desktop. A shell started from here would run with
    /// those rights too, so sessions then leave the shell alone.
    /// </summary>
    public bool Elevated { get; init; }

    /// <summary>
    /// True when this process lives on a session desktop of its own (strict mode). The shell controller then shows
    /// and leaves that desktop in place of closing and starting Explorer, which keeps running on the user's own.
    /// </summary>
    public bool SessionDesktop { get; init; }

    /// <summary>Null where there are no desktops to switch between.</summary>
    public ISessionDesktopProbe? StrictProbe { get; init; }

    /// <summary>Null where the system's volume can't be reached.</summary>
    public IAudioControl? Audio { get; init; }

    /// <summary>Frame rates of the running game. Null where nothing can measure them.</summary>
    public IFrameMeter? Frames { get; init; }

    /// <summary>Brightness and radios for the quick menu. Null where this platform has none to offer.</summary>
    public IQuickSettings? Quick { get; init; }

    public IRegistryReader Registry { get; init; } = NoRegistry.Instance;

    /// <summary>Null where Windows' packaged apps don't exist.</summary>
    public IPackagedApps? Apps { get; init; }

    /// <summary>Null where there is no Start menu to read.</summary>
    public IProgramList? Programs { get; init; }
}

/// <summary>A registry that exists only in memory, for the simulator and for tests.</summary>
public sealed class MemoryRegistry : IRegistryReader
{
    private readonly Dictionary<string, Dictionary<string, string>> _keys = new(StringComparer.OrdinalIgnoreCase);

    private static string Name(RegistryRoot root, string path, bool wow32) => $"{root}|{wow32}|{path.Trim('\\')}";

    public MemoryRegistry Set(RegistryRoot root, string path, string name, string value, bool wow32 = false)
    {
        var key = Name(root, path, wow32);
        if (!_keys.TryGetValue(key, out var values)) _keys[key] = values = new(StringComparer.OrdinalIgnoreCase);
        values[name] = value;
        return this;
    }

    public IReadOnlyList<string> SubKeys(RegistryRoot root, string path, bool wow32 = false)
    {
        var prefix = Name(root, path, wow32) + "\\";
        return [.. _keys.Keys.Where(k => k.StartsWith(prefix, StringComparison.OrdinalIgnoreCase)).Select(k => k[prefix.Length..].Split('\\')[0]).Distinct(StringComparer.OrdinalIgnoreCase)];
    }

    public string? Value(RegistryRoot root, string path, string name, bool wow32 = false) =>
        _keys.TryGetValue(Name(root, path, wow32), out var values) && values.TryGetValue(name, out var value) ? value : null;
}
