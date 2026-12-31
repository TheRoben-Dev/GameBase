using App.Protocol;
using App.Ui.Logic;
using Godot;

namespace App.Ui;

/// <summary>A screen that is a heading, a line under it, and a list.</summary>
public abstract partial class ListScreen : Screen
{
    private readonly Label _heading = Text(Styles.Heading), _summary = Text(Styles.Meta, wrap: true);
    private readonly NavRepeat _nav = new();
    protected ListView List { get; } = new() { RowHeight = 84 };

    protected ListScreen(Context context, string heading) : base(context)
    {
        _heading.Text = heading;
        AddChild(_heading);
        AddChild(_summary);
        AddChild(List);
    }

    protected string Summary { set => _summary.Text = value; }
    public int Rows => List.Count;
    public int FocusRow => List.Focus;

    protected void Navigate(in Pressed pressed, float dt)
    {
        var steps = _nav.Update(pressed.Vertical, dt);
        for (var i = 0; i < steps; i++)
        {
            if (List.Move(Math.Sign(pressed.Vertical))) Context.Tick();
            else { Context.Bump(); break; }
        }
    }

    public override void Step(float dt, Vector2 view, bool reducedMotion)
    {
        const float left = 84;
        var width = Mathf.Min(view.X - 2 * left, 1180);
        _heading.Position = new(left, 132);
        _summary.Position = new(left + 2, 132 + 52 * Styles.TextScale);
        _summary.Size = new(width, 0);
        var top = 132 + (112 + (_summary.GetLineCount() - 1) * 34) * Styles.TextScale;
        List.Step(dt, new(left - 22, top, width, Mathf.Max(84, view.Y - top - 140)), reducedMotion);
    }
}

/// <summary>What the stores are downloading, updating or removing right now. The stores do the work; this only shows it.</summary>
public partial class DownloadsScreen(Context context, Action<string> open) : ListScreen(context, "Downloads")
{
    private IReadOnlyList<HomeGame> _shown = [];
    private int _seen = -1;

    public static IReadOnlyList<HomeGame> Pick(IEnumerable<HomeGame> games) =>
    [
        .. games.Where(g => g.State is "working" or "paused" or "updateWaiting" or "needsRepair" or "uninstalling")
            .OrderBy(g => g.State switch { "working" => 0, "paused" => 1, "uninstalling" => 2, _ => 3 }).ThenBy(g => g.Title, StringComparer.OrdinalIgnoreCase),
    ];

    protected override void Opened() => _seen = -1;

    public override bool Act(in Pressed pressed, float dt)
    {
        Navigate(pressed, dt);
        if (pressed.Accept && List.Focus < _shown.Count)
        {
            Context.Play(UiSound.MenuOpen);
            open(_shown[List.Focus].Id);
        }
        else if (pressed.X && Context.Stores.Any(s => s.Id == "steam"))
        {
            Context.Play(UiSound.Move);
            Context.Link.Send(new OpenInStore("steam", "downloads"), failed: _ => Context.Toast("Steam's downloads could not be opened."));
        }
        return false;
    }

    public override (string Button, string Does)[] Hints(Controls.Names names)
    {
        var hints = new List<(string, string)>();
        if (_shown.Count > 0) hints.Add((names.A, "Open"));
        if (Context.Stores.Any(s => s.Id == "steam")) hints.Add((names.X, "Downloads in Steam"));
        hints.Add((names.B, "Home"));
        return [.. hints];
    }

    public override void Step(float dt, Vector2 view, bool reducedMotion)
    {
        if (_seen != Context.LibraryVersion)
        {
            _seen = Context.LibraryVersion;
            _shown = Pick(Context.Games);
            List.SetRows([.. _shown.Select(g => new ListRow(g.Title, HomeRow.Status(g), null, g.State is "working" or "paused" ? g.Progress ?? 0 : null, Paused: g.State == "paused"))]);
            var working = _shown.Count(g => g.State == "working");
            Summary = _shown.Count == 0 ? "Nothing is being downloaded, updated or removed. To install a game, open it in the library."
                : working == 0 ? "Nothing is moving right now." : working == 1 ? "One download is running. Progress is approximate." : $"{working} downloads are running. Progress is approximate.";
        }
        base.Step(dt, view, reducedMotion);
    }
}
