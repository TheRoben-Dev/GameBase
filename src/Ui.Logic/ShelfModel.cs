namespace App.Ui.Logic;

/// <summary>Sizes of the home row, in layout units (1080 units are the height of a 16:9 screen).</summary>
public sealed record ShelfMetrics(float CardWidth = 232, float CardHeight = 348, float Gap = 26, float FocusScale = 1.3f, float FocusLift = 18);

/// <summary>
/// The home row: which card has focus, and where every card belongs. The focused card stays at one anchor and the
/// row slides under it, so the eye never has to search for the selection.
/// </summary>
public sealed class ShelfModel(int count, ShelfMetrics metrics)
{
    public int Count { get; private set; } = count;
    public int Focus { get; private set; }
    public ShelfMetrics Metrics => metrics;

    public void Resize(int count)
    {
        Count = count;
        Focus = Math.Clamp(Focus, 0, Math.Max(0, count - 1));
    }

    /// <returns>False when the row ends there. The caller answers with a bump, so the press is still felt.</returns>
    public bool Move(int delta)
    {
        var next = Math.Clamp(Focus + delta, 0, Math.Max(0, Count - 1));
        if (next == Focus) return false;
        Focus = next;
        return true;
    }

    public bool FocusOn(int index)
    {
        if (index < 0 || index >= Count || index == Focus) return false;
        Focus = index;
        return true;
    }

    public float ScaleOf(int index) => index == Focus ? metrics.FocusScale : 1f;

    /// <summary>Horizontal center of a card, measured from the center of the focused card.</summary>
    public float OffsetOf(int index)
    {
        if (index == Focus) return 0;
        // The focused card is larger, so its neighbors make room.
        var room = (metrics.FocusScale - 1) * metrics.CardWidth / 2;
        var step = metrics.CardWidth + metrics.Gap;
        return (index - Focus) * step + Math.Sign(index - Focus) * room;
    }

    /// <summary>Cards further away than this from the focus are off screen and need no artwork yet.</summary>
    public bool IsNear(int index, float visibleWidth) => MathF.Abs(OffsetOf(index)) < visibleWidth + metrics.CardWidth;
}
