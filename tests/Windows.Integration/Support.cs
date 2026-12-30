using System.Diagnostics;
using System.Reflection;
using App.Core.Platform;
using Xunit.Sdk;
using Xunit.v3;

[assembly: Parallelization(Mode = ParallelMode.None)] // The tests share one desktop.

namespace App.Tests.Windows;

public static class Support
{
    private static string Meta(string key) =>
        typeof(Support).Assembly.GetCustomAttributes<AssemblyMetadataAttribute>().First(a => a.Key == key).Value!;

    public static string DummyApp(string name) =>
        Path.GetFullPath(Path.Combine(Meta("DummyApps"), name, "bin", Meta("Configuration"), Meta("Tfm"), name + ".exe"));

    public static string HostProgram(string name) => Path.GetFullPath(Path.Combine(Meta("HostFolder"), $"{App.Core.AppInfo.Name}.{name}.exe"));

    /// <summary>CI prints this file, so the log shows what this Windows build really did.</summary>
    public static void Report(string line)
    {
        if (Environment.GetEnvironmentVariable("CI_REPORT") is { Length: > 0 } report) File.AppendAllText(report, line + Environment.NewLine);
    }

    public static T? WaitFor<T>(Func<T?> probe, double seconds = 15) where T : class
    {
        var watch = Stopwatch.StartNew();
        while (watch.Elapsed.TotalSeconds < seconds)
        {
            if (probe() is { } found) return found;
            Thread.Sleep(50);
        }
        return null;
    }

    public static bool WaitUntil(Func<bool> condition, double seconds = 15) => WaitFor(() => condition() ? "" : null, seconds) is not null;

    /// <summary>Focus tests need a desktop that lets windows become foreground. Some runner sessions don't.</summary>
    public static void RequireInteractiveDesktop(IForegroundGuard guard)
    {
        Assert.SkipUnless(Environment.UserInteractive, "The runner session is not interactive");
        Assert.SkipWhen(guard.Foreground.IsNone && !WaitUntil(() => !guard.Foreground.IsNone, 3), "The runner session has no foreground window");
    }
}
