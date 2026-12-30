using App.Core.Config;

namespace App.Core.Focus;

/// <summary>One recorded foreground change next to what the given rules and settings decide for it now.</summary>
public sealed record ReplayStep(FocusRecord Record, WindowClass Class, string Rule, FocusAction Action)
{
    public bool Same => Class == Record.Class && Action == Record.Action;

    public override string ToString()
    {
        var w = Record.Window;
        var now = Same ? "" : $"   NOW {Class}/{Rule} -> {Action}";
        return $"{(Same ? " " : "!")} {Record.At:HH:mm:ss.fff} {Record.State,-9} {w.ProcessName} [{w.ClassName}] \"{w.Title}\"   {Record.Class}/{Record.Rule} -> {Record.Action}{now}";
    }
}

/// <summary>
/// Runs a recorded focus timeline through the classifier and the focus policy again. This shows what a change to the
/// rules or to the refocus settings would have done in a session that really happened, without a Windows PC.
///
/// What it replays: the classification of each window and the policy's action, including the refocus limit, on the
/// recorded clock. What it takes from the recording as given: which process was ours or the game's, and decisions
/// that came from the user or from the session state (see <see cref="FocusRecord.Override"/>).
/// </summary>
public static class FocusReplay
{
    public static IReadOnlyList<ReplayStep> Run(IEnumerable<FocusRecord> records, WindowClassifier classifier, FeatureFlags flags)
    {
        var steps = new List<ReplayStep>();
        var policy = new FocusPolicy(flags);
        string? game = null;
        foreach (var record in records)
        {
            // The engine starts every launch with a clean policy.
            if (record.GameId != game && record.GameId is not null) policy.Reset();
            game = record.GameId;

            HashSet<int> pid = [record.Window.Pid];
            var classification = classifier.Classify(record.Window,
                new(record.GameId, record.Relation == "game" ? pid : [], record.Relation == "own" ? pid : []));
            if (record.Override == "user-allowed") policy.Allow(record.Window.Handle);
            var action = policy.Decide(record.Window, classification, record.At).Action;
            // Decisions the session made on top of the rules stand as recorded, as long as the rules still see the same kind of window.
            if (record.Override is "show-windows" or "hand-to-game" or "quick-menu" or "launcher-surfaced" && classification.Class == record.Class) action = record.Action;
            steps.Add(new(record, classification.Class, classification.Rule, action));
        }
        return steps;
    }

    /// <summary>Reads a timeline file. Lines that are not records are counted, not fatal: a crash can cut the last line short.</summary>
    public static (List<FocusRecord> Records, int Unreadable) Load(TextReader reader)
    {
        var records = new List<FocusRecord>();
        var unreadable = 0;
        while (reader.ReadLine() is { } line)
        {
            if (string.IsNullOrWhiteSpace(line)) continue;
            try { records.AddRange(FocusTimeline.Read(new StringReader(line))); }
            catch (Exception e) when (e is System.Text.Json.JsonException or NotSupportedException) { unreadable++; }
        }
        return (records, unreadable);
    }
}
