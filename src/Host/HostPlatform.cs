using App.Core;
using App.Core.Diagnostics;
using App.Core.Platform;
using App.Core.Safety;

namespace App.Host;

/// <summary>The one place where the Host chooses between real Windows and nothing.</summary>
internal static class HostPlatform
{
#if WINDOWS
    public static PlatformServices? Create(AppPaths paths) => App.Platform.Windows.WindowsPlatform.Create(paths.Root);
#else
    public static PlatformServices? Create(AppPaths paths) => null;
#endif

    /// <summary>Handles the installer's and updater's own starts of this program. See <see cref="Installed"/>.</summary>
    public static void InstalledStartup(AppPaths paths, App.Core.Config.FeatureFlags flags)
    {
#if WINDOWS
        Installed.Startup(paths, flags);
#endif
    }

    public static App.Core.Updates.IUpdateBackend Updates(string source, ILog log) =>
#if WINDOWS
        Installed.Updates(source, log);
#else
        new App.Core.Updates.NoUpdates(AppInfo.Version);
#endif

    /// <summary>
    /// Tells the user something when there is no UI to do it and nobody reads what the Host prints: a plain message
    /// window from a short-lived second copy of this program, so that the Host itself can end.
    /// </summary>
    public static void Tell(string message)
    {
#if WINDOWS
        if (!App.Platform.Windows.UserNotice.NobodyReadsOutput || Environment.ProcessPath is not { } self) return;
        try { using var _ = System.Diagnostics.Process.Start(new System.Diagnostics.ProcessStartInfo(self) { ArgumentList = { "--tell", message }, UseShellExecute = false }); }
        catch (Exception e) when (e is System.ComponentModel.Win32Exception or InvalidOperationException) { }
#endif
    }

    /// <summary>The second copy's whole job: show the message, wait for the user, end.</summary>
    public static void ShowMessage(string message)
    {
#if WINDOWS
        App.Platform.Windows.UserNotice.Show(AppInfo.Name, message.Length > 2000 ? message[..2000] : message);
#endif
    }

    /// <summary>The installed Host has no console window. Started from a terminal, it prints into that one.</summary>
    public static void UseParentConsole()
    {
#if WINDOWS
        App.Platform.Windows.UserNotice.UseParentConsole();
#endif
    }

    public static ISafetyNet CreateSafetyNet(SnapshotStore store, PlatformServices os, string sessionId, ILog log) =>
        new WatchdogSafetyNet(store, () => new ProcessWatchdogLink(ProcessWatchdogLink.DefaultPath, sessionId), os, log);
}
