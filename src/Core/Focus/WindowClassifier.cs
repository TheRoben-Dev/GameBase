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
    /// <summary>
    /// Case-insensitive regular expressions. All that are present must match. Lookarounds and backreferences
    /// are not supported, which in return guarantees that no pattern can stall the focus guard.
    /// </summary>
    public string? Process { get; init; }
    public string? WindowClass { get; init; }
    public string? Title { get; init; }
    /// <summary>Limits the rule to these game IDs. Such rules are checked before general ones.</summary>
    public string[]? Games { get; init; }
    /// <summary>
    /// Marks the windows of a game launcher. While a game starts, such a window may be what the user has to click,
    /// so it is brought to the front if it keeps waiting. Other noise never is.
    /// </summary>
    public bool Launcher { get; init; }
    public string? Note { get; init; }
}

/// <param name="Launcher">The matching rule marks a game launcher.</param>
public sealed record Classification(WindowClass Class, string Rule, bool Launcher = false);

public sealed record ClassifierContext(string? GameId, IReadOnlySet<int> GamePids, IReadOnlySet<int> OwnPids);

/// <summary>Pure window classification. The same window and context always give the same answer.</summary>
public sealed class WindowClassifier
{
    // NonBacktracking matches in time linear to the text, so a careless pattern in a user's file can't hang anything.
    private const RegexOptions Options = RegexOptions.IgnoreCase | RegexOptions.CultureInvariant | RegexOptions.NonBacktracking;

    private sealed record Compiled(WindowRule Rule, Regex? Process, Regex? WindowClass, Regex? Title)
    {
        public bool Matches(WindowInfo w) =>
            (Process?.IsMatch(w.ProcessName) ?? true) && (WindowClass?.IsMatch(w.ClassName) ?? true) && (Title?.IsMatch(w.Title) ?? true);
    }

    private readonly List<Compiled> _gameRules = [], _generalRules = [];

    /// <param name="warn">Told about each rule that is left out because it can't be used.</param>
    public WindowClassifier(IEnumerable<WindowRule> rules, Action<string>? warn = null)
    {
        foreach (var rule in rules)
        {
            if ((rule.Process ?? rule.WindowClass ?? rule.Title) is null)
            {
                warn?.Invoke($"Window rule '{rule.Id}' has no pattern and is ignored");
                continue;
            }
            try
            {
                static Regex? Compile(string? pattern) => pattern is null ? null : new(pattern, Options);
                var compiled = new Compiled(rule, Compile(rule.Process), Compile(rule.WindowClass), Compile(rule.Title));
                (rule.Games is { Length: > 0 } ? _gameRules : _generalRules).Add(compiled);
            }
            catch (Exception e) when (e is ArgumentException or NotSupportedException)
            {
                warn?.Invoke($"Window rule '{rule.Id}' is ignored: {e.Message}");
            }
        }
    }

    public Classification Classify(WindowInfo window, ClassifierContext context)
    {
        if (context.OwnPids.Contains(window.Pid)) return new(WindowClass.Own, "own-process");
        if (context.GameId is not null)
            foreach (var rule in _gameRules)
                if (rule.Rule.Games!.Contains(context.GameId) && rule.Matches(window)) return new(rule.Rule.Class, rule.Rule.Id, rule.Rule.Launcher);
        if (context.GamePids.Contains(window.Pid)) return new(WindowClass.Game, "game-process-tree");
        foreach (var rule in _generalRules)
            if (rule.Matches(window)) return new(rule.Rule.Class, rule.Rule.Id, rule.Rule.Launcher);
        return new(WindowClass.Unknown, "no-rule");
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
        return new(user.Concat(BuiltInRules()), warn);
    }
}
