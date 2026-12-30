namespace App.Ui.Logic;

/// <summary>
/// A grid that is read row by row: which item has focus, and which row stands at the top of the screen. The view
/// only moves when the focus would leave it, so the eye keeps its place.
/// </summary>
public sealed class GridModel
{
    public int Count { get; private set; }
    public int Columns { get; private set; } = 1;
    public int Focus { get; private set; }
    /// <summary>The first row on screen.</summary>
    public int Top { get; private set; }
    public int Row => Focus / Columns;
    public int Column => Focus % Columns;
    public int Rows => (Count + Columns - 1) / Columns;

    public void Resize(int count, int columns)
    {
        (Count, Columns) = (Math.Max(0, count), Math.Max(1, columns));
        Focus = Math.Clamp(Focus, 0, Math.Max(0, Count - 1));
    }

    public bool FocusOn(int index)
    {
        if (index < 0 || index >= Count || index == Focus) return false;
        Focus = index;
        return true;
    }

    /// <returns>False when there is nothing in that direction.</returns>
    public bool Move(int dx, int dy)
    {
        if (Count == 0) return false;
        var next = Focus;
        if (dx != 0)
        {
            var column = Column + Math.Sign(dx);
            if (column < 0 || column >= Columns || Row * Columns + column >= Count) return false;
            next = Row * Columns + column;
        }
        else if (dy != 0)
        {
            var row = Row + Math.Sign(dy);
            if (row < 0 || row >= Rows) return false;
            // The last row may be shorter. Going down from beyond its end lands on its last item.
            next = Math.Min(row * Columns + Column, Count - 1);
        }
        if (next == Focus) return false;
        Focus = next;
        return true;
    }

    /// <summary>Moves the view just far enough that the focused row is among the rows that fit on screen.</summary>
    public int Follow(int visibleRows)
    {
        visibleRows = Math.Max(1, visibleRows);
        if (Row < Top) Top = Row;
        else if (Row > Top + visibleRows - 1) Top = Row - visibleRows + 1;
        Top = Math.Clamp(Top, 0, Math.Max(0, Rows - visibleRows));
        return Top;
    }
}

/// <summary>A list from top to bottom with one focused row, which the view follows.</summary>
public sealed class ListModel
{
    public int Count { get; private set; }
    public int Focus { get; private set; }
    public int Top { get; private set; }

    public void Resize(int count)
    {
        Count = Math.Max(0, count);
        Focus = Math.Clamp(Focus, 0, Math.Max(0, Count - 1));
    }

    public void Reset() => (Focus, Top) = (0, 0);

    public bool FocusOn(int index)
    {
        if (index < 0 || index >= Count || index == Focus) return false;
        Focus = index;
        return true;
    }

    public bool Move(int delta)
    {
        var next = Math.Clamp(Focus + delta, 0, Math.Max(0, Count - 1));
        if (next == Focus) return false;
        Focus = next;
        return true;
    }

    /// <summary>Keeps one more row in sight beyond the focused one where there is one, so the list shows that it goes on.</summary>
    public int Follow(int visibleRows)
    {
        visibleRows = Math.Max(1, visibleRows);
        var margin = visibleRows >= 4 ? 1 : 0;
        if (Focus - margin < Top) Top = Focus - margin;
        else if (Focus + margin > Top + visibleRows - 1) Top = Focus + margin - visibleRows + 1;
        Top = Math.Clamp(Top, 0, Math.Max(0, Count - visibleRows));
        return Top;
    }
}
