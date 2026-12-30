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

    /// <summary>
    /// Where the focused card's center belongs on a screen of the given width. In the middle of the row that is the
    /// middle of the screen. Near either end the row stops sliding instead of leaving half the screen empty, and the
    /// focus walks the last few cards to the edge.
    /// </summary>
    /// <param name="margin">Free space kept between the row's ends and the screen's edges.</param>
    public float AnchorX(float viewWidth, float margin)
    {
        if (Count == 0) return viewWidth / 2;
        var focusHalf = metrics.CardWidth * metrics.FocusScale / 2;
        var before = Focus == 0 ? focusHalf : metrics.CardWidth / 2 - OffsetOf(0);
        var after = Focus == Count - 1 ? focusHalf : metrics.CardWidth / 2 + OffsetOf(Count - 1);
        // The anchor with the row's start at the left margin, and with its end at the right margin.
        var startPinned = margin + before;
        var endPinned = viewWidth - margin - after;
        // A row that fits on the screen as a whole simply starts at the left.
        return endPinned >= startPinned ? startPinned : Math.Clamp(viewWidth / 2, endPinned, startPinned);
    }

    /// <summary>Cards further away than this from the focus are off screen and need no artwork yet.</summary>
    public bool IsNear(int index, float visibleWidth) => MathF.Abs(OffsetOf(index)) < visibleWidth + metrics.CardWidth;
}
