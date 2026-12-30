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
