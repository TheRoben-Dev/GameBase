using App.Core.Input;
using App.Core.Platform;

namespace App.Platform.Sim;

/// <summary>The platform interfaces on top of a <see cref="SimWorld"/>.</summary>
public sealed class SimPlatform(SimWorld world) : IForegroundGuard, IProcessTracker, ISteamRuntime, IShellController,
    IDisplayController, IPowerController, ISecretStore, INetworkStatus, IInputGuard, ISystemInfo, IAudioControl, IQuickSettings, IFrameMeter
{
    // The simulated game runs at a steady rate with a small wobble, so that the menu has something to show.
    private int? _measured;
    public void Watch(int? pid) => _measured = pid;
    FrameStats? IFrameMeter.Read() => _measured is null || world.FrameRate is not { } rate ? null : new(rate, Math.Round(rate * 0.82, 1));
    public string? Problem => world.FrameRate is null ? "no-tool" : null;
    /// <summary>The process whose frames are measured right now.</summary>
    public int? Measured => _measured;

    private readonly Dictionary<string, string> _secrets = [];
    private DisplayState _display = new("SIM-1", 1920, 1080, 60, false, Primary: true);
    /// <summary>How the simulated display is set right now, and every change that was made to it, in order.</summary>
    public DisplayState DisplayNow => _display;
    public List<DisplayState> DisplayChanges { get; } = [];
    private int _jobs;

    public static PlatformServices Create(SimWorld world)
    {
        var p = new SimPlatform(world);
        return new("simulator", p, p, p, p, p, p, p, p, p, p) { Audio = p, Quick = p, Frames = p };
    }

    public event Action<WindowEvent>? WindowChanged
    {
        add => world.WindowChanged += value;
        remove => world.WindowChanged -= value;
    }

    void IForegroundGuard.Start() { }
    void IForegroundGuard.Stop() { }
    public string HelperState => "none";
    public WindowHandle Foreground => world.Foreground;

    public WindowInfo? Describe(WindowHandle handle) => EnumerateWindows().FirstOrDefault(w => w.Handle == handle);

    public IReadOnlyList<WindowInfo> EnumerateWindows()
    {
        var names = world.Processes.ToDictionary(p => p.Pid, p => p.Name);
        return [.. world.Windows.Select(w => new WindowInfo(w.Handle, w.Pid, names.GetValueOrDefault(w.Pid, "?"), w.ClassName, w.Title,
            Visible: !w.Hidden, CoversMonitor: w is { Width: >= 1920, Height: >= 1080 }, Width: w.Width, Height: w.Height))];
    }

    public FocusAttempt TakeFocus(WindowHandle handle, IReadOnlyList<string> methods) =>
        methods.Count > 0 && world.Activate(handle) ? new(true, methods[0], [methods[0]]) : new(false, null, methods);

    public bool SendBehind(WindowHandle handle) => world.SendBehind(handle);
    public bool PlaceBehind(WindowHandle handle, WindowHandle reference) => world.PlaceBehind(handle, reference);

    public IReadOnlyList<ProcessInfo> Snapshot() => world.Processes;

    public (ProcessKey Root, string JobId) StartTracked(ProcessLaunch launch)
    {
        var job = $"job-{++_jobs}";
        var name = launch.FileName.Split('\\', '/')[^1];
        return (world.StartProcess(Path.GetFileNameWithoutExtension(name), launch.FileName, job: job).Key, job);
    }

    public void StartThroughShell(ProcessLaunch launch) => world.StartProcess(Path.GetFileNameWithoutExtension(launch.FileName.Split('\\', '/')[^1]), launch.FileName);

    public void OpenUri(string uri) => world.OpenUri(uri);

    public void RequestClose(IReadOnlyCollection<ProcessKey> processes) =>
        world.After(300, () => Terminate(processes));

    public void Terminate(IReadOnlyCollection<ProcessKey> processes)
    {
        foreach (var p in processes) world.EndProcess(p.Pid);
        world.RunningAppId = 0;
    }

    public uint? RunningAppId => world.RunningAppId;
    public string? InstallFolder => world.SteamFolder;
    public bool ClientRunning => world.SteamClientRunning;

    public bool StartSilently()
    {
        if (world.SteamFolder is null || !world.SteamExeWorks) return false;
        world.SteamClientRunning = true;
        world.AskSteam("-silent");
        return true;
    }

    public bool Open(string address, bool throughShell)
    {
        if (!SteamLinks.IsValid(address) || world.SteamFolder is null || (!throughShell && !world.SteamExeWorks)) return false;
        world.SteamClientRunning = true;
        world.AskSteam(address);
        return true;
    }

    public ShellState State => world.ShellRunning ? ShellState.Running : ShellState.NotRunning;

    public ShellCloseResult Close(string method)
    {
        if (method == "hide") { world.TaskbarVisible = false; return new(false, "hide"); }
        if (world.ShellStays) return new(false, method, "refused");
        world.ShellRunning = false;
        return new(true, method == "auto" ? "restart-manager" : method);
    }

    public bool Restore() => world.ShellRunning = world.TaskbarVisible = true;
    public void SetTaskbarVisible(bool visible) => world.TaskbarVisible = visible;

    public IReadOnlyList<DisplayState> Capture() => [_display];
    public bool Apply(DisplayState state)
    {
        if (world.DisplayRefuses) return false;
        DisplayChanges.Add(_display = state);
        return true;
    }
    public IReadOnlyList<DisplayMode> Modes(string device) => device != _display.Device ? [] :
    [
        new(1280, 720, 60), new(1280, 720, 120), new(1920, 1080, 60), new(1920, 1080, 120), new(1920, 1080, 144),
        new(2560, 1440, 60), new(2560, 1440, 120), new(2560, 1440, 144), new(3840, 2160, 60),
    ];

    // Not the ID of any real Windows power plan.
    public Guid? ActivePlan { get; private set; } = new Guid("51000000-0000-4000-8000-000000000001");
    public bool SetActivePlan(Guid plan) { ActivePlan = plan; return true; }
    public IReadOnlyList<PowerPlan> Plans() => [.. world.OnePowerPlan ? [SimPlans[0]] : SimPlans, .. LimitedTo is null ? Array.Empty<PowerPlan>() : [new PowerPlan(PowerLimit.Plan, "Limited")]];
    /// <summary>The limited copy of a plan, while there is one: what it was copied from and how far the processor may go.</summary>
    public (Guid From, int Percent)? LimitedTo { get; private set; }
    public bool ActivateLimited(Guid basePlan, int maxProcessorPercent)
    {
        if (world.PowerRefuses || basePlan == PowerLimit.Plan || maxProcessorPercent is < PowerLimit.Least or > 100) return false;
        LimitedTo = (basePlan, maxProcessorPercent);
        ActivePlan = PowerLimit.Plan;
        return true;
    }
    public void RemoveLimited() { if (ActivePlan != PowerLimit.Plan) LimitedTo = null; }
    private static readonly PowerPlan[] SimPlans =
        [new(new("51000000-0000-4000-8000-000000000001"), "Balanced"), new(new("51000000-0000-4000-8000-000000000002"), "High performance"), new(new("51000000-0000-4000-8000-000000000003"), "Power saver")];

    // Brightness and radios of a PC that has all three, unless the world says otherwise.
    QuickFacts IQuickSettings.Read() => world.Quick;
    public bool SetBrightness(double level)
    {
        if (world.Quick.Brightness is null) return false;
        world.Quick = world.Quick with { Brightness = Math.Clamp(level, 0, 1) };
        return true;
    }
    public bool SetRadio(RadioKind kind, bool on)
    {
        if ((kind == RadioKind.Wifi ? world.Quick.Wifi : world.Quick.Bluetooth) is null) return false;
        world.Quick = kind == RadioKind.Wifi ? world.Quick with { Wifi = on } : world.Quick with { Bluetooth = on };
        // Without Wi-Fi this simulated PC has no network.
        if (kind == RadioKind.Wifi) world.Online = on;
        return true;
    }
    /// <summary>The simulator must never touch the machine it runs on, so this only records the request.</summary>
    public void Perform(PowerAction action) => LastPowerAction = action;
    public PowerAction? LastPowerAction { get; private set; }

    // A volume of its own: the simulator never touches the sound of the machine it runs on.
    private AudioLevel _audio = new(0.6f, false);
    public AudioLevel? Read()
    {
        // A sound device that does not answer, for as long as the test holds it.
        world.AudioHeld?.Wait();
        return _audio;
    }
    public bool Set(float level)
    {
        _audio = new(Math.Clamp(level, 0, 1), _audio.Muted && level <= 0);
        return true;
    }

    // The same names as on Windows are taken and refused, so that a name Windows would refuse fails here first.
    public void Set(string name, string secret) => _secrets[SecretNames.Checked(name)] = secret;
    public string? Get(string name) => _secrets.GetValueOrDefault(SecretNames.Checked(name));
    public void Delete(string name) => _secrets.Remove(SecretNames.Checked(name));
    public IReadOnlyList<string> Names => [.. _secrets.Keys];

    public SystemSummary Describe() => new("Simulated Windows 11", "26100.0", "Simulated CPU", 8, 16384, ["Simulated GPU"]);

    public bool IsOnline => world.Online;

    public event Action<InputSignal>? Signaled
    {
        add => world.Signaled += value;
        remove => world.Signaled -= value;
    }

    void IInputGuard.Start(InputGuardOptions options) => world.InputGuard = options;
    void IInputGuard.Report(PadState state) => world.ReportPad(state);
    void IInputGuard.Stop() => (world.InputGuard, world.PointerMode) = (null, false);
    public bool PointerMode { get => world.PointerMode; set => world.PointerMode = value; }
    public bool Type(string text)
    {
        if (world.TypingRefused) return false;
        world.Typed.Add((world.Foreground, text));
        return true;
    }
    public IReadOnlyList<string> Active => world.InputGuard is { } o ? o.BlockSystemKeys ? ["hotkey", "key-block", "controller"] : ["hotkey", "controller"] : [];
}
