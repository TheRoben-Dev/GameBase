using System.Reflection;
using App.Core.Config;
using App.Core.Focus;
using App.Core.Input;
using App.Core.Session;
using App.Platform.Sim;

namespace App.Tests.Simulation;

/// <summary>
/// Focus timelines as regression tests, in two directions. Each scripted session must still produce the timeline
/// that is stored under tests/Timelines, so a change in the engine's focus behavior shows up as a diff to review.
/// And every stored timeline, including ones recorded on real Windows under tests/Timelines/recorded, must replay
/// to the same decisions with the current rules.
///
/// After an intended change, write the files again with UPDATE_TIMELINES=1 and review the diff.
/// </summary>
public class TimelineTests
{
    private static readonly string Folder = Path.GetFullPath(typeof(TimelineTests).Assembly
        .GetCustomAttributes<AssemblyMetadataAttribute>().First(a => a.Key == "Timelines").Value!);

    private static readonly Dictionary<string, Action<SimRig>> Scripts = new()
    {
        ["quick-menu"] = rig =>
        {
            rig.Launch(SimScenarios.Normal);
            rig.Run(3000);
            rig.World.Signal(InputSignal.Menu);
            rig.Run(1000);
            rig.World.Signal(InputSignal.Menu);
            rig.Run(1000);
            // A game that keeps handing focus to the UI.
            for (var i = 0; i < 6; i++) { rig.World.Activate(rig.Ui); rig.Run(100); }
        },
        ["show-windows-after-timeout"] = rig =>
        {
            rig.Launch(SimScenarios.Slow);
            rig.Run(46_000);
            rig.Engine.Choose(LaunchChoice.ShowWindows);
            rig.Run(100);
            var installer = rig.World.StartProcess("vcredist", @"C:\Games\5000\redist\vcredist.exe");
            rig.World.OpenWindow(installer.Pid, "Setup", width: 500, height: 300);
            rig.Run(2000);
        },
        ["user-shows-unknown-window"] = rig =>
        {
            rig.Launch(SimScenarios.Normal);
            rig.Run(3000);
            var tool = rig.World.StartProcess("mysterytool", @"C:\Apps\mysterytool.exe");
            var window = rig.World.OpenWindow(tool.Pid, "Hello", width: 500, height: 300);
            rig.Run(500);
            rig.Engine.ResolveAttention(rig.View.Attention.Single().Id, show: true);
            rig.Run(500);
            rig.World.Activate(window.Handle);
            rig.Run(500);
        },
        ["launcher-takes-focus-and-waits"] = rig =>
        {
            rig.Launch(SimScenarios.Slow);
            rig.Run(500);
            var launcher = rig.World.StartProcess("upc", @"C:\Program Files (x86)\Ubisoft\Ubisoft Game Launcher\upc.exe");
            var first = rig.World.OpenWindow(launcher.Pid, "Ubisoft Connect", width: 1280, height: 720);
            rig.Run(5000);
            // The user answers it, and the launcher shows its next window.
            rig.World.CloseWindow(first.Handle);
            rig.World.OpenWindow(launcher.Pid, "Cloud save", width: 600, height: 300);
            rig.Run(2000);
        },
        ["launcher-passes-by"] = rig =>
        {
            rig.Launch(SimScenarios.Normal);
            var launcher = rig.World.StartProcess("epicgameslauncher", @"C:\Program Files\Epic Games\Launcher\EpicGamesLauncher.exe");
            var window = rig.World.OpenWindow(launcher.Pid, "Epic Games Launcher", width: 1280, height: 720);
            rig.Run(1200);
            rig.World.CloseWindow(window.Handle);
            rig.Run(4000);
            // It comes back while the game runs, and is an interruption like any other.
            rig.World.OpenWindow(launcher.Pid, "Epic Games Launcher", width: 1280, height: 720);
            rig.Run(1000);
        },
    };

    public static TheoryData<string> Names => [.. SimScenarios.All.Select(s => "scenario-" + s), .. Scripts.Keys];

    public static TheoryData<string> Files => [.. Directory.EnumerateFiles(Folder, "*.jsonl", SearchOption.AllDirectories)
        .Select(f => Path.GetRelativePath(Folder, f).Replace('\\', '/')).Order(StringComparer.Ordinal)];

    private static string Record(string name)
    {
        using var rig = new SimRig();
        if (Scripts.TryGetValue(name, out var script)) script(rig);
        else
        {
            rig.Launch(name["scenario-".Length..]);
            rig.Run(20_000);
        }
        return string.Concat(rig.Engine.Timeline.Records.Select(r => FocusTimeline.Serialize(r) + "\n"));
    }

    [Theory]
    [MemberData(nameof(Names))]
    public void Scripted_session_still_produces_its_stored_timeline(string name)
    {
        var file = Path.Combine(Folder, name + ".jsonl");
        var now = Record(name);
        if (Environment.GetEnvironmentVariable("UPDATE_TIMELINES") == "1") File.WriteAllText(file, now);
        Assert.True(File.Exists(file), $"No stored timeline for {name}. Run the tests once with UPDATE_TIMELINES=1.");
        Assert.Equal(File.ReadAllText(file).ReplaceLineEndings("\n"), now);
    }

    [Theory]
    [MemberData(nameof(Files))]
    public void Stored_timeline_replays_to_the_same_decisions(string file)
    {
        using var reader = new StreamReader(Path.Combine(Folder, file));
        var (records, unreadable) = FocusReplay.Load(reader);
        Assert.Equal(0, unreadable);
        var steps = FocusReplay.Run(records, new(WindowClassifier.BuiltInRules()), new FeatureFlags());
        Assert.Empty(steps.Where(s => !s.Same).Select(s => s.ToString()));
    }

    [Theory]
    [MemberData(nameof(Files))]
    public void Stored_timeline_plays_back_in_the_simulator_to_the_same_decisions(string file)
    {
        using var reader = new StreamReader(Path.Combine(Folder, file));
        var steps = SimReplay.Run(FocusReplay.Load(reader).Records, new(WindowClassifier.BuiltInRules()), new FeatureFlags());
        Assert.NotEmpty(steps);
        Assert.Empty(steps.Where(s => !s.Same).Select(s => s.ToString()));
    }

    [Fact]
    public void A_changed_engine_setting_shows_up_when_played_back_in_the_simulator()
    {
        using var reader = new StreamReader(Path.Combine(Folder, "scenario-detached.jsonl"));
        var steps = SimReplay.Run(FocusReplay.Load(reader).Records, new(WindowClassifier.BuiltInRules()),
            new FeatureFlags(new Dictionary<string, string> { ["focus.adoptFullscreen"] = "off" }));
        // Without adoption the engine no longer takes that window for the game. The rules alone could not show this.
        Assert.Contains(steps, s => !s.Same && s.Recorded.Rule == "adopted-fullscreen" && s.Replayed is { Class: WindowClass.Unknown, Action: FocusAction.Correct });
    }

    [Fact]
    public void A_changed_rule_shows_up_as_a_different_decision()
    {
        using var reader = new StreamReader(Path.Combine(Folder, "scenario-focus-steal.jsonl"));
        var records = FocusReplay.Load(reader).Records;
        var rules = WindowClassifier.ParseRules("""[{ "id": "allow-discord", "class": "Required", "process": "^discord$" }]""");
        var steps = FocusReplay.Run(records, new(rules.Concat(WindowClassifier.BuiltInRules())), new FeatureFlags());
        var changed = steps.Where(s => !s.Same).ToList();
        Assert.NotEmpty(changed);
        Assert.All(changed, s => Assert.Equal(("discord", WindowClass.Required, "allow-discord", FocusAction.Surface),
            (s.Record.Window.ProcessName, s.Class, s.Rule, s.Action)));
    }

    [Fact]
    public void A_changed_refocus_limit_shows_up_as_a_different_decision()
    {
        using var reader = new StreamReader(Path.Combine(Folder, "scenario-focus-steal.jsonl"));
        var records = FocusReplay.Load(reader).Records;
        var steps = FocusReplay.Run(records, new(WindowClassifier.BuiltInRules()), new FeatureFlags(new Dictionary<string, string> { ["focus.refocusLimit"] = "1" }));
        Assert.Contains(steps, s => !s.Same && s.Record.Action == FocusAction.Correct && s.Action == FocusAction.Yield);
    }

    [Fact]
    public void A_cut_off_last_line_is_counted_not_fatal()
    {
        var text = File.ReadAllText(Path.Combine(Folder, "scenario-normal.jsonl"));
        var (records, unreadable) = FocusReplay.Load(new StringReader(text + text[..40] + "\n"));
        Assert.NotEmpty(records);
        Assert.Equal(1, unreadable);
    }
}
