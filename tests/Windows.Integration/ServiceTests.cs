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
    public void A_steam_key_is_kept_and_found_again_under_the_names_the_app_really_uses()
    {
        // Up to 1.0.1 the test above was the only one, with a name of its own. The names the Steam key is kept
        // under have a dot, which this store refused: no key was ever kept on a Windows PC.
        var folder = Directory.CreateTempSubdirectory().FullName;
        const string key = "0123456789ABCDEF0123456789ABCDEF";
        const ulong id = 76561197960287930;
        var keys = new App.Stores.Steam.SteamKeySignIn(new SecretStore(folder));
        Assert.Null(keys.Current);
        keys.Keep(new(key, id));
        var again = new App.Stores.Steam.SteamKeySignIn(new SecretStore(folder));
        Assert.Equal(new App.Stores.Steam.SteamCredentials(key, id), again.Current);
        var files = Directory.GetFiles(folder);
        Assert.Equal(2, files.Length);
        Assert.All(files, file => Assert.DoesNotContain(key, File.ReadAllText(file)));
        Assert.Equal(2, new SecretStore(folder).Names.Count);
        again.Forget();
        Assert.Empty(Directory.GetFiles(folder));
        Assert.Null(new App.Stores.Steam.SteamKeySignIn(new SecretStore(folder)).Current);
        Support.Report("Steam key: kept encrypted under its real names, found again by a new start, and removed");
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
    public void The_power_plans_of_this_pc_are_listed_by_name_and_the_active_one_is_among_them()
    {
        var power = new PowerController();
        var plans = power.Plans();
        Support.Report($"Power plans: {plans.Count} listed ({string.Join(", ", plans.Select(p => p.Name))})");
        Assert.SkipWhen(power.ActivePlan is null, "The runner has no active power plan");
        Assert.Contains(plans, p => p.Id == power.ActivePlan);
        Assert.All(plans, p => Assert.False(string.IsNullOrWhiteSpace(p.Name) || p.Name.Contains('\0')));
        Assert.Equal(plans.Count, plans.Select(p => p.Id).Distinct().Count());
    }

    /// <summary>
    /// The processor limit: a copy of the plan in use, with Windows' "maximum processor state" lowered, becomes the
    /// active plan, the plan it was copied from stays as it was, and afterwards nothing of it is left.
    /// </summary>
    [Fact]
    public void A_limited_copy_of_the_plan_in_use_is_made_used_and_removed_again()
    {
        var power = new PowerController();
        Assert.SkipWhen(power.ActivePlan is null, "The runner has no active power plan");
        var before = power.ActivePlan!.Value;
        var own = PowerController.MaxProcessorPercent(before);
        var count = power.Plans().Count;
        try
        {
            var made = power.ActivateLimited(before, 70);
            var copy = power.Plans().FirstOrDefault(p => p.Id == App.Core.Platform.PowerLimit.Plan);
            Support.Report($"Processor limit: copy of the plan in use made and activated: {made}; its maximum processor state: {PowerController.MaxProcessorPercent(App.Core.Platform.PowerLimit.Plan)} % (the plan itself: {own} %); listed as '{copy?.Name}'");
            Assert.True(made);
            Assert.Equal(App.Core.Platform.PowerLimit.Plan, power.ActivePlan);
            Assert.Equal(70u, PowerController.MaxProcessorPercent(App.Core.Platform.PowerLimit.Plan));
            Assert.Equal(own, PowerController.MaxProcessorPercent(before));
            Assert.StartsWith(App.Core.AppInfo.Name, copy!.Name);

            // Another limit replaces the copy while it is in use.
            Assert.True(power.ActivateLimited(before, 50));
            Assert.Equal(50u, PowerController.MaxProcessorPercent(App.Core.Platform.PowerLimit.Plan));
            Assert.Equal(count + 1, power.Plans().Count);
            // Below half and above the whole nothing is made.
            Assert.False(power.ActivateLimited(before, 40));
            Assert.False(power.ActivateLimited(App.Core.Platform.PowerLimit.Plan, 70));
            // While in use it is not removed.
            power.RemoveLimited();
            Assert.Equal(App.Core.Platform.PowerLimit.Plan, power.ActivePlan);
        }
        finally
        {
            power.SetActivePlan(before);
            power.RemoveLimited();
        }
        Assert.Equal(before, power.ActivePlan);
        Assert.DoesNotContain(power.Plans(), p => p.Id == App.Core.Platform.PowerLimit.Plan);
        Assert.Equal(own, PowerController.MaxProcessorPercent(before));
        Support.Report("Processor limit: afterwards the plan from before is active again, unchanged, and the copy is gone");
    }

    /// <summary>
    /// A PC without a built-in panel, a monitor that answers, or a radio is the usual test machine. What is proven
    /// there is that asking does no harm and that nothing is offered which is not there.
    /// </summary>
    [Fact]
    public void Brightness_and_radios_are_asked_without_harm_and_only_what_is_there_is_offered()
    {
        var quick = new QuickSettings("auto", radios: true, App.Core.Diagnostics.NullLog.Instance);
        Assert.Equal(App.Core.Platform.QuickFacts.None, quick.Read());
        var facts = quick.ReadNow();
        Support.Report($"Quick settings: brightness {(facts.Brightness is { } b ? $"{b:P0}" : "not offered")}, Wi-Fi {Radio(facts.Wifi)}, Bluetooth {Radio(facts.Bluetooth)}");
        if (facts.Brightness is { } level)
        {
            // The same level again: the route works, and nothing changes for whoever looks at this screen.
            Assert.True(quick.SetBrightness(level));
            Assert.Equal(level, quick.ReadNow().Brightness!.Value, 1);
        }
        else Assert.False(quick.SetBrightness(0.5));
        if (facts.Wifi is null) Assert.False(quick.SetRadio(App.Core.Platform.RadioKind.Wifi, true));
        if (facts.Bluetooth is null) Assert.False(quick.SetRadio(App.Core.Platform.RadioKind.Bluetooth, true));
        // A radio that is there is set to what it is already, so that the machine stays as it was.
        if (facts.Bluetooth is { } bluetooth) Assert.True(quick.SetRadio(App.Core.Platform.RadioKind.Bluetooth, bluetooth));
        Assert.Equal(App.Core.Platform.QuickFacts.None, new QuickSettings("off", radios: false, App.Core.Diagnostics.NullLog.Instance).ReadNow());

        static string Radio(bool? on) => on switch { true => "on", false => "off", _ => "not offered" };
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
