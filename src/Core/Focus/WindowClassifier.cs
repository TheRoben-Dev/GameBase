using System.Reflection;
using System.Text.Json;
using System.Text.Json.Serialization;
using System.Text.RegularExpressions;
using App.Core.Platform;

namespace App.Core.Focus;

public enum WindowClass
{
    /// <summary>One of our own windows.</summary>
    Own,
    /// <summary>Part of the running game's process tree.</summary>
    Game,
    /// <summary>Login, EULA, anti-cheat, cloud-sync conflict: the user has to answer it.</summary>
    Required,
    Noise,
    /// <summary>Handled like noise, but always listed under Needs attention.</summary>
    Unknown,
}

public sealed record WindowRule
{
    public required string Id { get; init; }
    public required WindowClass Class { get; init; }
    /// <summary>Case-insensitive regular expressions. All that are present must match.</summary>
    public string? Process { get; init; }
    public string? WindowClass { get; init; }
    public string? Title { get; init; }
    /// <summary>Limits the rule to these game IDs. Such rules are checked before general ones.</summary>
    public string[]? Games { get; init; }
    public string? Note { get; init; }

    internal bool Matches(WindowInfo w) =>
        (Process ?? WindowClass ?? Title) is not null &&
        Is(Process, w.ProcessName) && Is(WindowClass, w.ClassName) && Is(Title, w.Title);

    private static bool Is(string? pattern, string text) => pattern is null ||
        Regex.IsMatch(text, pattern, RegexOptions.IgnoreCase | RegexOptions.CultureInvariant, TimeSpan.FromMilliseconds(50));
}

public sealed record Classification(WindowClass Class, string Rule);

public sealed record ClassifierContext(string? GameId, IReadOnlySet<int> GamePids, IReadOnlySet<int> OwnPids);

/// <summary>Pure window classification. The same window and context always give the same answer.</summary>
public sealed class WindowClassifier
{
    private readonly List<WindowRule> _rules;

    public WindowClassifier(IEnumerable<WindowRule> rules) =>
        // OrderBy is stable, so rules of equal rank keep their file order.
        _rules = [.. rules.OrderBy(r => r.Games is { Length: > 0 } ? 0 : 1)];

    public Classification Classify(WindowInfo window, ClassifierContext context)
    {
        if (context.OwnPids.Contains(window.Pid)) return new(WindowClass.Own, "own-process");
        foreach (var rule in _rules.Where(r => r.Games is { Length: > 0 }))
            if (context.GameId is not null && rule.Games!.Contains(context.GameId) && SafeMatch(rule, window))
                return new(rule.Class, rule.Id);
        if (context.GamePids.Contains(window.Pid)) return new(WindowClass.Game, "game-process-tree");
        foreach (var rule in _rules.Where(r => r.Games is not { Length: > 0 }))
            if (SafeMatch(rule, window)) return new(rule.Class, rule.Id);
        return new(WindowClass.Unknown, "no-rule");
    }

    private static bool SafeMatch(WindowRule rule, WindowInfo window)
    {
        try { return rule.Matches(window); }
        catch (Exception e) when (e is RegexMatchTimeoutException or ArgumentException) { return false; }
    }

    private static readonly JsonSerializerOptions Json = new()
    {
        PropertyNameCaseInsensitive = true,
        ReadCommentHandling = JsonCommentHandling.Skip,
        AllowTrailingCommas = true,
        Converters = { new JsonStringEnumConverter() },
    };

    public static IReadOnlyList<WindowRule> ParseRules(string json) =>
        JsonSerializer.Deserialize<List<WindowRule>>(json, Json) ?? [];

    public static IReadOnlyList<WindowRule> BuiltInRules()
    {
        using var stream = Assembly.GetExecutingAssembly().GetManifestResourceStream("window-rules.json")!;
        using var reader = new StreamReader(stream);
        return ParseRules(reader.ReadToEnd());
    }

    /// <summary>The user's rules come first, so they override the built-in ones. A broken file is reported and skipped.</summary>
    public static WindowClassifier Load(string userRulesPath, Action<string>? warn = null)
    {
        IReadOnlyList<WindowRule> user = [];
        try { if (File.Exists(userRulesPath)) user = ParseRules(File.ReadAllText(userRulesPath)); }
        catch (Exception e) when (e is JsonException or IOException or UnauthorizedAccessException)
        { warn?.Invoke($"Window rules could not be read, using built-in rules: {e.Message}"); }
        return new(user.Concat(BuiltInRules()));
    }
}
