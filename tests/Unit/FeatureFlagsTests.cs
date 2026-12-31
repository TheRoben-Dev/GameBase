using App.Core.Config;

namespace App.Tests.Unit;

public class FeatureFlagsTests
{
    private static FeatureFlags Load(string json, List<string>? warnings = null)
    {
        var path = Path.GetTempFileName();
        try { File.WriteAllText(path, json); return FeatureFlags.Load(path, w => warnings?.Add(w)); }
        finally { File.Delete(path); }
    }

    [Fact]
    public void Every_default_is_valid()
    {
        foreach (var flag in FeatureFlags.All)
            Assert.True(flag.Allowed.Length == 0 || flag.Allowed.Contains(flag.Default), flag.Name);
        Assert.Equal(FeatureFlags.All.Count, FeatureFlags.All.Select(f => f.Name).Distinct().Count());
    }

    [Fact]
    public void What_the_settings_screen_offers_are_values_the_flags_take()
    {
        Assert.Equal(UserSettings.Offered.Count, UserSettings.Offered.Select(o => o.Flag.Name).Distinct().Count());
        foreach (var offered in UserSettings.Offered)
        {
            Assert.Contains(offered.Flag, FeatureFlags.All);
            Assert.True(offered.Values.Length >= 2, offered.Flag.Name);
            Assert.Contains(offered.Flag.Default, offered.Values);
            if (offered.Flag.Allowed.Length > 0) Assert.All(offered.Values, v => Assert.Contains(v, offered.Flag.Allowed));
        }
        // A controller's way out of a frozen game can't be switched off from the screen.
        Assert.DoesNotContain("0", UserSettings.Offered.Single(o => o.Flag == FeatureFlags.ExitHoldMs).Values);
    }

    [Fact]
    public void Settings_read_what_the_next_start_will_use()
    {
        var path = Path.Combine(Path.GetTempPath(), $"settings-{Guid.NewGuid():N}.json");
        try
        {
            Assert.Equal("on", UserSettings.Read(path, safeModeUnlessSet: true).Single(s => s.Name == "session.safeMode").Value);
            Assert.Equal("off", UserSettings.Read(path, safeModeUnlessSet: false).Single(s => s.Name == "session.safeMode").Value);
            Assert.False(UserSettings.SessionDecided(path));
            Assert.True(UserSettings.TrySet(path, "focus.guard", "off"));
            Assert.False(UserSettings.SessionDecided(path));
            Assert.True(UserSettings.TrySet(path, "session.safeMode", "off"));
            Assert.True(UserSettings.SessionDecided(path));
            // Once the user has said it, the default of an undecided copy no longer counts.
            Assert.Equal("off", UserSettings.Read(path, safeModeUnlessSet: true).Single(s => s.Name == "session.safeMode").Value);
            Assert.False(UserSettings.TrySet(path, "session.safeMode", "sometimes"));
            Assert.False(UserSettings.TrySet(path, "explorer.closeMethod", "taskkill"));
            Assert.False(UserSettings.TrySet(path, "focus.pollMs", "5"));
            Assert.True(UserSettings.TrySet(path, "explorer.closeMethod", "hide"));
            Assert.Equal("hide", FeatureFlags.Load(path).Get(FeatureFlags.ExplorerClose));
        }
        finally { File.Delete(path); }
    }

    [Fact]
    public void Reads_strings_numbers_comments_and_trailing_commas()
    {
        var flags = Load("""{ "flags": { /* why */ "focus.exitGraceMs": 3500, "focus.exitDetection": "process", } }""");
        Assert.Equal(TimeSpan.FromMilliseconds(3500), flags.GetMs(FeatureFlags.ExitGraceMs));
        Assert.Equal("process", flags.Get(FeatureFlags.ExitDetection));
    }

    [Theory]
    [InlineData("{ not json")]
    [InlineData("[]")]
    [InlineData("""{ "flags": 5 }""")]
    [InlineData("""{ "flags": { "focus.exitDetection": "magic", "focus.exitGraceMs": "-4" } }""")]
    public void Damaged_config_falls_back_to_defaults(string json)
    {
        var flags = Load(json);
        Assert.Equal("auto", flags.Get(FeatureFlags.ExitDetection));
        Assert.Equal(2000, flags.GetInt(FeatureFlags.ExitGraceMs));
    }

    [Fact]
    public void Unknown_flags_are_reported()
    {
        var warnings = new List<string>();
        Load("""{ "flags": { "focus.typo": "on" } }""", warnings);
        Assert.Contains("focus.typo", Assert.Single(warnings));
    }
}

public class GameChoicesTests : IDisposable
{
    private readonly string _folder = Path.Combine(Path.GetTempPath(), $"choices-{Guid.NewGuid():N}");
    private string File1 => Path.Combine(_folder, "games.json");
    public void Dispose() { if (Directory.Exists(_folder)) Directory.Delete(_folder, recursive: true); }

    [Fact]
    public void Choices_are_kept_between_starts()
    {
        var choices = new GameChoices(File1);
        Assert.Equal(GameChoice.None, choices.For("steam:620"));
        Assert.Empty(choices.Collections);
        Assert.True(choices.SetCollection("steam:620", "Co-op", true));
        Assert.True(choices.SetCollection("steam:620", GameChoices.Favorites, true));
        Assert.True(choices.SetCollection("steam:440", "Shooters", true));
        Assert.True(choices.SetKeepShell("steam:440", true));

        var again = new GameChoices(File1);
        Assert.Equal(["Co-op", "Favorites"], again.For("steam:620").Collections);
        Assert.Null(again.For("steam:620").KeepShell);
        Assert.True(again.For("steam:440").KeepShell);
        Assert.Equal(["Favorites", "Co-op", "Shooters"], again.Collections);
        Assert.False(File.Exists(File1 + ".new"));
    }

    [Fact]
    public void A_games_display_wish_is_kept_whole_and_only_when_it_could_be_a_display()
    {
        var choices = new GameChoices(File1);
        Assert.True(choices.SetDisplay("steam:620", new(2560, 1440, 120, Hdr: true)));
        Assert.True(choices.SetDisplay("steam:440", new(RefreshHz: 144)));
        Assert.True(choices.SetDisplay("steam:10", new(Hdr: false)));
        // Half a size, sizes and rates no display has: nothing of it is stored.
        foreach (var wrong in new App.Core.Platform.GameDisplay[] { new(Width: 1920), new(Height: 1080), new(10, 10), new(1920, 1080, 5), new(100_000, 1080), new(RefreshHz: 5000), new(1920, -1080) })
            Assert.False(choices.SetDisplay("steam:620", wrong));

        var again = new GameChoices(File1);
        Assert.Equal(new App.Core.Platform.GameDisplay(2560, 1440, 120, true), again.For("steam:620").Display);
        Assert.Equal(new App.Core.Platform.GameDisplay(RefreshHz: 144), again.For("steam:440").Display);
        Assert.Equal(new App.Core.Platform.GameDisplay(Hdr: false), again.For("steam:10").Display);

        // Nothing asked for is the same as no wish, and the game leaves the file with it.
        Assert.True(again.SetDisplay("steam:440", new()));
        Assert.True(again.SetDisplay("steam:10", null));
        Assert.Null(new GameChoices(File1).For("steam:440").Display);
        Assert.DoesNotContain("steam:10", File.ReadAllText(File1));
    }

    [Fact]
    public void A_display_wish_written_by_hand_that_makes_no_sense_is_not_read()
    {
        Directory.CreateDirectory(_folder);
        File.WriteAllText(File1, """
            {"version":1,"games":{
              "a":{"display":{"width":1920}},
              "b":{"display":{"width":"wide","height":1080,"refreshHz":120}},
              "c":{"display":{"width":1920,"height":1080,"refreshHz":999999}},
              "d":{"display":"big"},
              "e":{"display":{"width":1920,"height":1080,"hdr":"yes"}}
            }}
            """);
        var choices = new GameChoices(File1);
        Assert.Null(choices.For("a").Display);
        // A word where a number belongs is left out, and what is left is half a size.
        Assert.Null(choices.For("b").Display);
        Assert.Null(choices.For("c").Display);
        Assert.Null(choices.For("d").Display);
        Assert.Equal(new App.Core.Platform.GameDisplay(1920, 1080), choices.For("e").Display);
    }

    [Fact]
    public void A_wish_changes_only_what_it_names_and_never_asks_a_display_for_hdr_it_does_not_have()
    {
        var now = new App.Core.Platform.DisplayState("D1", 1920, 1080, 60, false, Primary: true);
        Assert.Equal(now with { RefreshHz = 144 }, new App.Core.Platform.GameDisplay(RefreshHz: 144).On(now));
        Assert.Equal(now with { Width = 1280, Height = 720, Hdr = true }, new App.Core.Platform.GameDisplay(1280, 720, Hdr: true).On(now));
        Assert.Equal(now with { Hdr = null }, new App.Core.Platform.GameDisplay(Hdr: true).On(now with { Hdr = null }));
        Assert.Equal(now, new App.Core.Platform.GameDisplay().On(now));
    }

    [Fact]
    public void A_collection_lasts_for_as_long_as_a_game_is_in_it()
    {
        var choices = new GameChoices(File1);
        choices.SetCollection("a", "Racing", true);
        choices.SetCollection("b", "racing", true);
        // The same name in other letters is the same collection.
        Assert.Equal(["Racing"], choices.Collections);
        Assert.Equal(["Racing"], choices.For("b").Collections);
        choices.SetCollection("a", "RACING", false);
        choices.SetCollection("b", "Racing", false);
        Assert.Empty(choices.Collections);
        Assert.Equal(GameChoice.None, new GameChoices(File1).For("a"));
        Assert.DoesNotContain("\"a\"", File.ReadAllText(File1));
    }

    [Theory]
    [InlineData("  Two   words ", "Two words"), InlineData("Co-op", "Co-op"), InlineData("Zürich 2", "Zürich 2")]
    public void Names_are_tidied(string given, string kept) => Assert.Equal(kept, GameChoices.CleanName(given));

    [Theory]
    [InlineData(""), InlineData("   "), InlineData("a\nb"), InlineData("tab\there"), InlineData("\u0000"), InlineData("0123456789012345678901234567890123456789x")]
    public void Names_that_cannot_be_names_are_refused(string name)
    {
        Assert.Null(GameChoices.CleanName(name));
        var choices = new GameChoices(File1);
        Assert.False(choices.SetCollection("a", name, true));
        Assert.False(File.Exists(File1));
    }

    [Fact]
    public void There_is_room_for_many_collections_but_not_without_end()
    {
        var choices = new GameChoices(File1);
        for (var i = 0; i < GameChoices.MaxCollections; i++) Assert.True(choices.SetCollection("a", $"Collection {i}", true));
        Assert.False(choices.SetCollection("a", "One too many", true));
        Assert.False(choices.SetCollection("b", "One too many", true));
        // An existing one can still take another game.
        Assert.True(choices.SetCollection("b", "Collection 3", true));
        Assert.False(choices.SetCollection("", "Racing", true));
        Assert.False(choices.SetCollection(new string('g', GameChoices.MaxGameIdLength + 1), "Racing", true));
    }

    [Theory]
    [InlineData("not json"), InlineData("[1]"), InlineData("""{ "games": 3 }"""), InlineData("""{ "games": { "a": { "collections": "x", "keepShell": "yes" }, "b": 4 } }""")]
    public void A_broken_file_counts_as_empty(string text)
    {
        Directory.CreateDirectory(_folder);
        File.WriteAllText(File1, text);
        var choices = new GameChoices(File1);
        Assert.Empty(choices.Collections);
        Assert.Equal(GameChoice.None, choices.For("a"));
    }

    [Fact]
    public void What_was_written_by_hand_is_read_and_tidied()
    {
        Directory.CreateDirectory(_folder);
        File.WriteAllText(File1, """{ "games": { "a": { "collections": ["  Racing ", "bad\nname", 7, "Racing"], "keepShell": true } } }""");
        var choice = new GameChoices(File1).For("a");
        Assert.Equal(["Racing"], choice.Collections);
        Assert.True(choice.KeepShell);
    }
}
