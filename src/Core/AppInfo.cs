using System.Reflection;

namespace App.Core;

/// <summary>Product identity. The name itself is set once, in Directory.Build.props.</summary>
public static class AppInfo
{
    public static string Name { get; } =
        typeof(AppInfo).Assembly.GetCustomAttributes<AssemblyMetadataAttribute>()
            .First(a => a.Key == "ProductName").Value!;

    public static string Version { get; } =
        typeof(AppInfo).Assembly.GetName().Version?.ToString(3) ?? "0.0.0";

    /// <summary>Per-user pipe name. Kept short because macOS limits Unix socket paths to 104 bytes.</summary>
    public static string PipeName(string instance = "host") => $"{Name}.{instance}";
}

/// <summary>Per-user data folders. Setting {PRODUCT}_HOME moves everything, which tests and portable installs use.</summary>
public sealed class AppPaths(string root)
{
    public string Root { get; } = root;
    public string Config => Path.Combine(Root, "config.json");
    public string WindowRules => Path.Combine(Root, "window-rules.json");
    public string Snapshot => Path.Combine(Root, "session-snapshot.json");
    /// <summary>Kept apart, so that a real session never restores a simulated one.</summary>
    public string SimSnapshot => Path.Combine(Root, "session-snapshot.sim.json");
    public string InstanceLock => Path.Combine(Root, "host.lock");
    public string Logs => Path.Combine(Root, "logs");
    public string Cache => Path.Combine(Root, "cache");

    public static AppPaths Default()
    {
        var overridden = Environment.GetEnvironmentVariable(AppInfo.Name.ToUpperInvariant() + "_HOME");
        if (!string.IsNullOrWhiteSpace(overridden)) return new(Path.GetFullPath(overridden));
        var local = Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData, Environment.SpecialFolderOption.Create);
        return new(Path.Combine(local, AppInfo.Name));
    }
}
