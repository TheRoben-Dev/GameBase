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

    /// <summary>The environment variable that moves all data, and that a portable copy hands to the programs it starts.</summary>
    public static string HomeVariable => Name.ToUpperInvariant() + "_HOME";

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

    /// <summary>The hash of the PIN that stands before the hidden games. Deleting the file lets a new PIN be chosen.</summary>
    public string HiddenPin => Path.Combine(Root, "hidden-pin.json");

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
        GameChoices, GameChoices + ".new", HiddenPin, HiddenPin + ".new", ManualGames, ManualGames + ".new",
        Path.Combine(Root, "self-test-snapshot.json"), Path.Combine(Root, "self-test.tmp"),
        Logs, Cache, Library, Tools, Path.Combine(Root, "exports"), Path.Combine(Root, "secrets"),
    ];

    /// <summary>
    /// Folders the program makes for the user's own files: pictures for the background and music for the home
    /// screen. What is in them is the user's, so an uninstall never deletes it. It removes these folders only
    /// while they are empty; with files in them they stay, and the data folder with them.
    /// </summary>
    public IReadOnlyList<string> UserMedia => [Path.Combine(Root, "backgrounds"), Path.Combine(Root, "music")];

    /// <summary>Removes what <see cref="Owned"/> lists, and the folders for the user's own files while they are empty. Returns what could not be removed.</summary>
    public IReadOnlyList<string> RemoveOwned()
    {
        var left = new List<string>();
        foreach (var folder in UserMedia)
        {
            try { if (Directory.Exists(folder) && !Directory.EnumerateFileSystemEntries(folder).Any()) Directory.Delete(folder); }
            catch (Exception e) when (e is IOException or UnauthorizedAccessException) { left.Add(folder); }
        }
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

    public static AppPaths Default() => Default(AppContext.BaseDirectory);

    /// <summary>
    /// Where this copy keeps its data: where {PRODUCT}_HOME says, or next to the program for a portable copy,
    /// or else in the product's folder in the user's local application data.
    /// </summary>
    public static AppPaths Default(string programFolder)
    {
        var overridden = Environment.GetEnvironmentVariable(AppInfo.HomeVariable);
        if (!string.IsNullOrWhiteSpace(overridden)) return new(Path.GetFullPath(overridden));
        if (PortableData(programFolder) is { } beside && Writable(beside)) return new(beside);
        var local = Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData, Environment.SpecialFolderOption.Create);
        return new(Path.Combine(local, AppInfo.Name));
    }

    /// <summary>
    /// The data folder of a portable copy, or null for any other. The portable package is a folder with the
    /// installer tool's marker file ".portable" in it and the program in "current" under it; its data goes into
    /// "data" beside them, so that the folder can be moved or deleted as a whole.
    /// </summary>
    public static string? PortableData(string programFolder)
    {
        try
        {
            var parent = Path.GetDirectoryName(Path.TrimEndingDirectorySeparator(Path.GetFullPath(programFolder)));
            return parent is not null && File.Exists(Path.Combine(parent, ".portable")) ? Path.Combine(parent, "data") : null;
        }
        catch (Exception e) when (e is ArgumentException or IOException or UnauthorizedAccessException or NotSupportedException) { return null; }
    }

    /// <summary>A portable copy unpacked where the user may not write (under Program Files, on a read-only drive) keeps its data in the user's folder after all.</summary>
    private static bool Writable(string folder)
    {
        try
        {
            Directory.CreateDirectory(folder);
            var probe = Path.Combine(folder, $".write-{Environment.ProcessId}");
            File.WriteAllBytes(probe, []);
            File.Delete(probe);
            return true;
        }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException) { return false; }
    }
}
