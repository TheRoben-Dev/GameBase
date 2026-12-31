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

    /// <summary>Brightness and radios need the flags and a log, which the platform itself is made without.</summary>
    public static IQuickSettings QuickSettings(App.Core.Config.FeatureFlags flags, App.Core.Diagnostics.ILog log) =>
        new App.Platform.Windows.QuickSettings(flags.Get(App.Core.Config.FeatureFlags.QuickBrightness), flags.Get(App.Core.Config.FeatureFlags.QuickRadios) == "on", log);

    /// <summary>PresentMon, where the user has it. Null when frame rates are switched off.</summary>
    public static IFrameMeter? FrameMeter(App.Core.Config.FeatureFlags flags, AppPaths paths, App.Core.Diagnostics.ILog log, string? output = null)
    {
        if (flags.Get(App.Core.Config.FeatureFlags.FrameRate) == "off") return null;
        var path = flags.Get(App.Core.Config.FeatureFlags.PresentMonPath);
        return new App.Platform.Windows.PresentMonMeter(App.Platform.Windows.PresentMonMeter.Find(path.Length > 0 ? path : "auto", paths.Tools), log,
            output is "stdout" or "file" ? output : flags.Get(App.Core.Config.FeatureFlags.PresentMonOutput), paths.Cache);
    }
#else
    public static IQuickSettings? QuickSettings(App.Core.Config.FeatureFlags flags, App.Core.Diagnostics.ILog log) => null;
    public static IFrameMeter? FrameMeter(App.Core.Config.FeatureFlags flags, AppPaths paths, App.Core.Diagnostics.ILog log, string? output = null) => null;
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
    /// Runs this program again as the Host of a strict session, on a desktop of its own, and waits for it.
    /// Null when that could not even be started; nothing was changed then.
    /// </summary>
    public static (int Code, IReadOnlyList<string> Closed)? RunStrictSession(string sessionId, string[] args, ILog log)
    {
#if WINDOWS
        if (Environment.ProcessPath is { } self
            && App.Platform.Windows.StrictSession.Run(sessionId, self, args, log, closeGrace: TimeSpan.FromSeconds(15)) is { Ran: true } outcome)
            return (outcome.ExitCode, outcome.Closed);
#endif
        return null;
    }

    /// <summary>Hands a version that an earlier copy of this program downloaded over for installation. Returns whether it did.</summary>
    public static bool InstallDownloadedUpdate(App.Core.Config.FeatureFlags flags, ILog log) =>
#if WINDOWS
        Installed.InstallDownloaded(flags, log);
#else
        false;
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
