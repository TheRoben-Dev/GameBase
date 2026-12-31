using System.Diagnostics;
using System.Text;
using App.Core.Config;
using App.Core.Diagnostics;
using App.Core.Platform;

namespace App.Core.Stores;

public static class StoreIds
{
    public const string Steam = "steam", Gog = "gog", Epic = "epic", Manual = "manual", Xbox = "xbox", Ea = "ea", Ubisoft = "ubisoft", BattleNet = "battlenet";

    /// <summary>
    /// Which copy of a game is shown when it is in several stores and the user has not chosen: the store that
    /// can tell the most about it comes first, the user's own entries last.
    /// </summary>
    public static IReadOnlyList<string> Preference { get; } = [Steam, Gog, Epic, Xbox, Ea, Ubisoft, BattleNet, Manual];

    public static int Rank(string store)
    {
        for (var i = 0; i < Preference.Count; i++) if (Preference[i] == store) return i;
        return Preference.Count;
    }
}

/// <summary>For stores that have a program of their own on the PC, which this program hands work to.</summary>
public interface IStoreClient
{
    bool ClientInstalled { get; }
}

/// <summary>For stores whose list the user keeps: a game can be taken off it again.</summary>
public interface IStoreRemovable
{
    bool Remove(Game game);
}

/// <summary>For the store that holds what the user added themselves.</summary>
public interface IStoreUserList : IStoreRemovable
{
    /// <summary>The id the program has, or would have, as a game of this store.</summary>
    string IdFor(StartMenuProgram program);
    /// <returns>The new game's id in this store, or null when it could not be added.</returns>
    string? Add(StartMenuProgram program);
}

/// <summary>One entry of Windows' list of installed programs.</summary>
/// <param name="Key">The name of its registry key, which several launchers build from their own game ids.</param>
public sealed record InstalledProgram(string Key, string Name, string? Publisher, string? InstallLocation, string? UninstallString);

/// <summary>
/// Windows' list of installed programs, "Installed apps" in the Settings. Most launchers enter their games
/// there, which makes it the one place that needs no knowledge of a launcher's own files.
/// </summary>
public static class InstalledPrograms
{
    public const string Path = @"SOFTWARE\Microsoft\Windows\CurrentVersion\Uninstall";

    public static IReadOnlyList<InstalledProgram> Read(IRegistryReader registry)
    {
        var list = new List<InstalledProgram>();
        // Programs for all users, as 64-bit and as 32-bit programs see them, then the user's own.
        foreach (var (root, wow32) in new[] { (RegistryRoot.LocalMachine, false), (RegistryRoot.LocalMachine, true), (RegistryRoot.CurrentUser, false) })
        {
            foreach (var key in registry.SubKeys(root, Path, wow32))
            {
                var at = Path + "\\" + key;
                if (registry.Value(root, at, "DisplayName", wow32) is not { Length: > 0 } name) continue;
                list.Add(new(key, name, registry.Value(root, at, "Publisher", wow32), Folder(registry.Value(root, at, "InstallLocation", wow32)),
                    registry.Value(root, at, "UninstallString", wow32)));
            }
        }
        return list;
    }

    /// <summary>A folder as launchers write it: sometimes quoted, sometimes with forward slashes or a slash at the end.</summary>
    public static string? Folder(string? written)
    {
        if (string.IsNullOrWhiteSpace(written)) return null;
        var folder = written.Trim().Trim('"').Replace('/', System.IO.Path.DirectorySeparatorChar).Replace('\\', System.IO.Path.DirectorySeparatorChar);
        folder = folder.Length > 3 ? folder.TrimEnd(System.IO.Path.DirectorySeparatorChar) : folder;
        return folder.Length == 0 ? null : folder;
    }
}

/// <summary>What the stores that read local files share: where to look, and one look at the installed programs for all of them.</summary>
public sealed class StorePlaces(IRegistryReader registry, IProcessTracker processes, FeatureFlags flags, ILog log)
{
    private readonly Lock _gate = new();
    private IReadOnlyList<InstalledProgram>? _programs;
    private long _programsAt;

    public IRegistryReader Registry => registry;
    public IProcessTracker Processes => processes;
    public FeatureFlags Flags => flags;
    public ILog Log => log;

    /// <summary>C:\ProgramData on Windows.</summary>
    public string ProgramData { get; init; } = Environment.GetFolderPath(Environment.SpecialFolder.CommonApplicationData);
    public string LocalAppData { get; init; } = Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData);
    public string RoamingAppData { get; init; } = Environment.GetFolderPath(Environment.SpecialFolder.ApplicationData);

    /// <summary>The roots of the drives that are built in, such as "C:\".</summary>
    public Func<IReadOnlyList<string>> Drives { get; init; } = () =>
    {
        try { return [.. DriveInfo.GetDrives().Where(d => d.DriveType == DriveType.Fixed && d.IsReady).Select(d => d.RootDirectory.FullName)]; }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException) { return []; }
    };

    /// <summary>The installed programs. All stores of one refresh share one reading of the list.</summary>
    public IReadOnlyList<InstalledProgram> Programs()
    {
        lock (_gate)
        {
            var now = Stopwatch.GetTimestamp();
            if (_programs is null || Stopwatch.GetElapsedTime(_programsAt, now) > TimeSpan.FromSeconds(5))
                (_programs, _programsAt) = (InstalledPrograms.Read(registry), now);
            return _programs;
        }
    }

    /// <summary>
    /// Starts a game's program as a job of this program, so that everything it starts can be followed. A program
    /// that asks for administrator rights can't be started that way (Windows answers with error 740); it is then
    /// started as a double-click would, and followed by its folder alone.
    /// </summary>
    public (ProcessKey? Root, string? JobId) Start(string store, ProcessLaunch launch)
    {
        try
        {
            var (root, job) = processes.StartTracked(launch);
            return (root, job.Length > 0 ? job : null);
        }
        catch (System.ComponentModel.Win32Exception e) when (e.NativeErrorCode == 740)
        {
            log.Info("store.start.elevated", ("store", store));
            processes.StartThroughShell(launch);
            return (null, null);
        }
    }

    /// <summary>Opens one of a launcher's own addresses. Stores build these from fixed patterns and ids they checked.</summary>
    public bool Open(string store, string address)
    {
        try
        {
            processes.OpenUri(address);
            log.Info("store.link", ("store", store), ("address", address), ("accepted", true));
            return true;
        }
        catch (Exception e) when (e is not OutOfMemoryException)
        {
            log.Warn("store.link", ("store", store), ("address", address), ("accepted", false), ("error", e));
            return false;
        }
    }
}

public static class Titles
{
    private const string Accented = "àáâãäåāăąçćĉċčďđèéêëēĕėęěĝğġģĥħìíîïĩīĭįıĵķĺļľŀłñńņňòóôõöøōŏőŕŗřśŝşšţťŧùúûüũūŭůűųŵýÿŷźżž";
    private const string Plain = "aaaaaaaaacccccddeeeeeeeeegggghhiiiiiiiiijklllllnnnnooooooooorrrsssstttuuuuuuuuuuwyyyzzz";

    /// <summary>A title as it is shown: without trademark signs, with single spaces.</summary>
    public static string Clean(string title)
    {
        var text = new StringBuilder(title.Length);
        foreach (var c in title)
        {
            if (c is '™' or '®' or '©' || char.IsControl(c)) continue;
            if (char.IsWhiteSpace(c)) { if (text.Length > 0 && text[^1] != ' ') text.Append(' '); }
            else text.Append(c);
        }
        return text.ToString().Trim();
    }

    /// <summary>
    /// A title as it is compared between stores: letters and digits only, lower case, accents as their plain
    /// letters, "&amp;" as "and". Done by hand, because the program runs without the system's language tables.
    /// "The Witcher 3: Wild Hunt" and "The Witcher® 3 - Wild Hunt" get the same key; an edition's name stays
    /// part of it, since another edition is often another product.
    /// </summary>
    public static string Key(string title)
    {
        var key = new StringBuilder(title.Length);
        foreach (var raw in title.ToLowerInvariant())
        {
            var c = raw;
            if (c == '&') { key.Append("and"); continue; }
            if (c == 'ß') { key.Append("ss"); continue; }
            if (c == 'æ') { key.Append("ae"); continue; }
            if (c == 'œ') { key.Append("oe"); continue; }
            if (c >= '\u00C0' && Accented.IndexOf(c) is >= 0 and var at) c = Plain[at];
            if (char.IsLetterOrDigit(c)) key.Append(c);
        }
        return key.ToString();
    }
}

/// <param name="SameAs">The user said this is the same game as that one, whatever the titles say.</param>
/// <param name="Separate">The user said this is not the game it was put together with.</param>
public readonly record struct MatchChoice(string? SameAs, bool Separate);

/// <summary>
/// Decides which entries of different stores are the same game. Pure, so that every case can be tested. Titles
/// that compare equal are taken for the same game, one copy per store at most; the user's corrections win over
/// the titles in both directions.
/// </summary>
public static class GameMatcher
{
    /// <returns>For every game the id of its group's first member. A game alone is its own group.</returns>
    public static IReadOnlyDictionary<string, string> Group(IReadOnlyCollection<(string Id, string Store, string Title)> games, Func<string, MatchChoice> choice)
    {
        var parent = games.ToDictionary(g => g.Id, g => g.Id, StringComparer.Ordinal);
        var store = games.ToDictionary(g => g.Id, g => g.Store, StringComparer.Ordinal);

        string Find(string id)
        {
            while (parent[id] != id) id = parent[id] = parent[parent[id]];
            return id;
        }

        foreach (var bucket in games.Where(g => !choice(g.Id).Separate).GroupBy(g => Titles.Key(g.Title), StringComparer.Ordinal))
        {
            if (bucket.Key.Length == 0) continue;
            // Two games of one store with the same title are two games. Only the first of each store joins the others.
            string? first = null;
            foreach (var game in bucket.GroupBy(g => g.Store, StringComparer.Ordinal).Select(s => s.OrderBy(g => g.Id, StringComparer.Ordinal).First()))
            {
                if (first is null) first = game.Id;
                else parent[Find(game.Id)] = Find(first);
            }
        }

        foreach (var game in games)
        {
            if (choice(game.Id).SameAs is not { } other || !parent.ContainsKey(other) || other == game.Id) continue;
            var (a, b) = (Find(game.Id), Find(other));
            if (a == b) continue;
            // One copy per store also holds for what the user joined: the group would have no way to show two.
            var stores = games.Where(g => Find(g.Id) == b).Select(g => g.Store).ToHashSet(StringComparer.Ordinal);
            if (games.Where(g => Find(g.Id) == a).Any(g => stores.Contains(g.Store))) continue;
            parent[a] = b;
        }

        // The group is named after the member that would be shown first, so that the name rarely changes.
        var names = games.GroupBy(g => Find(g.Id), StringComparer.Ordinal)
            .ToDictionary(g => g.Key, g => g.OrderBy(m => StoreIds.Rank(m.Store)).ThenBy(m => m.Id, StringComparer.Ordinal).First().Id, StringComparer.Ordinal);
        return games.ToDictionary(g => g.Id, g => names[Find(g.Id)], StringComparer.Ordinal);
    }

    /// <summary>The copy that stands for its group: the one the user chose, else an installed one, else the best store's.</summary>
    public static T Shown<T>(IEnumerable<T> copies, Func<T, string> store, Func<T, string> id, Func<T, bool> installed, Func<T, bool> preferred) =>
        copies.OrderBy(c => preferred(c) ? 0 : 1).ThenBy(c => installed(c) ? 0 : 1).ThenBy(c => StoreIds.Rank(store(c))).ThenBy(id, StringComparer.Ordinal).First();
}

/// <summary>Splits a command line's arguments the way Windows programs do, for the argument texts launchers keep in their files.</summary>
public static class Arguments
{
    public static IReadOnlyList<string> Split(string? text)
    {
        var list = new List<string>();
        if (string.IsNullOrWhiteSpace(text)) return list;
        var current = new StringBuilder();
        var quoted = false;
        var any = false;
        foreach (var c in text)
        {
            if (c == '"') { quoted = !quoted; any = true; }
            else if (char.IsWhiteSpace(c) && !quoted)
            {
                if (any || current.Length > 0) list.Add(current.ToString());
                current.Clear();
                any = false;
            }
            else current.Append(c);
        }
        if (any || current.Length > 0) list.Add(current.ToString());
        return list;
    }
}

public static class StoreFolders
{
    /// <summary>The file inside a folder that a launcher's file names, or null when the name leads out of the folder or nothing is there.</summary>
    public static string? Inside(string folder, string? relative)
    {
        if (string.IsNullOrWhiteSpace(relative)) return null;
        try
        {
            var root = Path.GetFullPath(folder);
            var full = Path.GetFullPath(Path.Combine(root, relative.Replace('\\', Path.DirectorySeparatorChar).Replace('/', Path.DirectorySeparatorChar)));
            var comparison = OperatingSystem.IsWindows() ? StringComparison.OrdinalIgnoreCase : StringComparison.Ordinal;
            if (!full.StartsWith(root.TrimEnd(Path.DirectorySeparatorChar) + Path.DirectorySeparatorChar, comparison)) return null;
            return File.Exists(full) ? full : null;
        }
        catch (Exception e) when (e is ArgumentException or IOException or NotSupportedException or UnauthorizedAccessException) { return null; }
    }

    public static bool Exists(string? folder)
    {
        try { return !string.IsNullOrWhiteSpace(folder) && Directory.Exists(folder); }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException or ArgumentException) { return false; }
    }

    /// <summary>Ids that go into a launcher's address may hold nothing that could change the address.</summary>
    public static bool IsPlainId(string? id, int max = 128) =>
        id is { Length: > 0 } && id.Length <= max && id.All(c => char.IsAsciiLetterOrDigit(c) || c is '_' or '-' or '.');
}

/// <summary>What a helper program said.</summary>
/// <param name="ExitCode">Null when it could not be started or did not finish in time.</param>
public sealed record ToolResult(int? ExitCode, string Output, bool TimedOut);

/// <summary>Runs a command-line helper that the user installed, such as Legendary, as a program of its own and reads what it prints.</summary>
public static class ToolRunner
{
    private const int MaxOutput = 32 * 1024 * 1024;

    public static async Task<ToolResult> RunAsync(string program, IReadOnlyList<string> arguments, IReadOnlyDictionary<string, string>? environment, TimeSpan timeout, CancellationToken ct)
    {
        using var process = new Process();
        process.StartInfo = new ProcessStartInfo(program)
        {
            UseShellExecute = false, CreateNoWindow = true, RedirectStandardOutput = true, RedirectStandardError = true, RedirectStandardInput = true,
            StandardOutputEncoding = Encoding.UTF8, WorkingDirectory = Path.GetDirectoryName(Path.GetFullPath(program)) ?? "",
        };
        foreach (var argument in arguments) process.StartInfo.ArgumentList.Add(argument);
        foreach (var (name, value) in environment ?? new Dictionary<string, string>()) process.StartInfo.Environment[name] = value;
        try
        {
            if (!process.Start()) return new(null, "", false);
        }
        catch (Exception e) when (e is System.ComponentModel.Win32Exception or IOException or InvalidOperationException) { return new(null, "", false); }
        // A helper that asks a question would wait for ever; it gets the end of input instead.
        process.StandardInput.Close();
        using var limit = CancellationTokenSource.CreateLinkedTokenSource(ct);
        limit.CancelAfter(timeout);
        try
        {
            var errors = process.StandardError.ReadToEndAsync(limit.Token);
            var output = new StringBuilder();
            var buffer = new char[16384];
            int read;
            while ((read = await process.StandardOutput.ReadAsync(buffer, limit.Token).ConfigureAwait(false)) > 0)
            {
                if (output.Length + read > MaxOutput) throw new IOException("The helper printed more than any answer should hold.");
                output.Append(buffer, 0, read);
            }
            await process.WaitForExitAsync(limit.Token).ConfigureAwait(false);
            await errors.ConfigureAwait(false);
            return new(process.ExitCode, output.ToString(), false);
        }
        catch (Exception e) when (e is OperationCanceledException or IOException)
        {
            try { process.Kill(entireProcessTree: true); } catch (Exception k) when (k is InvalidOperationException or System.ComponentModel.Win32Exception or NotSupportedException) { }
            if (ct.IsCancellationRequested) throw new OperationCanceledException(ct);
            return new(null, "", e is OperationCanceledException);
        }
    }

    /// <summary>A program by its name, as a command prompt would find it in the folders of PATH.</summary>
    public static string? OnPath(string name)
    {
        foreach (var folder in (Environment.GetEnvironmentVariable("PATH") ?? "").Split(Path.PathSeparator, StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries))
        {
            try
            {
                var file = Path.Combine(folder, name);
                if (File.Exists(file)) return Path.GetFullPath(file);
            }
            catch (Exception e) when (e is ArgumentException or IOException or NotSupportedException or UnauthorizedAccessException) { }
        }
        return null;
    }
}
