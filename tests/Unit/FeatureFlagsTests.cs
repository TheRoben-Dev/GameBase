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
            Assert.True(UserSettings.TrySet(path, "session.safeMode", "off"));
            // Once the user has said it, a preview's own default no longer counts.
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
