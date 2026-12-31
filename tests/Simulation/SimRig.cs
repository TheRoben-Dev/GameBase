using App.Core.Config;
using App.Core.Diagnostics;
using App.Core.Focus;
using App.Core.Platform;
using App.Core.Safety;
using App.Core.Session;
using App.Core.Stores;
using App.Platform.Sim;

namespace App.Tests.Simulation;

public sealed class ManualTime : TimeProvider
{
    private DateTimeOffset _now = new(2026, 1, 1, 0, 0, 0, TimeSpan.Zero);
    public override DateTimeOffset GetUtcNow() => _now;
    public override long GetTimestamp() => _now.Ticks;
    public override long TimestampFrequency => TimeSpan.TicksPerSecond;
    public void Advance(double ms) => _now = _now.AddMilliseconds(ms);
}

/// <summary>The real engine over a simulated Windows, on manual time.</summary>
public sealed class SimRig : IDisposable
{
    public ManualTime Time { get; } = new();
    public SimWorld World { get; }
    public SimStore Store { get; }
    public SessionEngine Engine { get; }
    public WindowHandle Ui { get; }
    public List<SessionView> History { get; } = [];
    /// <summary>Longest time without our UI, the game or a required dialog in front, while in a session.</summary>
    public double WorstStolenMs { get; private set; }

    public string Home { get; } = Directory.CreateTempSubdirectory("gm-sim-").FullName;
    public SnapshotStore Snapshot { get; }
    public PlatformServices Os { get; }

    /// <param name="safety">Builds another safety net than the direct one.</param>
    public SimRig(Dictionary<string, string>? flags = null, bool safeMode = false, bool elevated = false,
        Func<SimRig, ISafetyNet>? safety = null, bool enter = true, bool sessionDesktop = false, bool shellStays = false, ILog? log = null)
    {
        World = new(Time);
        Store = new(World);
        Snapshot = new(Path.Combine(Home, "snapshot.json"));
        World.ShellStays = shellStays;
        Os = SimPlatform.Create(World) with { Elevated = elevated, SessionDesktop = sessionDesktop };
        Engine = new(Os, safety?.Invoke(this) ?? new DirectSafetyNet(Snapshot, Os, NullLog.Instance), new("test", safeMode),
            new(flags), new(WindowClassifier.BuiltInRules()), Time, log ?? NullLog.Instance);
        Engine.Changed += History.Add;
        var ui = World.StartProcess("ui");
        Ui = World.OpenWindow(ui.Pid, "UI").Handle;
        Engine.SetUiWindow(Ui, ui.Pid);
        if (!enter) return;
        Engine.Enter();
        Run(100);
    }

    public SessionView View => Engine.View;
    public string FrontProcess => World.Processes.FirstOrDefault(p => World.Windows.Any(w => w.Handle == World.Foreground && w.Pid == p.Pid))?.Name ?? "none";

    /// <summary>The simulated display, to see how it is set and what was changed about it.</summary>
    public SimPlatform Screen => (SimPlatform)Os.Display;

    public void Launch(string scenario, bool keepExplorer = false, GameDisplay? display = null)
    {
        Store.ForcedScenario = scenario;
        var game = SimStore.Library[0] with { KeepExplorer = keepExplorer, Display = display };
        // Completed synchronously on manual time, so that the test does not depend on the thread pool.
        Start(game, Store.LaunchAsync(game, default).Result);
    }

    /// <summary>Hands the engine a launch that a store already made, and waits until the engine has its answer.</summary>
    public void Start(Game game, LaunchSession session)
    {
        var ready = new ManualResetEventSlim();
        Engine.WorkAvailable += ready.Set;
        Engine.StartGame(game, _ => Task.FromResult(session));
        ready.Reset();
        Engine.Step();
        ready.Wait(TimeSpan.FromSeconds(10));
        Engine.WorkAvailable -= ready.Set;
    }

    public void Run(double ms)
    {
        double stolen = 0;
        for (double t = 0; t < ms; t += 50)
        {
            Time.Advance(50);
            World.Step();
            Engine.Step();
            stolen = FrontProcess is "ui" or "5000" or "steam" ? 0 : stolen + 50;
            WorstStolenMs = Math.Max(WorstStolenMs, stolen);
        }
    }

    public void Dispose()
    {
        Engine.Dispose();
        Directory.Delete(Home, recursive: true);
    }
}
