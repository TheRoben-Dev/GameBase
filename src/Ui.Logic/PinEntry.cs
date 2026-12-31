using System.Globalization;

namespace App.Ui.Logic;

/// <summary>The words around the PIN for hidden games. Pure, so that each is tested.</summary>
public static class PinEntry
{
    public const int MaxLength = 6;

    /// <summary>A PIN is four or six digits, nothing else.</summary>
    public static bool IsPin(string? text) => text is { Length: 4 or 6 } && text.All(char.IsAsciiDigit);

    /// <summary>What to tell the user after the Host refused a PIN.</summary>
    /// <param name="reason">The failure as the Host words it: its code, a colon, and for "wait" the seconds.</param>
    public static string Refusal(string reason)
    {
        var parts = reason.Split(':', 2, StringSplitOptions.TrimEntries);
        return parts[0] switch
        {
            "wrong-pin" => "That is not the PIN.",
            "wait" => Wait(parts.Length > 1 && int.TryParse(parts[1], NumberStyles.None, CultureInfo.InvariantCulture, out var seconds) ? seconds : 30),
            "invalid" => "A PIN is 4 or 6 digits.",
            "failed" => "The PIN could not be saved.",
            _ => "Hidden games are not available right now.",
        };
    }

    public static string Wait(int seconds) => seconds < 90
        ? string.Create(CultureInfo.InvariantCulture, $"Too many wrong PINs. Try again in {Math.Max(1, seconds)} seconds.")
        : string.Create(CultureInfo.InvariantCulture, $"Too many wrong PINs. Try again in {(seconds + 59) / 60} minutes.");
}
