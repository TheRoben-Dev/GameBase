using System.IO.Compression;
using System.Text;
using System.Text.Json;
using System.Text.Json.Nodes;
using App.Core.Config;
using App.Core.Platform;

namespace App.Core.Diagnostics;

/// <param name="Name">Path inside the zip file.</param>
/// <param name="Bytes">Size after names and secrets were removed.</param>
public sealed record ExportEntry(string Name, long Bytes, string Contains);

/// <param name="Path">The zip file, or null for a preview.</param>
public sealed record ExportResult(string? Path, IReadOnlyList<ExportEntry> Entries);

/// <summary>
/// One zip file with what a remote diagnosis needs: logs, focus timelines, config, the Windows build, a hardware
/// summary and the state of every feature flag. Nothing is sent anywhere: the file is written to the user's disk,
/// and what they do with it is up to them.
///
/// Only the files named here are ever read, so nothing else in the data folder can slip in. Stored secrets are
/// never read into the export; their values are only used to cut them out, should one ever have reached a log.
/// </summary>
public sealed class DiagnosticsExport(AppPaths paths, PlatformServices os, FeatureFlags flags, TimeProvider time)
{
    /// <summary>The newest log files up to this total, and the end of any single file larger than its share.</summary>
    public const long MaxLogBytes = 24 * 1024 * 1024, MaxFileBytes = 4 * 1024 * 1024;

    public const string ManifestName = "README.txt";

    public string DefaultFolder => Path.Combine(paths.Root, "exports");

    /// <summary>Lists what an export would contain, without writing anything.</summary>
    public ExportResult Preview() => Build(null);

    /// <summary>Writes the zip file into the data folder's "exports" folder, or to the given path.</summary>
    public ExportResult Write(string? zipPath = null)
    {
        zipPath ??= Path.Combine(DefaultFolder, $"{AppInfo.Name}-diagnostics-{time.GetUtcNow():yyyyMMdd-HHmmss}.zip");
        Directory.CreateDirectory(Path.GetDirectoryName(Path.GetFullPath(zipPath))!);
        var temporary = zipPath + ".tmp";
        ExportResult result;
        using (var zip = new ZipArchive(File.Create(temporary), ZipArchiveMode.Create))
            result = Build(zip);
        File.Move(temporary, zipPath, overwrite: true);
        return result with { Path = zipPath };
    }

    private ExportResult Build(ZipArchive? zip)
    {
        var scrubber = Scrubber.ForThisPc(StoredSecrets());
        var entries = new List<ExportEntry>();

        void Add(string name, string contains, string text)
        {
            var bytes = Encoding.UTF8.GetBytes(scrubber.Clean(text));
            entries.Add(new(name, bytes.Length, contains));
            if (zip is null) return;
            using var stream = zip.CreateEntry(name, CompressionLevel.Optimal).Open();
            stream.Write(bytes);
        }

        Add("system.json", "App version, Windows build, processor, memory, graphics cards, displays, feature flags", SystemReport());
        if (ReadAll(paths.Config) is { } config) Add("config.json", "Your settings file", config);
        if (ReadAll(paths.WindowRules) is { } rules) Add("window-rules.json", "Your own window rules", rules);
        if (ReadAll(paths.Snapshot) is { } snapshot) Add("session-snapshot.json", "State of the desktop from before a session that did not end cleanly", snapshot);

        long budget = MaxLogBytes;
        var logs = Directory.Exists(paths.Logs)
            ? new DirectoryInfo(paths.Logs).GetFiles("*.jsonl").OrderByDescending(f => f.LastWriteTimeUtc).ThenBy(f => f.Name, StringComparer.Ordinal).ToList() : [];
        var skipped = 0;
        foreach (var file in logs)
        {
            // A file is taken whole, or cut to the full per-file size. What is left of the budget is never spent on a stub.
            if (budget <= 0 || ReadEnd(file.FullName, MaxFileBytes, budget) is not var (text, taken)) { skipped++; continue; }
            budget -= taken;
            Add("logs/" + file.Name, file.Name.StartsWith("focus-", StringComparison.Ordinal)
                ? "Focus timeline: every window that came to the front, with its program name and window title, and what was done"
                : "Log of one program run", text);
        }

        var manifest = new StringBuilder()
            .AppendLine($"{AppInfo.Name} {AppInfo.Version} diagnostics, created {time.GetUtcNow():yyyy-MM-dd HH:mm} UTC")
            .AppendLine()
            .AppendLine("This file was written to your disk and sent nowhere. Open it and look before you share it.")
            .AppendLine()
            .AppendLine("Removed from every file: your user name and the name of this PC, the user part of folder paths,")
            .AppendLine("account identifiers, e-mail addresses, and anything that looks like a key, token or password.")
            .AppendLine("Stored keys and tokens are not part of the export at all.")
            .AppendLine()
            .AppendLine("Still included, because focus problems can't be found without them: the names of running programs")
            .AppendLine("and the titles of windows that came to the front during a session.")
            .AppendLine()
            .AppendLine("Contents:");
        foreach (var entry in entries) manifest.AppendLine($"  {entry.Name}  ({entry.Bytes:N0} bytes)  {entry.Contains}");
        if (skipped > 0) manifest.AppendLine($"  {skipped} older log file(s) left out to keep the export small");
        Add(ManifestName, "This list", manifest.ToString());
        return new(null, entries);
    }

    private List<string> StoredSecrets()
    {
        var values = new List<string>();
        try
        {
            foreach (var name in os.Secrets.Names)
                if (os.Secrets.Get(name) is { Length: > 0 } value) values.Add(value);
        }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException) { }
        return values;
    }

    private string SystemReport()
    {
        var report = new JsonObject
        {
            ["app"] = new JsonObject { ["name"] = AppInfo.Name, ["version"] = AppInfo.Version, ["platform"] = os.Name },
            ["created"] = time.GetUtcNow().UtcDateTime.ToString("yyyy-MM-ddTHH:mm:ssZ"),
        };
        // Each part on its own: a driver that fails one question must not cost the answers to the others.
        Try(report, "system", () =>
        {
            var s = os.Info.Describe();
            return new JsonObject
            {
                ["os"] = s.Os, ["build"] = s.OsBuild, ["cpu"] = s.Cpu, ["logicalCores"] = s.LogicalCores, ["memoryMb"] = s.MemoryMb,
                ["gpus"] = new JsonArray([.. s.Gpus.Select(g => (JsonNode)g)]),
            };
        });
        Try(report, "displays", () => new JsonArray([.. os.Display.Capture().Select(d => (JsonNode)new JsonObject
        {
            ["device"] = d.Device, ["width"] = d.Width, ["height"] = d.Height, ["refreshHz"] = d.RefreshHz, ["hdr"] = d.Hdr,
        })]));
        Try(report, "state", () => new JsonObject
        {
            ["elevated"] = os.Elevated, ["shell"] = os.Shell.State.ToString(), ["online"] = os.Network.IsOnline,
            ["powerPlan"] = os.Power.ActivePlan?.ToString(), ["restoreOwed"] = File.Exists(paths.Snapshot),
            ["storedSecrets"] = os.Secrets.Names.Count,
        });
        var flagStates = new JsonObject();
        foreach (var flag in FeatureFlags.All)
            flagStates[flag.Name] = new JsonObject { ["value"] = flags.Get(flag), ["default"] = flag.Default, ["changed"] = flags.Get(flag) != flag.Default };
        report["flags"] = flagStates;
        return report.ToJsonString(new JsonSerializerOptions { WriteIndented = true });
    }

    private static void Try(JsonObject report, string name, Func<JsonNode> read)
    {
        try { report[name] = read(); }
        catch (Exception e) { report[name] = $"unavailable: {e.GetType().Name}"; }
    }

    private static string? ReadAll(string path) => File.Exists(path) ? ReadEnd(path, MaxFileBytes, MaxFileBytes)?.Text : null;

    /// <summary>
    /// Reads the end of a file that another process may still be writing, at most maxBytes of it, and starts at a
    /// line break when it had to cut. Null when the file can't be read or needs more than the budget allows.
    /// </summary>
    private static (string Text, long Taken)? ReadEnd(string path, long maxBytes, long budget)
    {
        try
        {
            using var stream = new FileStream(path, FileMode.Open, FileAccess.Read, FileShare.ReadWrite | FileShare.Delete);
            // The length is asked of the open file. A folder listing on Windows can report an old size, even 0,
            // for a file that some process still has open for writing.
            var taken = Math.Min(stream.Length, maxBytes);
            if (taken > budget) return null;
            var cut = stream.Length > taken;
            if (cut) stream.Seek(-taken, SeekOrigin.End);
            var buffer = new byte[taken];
            stream.ReadExactly(buffer);
            var text = Encoding.UTF8.GetString(buffer).TrimStart('\uFEFF');
            return (cut ? "(earlier lines left out)\n" + text[(text.IndexOf('\n') + 1)..] : text, taken);
        }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException) { return null; }
    }
}
