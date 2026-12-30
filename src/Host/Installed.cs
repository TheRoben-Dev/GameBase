#if WINDOWS
using App.Core;
using App.Core.Config;
using App.Core.Diagnostics;
using App.Core.Platform;
using App.Core.Safety;
using App.Core.Updates;
using Velopack;
using Velopack.Sources;

namespace App.Host;

/// <summary>
/// Everything about being an installed copy. Velopack (https://docs.velopack.io) made the installer and installs
/// new versions; when and whether that happens is decided by <see cref="Updater"/>.
/// </summary>
internal static class Installed
{
    /// <summary>
    /// Must run first in the program. The installer and the updater start the Host with their own arguments to
    /// tell it that it was installed, updated or is about to be removed; this handles those and ends the process.
    /// In a normal start it does nothing, or installs a version that was downloaded earlier and starts again.
    /// </summary>
    public static void Startup(AppPaths paths, FeatureFlags flags) =>
        VelopackApp.Build()
            // A downloaded version is only installed while the user's choice is still yes.
            .SetAutoApplyOnStartup(flags.Get(FeatureFlags.UpdateCheck) == "on")
            .OnBeforeUninstallFastCallback(_ => Uninstall(paths))
            .Run();

    /// <summary>A clean uninstall: the desktop as it was, and nothing of ours left in the user's folders.</summary>
    private static void Uninstall(AppPaths paths)
    {
        try
        {
            // The installer ends our processes first. If a session was running, this puts the desktop back.
            var store = new SnapshotStore(paths.Snapshot);
            if (store.Exists && HostPlatform.Create(paths) is { } os)
                SystemRestorer.RestoreAndClear(store, os.Shell, os.Display, os.Power, NullLog.Instance);
        }
        catch (Exception e) when (e is not OutOfMemoryException) { }
        paths.RemoveOwned();
        // The UI's own folder, where Godot keeps compiled shaders.
        try
        {
            var roaming = Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.ApplicationData), AppInfo.Name);
            var ui = Path.Combine(roaming, "ui");
            if (Directory.Exists(ui)) Directory.Delete(ui, recursive: true);
            if (Directory.Exists(roaming) && !Directory.EnumerateFileSystemEntries(roaming).Any()) Directory.Delete(roaming);
        }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException) { }
        RemoveInstallerLogLater();
    }

    /// <summary>
    /// The installer's own tool keeps a log outside our folders and is still writing to it while this runs.
    /// A fixed command removes that one file, and its folder if nothing else is in it, a few seconds later.
    /// </summary>
    private static void RemoveInstallerLogLater()
    {
        try
        {
            var folder = Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData), "velopack");
            var file = Path.Combine(folder, $"velopack_{AppInfo.Name}.App.log");
            if (file.Contains('"') || file.Contains('%')) return;
            // Started from the Windows folder: a process whose current folder is ours would keep that folder from going away.
            using var _ = System.Diagnostics.Process.Start(new System.Diagnostics.ProcessStartInfo(
                Path.Combine(Environment.SystemDirectory, "cmd.exe"), $"/d /c ping -n 10 127.0.0.1 >nul & del /q \"{file}\" & rmdir \"{folder}\"")
            {
                UseShellExecute = false, CreateNoWindow = true, WorkingDirectory = Environment.SystemDirectory,
            });
        }
        catch (Exception e) when (e is System.ComponentModel.Win32Exception or IOException or InvalidOperationException) { }
    }

    public static IUpdateBackend Updates(string source, ILog log)
    {
        if (string.IsNullOrWhiteSpace(source)) return new NoUpdates(AppInfo.Version);
        try { return new Backend(source); }
        catch (Exception e) when (e is not OutOfMemoryException)
        {
            log.Warn("update.unavailable", ("error", e));
            return new NoUpdates(AppInfo.Version);
        }
    }

    private sealed class Backend : IUpdateBackend
    {
        private readonly UpdateManager _manager;
        private UpdateInfo? _found;

        public Backend(string source)
        {
            // A folder is for tests and for people who build their own releases. Everything else is a GitHub repository.
            IUpdateSource from = Directory.Exists(source) ? new SimpleFileSource(new DirectoryInfo(source))
                : new GithubSource(source, null, prerelease: AppInfo.IsPreview);
            _manager = new UpdateManager(from, new UpdateOptions { AllowVersionDowngrade = false });
        }

        public bool Installed => _manager.IsInstalled;
        public string CurrentVersion => _manager.CurrentVersion?.ToString() ?? AppInfo.Version;

        public async Task<string?> FindNewerAsync(CancellationToken ct)
        {
            _found = await _manager.CheckForUpdatesAsync().WaitAsync(ct);
            return _found?.TargetFullRelease.Version.ToString();
        }

        // Velopack compares every downloaded package with the checksum and size its release lists, and throws
        // when they differ. Nothing is unpacked before that.
        public Task DownloadAsync(CancellationToken ct) =>
            _found is { } found ? _manager.DownloadUpdatesAsync(found, null, ct) : throw new InvalidOperationException("Nothing was found to download.");

        public void InstallAfterExit()
        {
            if (_found is { } found) _manager.WaitExitThenApplyUpdates(found.TargetFullRelease, silent: true, restart: false);
        }
    }
}
#endif
