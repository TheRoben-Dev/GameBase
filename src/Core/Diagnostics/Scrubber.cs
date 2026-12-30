using System.Text.RegularExpressions;

namespace App.Core.Diagnostics;

/// <summary>
/// Takes names and secrets out of text before it leaves the PC in a diagnostics export. It errs on the side of
/// removing too much: a log line with a hole in it is still useful, a leaked key is not.
/// </summary>
public sealed partial class Scrubber
{
    public const string User = "<user>", Pc = "<pc>", Removed = "<removed>";

    private readonly List<(Regex Pattern, string Replacement)> _names = [];

    /// <param name="userName">The account name, also as it may appear outside of paths.</param>
    /// <param name="extraSecrets">Known secret values, removed wherever they appear, whatever they look like.</param>
    public Scrubber(string? userName, string? machineName, IEnumerable<string>? extraSecrets = null)
    {
        foreach (var secret in extraSecrets ?? [])
            if (secret.Length >= 4) _names.Add((new(Regex.Escape(secret), RegexOptions.CultureInvariant), Removed));
        // Short names would hit ordinary words ("al", "max"). Paths are covered separately, whatever the name's length.
        if (userName is { Length: >= 3 }) _names.Add((Whole(userName), User));
        if (machineName is { Length: >= 3 }) _names.Add((Whole(machineName), Pc));
    }

    public static Scrubber ForThisPc(IEnumerable<string>? extraSecrets = null) => new(Environment.UserName, Environment.MachineName, extraSecrets);

    private static Regex Whole(string name) =>
        new($@"(?<![\p{{L}}\p{{N}}]){Regex.Escape(name)}(?![\p{{L}}\p{{N}}])", RegexOptions.IgnoreCase | RegexOptions.CultureInvariant);

    public string Clean(string text)
    {
        text = ProfilePath().Replace(text, m => m.Groups[1].Value + User);
        text = UnixHome().Replace(text, m => m.Groups[1].Value + User);
        text = NamedSecret().Replace(text, m => m.Groups[1].Value + Removed + m.Groups[3].Value);
        text = Bearer().Replace(text, m => m.Groups[1].Value + Removed);
        text = Jwt().Replace(text, Removed);
        text = HexKey().Replace(text, Removed);
        text = Sid().Replace(text, "<sid>");
        text = Email().Replace(text, "<email>");
        foreach (var (pattern, replacement) in _names) text = pattern.Replace(text, replacement);
        return text;
    }

    // C:\Users\name and C:\\Users\\name (as written inside JSON), also with forward slashes. Windows itself owns a few names.
    [GeneratedRegex(@"(\b[A-Za-z]:(?:\\{1,2}|/)(?:Users|Documents and Settings)(?:\\{1,2}|/))(?!(?:Public|Default|All Users)(?:[\\/""]|$))[^\\/:*?""<>|\r\n]+", RegexOptions.IgnoreCase | RegexOptions.CultureInvariant)]
    private static partial Regex ProfilePath();

    [GeneratedRegex(@"((?<![\w.])/(?:home|Users)/)(?!Shared/)[^/\s""':]+", RegexOptions.CultureInvariant)]
    private static partial Regex UnixHome();

    // "apiKey": "value", token=value, Password: value. The name stays, the value goes.
    [GeneratedRegex(@"((?:key|token|secret|password|passwd|credential|cookie|session_?id|steamLoginSecure)\w*""?\s*[:=]\s*""?)([^""\s,;&}]{4,})(""?)", RegexOptions.IgnoreCase | RegexOptions.CultureInvariant)]
    private static partial Regex NamedSecret();

    [GeneratedRegex(@"(\b(?:Bearer|Basic)\s+)[A-Za-z0-9+/_\-.=]{8,}", RegexOptions.IgnoreCase | RegexOptions.CultureInvariant)]
    private static partial Regex Bearer();

    [GeneratedRegex(@"\beyJ[A-Za-z0-9_\-]{8,}\.[A-Za-z0-9_\-]{8,}\.[A-Za-z0-9_\-]*")]
    private static partial Regex Jwt();

    // A Steam Web API key is 32 hex digits. So are some other things, such as our own pipe names, and nobody misses those.
    [GeneratedRegex(@"(?<![0-9A-Fa-f\-])[0-9A-Fa-f]{32,}(?![0-9A-Fa-f\-])")]
    private static partial Regex HexKey();

    // A user's security identifier names the account as surely as the user name does.
    [GeneratedRegex(@"\bS-1-5-21(?:-\d+){3,5}\b")]
    private static partial Regex Sid();

    [GeneratedRegex(@"(?<![\w.+\-])[\w.+\-]+@[\w\-]+(?:\.[\w\-]+)+", RegexOptions.CultureInvariant)]
    private static partial Regex Email();
}
