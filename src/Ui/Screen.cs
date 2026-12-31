using App.Protocol;
using App.Ui.Logic;
using Godot;

namespace App.Ui;

/// <summary>What every screen needs from the rest of the program, in one place.</summary>
public sealed class Context
{
    public required HostLink Link { get; init; }
    public required Artwork Art { get; init; }
    public required Action<UiSound> Play { get; init; }
    /// <summary>The focus moved: a quiet sound and a light tap in the hand.</summary>
    public required Action Tick { get; init; }
    /// <summary>The focus could not move: the edge sound and a firmer tap.</summary>
    public required Action Bump { get; init; }
    /// <summary>A short message at the top of the screen, and for how many seconds.</summary>
    public required Action<string, double> ToastFor { get; init; }
    public void Toast(string text, double seconds = 4) => ToastFor(text, seconds);
    /// <summary>Starts a game with the launch transition.</summary>
    public required Action<HomeGame> Launch { get; init; }

    /// <summary>The UI's own settings. Changing them takes effect at once and writes them to their file.</summary>
    public required Func<UiSettings> Settings { get; init; }
    public required Action<UiSettings> ChangeSettings { get; init; }
    /// <summary>What is known about updates, or null where this copy cannot update itself.</summary>
    public required Func<UpdatesChanged?> Updates { get; init; }
    public required Action<bool> ChooseUpdates { get; init; }
    /// <summary>The answer to the setup's question about the full session. It is saved and holds from the next start.</summary>
    public required Action<bool> ChooseSession { get; init; }
    public string Product { get; set; } = "";
    /// <summary>The user's own pictures and music, as last found in their folders.</summary>
    public Func<MediaFiles> Media { get; init; } = () => MediaFiles.None;
    /// <summary>Looks into those folders again. <see cref="MediaVersion"/> counts up when the answer is there.</summary>
    public Action RescanMedia { get; init; } = () => { };
    public int MediaVersion { get; set; }
    public string DataFolder { get; init; } = "";
    /// <summary>True when a controller spoke last, false for a keyboard.</summary>
    public required Func<bool> Pad { get; init; }
    public bool HostSettings { get; set; }
    /// <summary>The Host keeps collections and a game's own settings.</summary>
    public bool Choices { get; set; }
    public IReadOnlyList<string> Collections { get; set; } = [];

    public IReadOnlyList<HomeGame> Games { get; set; } = [];
    public IReadOnlyList<StoreDto> Stores { get; set; } = [];
    public float PixelsPerUnit { get; set; } = 1;
    /// <summary>Counts up whenever the library changed, so a screen knows when to look again.</summary>
    public int LibraryVersion { get; set; }

    /// <summary>The Host puts the same game from several stores together and takes corrections.</summary>
    public bool Matching { get; set; }
    /// <summary>The Host sets the display per game, where the user asks for it.</summary>
    public bool GameDisplay { get; set; }
    /// <summary>The Host can list the Start menu's programs, to add one as a game.</summary>
    public bool Programs { get; set; }
    public bool Interrupters { get; set; }
    /// <summary>The Host keeps hidden games behind a PIN.</summary>
    public bool Hiding { get; set; }
    /// <summary>Asks for the PIN so far and then for a new one.</summary>
    public Action ChangeHiddenPin { get; set; } = () => { };

    /// <summary>The entry with this id, or the one that holds the copy with this id.</summary>
    public HomeGame? Game(string id) => Games.FirstOrDefault(g => g.Id == id) ?? Games.FirstOrDefault(g => g.Copies.Length > 0 && g.Is(id));
    /// <summary>How many games the library has from this store, copies of games in several stores included.</summary>
    public int GamesOf(string store) => Games.Count(g => g.Store == store || (g.Copies.Length > 0 && g.Stores.Contains(store)));
    public IReadOnlyCollection<string> FeaturesOf(string store) => Stores.FirstOrDefault(s => s.Id == store)?.Features ?? [];
}

/// <summary>
/// One screen of a section. It fades and slides in on springs, so switching back before it has arrived simply
/// turns it around. A screen that is not shown costs nothing: it is not stepped and not drawn.
/// </summary>
public abstract partial class Screen : Control
{
    private static readonly SpringTuning ShowTuning = new(4.2f, 1f);
    private Spring _alpha;
    private float _target, _side;

    protected Screen(Context context)
    {
        Context = context;
        MouseFilter = MouseFilterEnum.Ignore;
        SetAnchorsPreset(LayoutPreset.FullRect);
        Modulate = Colors.Transparent;
        Visible = false;
    }

    protected Context Context { get; }
    public bool Showing => _target > 0.5f;
    /// <summary>0 hidden, 1 fully there.</summary>
    public float Alpha => Mathf.Clamp(_alpha.Value, 0, 1);

    /// <param name="side">-1 to come from or leave to the left, 1 for the right, 0 to fade in place.</param>
    public void Show(bool on, int side = 0)
    {
        if (on && !Showing) Opened();
        (_target, _side) = (on ? 1 : 0, side);
    }

    public void StepShown(float dt, bool reducedMotion)
    {
        var alpha = Mathf.Clamp(_alpha.Step(_target, dt, ShowTuning), 0, 1);
        Modulate = new(1, 1, 1, alpha);
        Visible = alpha > 0.004f;
        Position = new(reducedMotion ? 0 : (1 - alpha) * 70 * _side, 0);
    }

    /// <summary>Called when the screen is about to be shown, to bring its content up to date.</summary>
    protected virtual void Opened() { }

    /// <returns>True when a press of the back button was used up. Otherwise it leads back to the home section.</returns>
    public abstract bool Act(in Pressed pressed, float dt);
    public abstract void Step(float dt, Vector2 view, bool reducedMotion);
    public virtual (string Button, string Does)[] Hints(Controls.Names names) => [];
    public virtual int? Priority(string key) => null;

    protected static Label Text(LabelSettings settings, bool wrap = false) => new()
    {
        LabelSettings = settings, MouseFilter = MouseFilterEnum.Ignore,
        AutowrapMode = wrap ? TextServer.AutowrapMode.WordSmart : TextServer.AutowrapMode.Off,
    };
}
