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

    public static ISafetyNet CreateSafetyNet(SnapshotStore store, PlatformServices os, string sessionId, ILog log) =>
        new WatchdogSafetyNet(store, () => new ProcessWatchdogLink(ProcessWatchdogLink.DefaultPath, sessionId), os, log);
}
