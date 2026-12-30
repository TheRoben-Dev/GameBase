namespace App.Ui.Logic;

public enum KeyPress { Nothing, Typed, Done, Paste, Refused }

/// <summary>
/// The on-screen keyboard: which key has focus and what has been written. Rows may have different numbers of
/// keys; moving up and down keeps to the same place across the board, not to the same key number.
/// </summary>
public sealed class KeyboardModel
{
    public const string Shift = "shift", Symbols = "?123", Letters = "abc", Space = "space", Paste = "paste", Erase = "erase", Done = "done";
    private const float Width = 10;

    private static readonly string[][] LetterRows =
    [
        ["1", "2", "3", "4", "5", "6", "7", "8", "9", "0"],
        ["q", "w", "e", "r", "t", "y", "u", "i", "o", "p"],
        ["a", "s", "d", "f", "g", "h", "j", "k", "l", "-"],
        ["z", "x", "c", "v", "b", "n", "m", ".", "_", "@"],
        [Shift, Symbols, Space, Paste, Erase, Done],
    ];

    private static readonly string[][] SymbolRows =
    [
        ["1", "2", "3", "4", "5", "6", "7", "8", "9", "0"],
        ["!", "?", "#", "$", "%", "&", "/", "(", ")", "="],
        ["+", "*", "'", "\"", ",", ";", ":", "<", ">", "\\"],
        ["[", "]", "{", "}", "~", "^", "|", "`", "-", "_"],
        [Shift, Letters, Space, Paste, Erase, Done],
    ];

    private float _across = 0.5f;

    public string Text { get; private set; } = "";
    public int MaxLength { get; private set; } = 64;
    public int Row { get; private set; } = 1;
    public int Column { get; private set; }
    public bool Shifted { get; private set; }
    public bool SymbolsOn { get; private set; }

    public IReadOnlyList<IReadOnlyList<string>> Rows => SymbolsOn ? SymbolRows : LetterRows;
    public string Focused => Rows[Row][Column];

    public void Begin(string text, int maxLength)
    {
        MaxLength = Math.Max(1, maxLength);
        Text = Clean(text, MaxLength);
        (Row, Column, Shifted, SymbolsOn, _across) = (1, 0, false, false, 0.5f);
    }

    /// <summary>What a key shows and writes: letters follow shift.</summary>
    public string Face(string key) => key.Length == 1 && Shifted && !SymbolsOn ? key.ToUpperInvariant() : key;

    /// <summary>Left edge and width of a key, where the whole board is 10 wide.</summary>
    public (float Left, float Width) Span(int row, int column)
    {
        var width = Width / Rows[row].Count;
        return (column * width, width);
    }

    /// <returns>False at the edge of the board.</returns>
    public bool Move(int dx, int dy)
    {
        if (dx != 0)
        {
            var column = Column + Math.Sign(dx);
            if (column < 0 || column >= Rows[Row].Count) return false;
            Column = column;
            var (left, width) = Span(Row, Column);
            _across = left + width / 2;
            return true;
        }
        if (dy == 0) return false;
        var row = Row + Math.Sign(dy);
        if (row < 0 || row >= Rows.Count) return false;
        Row = row;
        Column = Math.Clamp((int)(_across / (Width / Rows[row].Count)), 0, Rows[row].Count - 1);
        return true;
    }

    /// <summary>Presses the focused key.</summary>
    public KeyPress Press()
    {
        switch (Focused)
        {
            case Shift: Shifted = !Shifted; return KeyPress.Typed;
            case Symbols or Letters:
                SymbolsOn = !SymbolsOn;
                return KeyPress.Typed;
            case Space: return Type(" ") ? KeyPress.Typed : KeyPress.Refused;
            case Erase: return Remove() ? KeyPress.Typed : KeyPress.Refused;
            case Paste: return KeyPress.Paste;
            case Done: return KeyPress.Done;
            default:
                if (!Type(Face(Focused))) return KeyPress.Refused;
                // Shift holds for one letter, as on a phone.
                Shifted = false;
                return KeyPress.Typed;
        }
    }

    /// <summary>Adds text, from a key, a real keyboard or the clipboard. Line breaks and other control characters are left out.</summary>
    /// <returns>False when nothing could be added.</returns>
    public bool Type(string text)
    {
        var next = Clean(Text + text, MaxLength);
        if (next == Text) return false;
        Text = next;
        return true;
    }

    public bool Remove()
    {
        if (Text.Length == 0) return false;
        // A character outside the basic plane is two units long and goes as one.
        Text = Text[..^(Text.Length >= 2 && char.IsLowSurrogate(Text[^1]) ? 2 : 1)];
        return true;
    }

    /// <summary>What to show of the text. A secret shows only its last four characters, enough to check the end of it.</summary>
    public string Shown(bool secret) => !secret || Text.Length <= 4 ? Text : new string('•', Text.Length - 4) + Text[^4..];

    private static string Clean(string text, int maxLength)
    {
        var clean = string.Concat(text.Where(c => !char.IsControl(c)));
        if (clean.Length > maxLength) clean = clean[..(char.IsHighSurrogate(clean[maxLength - 1]) ? maxLength - 1 : maxLength)];
        return clean;
    }
}
