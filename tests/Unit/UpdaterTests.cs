using App.Core;
using App.Core.Config;
using App.Core.Diagnostics;
using App.Core.Updates;

namespace App.Tests.Unit;

public class UpdaterTests
{
    private sealed class Backend(string current, string? offers) : IUpdateBackend
    {
        public bool Installed { get; init; } = true;
        public string CurrentVersion => current;
        public int Looks, Downloads, Installs;
        public Exception? FailLook, FailDownload;

        public Task<string?> FindNewerAsync(CancellationToken ct)
        {
            Looks++;
            return FailLook is null ? Task.FromResult(offers) : Task.FromException<string?>(FailLook);
        }

        public Task DownloadAsync(CancellationToken ct)
        {
            Downloads++;
            return FailDownload is null ? Task.CompletedTask : Task.FromException(FailDownload);
        }

        public void InstallAfterExit() => Installs++;
    }

    private static CancellationToken Ct => TestContext.Current.CancellationToken;

    private static (Updater Updater, List<UpdateStatus> Seen, List<UpdateChoice> Saved) Make(Backend backend, UpdateChoice choice)
    {
        var saved = new List<UpdateChoice>();
        var updater = new Updater(backend, () => choice, saved.Add, NullLog.Instance);
        var seen = new List<UpdateStatus>();
        updater.Changed += seen.Add;
        return (updater, seen, saved);
    }

    [Theory]
    [InlineData(UpdateChoice.Ask)]
    [InlineData(UpdateChoice.Off)]
    public async Task Without_a_yes_nothing_is_ever_asked_of_the_network(UpdateChoice choice)
    {
        var backend = new Backend("1.0.0", "2.0.0");
        var (updater, seen, _) = Make(backend, choice);
        updater.Start(Ct);
        await updater.Settled;
        Assert.Equal((0, 0), (backend.Looks, backend.Downloads));
        Assert.Empty(seen);
        Assert.False(updater.InstallOnExit());
        Assert.Equal(0, backend.Installs);
    }

    [Fact]
    public async Task With_a_yes_a_newer_version_is_downloaded_and_installed_only_when_the_program_ends()
    {
        var backend = new Backend("1.0.0", "1.1.0");
        var (updater, seen, _) = Make(backend, UpdateChoice.On);
        updater.Start(Ct);
        await updater.Settled;
        Assert.Equal((1, 1, 0), (backend.Looks, backend.Downloads, backend.Installs));
        Assert.Equal([(false, "1.1.0"), (true, "1.1.0")], seen.Select(s => (s.Ready, s.Available!)));
        Assert.True(updater.InstallOnExit());
        Assert.Equal(1, backend.Installs);
    }

    [Fact]
    public async Task Starting_twice_looks_once()
    {
        var backend = new Backend("1.0.0", null);
        var (updater, _, _) = Make(backend, UpdateChoice.On);
        updater.Start(Ct);
        updater.Start(Ct);
        await updater.Settled;
        Assert.Equal(1, backend.Looks);
        Assert.False(updater.InstallOnExit());
    }

    [Theory]
    [InlineData("1.0.0")]
    [InlineData("0.9.9")]
    [InlineData("1.0.0-beta.2")]
    [InlineData("not a version")]
    public async Task A_version_that_is_not_newer_is_never_taken_whatever_the_release_site_says(string offered)
    {
        var backend = new Backend("1.0.0", offered);
        var (updater, _, _) = Make(backend, UpdateChoice.On);
        updater.Start(Ct);
        await updater.Settled;
        Assert.Equal(0, backend.Downloads);
        Assert.Equal((null, false, "not-newer"), (updater.Status.Available, updater.Status.Ready, updater.Status.Problem));
        Assert.False(updater.InstallOnExit());
    }

    [Fact]
    public async Task A_failed_look_or_download_is_quiet_and_installs_nothing()
    {
        var offline = new Backend("1.0.0", "1.1.0") { FailLook = new HttpRequestException("offline") };
        var (first, _, _) = Make(offline, UpdateChoice.On);
        first.Start(Ct);
        await first.Settled;
        Assert.Equal("check-failed", first.Status.Problem);

        // What a checksum that does not match looks like from here: the download throws.
        var damaged = new Backend("1.0.0", "1.1.0") { FailDownload = new InvalidDataException("checksum") };
        var (second, _, _) = Make(damaged, UpdateChoice.On);
        second.Start(Ct);
        await second.Settled;
        Assert.Equal(("1.1.0", false, "download-failed"), (second.Status.Available, second.Status.Ready, second.Status.Problem));
        Assert.False(second.InstallOnExit());
        Assert.Equal(0, damaged.Installs);
    }

    [Fact]
    public async Task Saying_yes_saves_the_choice_and_looks_right_away_and_saying_no_later_stops_the_install()
    {
        var backend = new Backend("1.0.0", "1.1.0");
        var (updater, _, saved) = Make(backend, UpdateChoice.Ask);
        updater.Choose(true, Ct);
        await updater.Settled;
        Assert.Equal([UpdateChoice.On], saved);
        Assert.True(updater.Status.Ready);

        updater.Choose(false, Ct);
        Assert.Equal([UpdateChoice.On, UpdateChoice.Off], saved);
        Assert.False(updater.InstallOnExit());
        Assert.Equal(0, backend.Installs);
    }

    [Fact]
    public async Task A_copy_that_was_not_installed_never_updates_and_says_so()
    {
        var backend = new Backend("1.0.0", "2.0.0") { Installed = false };
        var (updater, _, saved) = Make(backend, UpdateChoice.On);
        Assert.Equal((false, UpdateChoice.Off), (updater.Status.Supported, updater.Status.Choice));
        updater.Start(Ct);
        updater.Choose(true, Ct);
        await updater.Settled;
        Assert.Equal(0, backend.Looks);
        Assert.Empty(saved);
    }

    [Theory]
    [InlineData("0.2.0", "0.1.0", true)]
    [InlineData("0.1.1", "0.1.0", true)]
    [InlineData("0.10.0", "0.9.0", true)]
    [InlineData("1.0.0", "1.0.0", false)]
    [InlineData("1.0", "1.0.0", false)]
    [InlineData("1.0.1-preview.3", "1.0.0", true)]
    [InlineData("", "1.0.0", false)]
    public void Versions_compare_by_their_numbers(string offered, string current, bool newer) =>
        Assert.Equal(newer, Updater.IsNewer(offered, current));
}

public class ConfigFileTests : IDisposable
{
    private readonly string _folder = Directory.CreateTempSubdirectory("gm-config-").FullName;
    private string File_ => Path.Combine(_folder, "config.json");

    public void Dispose() => Directory.Delete(_folder, recursive: true);

    [Fact]
    public void Saving_one_flag_creates_the_file_and_keeps_everything_else_in_it()
    {
        FeatureFlags.Save(File_, FeatureFlags.UpdateCheck, "on");
        Assert.Equal("on", FeatureFlags.Load(File_).Get(FeatureFlags.UpdateCheck));

        File.WriteAllText(File_, """
            {
              // The user's own notes do not survive, their settings do.
              "flags": { "session.safeMode": "off", "UPDATE.check": "on" },
              "other": { "kept": true },
            }
            """);
        FeatureFlags.Save(File_, FeatureFlags.UpdateCheck, "off");
        var flags = FeatureFlags.Load(File_);
        Assert.Equal(("off", "off"), (flags.Get(FeatureFlags.UpdateCheck), flags.Get(FeatureFlags.SafeMode)));
        Assert.Contains("\"kept\": true", File.ReadAllText(File_));
        Assert.DoesNotContain("UPDATE.check", File.ReadAllText(File_));
        Assert.False(File.Exists(File_ + ".new"));
    }

    [Fact]
    public void A_damaged_file_is_replaced_and_an_invalid_value_is_refused()
    {
        File.WriteAllText(File_, "{ not json");
        FeatureFlags.Save(File_, FeatureFlags.UpdateCheck, "on");
        Assert.Equal("on", FeatureFlags.Load(File_).Get(FeatureFlags.UpdateCheck));
        Assert.Throws<ArgumentException>(() => FeatureFlags.Save(File_, FeatureFlags.UpdateCheck, "maybe"));
    }

    [Fact]
    public void Set_means_named_in_the_file_with_a_valid_value()
    {
        Assert.False(new FeatureFlags().IsSet(FeatureFlags.SafeMode));
        Assert.True(new FeatureFlags(new Dictionary<string, string> { ["session.safeMode"] = "off" }).IsSet(FeatureFlags.SafeMode));
        Assert.False(new FeatureFlags(new Dictionary<string, string> { ["session.safeMode"] = "perhaps" }).IsSet(FeatureFlags.SafeMode));
    }

    [Fact]
    public void An_uninstall_removes_what_is_ours_and_leaves_what_is_not()
    {
        var paths = new AppPaths(_folder);
        foreach (var path in paths.Owned)
        {
            if (Path.HasExtension(path)) File.WriteAllText(path, "x");
            else
            {
                Directory.CreateDirectory(Path.Combine(path, "inner"));
                File.WriteAllText(Path.Combine(path, "inner", "file"), "x");
            }
        }
        var stranger = Path.Combine(_folder, "someone-elses.txt");
        File.WriteAllText(stranger, "keep me");

        Assert.Empty(paths.RemoveOwned());
        Assert.Equal([stranger], Directory.EnumerateFileSystemEntries(_folder));

        File.Delete(stranger);
        Assert.Empty(paths.RemoveOwned());
        Assert.False(Directory.Exists(_folder));
        Directory.CreateDirectory(_folder);
    }

    [Fact]
    public void An_uninstall_takes_the_empty_folders_for_the_users_pictures_and_music_and_never_their_files()
    {
        var paths = new AppPaths(_folder);
        // The UI makes these two folders at its first start; the names are the UI's.
        Assert.Equal([App.Ui.Logic.MediaFiles.PictureFolder, App.Ui.Logic.MediaFiles.MusicFolder], paths.UserMedia.Select(Path.GetFileName));
        Assert.Equal(MadeByTheUi().Order(), Directory.EnumerateDirectories(_folder).Order());
        Assert.Empty(paths.RemoveOwned());
        Assert.False(Directory.Exists(_folder));

        var photo = Path.Combine(MadeByTheUi()[0], "holiday.jpg");
        File.WriteAllText(photo, "the user's own");
        File.WriteAllText(paths.UiSettings, "{}");
        Assert.Empty(paths.RemoveOwned());
        // The picture is still there, in its folder; the empty music folder and the settings are gone.
        Assert.Equal([photo], Directory.EnumerateFiles(_folder, "*", SearchOption.AllDirectories));
        Assert.Equal([paths.UserMedia[0]], Directory.EnumerateFileSystemEntries(_folder));
        File.Delete(photo);
        Assert.Empty(paths.RemoveOwned());
        Assert.False(Directory.Exists(_folder));
        Directory.CreateDirectory(_folder);

        string[] MadeByTheUi()
        {
            var found = App.Ui.Logic.MediaFiles.Scan(_folder);
            Assert.Empty(found.Pictures);
            return [.. paths.UserMedia];
        }
    }

    [Fact]
    public void Every_path_the_program_names_in_its_data_folder_is_on_the_uninstall_list()
    {
        var paths = new AppPaths(_folder);
        var named = typeof(AppPaths).GetProperties().Where(p => p.PropertyType == typeof(string) && p.Name != nameof(AppPaths.Root))
            .Select(p => (string)p.GetValue(paths)!);
        Assert.All(named, path => Assert.Contains(path, paths.Owned));
    }

    [Fact]
    public void A_portable_copy_keeps_its_data_beside_itself_and_any_other_copy_does_not()
    {
        // The portable package: a folder with the marker file in it and the program in "current" under it.
        var program = Path.Combine(_folder, "Portable", "current");
        Directory.CreateDirectory(program);
        Assert.Null(AppPaths.PortableData(program));
        File.WriteAllText(Path.Combine(_folder, "Portable", ".portable"), "");
        var beside = Path.Combine(_folder, "Portable", "data");
        Assert.Equal(beside, AppPaths.PortableData(program));
        Assert.Equal(beside, AppPaths.PortableData(program + Path.DirectorySeparatorChar));
        // The UI's own folder lies one level deeper and is told by the Host instead.
        Assert.Null(AppPaths.PortableData(Path.Combine(program, "ui")));

        Assert.SkipWhen(Environment.GetEnvironmentVariable(AppInfo.HomeVariable) is { Length: > 0 }, $"{AppInfo.HomeVariable} is set here and wins over everything");
        Assert.Equal(beside, AppPaths.Default(program).Root);
        Assert.True(Directory.Exists(beside));
        var installed = Path.Combine(_folder, "Installed", "current");
        Directory.CreateDirectory(installed);
        Assert.EndsWith(AppInfo.Name, AppPaths.Default(installed).Root);
        Assert.DoesNotContain("Installed", AppPaths.Default(installed).Root);
    }
}
