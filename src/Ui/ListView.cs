using App.Ui.Logic;
using Godot;

namespace App.Ui;

/// <param name="Value">Stands at the right end of the row, such as a setting's current value.</param>
/// <param name="Progress">0 to 1 draws a bar along the row's lower edge.</param>
/// <param name="Faint">For rows that are there but matter less, such as friends who are offline.</param>
/// <param name="Picture">The name of a small square picture at the row's start, as <see cref="Artwork"/> knows it. Painted from the name until a real one is there.</param>
/// <param name="Dot">A dot of this color on the picture's corner, such as a friend's state.</param>
public sealed record ListRow(string Title, string? Detail = null, string? Value = null, double? Progress = null, bool Faint = false, bool Paused = false,
    string? Picture = null, Color? Dot = null);

/// <summary>
/// A list from top to bottom: friends, downloads, achievements, settings, a page's actions. Only the rows on
/// screen have nodes, and a row's text is only set when it changes. The highlight follows the focus on a spring.
/// </summary>
public partial class ListView : Control
{
    private sealed class Slot
    {
        public readonly Label Title = New(Styles.Row), Detail = New(Styles.RowDetail), Value = New(Styles.RowDetail);
        public readonly ColorRect Track = new() { Color = new(0, 0, 0, 0.5f), MouseFilter = MouseFilterEnum.Ignore };
        public readonly ColorRect Fill = new() { MouseFilter = MouseFilterEnum.Ignore };
        public readonly ColorRect Plate = new() { Color = new(1, 1, 1, 0.08f), MouseFilter = MouseFilterEnum.Ignore };
        public readonly TextureRect Picture = new() { MouseFilter = MouseFilterEnum.Ignore, ExpandMode = TextureRect.ExpandModeEnum.IgnoreSize, StretchMode = TextureRect.StretchModeEnum.Scale };
        public readonly Panel Dot = new() { MouseFilter = MouseFilterEnum.Ignore };
        public readonly StyleBoxFlat DotBox = new() { BorderColor = new(0.05f, 0.06f, 0.09f, 1) };
        public ListRow? Row;
        public int Index = -1, Seen;
        /// <summary>How wide the value is when written out, measured when it is set.</summary>
        public float ValueWidth;
        public int MeasuredAt;

        private static Label New(LabelSettings settings) => new()
        {
            LabelSettings = settings, MouseFilter = MouseFilterEnum.Ignore, ClipText = true,
            TextOverrunBehavior = TextServer.OverrunBehavior.TrimEllipsis, VerticalAlignment = VerticalAlignment.Center,
        };
    }

    private readonly Panel _bar = new() { MouseFilter = MouseFilterEnum.Ignore };
    private readonly List<Slot> _slots = [];
    private IReadOnlyList<ListRow> _rows = [];
    private Spring _scroll, _barY, _barAlpha;
    private bool _placed;
    private int _frame;

    public ListModel Model { get; } = new();
    /// <summary>Row height in layout units at text scale 1.</summary>
    public float RowHeight { get; set; } = 66;
    /// <summary>False while another part of the screen has the input. The highlight then steps back.</summary>
    public bool Active { get; set; } = true;
    /// <summary>Where rows get their pictures from. Without it, rows show none.</summary>
    public Artwork? Art { get; set; }
    /// <summary>The size at which row pictures are made, in pixels: enough for a tall row on a 4K screen.</summary>
    public const int PictureSize = 128;
    public int Count => _rows.Count;
    /// <summary>The rows that are on screen now, the first and the one after the last.</summary>
    public (int First, int End) Shown { get; private set; }
    public int Focus => Model.Focus;

    public ListView()
    {
        MouseFilter = MouseFilterEnum.Ignore;
        ClipContents = true;
        var box = new StyleBoxFlat { BgColor = new(1, 1, 1, 0.13f), BorderColor = new(1, 1, 1, 0.30f) };
        box.SetCornerRadiusAll(12);
        box.SetBorderWidthAll(1);
        _bar.AddThemeStyleboxOverride("panel", box);
        AddChild(_bar);
        // Enough rows for a full screen are made at the start, so that opening a list creates nothing.
        Slots(14);
    }

    private void Slots(int count)
    {
        while (_slots.Count < count)
        {
            var slot = new Slot();
            slot.Dot.AddThemeStyleboxOverride("panel", slot.DotBox);
            foreach (var node in new Control[] { slot.Title, slot.Detail, slot.Value, slot.Track, slot.Fill, slot.Plate, slot.Picture, slot.Dot })
            {
                node.Visible = false;
                AddChild(node);
            }
            slot.Value.HorizontalAlignment = HorizontalAlignment.Right;
            _slots.Add(slot);
        }
    }

    public void SetRows(IReadOnlyList<ListRow> rows)
    {
        _rows = rows;
        Model.Resize(rows.Count);
    }

    /// <summary>Back to the first row, with nothing in motion. For a list that shows something else now.</summary>
    public void Reset()
    {
        Model.Reset();
        _placed = false;
    }

    public bool Move(int delta) => Model.Move(delta);

    public void Step(float dt, Rect2 area, bool reducedMotion)
    {
        var scale = Styles.TextScale;
        var rowHeight = RowHeight * scale;
        var visible = Math.Max(1, Mathf.FloorToInt(area.Size.Y / rowHeight));
        Position = area.Position;
        // Only whole rows: the list ends where its last full row ends.
        Size = new(area.Size.X, visible * rowHeight);
        var top = Model.Follow(visible);
        if (!_placed || reducedMotion)
        {
            _placed = true;
            _scroll.SnapTo(top);
            _barY.SnapTo(Model.Focus);
        }
        var scroll = _scroll.Step(top, dt, SpringTuning.Snappy);
        var barAt = _barY.Step(Model.Focus, dt, SpringTuning.Snappy);
        var barAlpha = Mathf.Clamp(_barAlpha.Step(_rows.Count == 0 ? 0 : Active ? 1 : 0.4f, dt, new(5f, 1f)), 0, 1);
        // The highlight stretches a little in the direction it travels and is itself again when it arrives.
        var stretch = reducedMotion ? 0 : Mathf.Clamp(Mathf.Abs(_barY.Velocity) * 0.012f, 0, 0.22f) * rowHeight;
        _bar.Position = new(0, (barAt - scroll) * rowHeight + 3 - stretch / 2);
        _bar.Size = new(area.Size.X, rowHeight - 6 + stretch);
        _bar.Modulate = new(1, 1, 1, barAlpha);

        Slots(visible + 3);

        const float pad = 24;
        var first = Mathf.FloorToInt(scroll) - 1;
        _frame++;
        Shown = (Math.Max(0, first), Math.Min(_rows.Count, first + visible + 3));
        for (var index = Math.Max(0, first); index < _rows.Count && index <= first + visible + 2; index++)
        {
            // A row keeps its slot while it is on screen, so scrolling rewrites no text.
            var slot = _slots[index % _slots.Count];
            slot.Seen = _frame;
            var row = _rows[index];
            if (slot.Index != index || slot.Row != row)
            {
                (slot.Index, slot.Row) = (index, row);
                slot.Title.Text = row.Title;
                slot.Detail.Text = row.Detail ?? "";
                slot.Value.Text = row.Value ?? "";
                slot.MeasuredAt = 0;
                slot.Fill.Color = row.Paused ? new(0.75f, 0.75f, 0.78f, 0.9f) : new(1, 1, 1, 0.95f);
            }
            var y = (index - scroll) * rowHeight;
            // A value takes the room it needs and no more, so that the title beside it is cut as late as possible.
            var fontSize = Styles.RowDetail.FontSize;
            if (slot.MeasuredAt != fontSize)
            {
                slot.MeasuredAt = fontSize;
                slot.ValueWidth = string.IsNullOrEmpty(row.Value) || Styles.RowDetail.Font is not { } font ? 0
                    : font.GetStringSize(row.Value, HorizontalAlignment.Left, -1, fontSize).X + 10;
            }
            var valueWidth = string.IsNullOrEmpty(row.Value) ? 0 : Mathf.Min(area.Size.X * 0.6f, slot.ValueWidth > 0 ? slot.ValueWidth : 520);
            // A picture is a square that leaves the row some air above and below, and the text begins after it.
            var picture = row.Picture is not null && Art is not null ? rowHeight - 22 * scale : 0;
            var lead = picture > 0 ? picture + 20 : 0;
            var textWidth = area.Size.X - pad * 2 - lead - valueWidth - (valueWidth > 0 ? 16 : 0);
            var twoLines = !string.IsNullOrEmpty(row.Detail);
            var barRoom = row.Progress is null ? 0 : 10;
            // The row under the highlight is drawn a little toward the middle, and the rows it passes give way and come back.
            var pull = Active && !reducedMotion ? Organic.Pull(index - barAt) * 7 : 0;
            slot.Title.Position = new(pad + lead + pull, y + (twoLines ? (6 - barRoom * 0.5f) * scale : 0));
            slot.Title.Size = new(textWidth, twoLines ? rowHeight * 0.5f : rowHeight - barRoom);
            slot.Detail.Position = new(pad + lead + pull, y + rowHeight * 0.5f - barRoom * 0.9f * scale);
            slot.Detail.Size = new(textWidth, rowHeight * 0.40f);
            slot.Value.Position = new(area.Size.X - pad - valueWidth, y);
            slot.Value.Size = new(valueWidth, rowHeight - barRoom);
            var focused = index == Model.Focus;
            var alpha = row.Faint ? 0.5f : focused ? 1 : 0.74f;
            slot.Title.Modulate = slot.Detail.Modulate = slot.Value.Modulate = new(1, 1, 1, alpha);
            slot.Title.Visible = true;
            slot.Detail.Visible = twoLines;
            slot.Value.Visible = valueWidth > 0;
            slot.Track.Visible = slot.Fill.Visible = row.Progress is not null;
            slot.Plate.Visible = slot.Picture.Visible = picture > 0;
            slot.Dot.Visible = picture > 0 && row.Dot is not null;
            if (picture > 0)
            {
                var texture = Art!.Get(row.Picture!);
                if (texture is null) Art.Want(row.Picture!, row.Picture!, PictureSize, PictureSize, mipmaps: true);
                if (slot.Picture.Texture != texture) slot.Picture.Texture = texture;
                slot.Plate.Position = slot.Picture.Position = new(pad + pull, y + (rowHeight - picture) / 2);
                slot.Plate.Size = slot.Picture.Size = new(picture, picture);
                slot.Picture.Modulate = new(1, 1, 1, row.Faint ? 0.45f : focused ? 1 : 0.86f);
                if (row.Dot is { } dot)
                {
                    var size = Mathf.Round(picture * 0.3f);
                    if (slot.DotBox.BgColor != dot) slot.DotBox.BgColor = dot;
                    if (slot.DotBox.CornerRadiusTopLeft != (int)size) { slot.DotBox.SetCornerRadiusAll((int)size); slot.DotBox.SetBorderWidthAll(Math.Max(2, (int)(size * 0.18f))); }
                    slot.Dot.Position = slot.Picture.Position + new Vector2(picture - size * 0.72f, picture - size * 0.72f);
                    slot.Dot.Size = new(size, size);
                }
            }
            if (row.Progress is { } progress)
            {
                var width = area.Size.X - pad * 2;
                slot.Track.Position = slot.Fill.Position = new(pad, y + rowHeight - 14);
                slot.Track.Size = new(width, 5);
                slot.Fill.Size = new(width * (float)Math.Clamp(progress, 0.02, 1), 5);
            }
        }
        foreach (var slot in _slots)
        {
            if (slot.Seen == _frame) continue;
            slot.Title.Visible = slot.Detail.Visible = slot.Value.Visible = slot.Track.Visible = slot.Fill.Visible = false;
            slot.Plate.Visible = slot.Picture.Visible = slot.Dot.Visible = false;
            slot.Index = -1;
        }
    }
}
