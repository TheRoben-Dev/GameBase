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
    public void The_main_display_lists_its_modes_and_the_one_that_is_set_is_among_them()
    {
        var display = new DisplayController();
        var all = display.Capture();
        Assert.SkipWhen(all.Count == 0, "The runner has no display");
        var main = Assert.Single(all, d => d.Primary);
        var modes = display.Modes(main.Device);
        Support.Report($"Display: {all.Count} attached, main one at {main.Width}x{main.Height} {main.RefreshHz} Hz, HDR {(main.Hdr is { } hdr ? hdr ? "on" : "off" : "not there")}, "
            + $"{modes.Count} modes listed, from {modes[0].Width}x{modes[0].Height} to {modes[^1].Width}x{modes[^1].Height}");
        Assert.Contains(new App.Core.Platform.DisplayMode(main.Width, main.Height, main.RefreshHz), modes);
        Assert.Equal(modes.Count, modes.Distinct().Count());
        Assert.All(modes, m => Assert.True(m is { Width: > 0, Height: > 0, RefreshHz: > 0 }));
        Assert.Empty(display.Modes(@"\\.\NOSUCHDISPLAY"));
    }

    /// <summary>
    /// What a game's own display setting does: another listed mode for a while, then the one from before. The
    /// change is temporary by design (nothing is written to the registry), and this puts it back whatever happens.
    /// </summary>
    [Fact]
    [Trait("Category", "Shell")]
    public void Another_listed_mode_can_be_set_and_the_one_before_comes_back()
    {
        var display = new DisplayController();
        var all = display.Capture();
        Assert.SkipWhen(all.Count == 0, "The runner has no display");
        var before = all.FirstOrDefault(d => d.Primary) ?? all[0];
        var other = display.Modes(before.Device).Where(m => (m.Width, m.Height) != (before.Width, before.Height) && m.Width >= 800 && m.Height >= 600)
            .OrderBy(m => Math.Abs(m.Width - before.Width)).ThenBy(m => Math.Abs(m.RefreshHz - before.RefreshHz)).FirstOrDefault();
        Assert.SkipWhen(other is null, "The runner's display lists no other size");
        var wanted = new App.Core.Platform.GameDisplay(other!.Width, other.Height, other.RefreshHz).On(before);
        try
        {
            var applied = display.Apply(wanted);
            if (!applied)
            {
                Support.Report($"Display: the runner refused {other.Width}x{other.Height} {other.RefreshHz} Hz, so setting a mode stays unproven here");
                Assert.Skip("The runner's display driver refused another mode");
            }
            var now = display.Capture().Single(d => d.Device == before.Device);
            Assert.Equal((other.Width, other.Height, other.RefreshHz), (now.Width, now.Height, now.RefreshHz));
        }
        finally
        {
            Assert.True(display.Apply(before));
        }
        Assert.Equal(before, display.Capture().Single(d => d.Device == before.Device));
        Support.Report($"Display: set to {other.Width}x{other.Height} {other.RefreshHz} Hz and back to {before.Width}x{before.Height} {before.RefreshHz} Hz");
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
