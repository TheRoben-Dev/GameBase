using System.Buffers.Binary;
using System.Text;
using App.Core.Platform;

namespace App.Core.Stores;

/// <summary>What a Windows shortcut file points to.</summary>
public sealed record ShortcutTarget(string Path, string? Arguments, string? WorkingDirectory);

/// <summary>
/// Reads Windows shortcut files (.lnk) as their published format describes them, without asking the shell.
/// [MS-SHLLINK] https://learn.microsoft.com/openspecs/windows_protocols/ms-shllink
/// Only what is needed to find the program: the local path, the arguments and the working folder.
/// </summary>
public static class ShortcutFile
{
    private const uint HasIdList = 0x1, HasLinkInfo = 0x2, HasName = 0x4, HasRelativePath = 0x8, HasWorkingDir = 0x10, HasArguments = 0x20,
        HasIconLocation = 0x40, IsUnicode = 0x80, HasDarwinId = 0x1000;
    private const uint EnvironmentBlock = 0xA0000001;

    public static ShortcutTarget? Read(string file, Func<string, string>? expand = null)
    {
        try
        {
            var info = new FileInfo(file);
            // Shortcuts are a few kilobytes. Anything large with this ending is something else.
            if (!info.Exists || info.Length is < 76 or > 1_000_000) return null;
            return Parse(File.ReadAllBytes(file), expand ?? Environment.ExpandEnvironmentVariables);
        }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException or NotSupportedException or ArgumentException) { return null; }
    }

    public static ShortcutTarget? Parse(ReadOnlySpan<byte> data, Func<string, string> expand)
    {
        try
        {
            if (data.Length < 76 || BinaryPrimitives.ReadUInt32LittleEndian(data) != 0x4C) return null;
            // The class id of a shell link: 00021401-0000-0000-C000-000000000046.
            ReadOnlySpan<byte> clsid = [0x01, 0x14, 0x02, 0x00, 0x00, 0x00, 0x00, 0x00, 0xC0, 0x00, 0x00, 0x00, 0x00, 0x00, 0x00, 0x46];
            if (!data.Slice(4, 16).SequenceEqual(clsid)) return null;
            var flags = BinaryPrimitives.ReadUInt32LittleEndian(data[20..]);
            // A shortcut that Windows Installer resolves at start (an "advertised" one) names no file.
            if ((flags & HasDarwinId) != 0) return null;
            var at = 76;
            if ((flags & HasIdList) != 0) at += 2 + BinaryPrimitives.ReadUInt16LittleEndian(data[at..]);

            string? path = null;
            if ((flags & HasLinkInfo) != 0)
            {
                var info = data[at..];
                var size = (int)BinaryPrimitives.ReadUInt32LittleEndian(info);
                if (size < 28 || size > info.Length) return null;
                info = info[..size];
                var headerSize = BinaryPrimitives.ReadUInt32LittleEndian(info[4..]);
                var infoFlags = BinaryPrimitives.ReadUInt32LittleEndian(info[8..]);
                if ((infoFlags & 0x1) != 0)
                {
                    var basePath = (int)BinaryPrimitives.ReadUInt32LittleEndian(info[16..]);
                    var suffix = (int)BinaryPrimitives.ReadUInt32LittleEndian(info[24..]);
                    string? local = null, rest = null;
                    if (headerSize >= 0x24)
                    {
                        var baseUnicode = (int)BinaryPrimitives.ReadUInt32LittleEndian(info[28..]);
                        var suffixUnicode = (int)BinaryPrimitives.ReadUInt32LittleEndian(info[32..]);
                        if (baseUnicode > 0) local = Wide(info, baseUnicode);
                        if (suffixUnicode > 0) rest = Wide(info, suffixUnicode);
                    }
                    local ??= basePath > 0 ? Narrow(info, basePath) : null;
                    rest ??= suffix > 0 ? Narrow(info, suffix) : null;
                    if (!string.IsNullOrEmpty(local)) path = local + rest;
                }
                at += size;
            }

            string? arguments = null, workingDirectory = null;
            foreach (var flag in new[] { HasName, HasRelativePath, HasWorkingDir, HasArguments, HasIconLocation })
            {
                if ((flags & flag) == 0) continue;
                var count = BinaryPrimitives.ReadUInt16LittleEndian(data[at..]);
                at += 2;
                var bytes = (flags & IsUnicode) != 0 ? count * 2 : count;
                var text = (flags & IsUnicode) != 0 ? Encoding.Unicode.GetString(data.Slice(at, bytes)) : Encoding.Latin1.GetString(data.Slice(at, bytes));
                at += bytes;
                if (flag == HasArguments) arguments = text;
                else if (flag == HasWorkingDir) workingDirectory = text;
            }

            // Extra blocks: size, signature, content, until a size below 4. The one with environment variables
            // holds the path as the shortcut's maker wrote it, such as %ProgramFiles%\Game\game.exe.
            while (path is null && at + 8 <= data.Length)
            {
                var size = (int)BinaryPrimitives.ReadUInt32LittleEndian(data[at..]);
                if (size < 8 || at + size > data.Length) break;
                if (BinaryPrimitives.ReadUInt32LittleEndian(data[(at + 4)..]) == EnvironmentBlock && size >= 8 + 260 + 520)
                {
                    var wide = Wide(data.Slice(at, size), 8 + 260);
                    if (!string.IsNullOrWhiteSpace(wide)) path = wide;
                }
                at += size;
            }

            if (string.IsNullOrWhiteSpace(path)) return null;
            return new(expand(path), string.IsNullOrWhiteSpace(arguments) ? null : arguments, string.IsNullOrWhiteSpace(workingDirectory) ? null : expand(workingDirectory));
        }
        // A file that ends early or names lengths it does not have is not a shortcut this program can use.
        catch (ArgumentOutOfRangeException) { return null; }
    }

    private static string Narrow(ReadOnlySpan<byte> data, int at)
    {
        var rest = data[at..];
        var end = rest.IndexOf((byte)0);
        return Encoding.Latin1.GetString(end < 0 ? rest : rest[..end]);
    }

    private static string Wide(ReadOnlySpan<byte> data, int at)
    {
        var rest = data[at..];
        var length = 0;
        while (length + 1 < rest.Length && (rest[length] != 0 || rest[length + 1] != 0)) length += 2;
        return Encoding.Unicode.GetString(rest[..length]);
    }
}

/// <summary>The Start menu as a list of programs, read from its shortcut files.</summary>
public sealed class StartMenuList(IReadOnlyList<string> folders, string? windowsFolder = null) : IProgramList
{
    /// <summary>More shortcuts than this is not a Start menu a person filled.</summary>
    public const int Most = 2000;

    public static StartMenuList ForThisPc() => new(
        [Environment.GetFolderPath(Environment.SpecialFolder.Programs), Environment.GetFolderPath(Environment.SpecialFolder.CommonPrograms)],
        Environment.GetFolderPath(Environment.SpecialFolder.Windows));

    public IReadOnlyList<StartMenuProgram> StartMenu()
    {
        var found = new Dictionary<string, StartMenuProgram>(StringComparer.OrdinalIgnoreCase);
        foreach (var folder in folders.Where(f => !string.IsNullOrWhiteSpace(f)))
        {
            IEnumerable<string> files;
            try
            {
                if (!Directory.Exists(folder)) continue;
                files = Directory.EnumerateFiles(folder, "*.lnk", new EnumerationOptions { RecurseSubdirectories = true, IgnoreInaccessible = true, MaxRecursionDepth = 6 });
            }
            catch (Exception e) when (e is IOException or UnauthorizedAccessException) { continue; }
            foreach (var file in files.Take(Most))
            {
                var name = Path.GetFileNameWithoutExtension(file);
                if (IsHousekeeping(name) || ShortcutFile.Read(file) is not { } target) continue;
                if (!target.Path.EndsWith(".exe", StringComparison.OrdinalIgnoreCase) || !File.Exists(target.Path)) continue;
                // Windows' own tools are in every Start menu and are never what someone wants on a games list.
                if (!string.IsNullOrEmpty(windowsFolder) && Slashes(target.Path).StartsWith(Slashes(windowsFolder).TrimEnd('\\') + '\\', StringComparison.OrdinalIgnoreCase)) continue;
                // The user's own entry wins over the one for all users, and the first shortcut to a program over later ones.
                found.TryAdd(target.Path + "\n" + target.Arguments, new(Titles.Clean(name), file, target.Path, target.Arguments, target.WorkingDirectory));
            }
        }
        return [.. found.Values.OrderBy(p => p.Name, StringComparer.OrdinalIgnoreCase).ThenBy(p => p.Target, StringComparer.OrdinalIgnoreCase)];
    }

    /// <summary>Windows takes both kinds of slash in a path, so a comparison must not depend on which one was written.</summary>
    private static string Slashes(string path) => path.Replace('/', '\\');

    private static bool IsHousekeeping(string name) =>
        new[] { "uninstall", "deinstall", "readme", "manual", "license", "website", "help", "documentation" }.Any(word => name.Contains(word, StringComparison.OrdinalIgnoreCase));
}
