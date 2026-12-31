using System.Text;

namespace App.Core.Platform;

public static class CommandLine
{
    /// <summary>
    /// Builds a command line that CommandLineToArgvW splits back into exactly these arguments:
    /// https://learn.microsoft.com/windows/win32/api/shellapi/nf-shellapi-commandlinetoargvw
    /// </summary>
    public static string Build(string fileName, IEnumerable<string> arguments)
    {
        if (fileName.Contains('"')) throw new ArgumentException("A program path can't contain quotes", nameof(fileName));
        var line = new StringBuilder().Append('"').Append(fileName).Append('"');
        foreach (var argument in arguments) Append(line.Append(' '), argument);
        return line.ToString();
    }

    /// <summary>Only the arguments, for the calls that take the program separately.</summary>
    public static string Arguments(IEnumerable<string> arguments)
    {
        var line = new StringBuilder();
        foreach (var argument in arguments) Append(line.Length > 0 ? line.Append(' ') : line, argument);
        return line.ToString();
    }

    private static void Append(StringBuilder line, string argument)
    {
        if (argument.Length > 0 && argument.AsSpan().IndexOfAny(" \t\n\v\"") < 0) { line.Append(argument); return; }
        line.Append('"');
        var slashes = 0;
        foreach (var c in argument)
        {
            if (c == '\\') { slashes++; continue; }
            // Backslashes are only special in front of a quote.
            line.Append('\\', c == '"' ? slashes * 2 + 1 : slashes).Append(c);
            slashes = 0;
        }
        line.Append('\\', slashes * 2).Append('"');
    }
}
