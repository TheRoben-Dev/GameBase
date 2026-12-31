using App.Core.Config;
using App.Core.Focus;
using App.Core.Platform;
using App.Core.Session;

namespace App.Tests.Unit;

public class FocusTests
{
    [Fact]
    public void Known_interrupters_are_found_by_their_processes_and_windows_own_are_always_listed()
    {
        var none = Interrupters.On(["GameBase.Host", "steam", "explorer", "notepad"]);
        Assert.Equal(["windows-notifications", "game-bar"], none.Select(i => i.Program.Id));
        Assert.All(none, i => Assert.False(i.Running));

        var some = Interrupters.On(["Discord.exe", "NVIDIA Overlay", "GameBar", "gamebarftserver", "RTSS", "ms-teams", "discordance"]);
        Assert.Equal(["windows-notifications", "game-bar", "discord", "nvidia", "rtss", "chat"], some.Select(i => i.Program.Id));
        Assert.Equal([false, true, true, true, true, true], some.Select(i => i.Running));
    }

    [Fact]
    public void Only_documented_addresses_of_windows_settings_are_ever_opened()
    {
        Assert.All(Interrupters.Known, i =>
        {
            Assert.True(i.SettingsUri is null || (i.PartOfWindows && System.Text.RegularExpressions.Regex.IsMatch(i.SettingsUri, "^ms-settings:[a-z-]+$")), i.Id);
            Assert.False(string.IsNullOrWhiteSpace(i.Does) || string.IsNullOrWhiteSpace(i.TurnOff));
        });
        Assert.Equal(Interrupters.Known.Count, Interrupters.Known.Select(i => i.Id).Distinct().Count());
        Assert.Null(Interrupters.Find("ms-settings:notifications"));
        Assert.Equal("ms-settings:gaming-gamebar", Interrupters.Find("game-bar")!.SettingsUri);
    }

    private static readonly DateTimeOffset T0 = new(2026, 1, 1, 0, 0, 0, TimeSpan.Zero);
    private static readonly WindowClassifier BuiltIn = new(WindowClassifier.BuiltInRules());
    private static readonly ClassifierContext Context = new("steam:1", new HashSet<int> { 5 }, new HashSet<int> { 1 });

    private static WindowInfo W(string process, string title = "", int pid = 99, string cls = "X", long handle = 7) =>
        new(new(handle), pid, process, cls, title, true, Width: 800, Height: 600);

    [Theory]
    [InlineData("steam", "Cloud Sync Conflict", WindowClass.Required)]
    [InlineData("steamwebhelper", "Steam Subscriber Agreement", WindowClass.Required)]
    [InlineData("steamwebhelper", "Steam", WindowClass.Noise)]
    [InlineData("EasyAntiCheat_EOS", "", WindowClass.Required)]
    [InlineData("Battle.net", "Battle.net", WindowClass.Noise)]
    [InlineData("explorer", "Documents", WindowClass.Noise)]
    [InlineData("AcmeUpdater", "New version", WindowClass.Noise)]
    [InlineData("somethingelse", "?", WindowClass.Unknown)]
    public void Built_in_rules(string process, string title, WindowClass expected) =>
        Assert.Equal(expected, BuiltIn.Classify(W(process, title), Context).Class);

    [Fact]
    public void Own_and_game_processes_win_over_general_rules()
    {
        Assert.Equal(WindowClass.Own, BuiltIn.Classify(W("explorer", pid: 1), Context).Class);
        Assert.Equal(WindowClass.Game, BuiltIn.Classify(W("GameUpdater", pid: 5), Context).Class);
    }

    [Fact]
    public void Per_game_rules_win_for_that_game_only()
    {
        var c = new WindowClassifier([
            new() { Id = "general", Class = WindowClass.Noise, Process = "modtool" },
            new() { Id = "special", Class = WindowClass.Required, Process = "modtool", Games = ["steam:1"] }]);
        Assert.Equal("special", c.Classify(W("modtool"), Context).Rule);
        Assert.Equal("general", c.Classify(W("modtool"), Context with { GameId = "steam:2" }).Rule);
    }

    [Fact]
    public void Unusable_rules_are_reported_and_left_out()
    {
        var warnings = new List<string>();
        var c = new WindowClassifier([
            new() { Id = "broken", Class = WindowClass.Noise, Process = "(" },
            new() { Id = "lookahead", Class = WindowClass.Noise, Process = "a(?=b)" },
            new() { Id = "empty", Class = WindowClass.Noise },
            new() { Id = "fine", Class = WindowClass.Noise, Process = "^z$" }], warnings.Add);
        Assert.Equal(WindowClass.Unknown, c.Classify(W("a"), Context).Class);
        Assert.Equal(WindowClass.Noise, c.Classify(W("z"), Context).Class);
        Assert.Equal(3, warnings.Count);
    }

    [Fact]
    public void A_pattern_that_would_backtrack_forever_answers_at_once()
    {
        var c = new WindowClassifier([new() { Id = "evil", Class = WindowClass.Noise, Title = "^(a+)+$" }]);
        var watch = System.Diagnostics.Stopwatch.StartNew();
        Assert.Equal(WindowClass.Unknown, c.Classify(W("p", new string('a', 5000) + "!"), Context).Class);
        Assert.True(watch.Elapsed < TimeSpan.FromSeconds(2), watch.Elapsed.ToString());
    }

    [Fact]
    public void Every_built_in_rule_is_usable()
    {
        var warnings = new List<string>();
        _ = new WindowClassifier(WindowClassifier.BuiltInRules(), warnings.Add);
        Assert.Empty(warnings);
    }

    [Fact]
    public void Refocus_stops_after_the_limit_and_stays_stopped()
    {
        var policy = new FocusPolicy(new());
        var noise = new Classification(WindowClass.Noise, "n");
        for (var i = 0; i < 4; i++) Assert.Equal(FocusAction.Correct, policy.Decide(W("p", handle: i), noise, T0.AddMilliseconds(i * 100)).Action);
        Assert.Equal(FocusAction.Yield, policy.Decide(W("p"), noise, T0.AddSeconds(1)).Action);
        Assert.Equal(FocusAction.Yield, policy.Decide(W("p"), noise, T0.AddMinutes(5)).Action);
    }

    [Fact]
    public void Occasional_popups_never_reach_the_limit()
    {
        var policy = new FocusPolicy(new());
        for (var i = 0; i < 50; i++)
            Assert.Equal(FocusAction.Correct, policy.Decide(W("p"), new(WindowClass.Noise, "n"), T0.AddSeconds(i * 3)).Action);
    }

    [Fact]
    public void Unknown_is_corrected_but_listed_and_the_user_can_allow_it()
    {
        var policy = new FocusPolicy(new());
        var unknown = new Classification(WindowClass.Unknown, "no-rule");
        var first = policy.Decide(W("p"), unknown, T0);
        Assert.Equal((FocusAction.Correct, true), (first.Action, first.NeedsAttention));
        policy.Allow(new(7));
        Assert.Equal(FocusAction.Allow, policy.Decide(W("p"), unknown, T0).Action);
    }

    [Fact]
    public void Timeline_round_trips()
    {
        var writer = new StringWriter();
        var timeline = new FocusTimeline(writer);
        var record = new FocusRecord
        {
            At = T0, State = "InGame", GameId = "steam:1", Window = W("p", "Title"),
            Class = WindowClass.Noise, Rule = "n", Action = FocusAction.Correct, Method = "direct", Restored = true, TookMs = 1.5,
        };
        timeline.Add(record);
        Assert.Equal(record, Assert.Single(FocusTimeline.Read(new StringReader(writer.ToString()))));
    }

    [Fact]
    public async Task The_timeline_can_be_read_while_the_session_goes_on_writing_it()
    {
        // The Windows test of a waiting launcher reads the records while the engine's thread adds to them. Once, on
        // the test machine, that ended in "Collection was modified".
        var timeline = new FocusTimeline(capacity: 50);
        var record = new FocusRecord { At = T0, State = "Home", Window = W("p", "Title"), Class = WindowClass.Noise, Rule = "n", Action = FocusAction.Correct };
        using var stop = new CancellationTokenSource();
        var writing = Task.Run(() => { while (!stop.IsCancellationRequested) timeline.Add(record); }, TestContext.Current.CancellationToken);
        try
        {
            // On a busy machine the writer may start late. The reading only counts once it is under way.
            while (timeline.Records.Count < 50) await Task.Delay(1, TestContext.Current.CancellationToken);
            for (var i = 0; i < 20_000; i++) Assert.Equal(50, timeline.Records.Count(r => r.State == "Home"));
        }
        finally
        {
            stop.Cancel();
            await writing;
        }
        Assert.Equal(50, timeline.Records.Count);
    }

    [Fact]
    public void Exit_is_possible_from_every_state()
    {
        foreach (var state in Enum.GetValues<SessionState>())
            Assert.Equal(SessionState.Exiting, SessionMachine.Next(state, SessionTrigger.Exit));
    }
}
