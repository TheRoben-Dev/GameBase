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

    /// <summary>Before 1.0 every version is a preview: sessions start in safe mode unless the user chose otherwise.</summary>
    public static bool IsPreview { get; } = (typeof(AppInfo).Assembly.GetName().Version?.Major ?? 0) < 1;

    /// <summary>Where releases are published, written in Directory.Build.props. Empty in a build that has no such place.</summary>
    public static string UpdateSource { get; } =
        typeof(AppInfo).Assembly.GetCustomAttributes<AssemblyMetadataAttribute>().FirstOrDefault(a => a.Key == "UpdateSource")?.Value ?? "";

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
    /// <summary>Programs of others that the user put here for this one to run, such as PresentMon.</summary>
    public string Tools => Path.Combine(Root, "tools");
    /// <summary>The library's memory between starts. Everything in it can be fetched again.</summary>
    public string Library => Path.Combine(Root, "library");

    /// <summary>Where the UI keeps its settings.</summary>
    public string UiSettings => Path.Combine(Root, "ui.json");

    /// <summary>What the user decided about single games: collections and a game's own settings.</summary>
    public string GameChoices => Path.Combine(Root, "games.json");

    /// <summary>The games, programs and emulators the user added themselves. Written by hand too.</summary>
    public string ManualGames => Path.Combine(Root, "manual.json");

    /// <summary>
    /// Everything this program ever writes into its data folder. An uninstall removes exactly these, and the
    /// folder itself only when nothing else is left in it, so that a data folder someone pointed at a shared
    /// place loses nothing that isn't ours. The tools folder is on the list: what is in it was put there only
    /// for this program to run.
    /// </summary>
    public IReadOnlyList<string> Owned =>
    [
        Config, Config + ".new", WindowRules, Snapshot, SimSnapshot, InstanceLock, InstanceLock + ".sim", InstanceLock + ".door", UiSettings, UiSettings + ".new",
        GameChoices, GameChoices + ".new", ManualGames, ManualGames + ".new",
        Path.Combine(Root, "self-test-snapshot.json"), Path.Combine(Root, "self-test.tmp"),
        Logs, Cache, Library, Tools, Path.Combine(Root, "exports"), Path.Combine(Root, "secrets"),
    ];

    /// <summary>Removes what <see cref="Owned"/> lists. Returns what could not be removed.</summary>
    public IReadOnlyList<string> RemoveOwned()
    {
        var left = new List<string>();
        foreach (var path in Owned)
        {
            try
            {
                if (Directory.Exists(path)) Directory.Delete(path, recursive: true);
                else if (File.Exists(path)) File.Delete(path);
            }
            catch (Exception e) when (e is IOException or UnauthorizedAccessException) { left.Add(path); }
        }
        try { if (Directory.Exists(Root) && !Directory.EnumerateFileSystemEntries(Root).Any()) Directory.Delete(Root); }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException) { left.Add(Root); }
        return left;
    }

    public static AppPaths Default()
    {
        var overridden = Environment.GetEnvironmentVariable(AppInfo.Name.ToUpperInvariant() + "_HOME");
        if (!string.IsNullOrWhiteSpace(overridden)) return new(Path.GetFullPath(overridden));
        var local = Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData, Environment.SpecialFolderOption.Create);
        return new(Path.Combine(local, AppInfo.Name));
    }
}
