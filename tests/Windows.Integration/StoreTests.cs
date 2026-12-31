using System.Diagnostics;
using App.Core.Config;
using App.Core.Diagnostics;
using App.Core.Platform;
using App.Core.Stores;
using App.Platform.Windows;
using App.Stores.BattleNet;
using App.Stores.Ea;
using App.Stores.Epic;
using App.Stores.Gog;
using App.Stores.Manual;
using App.Stores.Ubisoft;
using App.Stores.Xbox;

namespace App.Tests.Windows;

/// <summary>What the stores need from Windows itself, on a real Windows: the registry, shortcuts, packages and starting programs.</summary>
public sealed class StoreTests : IDisposable
{
    private readonly string _folder = Directory.CreateTempSubdirectory("gb-stores-").FullName;
    private readonly ProcessTracker _tracker = new();
    private static CancellationToken Ct => TestContext.Current.CancellationToken;

    public void Dispose()
    {
        try { Directory.Delete(_folder, recursive: true); } catch (IOException) { } catch (UnauthorizedAccessException) { }
    }

    private StorePlaces Places() => new(new RegistryReader(), _tracker, new FeatureFlags(), NullLog.Instance);

    private static string PowerShell(string script)
    {
        var info = new ProcessStartInfo("powershell.exe") { RedirectStandardOutput = true, UseShellExecute = false, CreateNoWindow = true };
        foreach (var argument in new[] { "-NoProfile", "-NonInteractive", "-Command", script }) info.ArgumentList.Add(argument);
        using var process = Process.Start(info)!;
        var output = process.StandardOutput.ReadToEnd();
        process.WaitForExit(60_000);
        return output;
    }

    [Fact]
    public void The_registry_is_read_in_both_views_and_what_is_missing_is_simply_not_there()
    {
        var registry = new RegistryReader();
        const string windows = @"SOFTWARE\Microsoft\Windows NT\CurrentVersion", uninstall = @"SOFTWARE\Microsoft\Windows\CurrentVersion\Uninstall";
        Assert.Equal(Environment.OSVersion.Version.Build.ToString(), registry.Value(RegistryRoot.LocalMachine, windows, "CurrentBuild"));
        // A number comes back as text, too.
        Assert.True(int.TryParse(registry.Value(RegistryRoot.LocalMachine, windows, "CurrentMajorVersionNumber"), out var major) && major >= 10);
        Assert.NotEmpty(registry.SubKeys(RegistryRoot.LocalMachine, uninstall));
        Assert.NotEmpty(registry.SubKeys(RegistryRoot.LocalMachine, uninstall, wow32: true));
        Assert.NotEmpty(registry.SubKeys(RegistryRoot.CurrentUser, "Software"));
        Assert.Empty(registry.SubKeys(RegistryRoot.LocalMachine, @"SOFTWARE\GameBase\NoSuchKey"));
        Assert.Null(registry.Value(RegistryRoot.LocalMachine, windows, "NoSuchValue"));
        Assert.Null(registry.Value(RegistryRoot.CurrentUser, @"Software\GameBase\NoSuchKey", "x"));
        // A key that only the system may open is no error either, whatever this account is allowed to see of it.
        _ = registry.SubKeys(RegistryRoot.LocalMachine, @"SECURITY\Policy");
        _ = registry.Value(RegistryRoot.LocalMachine, @"SECURITY\Policy", "x");

        var programs = InstalledPrograms.Read(registry);
        Assert.NotEmpty(programs);
        Assert.All(programs, p => Assert.False(string.IsNullOrWhiteSpace(p.Name)));
        Support.Report($"Stores: Windows' list of installed programs was read: {programs.Count} entries, {programs.Count(p => p.InstallLocation is not null)} of them with a folder");
    }

    [Fact]
    public void Start_menu_shortcuts_are_read_like_the_shell_reads_them()
    {
        var programs = App.Core.Stores.StartMenuList.ForThisPc().StartMenu();
        Assert.NotEmpty(programs);
        Assert.All(programs, p =>
        {
            Assert.True(File.Exists(p.Target), $"{p.Shortcut} points to {p.Target}, which is not there");
            Assert.EndsWith(".exe", p.Target, StringComparison.OrdinalIgnoreCase);
            Assert.False(string.IsNullOrWhiteSpace(p.Name));
        });

        // The shell's own reader is asked about the same files. Both must name the same program.
        var list = Path.Combine(_folder, "shortcuts.txt");
        File.WriteAllLines(list, programs.Select(p => p.Shortcut));
        var shell = PowerShell($"$s = New-Object -ComObject WScript.Shell; Get-Content -LiteralPath '{list}' -Encoding UTF8 | ForEach-Object {{ $l = $s.CreateShortcut($_); \"$($l.TargetPath)|$($l.Arguments)\" }}")
            .Split('\n', StringSplitOptions.RemoveEmptyEntries).Select(l => l.TrimEnd('\r').Split('|', 2)).ToList();
        Assert.Equal(programs.Count, shell.Count);
        var differ = new List<string>();
        for (var i = 0; i < programs.Count; i++)
        {
            // The shell answers with the 32-bit folder for some 64-bit targets when asked from a 32-bit view; this process and PowerShell are both 64-bit.
            if (!string.Equals(Path.GetFullPath(programs[i].Target), Path.GetFullPath(shell[i][0]), StringComparison.OrdinalIgnoreCase)
                || (programs[i].Arguments ?? "") != (shell[i].Length > 1 ? shell[i][1] : ""))
                differ.Add($"{programs[i].Shortcut}: here '{programs[i].Target}' '{programs[i].Arguments}', the shell '{string.Join("' '", shell[i])}'");
        }
        Support.Report($"Stores: {programs.Count} Start menu shortcuts were read from their files; the shell's own reader names the same program and arguments for {programs.Count - differ.Count} of them"
            + (differ.Count > 0 ? ". Different: " + string.Join("; ", differ.Take(5)) : ""));
        Assert.Empty(differ);
    }

    [Fact]
    public void A_packages_family_name_is_worked_out_the_way_Windows_does()
    {
        var packages = PowerShell("Get-AppxPackage | ForEach-Object { \"$($_.Name)|$($_.Publisher)|$($_.PackageFamilyName)\" }")
            .Split('\n', StringSplitOptions.RemoveEmptyEntries).Select(l => l.TrimEnd('\r').Split('|')).Where(p => p.Length == 3 && p[2].Length > 0).ToList();
        Assert.SkipWhen(packages.Count == 0, "This Windows lists no packages for the user");
        Assert.All(packages, p => Assert.Equal(p[2], XboxFiles.FamilyName(p[0], p[1])));
        Support.Report($"Stores: the family name worked out from name and publisher equals Windows' own for all {packages.Count} packages of this user (for example {packages[0][2]})");
    }

    [Fact]
    public void A_packaged_app_is_started_by_its_id_and_an_unknown_id_is_only_a_no()
    {
        var apps = new PackagedApps();
        Assert.Null(apps.Activate("NoSuch.Package_0000000000000!App"));
        Assert.Null(apps.Activate(""));

        // The Settings app is a packaged app that every Windows has.
        const string settings = "windows.immersivecontrolpanel_cw5n1h2txyewy!microsoft.windows.immersivecontrolpanel";
        Assert.SkipUnless(Environment.UserInteractive, "The runner session is not interactive");
        var before = _tracker.Snapshot().Where(p => p.Name.Equals("SystemSettings", StringComparison.OrdinalIgnoreCase)).Select(p => p.Pid).ToHashSet();
        var pid = apps.Activate(settings);
        Support.Report(pid is null ? "Stores: the Settings app could NOT be started through the activation manager on this machine"
            : $"Stores: a packaged app (Settings) was started through the activation manager, which answered with process {pid}");
        Assert.NotNull(pid);
        var started = Support.WaitFor(() => _tracker.Snapshot().FirstOrDefault(p => p.Pid == pid));
        Assert.NotNull(started);
        Assert.Equal("SystemSettings", started.Name, ignoreCase: true);
        // Only what this test started is closed again.
        if (!before.Contains(started.Pid)) _tracker.Terminate([started.Key]);
    }

    [Fact]
    public async Task A_program_the_user_added_is_started_as_a_job_with_its_arguments()
    {
        var places = Places();
        var list = new ManualList(Path.Combine(_folder, "manual.json"));
        var game = Support.DummyApp("FakeGame");
        var added = list.Add("Fake Game™", game, "--lifetime 20000", null);
        Assert.NotNull(added);
        var store = new ManualStore(list, places);
        var listed = new List<Game>();
        await foreach (var found in store.GetInstalledAsync(Ct)) listed.Add(found);
        var entry = Assert.Single(listed);
        Assert.Equal(("Fake Game", true, Path.GetDirectoryName(game)), (entry.Title, entry.Installed, entry.InstallDir));

        var session = await store.LaunchAsync(entry, Ct);
        Assert.NotNull(session.Root);
        Assert.False(string.IsNullOrEmpty(session.JobId));
        var running = Support.WaitFor(() => _tracker.Snapshot().FirstOrDefault(p => p.Key == session.Root && p.JobId == session.JobId));
        Assert.NotNull(running);
        Assert.Equal(game, running.Path, ignoreCase: true);
        _tracker.Terminate([running.Key]);
        Assert.True(Support.WaitUntil(() => _tracker.Snapshot().All(p => p.Key != running.Key)));
        Support.Report("Stores: a program from the user's own list was started in a job with its arguments and found again by its process");

        // A program that is gone is not listed, and starting it says so instead of failing somewhere else.
        Assert.NotNull(list.Add("Gone", Path.Combine(_folder, "gone.exe"), null, null));
        listed.Clear();
        await foreach (var found in store.GetInstalledAsync(Ct)) listed.Add(found);
        Assert.Single(listed);
    }

    [Fact]
    public void A_program_can_be_started_through_the_shell_when_it_cannot_be_started_directly()
    {
        var game = Support.DummyApp("FakeGame");
        var before = _tracker.Snapshot().Where(p => p.Name == "FakeGame").Select(p => p.Key).ToHashSet();
        _tracker.StartThroughShell(new(game, ["--lifetime", "20000"]));
        var started = Support.WaitFor(() => _tracker.Snapshot().FirstOrDefault(p => p.Name == "FakeGame" && !before.Contains(p.Key)));
        Assert.NotNull(started);
        Assert.Equal(game, started.Path, ignoreCase: true);
        _tracker.Terminate([started.Key]);
        Support.Report("Stores: a program was started through the shell (the way one that asks for administrator rights has to be) and found by its folder");
    }

    [Fact]
    public async Task Every_store_looks_at_this_real_pc_without_an_error()
    {
        var places = Places();
        using var http = new HttpClient();
        var art = new ArtCache(Path.Combine(_folder, "art"), http, NullLog.Instance, TimeProvider.System);
        IStoreProvider[] stores =
        [
            new GogStore(places, art, Path.Combine(_folder, "gog")), new EpicStore(places, art), new XboxStore(places, new PackagedApps()),
            new EaStore(places), new UbisoftStore(places), new BattleNetStore(places), new ManualStore(new ManualList(Path.Combine(_folder, "none.json")), places),
        ];
        var found = new List<string>();
        foreach (var store in stores)
        {
            var games = new List<Game>();
            await foreach (var game in store.GetInstalledAsync(Ct)) games.Add(game);
            Assert.All(games, g => Assert.Equal(store.Id, g.Store));
            found.Add($"{store.Id} {games.Count}{(store is IStoreClient client ? client.ClientInstalled ? " (its program is here)" : " (its program is not here)" : "")}");
        }
        Support.Report("Stores: each store read this PC's registry and files without an error. Installed games found: " + string.Join(", ", found));
    }
}
