using App.Platform.Windows;

namespace App.Tests.Windows;

public class ServiceTests
{
    [Fact]
    public void Secrets_are_encrypted_on_disk()
    {
        var folder = Directory.CreateTempSubdirectory().FullName;
        var store = new SecretStore(folder);
        Assert.Null(store.Get("steam-key"));
        store.Set("steam-key", "ABCDEF-secret");
        Assert.Equal("ABCDEF-secret", store.Get("steam-key"));
        Assert.DoesNotContain("secret", File.ReadAllText(Path.Combine(folder, "steam-key.bin")));
        File.WriteAllBytes(Path.Combine(folder, "steam-key.bin"), [1, 2, 3]);
        Assert.Null(store.Get("steam-key"));
        store.Delete("steam-key");
        Assert.Throws<ArgumentException>(() => store.Set("../escape", "x"));
    }

    [Fact]
    public void The_volume_is_read_and_setting_it_to_itself_changes_nothing()
    {
        var audio = new AudioControl();
        var before = audio.Read();
        if (before is null)
        {
            // A machine with no playback device must answer "none" and refuse, not throw.
            Assert.False(audio.Set(0.5f));
            Support.Report("Volume: this machine has no default playback device. Reading answered 'none' and setting was refused, both without an error");
            return;
        }
        Assert.InRange(before.Level, 0f, 1f);
        Assert.True(audio.Set(before.Level));
        var after = audio.Read();
        Assert.NotNull(after);
        Assert.Equal(before.Level, after.Level, 2);
        Assert.False(audio.Set(float.NaN));
        Support.Report($"Volume: read {before.Level:P0}{(before.Muted ? " (muted)" : "")} from the default playback device and set it to the same value");
    }

    [Fact]
    public void Power_plan_can_be_read_and_set_to_itself()
    {
        var power = new PowerController();
        Assert.SkipWhen(power.ActivePlan is null, "The runner has no active power plan");
        Assert.True(power.SetActivePlan(power.ActivePlan!.Value));
    }

    [Fact]
    public void Display_state_is_readable_and_applying_it_changes_nothing()
    {
        var display = new DisplayController();
        var before = display.Capture();
        Assert.SkipWhen(before.Count == 0, "The runner has no display");
        Assert.All(before, d => Assert.True(d is { Width: > 0, Height: > 0 }));
        Assert.All(before, d => Assert.True(display.Apply(d)));
        Assert.Equal(before, display.Capture());
    }

    [Fact]
    public void System_summary_describes_this_windows()
    {
        var summary = new SystemInfo().Describe();
        Support.Report($"System summary: {summary.Os}, build {summary.OsBuild}, {summary.Cpu}, {summary.LogicalCores} cores, {summary.MemoryMb} MB, graphics: {string.Join(" / ", summary.Gpus)}");
        Assert.StartsWith("Windows", summary.Os);
        Assert.Matches(@"^\d{5}\.\d+$", summary.OsBuild);
        Assert.NotEqual("unknown", summary.Cpu);
        Assert.True(summary is { LogicalCores: > 0, MemoryMb: > 512 });
    }

    [Fact]
    public void Diagnostics_export_of_a_real_data_folder_holds_no_user_name_and_no_secret()
    {
        var home = Directory.CreateTempSubdirectory("gm-diag-").FullName;
        try
        {
            var paths = new App.Core.AppPaths(home);
            var os = WindowsPlatform.Create(home);
            os.Secrets.Set("steam-key", "0123456789ABCDEF0123456789ABCDEF");
            using (var log = App.Core.Diagnostics.JsonLog.ToFile(paths.Logs, "host", "test"))
            {
                // What real logs hold: paths under the profile, and once in a while something that should not be there.
                log.Write(App.Core.Diagnostics.LogLevel.Info, "paths", ("home", home), ("profile", Environment.GetFolderPath(Environment.SpecialFolder.UserProfile)),
                    ("user", Environment.UserName), ("pc", Environment.MachineName));
                log.Write(App.Core.Diagnostics.LogLevel.Info, "leak", ("url", "https://api.steampowered.com/x?key=0123456789ABCDEF0123456789ABCDEF"));
            }
            var result = new App.Core.Diagnostics.DiagnosticsExport(paths, os, new(), TimeProvider.System).Write();
            using var zip = System.IO.Compression.ZipFile.OpenRead(result.Path!);
            var everything = string.Join("\n", zip.Entries.Select(e => new StreamReader(e.Open()).ReadToEnd()));
            Assert.DoesNotContain("0123456789ABCDEF0123456789ABCDEF", everything);
            Assert.DoesNotContain(Environment.UserName, everything, StringComparison.OrdinalIgnoreCase);
            Assert.DoesNotContain(Environment.MachineName, everything, StringComparison.OrdinalIgnoreCase);
            Assert.Contains("\"build\"", everything);
            Assert.DoesNotContain("secrets/", string.Join(" ", zip.Entries.Select(e => e.FullName)));
            Support.Report($"Diagnostics export on Windows: {string.Join(", ", result.Entries.Select(e => $"{e.Name} ({e.Bytes} bytes)"))}");
        }
        finally { Directory.Delete(home, recursive: true); }
    }

    [Fact]
    public void Steam_state_is_absent_without_steam() => Assert.Null(new SteamRuntime().RunningAppId);
}
