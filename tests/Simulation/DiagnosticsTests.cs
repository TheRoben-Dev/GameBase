using System.IO.Compression;
using System.Text.Json.Nodes;
using App.Core;
using App.Core.Config;
using App.Core.Diagnostics;
using App.Platform.Sim;

namespace App.Tests.Simulation;

public sealed class DiagnosticsTests : IDisposable
{
    private const string Key = "0123456789ABCDEF0123456789ABCDEF", Token = "tok-odd-shaped-secret-17";
    private readonly AppPaths _paths = new(Directory.CreateTempSubdirectory("gm-diag-").FullName);
    private readonly App.Core.Platform.PlatformServices _os = SimPlatform.Create(new(TimeProvider.System));
    private readonly string _user = Environment.UserName;

    private DiagnosticsExport Export(Dictionary<string, string>? flags = null) => new(_paths, _os, new FeatureFlags(flags), TimeProvider.System);

    private void Fill()
    {
        Directory.CreateDirectory(_paths.Logs);
        _os.Secrets.Set("steam-key", Key);
        _os.Secrets.Set("gog-token", Token);
        File.WriteAllText(_paths.Config, """{ "flags": { "focus.refocusLimit": "2" }, "steamApiKey": "0123456789ABCDEF0123456789ABCDEF" }""");
        File.WriteAllText(_paths.WindowRules, """[{ "id": "mine", "class": "Noise", "process": "^chat$" }]""");
        File.WriteAllText(Path.Combine(_paths.Logs, "20260101-000000-host-abc.jsonl"),
            $$"""
            {"event":"game.started","path":"C:\\Users\\{{_user}}\\Games\\x.exe","user":"{{_user}}"}
            {"event":"http","url":"https://api.steampowered.com/x?key={{Key}}"}
            {"event":"odd","text":"someone logged {{Token}} by mistake"}

            """);
        File.WriteAllText(Path.Combine(_paths.Logs, "focus-abc.jsonl"), """{"at":"2026-01-01T00:00:00+00:00","state":"Home"}""" + "\n");
        // Things that must never be picked up.
        Directory.CreateDirectory(Path.Combine(_paths.Root, "secrets"));
        File.WriteAllText(Path.Combine(_paths.Root, "secrets", "steam-key.bin"), "encrypted-bytes");
        File.WriteAllText(Path.Combine(_paths.Root, "notes.txt"), "private notes");
        File.WriteAllText(Path.Combine(_paths.Logs, "not-a-log.txt"), "something else");
        Directory.CreateDirectory(_paths.Cache);
        File.WriteAllText(Path.Combine(_paths.Cache, "cover.jpg"), "image");
    }

    private static Dictionary<string, string> ReadZip(string path)
    {
        using var zip = ZipFile.OpenRead(path);
        return zip.Entries.ToDictionary(e => e.FullName, e => new StreamReader(e.Open()).ReadToEnd());
    }

    [Fact]
    public void The_export_holds_the_listed_files_and_nothing_else()
    {
        Fill();
        var result = Export().Write();
        var files = ReadZip(result.Path!);
        Assert.Equal(["README.txt", "config.json", "logs/20260101-000000-host-abc.jsonl", "logs/focus-abc.jsonl", "system.json", "window-rules.json"],
            files.Keys.Order(StringComparer.Ordinal));
        Assert.Equal(files.Keys.Order(StringComparer.Ordinal), result.Entries.Select(e => e.Name).Order(StringComparer.Ordinal));
        Assert.StartsWith(Path.Combine(_paths.Root, "exports"), result.Path);
        // The list inside the zip names every other file in it.
        Assert.All(files.Keys.Where(k => k != DiagnosticsExport.ManifestName), name => Assert.Contains(name, files[DiagnosticsExport.ManifestName]));
        Assert.All(result.Entries, e => Assert.Equal(System.Text.Encoding.UTF8.GetByteCount(files[e.Name]), e.Bytes));
    }

    [Fact]
    public void No_secret_and_no_user_name_is_in_any_file()
    {
        Fill();
        var files = ReadZip(Export().Write().Path!);
        var everything = string.Join("\n", files.Values);
        Assert.DoesNotContain(Key, everything);
        Assert.DoesNotContain(Token, everything);
        Assert.DoesNotContain("encrypted-bytes", everything);
        Assert.DoesNotContain("private notes", everything);
        Assert.DoesNotContain($@"Users\\{_user}", everything);
        if (_user.Length >= 3) Assert.DoesNotContain($"\"{_user}\"", everything);
        Assert.Contains($@"C:\\Users\\{Scrubber.User}\\Games\\x.exe", files["logs/20260101-000000-host-abc.jsonl"]);
        // What makes the export useful is still there.
        Assert.Contains("focus.refocusLimit", files["config.json"]);
        Assert.Contains("game.started", files["logs/20260101-000000-host-abc.jsonl"]);
    }

    [Fact]
    public void The_system_report_names_the_pc_and_every_flag()
    {
        Fill();
        var files = ReadZip(Export(new() { ["focus.refocusLimit"] = "2" }).Write().Path!);
        var report = JsonNode.Parse(files["system.json"])!;
        Assert.Equal((AppInfo.Name, "simulator"), ((string)report["app"]!["name"]!, (string)report["app"]!["platform"]!));
        Assert.Equal(("Simulated Windows 11", "26100.0", 8), ((string)report["system"]!["os"]!, (string)report["system"]!["build"]!, (int)report["system"]!["logicalCores"]!));
        Assert.Equal("Simulated GPU", (string)report["system"]!["gpus"]![0]!);
        Assert.NotEmpty(report["displays"]!.AsArray());
        Assert.Equal(2, (int)report["state"]!["storedSecrets"]!);
        Assert.All(FeatureFlags.All, f => Assert.NotNull(report["flags"]![f.Name]));
        Assert.Equal(("2", "4", true), ((string)report["flags"]!["focus.refocusLimit"]!["value"]!, (string)report["flags"]!["focus.refocusLimit"]!["default"]!,
            (bool)report["flags"]!["focus.refocusLimit"]!["changed"]!));
        Assert.False((bool)report["flags"]!["focus.guard"]!["changed"]!);
    }

    [Fact]
    public void A_preview_lists_the_same_files_and_writes_nothing()
    {
        Fill();
        var preview = Export().Preview();
        Assert.Null(preview.Path);
        Assert.False(Directory.Exists(Path.Combine(_paths.Root, "exports")));
        var written = Export().Write();
        Assert.Equal(written.Entries.Select(e => e.Name), preview.Entries.Select(e => e.Name));
    }

    [Fact]
    public void An_empty_data_folder_still_gives_a_report()
    {
        var files = ReadZip(Export().Write().Path!);
        Assert.Equal(["README.txt", "system.json"], files.Keys.Order(StringComparer.Ordinal));
    }

    [Fact]
    public void Large_and_many_logs_are_cut_from_the_old_end()
    {
        Directory.CreateDirectory(_paths.Logs);
        var line = new string('x', 1023) + "\n";
        for (var i = 0; i < 8; i++)
        {
            var path = Path.Combine(_paths.Logs, $"2026010{i}-host.jsonl");
            using (var writer = new StreamWriter(path))
            {
                writer.Write("first line of file " + i + "\n");
                for (var kb = 0; kb < 5 * 1024; kb++) writer.Write(line);
                writer.Write("last line of file " + i + "\n");
            }
            File.SetLastWriteTimeUtc(path, new DateTime(2026, 1, 1 + i, 0, 0, 0, DateTimeKind.Utc));
        }
        var result = Export().Write();
        var files = ReadZip(result.Path!);
        var logs = files.Keys.Where(k => k.StartsWith("logs/", StringComparison.Ordinal)).Order(StringComparer.Ordinal).ToList();
        // 24 MB in total at 4 MB a file: the six newest files, each with its end.
        Assert.Equal(["logs/20260102-host.jsonl", "logs/20260103-host.jsonl", "logs/20260104-host.jsonl", "logs/20260105-host.jsonl",
            "logs/20260106-host.jsonl", "logs/20260107-host.jsonl"], logs);
        Assert.All(logs, name =>
        {
            Assert.StartsWith("(earlier lines left out)\n", files[name]);
            Assert.DoesNotContain("first line", files[name]);
            Assert.Contains("last line of file", files[name]);
        });
        Assert.Contains("2 older log file(s) left out", files[DiagnosticsExport.ManifestName]);
    }

    [Fact]
    public void A_log_that_is_still_being_written_is_read()
    {
        using var log = JsonLog.ToFile(_paths.Logs, "host", "live");
        log.Info("still.open", ("n", 1));
        var files = ReadZip(Export().Write().Path!);
        Assert.Contains("still.open", Assert.Single(files, f => f.Key.StartsWith("logs/", StringComparison.Ordinal)).Value);
    }

    public void Dispose() => Directory.Delete(_paths.Root, recursive: true);
}
