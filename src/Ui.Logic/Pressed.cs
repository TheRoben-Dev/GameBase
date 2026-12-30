namespace App.Ui.Logic;

/// <summary>
/// One frame of input, already reduced to what was asked for. Directions are held states; everything else is true
/// only in the frame the button went down.
/// </summary>
/// <param name="Section">-1 or 1 when the shoulder buttons ask for the section to the left or right.</param>
/// <param name="Page">-1 or 1 when the triggers ask for a larger jump.</param>
/// <param name="Typed">Text from a keyboard, while something is being written.</param>
/// <param name="Erase">Backspace presses from a keyboard, while something is being written.</param>
public readonly record struct Pressed(int Horizontal = 0, int Vertical = 0, bool Accept = false, bool Cancel = false, bool X = false, bool Y = false,
    bool Menu = false, int Section = 0, int Page = 0, string? Typed = null, int Erase = 0);
