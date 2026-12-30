using System.Globalization;
using System.Text.RegularExpressions;

namespace App.Core.Focus;

/// <summary>
/// The whole language between the Host and the optional focus helper: text lines over a pipe that only the current
/// user can open. The helper has more rights than the Host, so it understands exactly two requests and nothing
/// else: no paths, no command lines, no window messages.
///
///   ping            answer: "pong uiaccess=1" or "pong uiaccess=0"
///   focus NUMBER    make the window with this handle the foreground window; answer: "ok" or "no"
///
/// Anything else is answered with "bad", and after a few of those the helper ends.
/// </summary>
public static partial class FocusHelperProtocol
{
    public const int MaxLine = 64, MaxBadRequests = 3;
    public const string Ping = "ping", Ok = "ok", No = "no", Bad = "bad";

    /// <summary>The Host invents a new pipe name for every start. The helper connects to nothing that doesn't look like one.</summary>
    public static string NewPipeName() => $"{AppInfo.Name}.focus.{Guid.NewGuid():N}";

    public static bool IsPipeName(string? name) =>
        name is not null && name.StartsWith($"{AppInfo.Name}.focus.", StringComparison.Ordinal) && Suffix().IsMatch(name[(AppInfo.Name.Length + 7)..]);

    [GeneratedRegex("^[0-9a-f]{32}$")]
    private static partial Regex Suffix();

    public static string Pong(bool uiAccess) => $"pong uiaccess={(uiAccess ? 1 : 0)}";

    /// <summary>True, false, or null when the line is not a pong.</summary>
    public static bool? ReadPong(string? line) => line switch { "pong uiaccess=1" => true, "pong uiaccess=0" => false, _ => null };

    public static string Focus(nint window) => "focus " + ((long)window).ToString(CultureInfo.InvariantCulture);

    /// <summary>
    /// Runs the helper's side until the pipe closes. Returns the number of requests served.
    /// </summary>
    /// <param name="focus">Makes the window the foreground window, and says whether it then was.</param>
    public static int Serve(TextReader requests, TextWriter answers, bool uiAccess, Func<nint, bool> focus)
    {
        int served = 0, bad = 0;
        while (bad < MaxBadRequests && ReadLine(requests) is { } line)
        {
            string answer;
            if (line == Ping) answer = Pong(uiAccess);
            else if (TryReadFocus(line, out var window)) answer = focus(window) ? Ok : No;
            else answer = Bad;

            if (answer == Bad) bad++;
            else served++;
            answers.WriteLine(answer);
            answers.Flush();
        }
        return served;
    }

    private static bool TryReadFocus(string line, out nint window)
    {
        window = 0;
        if (!line.StartsWith("focus ", StringComparison.Ordinal)) return false;
        var digits = line.AsSpan(6);
        // Digits only: no sign, no spaces, no hex. Window handles are positive and fit 32 bits even on 64-bit Windows
        // (https://learn.microsoft.com/windows/win32/winprog64/interprocess-communication).
        if (digits.Length is 0 or > 10 || digits.ContainsAnyExceptInRange('0', '9')) return false;
        if (!long.TryParse(digits, NumberStyles.None, CultureInfo.InvariantCulture, out var value) || value is 0 or > uint.MaxValue) return false;
        window = (nint)value;
        return true;
    }

    /// <summary>Like ReadLine, but a sender can't make the helper buffer an endless line. Null at the end, or on an overlong line.</summary>
    private static string? ReadLine(TextReader reader)
    {
        Span<char> buffer = stackalloc char[MaxLine];
        var length = 0;
        while (true)
        {
            var c = reader.Read();
            if (c < 0) return null;
            if (c == '\n') return new string(buffer[..length]).TrimEnd('\r');
            if (length == MaxLine) return null;
            buffer[length++] = (char)c;
        }
    }
}
