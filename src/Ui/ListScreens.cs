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

/// <summary>Friends from the stores that have them: who is around, and what they are playing. Chat is the store's business.</summary>
public partial class FriendsScreen(Context context) : ListScreen(context, "Friends")
{
    private IReadOnlyList<FriendDto> _friends = [];
    private double _age = double.MaxValue;
    private bool _asking, _answered;

    public bool Answered => _answered;

    protected override void Opened()
    {
        // Friends come and go. Looking again each time the section opens is often enough, and never more than once in half a minute.
        if (_age > 30) Ask();
    }

    private void Ask()
    {
        if (_asking) return;
        (_asking, _age) = (true, 0);
        if (!_answered) Summary = "Asking the store";
        Context.Link.Send(new GetFriends(), reply =>
        {
            (_asking, _answered) = (false, true);
            if (reply is not FriendsData data) { Summary = "The friends list could not be fetched."; return; }
            var now = DateTimeOffset.Now;
            _friends = [.. data.Friends.OrderBy(f => Texts.FriendRank(f.Status, f.GameTitle)).ThenBy(f => f.Name, StringComparer.OrdinalIgnoreCase)];
            List.SetRows([.. _friends.Select(f => new ListRow(f.Name, Texts.Friend(f.Status, f.GameTitle, f.LastSeen, now), Faint: f.Status == "offline"))]);
            var store = Context.Stores.FirstOrDefault(s => s.Features.Contains("friends"))?.Id ?? "steam";
            var playing = _friends.Count(f => Texts.FriendRank(f.Status, f.GameTitle) == 0);
            var around = _friends.Count(f => f.Status != "offline");
            var problem = Texts.Problem(data.Problem, store, "friends");
            Summary = problem is not null ? _friends.Count > 0 ? problem + " This is what was known before." : problem
                : _friends.Count == 0 ? "No friends on this account yet."
                : around == 0 ? "Nobody is around right now." : $"{around} around, {playing} of them in a game.";
        }, _ => { (_asking, _answered) = (false, true); Summary = "The friends list could not be fetched."; });
    }

    // Chat belongs to the store's own program, and so far only Steam has one to hand over to.
    private static bool CanChat(FriendDto friend) => friend.Store == "steam";

    public override bool Act(in Pressed pressed, float dt)
    {
        Navigate(pressed, dt);
        if (pressed.Accept && List.Focus < _friends.Count && CanChat(_friends[List.Focus]))
        {
            var friend = _friends[List.Focus];
            Context.Play(UiSound.Move);
            Context.Link.Send(new OpenInStore(friend.Store, "chat", FriendId: friend.Id), failed: _ => Context.Toast("The chat could not be opened."));
        }
        else if (pressed.X)
        {
            Context.Play(UiSound.Move);
            Ask();
        }
        return false;
    }

    public override (string Button, string Does)[] Hints(Controls.Names names) =>
        List.Focus < _friends.Count && CanChat(_friends[List.Focus]) ? [(names.A, $"Chat in {Texts.StoreName(_friends[List.Focus].Store)}"), (names.X, "Look again"), (names.B, "Home")] : [(names.X, "Look again"), (names.B, "Home")];

    public override void Step(float dt, Vector2 view, bool reducedMotion)
    {
        _age += dt;
        // While the section stays open, the list is brought up to date once a minute.
        if (_age > 60 && Showing) Ask();
        base.Step(dt, view, reducedMotion);
    }
}
