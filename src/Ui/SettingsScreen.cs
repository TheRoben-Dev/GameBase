using App.Protocol;
using App.Ui.Logic;
using Godot;

namespace App.Ui;

/// <summary>
/// Settings: groups on the left, the chosen group's rows on the right, and under them what the focused row does.
/// The UI's own settings act at once. The Host's are written to its file and hold from the next start, which
/// each row says.
/// </summary>
public partial class SettingsScreen : Screen
{
    private readonly ListView _groups = new() { RowHeight = 62 }, _items = new() { RowHeight = 62 };
    private readonly Label _about = Text(Styles.Meta, wrap: true), _capture = Text(Styles.Heading);
    private readonly NavRepeat _nav = new();
    private readonly Func<string, string, Action<string?>, bool, int, bool> _write;
    private readonly Action _setup;
    private IReadOnlyList<SettingsGroup> _shown = [];
    private Dictionary<string, (string Value, IReadOnlyList<string> Allowed)>? _host;
    private IReadOnlyList<DiagnosticsEntryDto>? _preview;
    private List<ProgramDto>? _programs;
    private IReadOnlyList<InterrupterDto>? _interrupters;
    private string? _capturing;
    private bool _inItems;
    private int _seen = -1, _seenMedia = -1;

    /// <param name="write">Opens the keyboard: title, starting text, what to do with the answer, whether it is a secret, and its greatest length.</param>
    /// <param name="setup">Shows the first-time setup again.</param>
    public SettingsScreen(Context context, Func<string, string, Action<string?>, bool, int, bool> write, Action setup) : base(context)
    {
        (_write, _setup) = (write, setup);
        AddChild(_groups);
        AddChild(_items);
        AddChild(_about);
        AddChild(_capture);
        _capture.Visible = false;
    }

    /// <summary>True while the next controller button pressed is taken as the new button for an action.</summary>
    public bool Capturing => _capturing is not null;
    public bool InItems => _inItems;
    /// <summary>How many parts of a diagnostics file are listed, or 0 while the settings themselves show.</summary>
    public int Previewing => _preview?.Count ?? 0;
    /// <summary>How many Start menu programs are listed, or 0 while the settings themselves show.</summary>
    public int Programs => _programs?.Count ?? 0;
    public IReadOnlyList<InterrupterDto>? Interrupters => _interrupters;
    public InterrupterDto? FocusedInterrupter => _interrupters is { } list && _items.Focus < list.Count ? list[_items.Focus] : null;
    public ProgramDto? FocusedProgram => _programs is { } list && _items.Focus < list.Count ? list[_items.Focus] : null;
    public IReadOnlyList<SettingsGroup> Shown => _shown;
    public int GroupFocus => _groups.Focus;
    public SettingItem? Focused => !_inItems || _preview is not null || _programs is not null || _interrupters is not null || Group is not { } group || _items.Focus >= group.Items.Count ? null : group.Items[_items.Focus];
    private SettingsGroup? Group => _groups.Focus < _shown.Count ? _shown[_groups.Focus] : null;

    protected override void Opened()
    {
        (_preview, _capturing, _programs, _interrupters) = (null, null, null, null);
        // Pictures or music may have been put into their folders since the last look.
        Context.RescanMedia();
        if (Context.HostSettings) Context.Link.Send(new GetSettings(), reply => { if (reply is SettingsData data) Take(data); });
        Fill();
    }

    private void Take(SettingsData data)
    {
        _host = data.Settings.ToDictionary(s => s.Name, s => (s.Value, s.Allowed));
        Fill();
    }

    private void Fill()
    {
        _seen = Context.LibraryVersion;
        _seenMedia = Context.MediaVersion;
        var media = Context.Media();
        var updates = Context.Updates();
        var welcome = Context.Link.Welcome;
        _shown = SettingsModel.Build(new(Context.Settings(), _host, [.. Context.Stores.Select(s => new StoreState(s.Id, s.ClientInstalled, s.SignedIn, s.Problem, Context.GamesOf(s.Id), s.Features))],
            updates?.Choice, welcome?.Version ?? "", updates?.Available, updates?.Ready ?? false, CanExport: true, Context.Product, Context.Programs, Context.Interrupters,
            media.Pictures.Count, media.Music.Count, Context.DataFolder, Context.Hiding));
        _groups.SetRows([.. _shown.Select(g => new ListRow(g.Title))]);
        // The parts of a diagnostics file have two lines each, and need the room.
        _items.RowHeight = _preview is null ? 62 : 84;
        if (_preview is { } preview)
            _items.SetRows([.. preview.Select(e => new ListRow(e.Name, e.Contains, Texts.FileSize(e.Bytes)))]);
        else if (_programs is { } programs)
            _items.SetRows([.. programs.Select(p => new ListRow(p.Name, null, p.Added ? "In the library" : null))]);
        else if (_interrupters is { } interrupters)
            _items.SetRows([.. interrupters.Select(i => new ListRow(i.Name, null, i.Running ? "Running now" : "Part of Windows"))]);
        else
            _items.SetRows([.. (Group?.Items ?? []).Select(i => new ListRow(i.Title, null, i.Value, Faint: i.Kind == SettingKind.Info && i.Value.Length == 0))]);
    }

    /// <summary>A controller button went down while one was being chosen.</summary>
    public void Captured(int button)
    {
        if (_capturing is not { } action) return;
        if (!ButtonMap.CanUse(button))
        {
            Context.Bump();
            Context.Toast("That button steers or belongs to the system. Choose another one.");
            return;
        }
        _capturing = null;
        var ui = Context.Settings();
        Context.ChangeSettings(ui with { Buttons = ButtonMap.Format(ButtonMap.Assign(ButtonMap.Parse(ui.Buttons), action, button)) });
        Context.Play(UiSound.MenuClose);
        Fill();
    }

    public override bool Act(in Pressed pressed, float dt)
    {
        if (_capturing is not null)
        {
            // Only the keyboard's Escape gets out without choosing. Every controller button is an answer.
            if (pressed.Cancel && !Context.Pad()) { _capturing = null; Context.Play(UiSound.Back); }
            return true;
        }
        var list = _inItems ? _items : _groups;
        var before = _groups.Focus;
        var steps = _nav.Update(pressed.Vertical, dt);
        for (var i = 0; i < steps; i++)
        {
            if (list.Move(Math.Sign(pressed.Vertical))) Context.Tick();
            else { Context.Bump(); break; }
        }
        if (_groups.Focus != before)
        {
            _items.Reset();
            Fill();
        }
        if (_programs is { } programs)
        {
            if (pressed.Cancel)
            {
                _programs = null;
                _items.Reset();
                Context.Play(UiSound.Back);
                Fill();
                return true;
            }
            if (pressed.Accept && FocusedProgram is { } program)
            {
                if (program.Added) { Context.Bump(); Context.Toast($"{program.Name} is in the library already."); return false; }
                Context.Play(UiSound.Move);
                Context.Link.Send(new AddProgram(program.Id), reply =>
                {
                    if (reply is not GameAdded) return;
                    Context.Toast($"{program.Name} is in the library now.");
                    if (_programs is not { } shown || shown.IndexOf(program) is not (>= 0 and var at)) return;
                    shown[at] = program with { Added = true };
                    Fill();
                }, _ => Context.Toast($"{program.Name} could not be added."));
            }
            return false;
        }
        if (_interrupters is not null)
        {
            if (pressed.Cancel)
            {
                _interrupters = null;
                _items.Reset();
                Context.Play(UiSound.Back);
                Fill();
                return true;
            }
            if (pressed.Accept && FocusedInterrupter is { } program)
            {
                if (!program.CanOpen) { Context.Bump(); return false; }
                Context.Play(UiSound.Move);
                Context.Link.Send(new OpenInterrupterSettings(program.Id),
                    _ => Context.Toast("Windows' settings are opening. The controller works as a mouse there; come back with the menu button.", 7),
                    _ => Context.Toast("Windows did not open its settings."));
            }
            return false;
        }
        if (_preview is not null)
        {
            if (!pressed.Cancel && !pressed.Accept) return false;
            _preview = null;
            _items.Reset();
            Context.Play(UiSound.Back);
            Fill();
            return true;
        }
        if (!_inItems)
        {
            if ((pressed.Accept || pressed.Horizontal > 0) && _items.Count > 0)
            {
                _inItems = true;
                Context.Tick();
            }
            return false;
        }
        if (pressed.Cancel || pressed.Horizontal < 0)
        {
            _inItems = false;
            Context.Play(UiSound.Back);
            return true;
        }
        if (pressed.Accept && Focused is { } item) Press(item);
        return false;
    }

    private void Press(SettingItem item)
    {
        if (SettingsModel.Apply(Context.Settings(), item) is { } ui)
        {
            Context.ChangeSettings(ui);
            Context.Play(UiSound.Move);
            Fill();
            return;
        }
        if (SettingsModel.HostChange(item) is var (name, value))
        {
            Context.Play(UiSound.Move);
            Context.Link.Send(new SetSetting(name, value), reply => { if (reply is SettingsData data) Take(data); }, _ => Context.Toast("The setting could not be saved."));
            return;
        }
        switch (item.Id)
        {
            case "updates.auto":
                Context.Play(UiSound.Move);
                Context.ChooseUpdates(item.Next == "on");
                break;
            case "steam.key":
                Context.Play(UiSound.MenuOpen);
                _write("Your Steam Web API key", "", key =>
                {
                    if (string.IsNullOrWhiteSpace(key)) return;
                    Context.Toast("Asking Steam about the key");
                    Context.Link.Send(new SignInStore("steam", key.Trim()), reply =>
                    {
                        if (reply is SignedIn signedIn) Context.Toast(signedIn.Account.Length > 0 ? $"Connected to Steam as {signedIn.Account}. The library is being fetched." : "Connected to Steam. The library is being fetched.");
                    }, reason => Context.Toast(Texts.SignInFailure(reason.Split(':')[0])));
                }, true, 32);
                break;
            case "hidden.pin":
                Context.ChangeHiddenPin();
                break;
            case "steam.signOut":
                Context.Play(UiSound.Move);
                Context.Link.Send(new SignOutStore("steam"), _ => Context.Toast("The key was removed from this PC."), _ => Context.Toast("The key could not be removed."));
                break;
            case "programs.add":
                Context.Play(UiSound.MenuOpen);
                Context.Link.Send(new GetPrograms(), reply =>
                {
                    if (reply is not ProgramsData data) return;
                    _programs = [.. data.Programs.OrderBy(p => LibraryView.Fold(p.Name), StringComparer.Ordinal).ThenBy(p => p.Id, StringComparer.Ordinal)];
                    _items.Reset();
                    Fill();
                    if (_programs.Count == 0) Context.Toast("No programs were found in the Start menu.");
                }, _ => Context.Toast("The programs could not be listed."));
                break;
            case "focus.interrupters":
                Context.Play(UiSound.MenuOpen);
                Context.Link.Send(new GetInterrupters(), reply =>
                {
                    if (reply is not InterruptersData data) return;
                    _interrupters = data.Programs;
                    _items.Reset();
                    Fill();
                }, _ => Context.Toast("The programs could not be listed."));
                break;
            case "diag.preview":
                Context.Play(UiSound.MenuOpen);
                Context.Link.Send(new ExportDiagnostics(Preview: true), reply =>
                {
                    if (reply is not DiagnosticsData data) return;
                    _preview = data.Entries;
                    _items.Reset();
                    Fill();
                }, _ => Context.Toast("The list could not be made."));
                break;
            case "diag.write":
                Context.Play(UiSound.Move);
                Context.Link.Send(new ExportDiagnostics(Preview: false), reply => { if (reply is DiagnosticsData { Path: { } path }) Context.Toast($"Written to {path}", 9); },
                    _ => Context.Toast("The file could not be written."));
                break;
            case "setup.again":
                Context.Play(UiSound.MenuOpen);
                _setup();
                break;
            case var id when id.StartsWith("button.", StringComparison.Ordinal):
                _capturing = id["button.".Length..];
                Context.Play(UiSound.MenuOpen);
                break;
            default:
                Context.Bump();
                break;
        }
    }

    public override (string Button, string Does)[] Hints(Controls.Names names)
    {
        if (_capturing is not null) return names.Pad ? [] : [(names.B, "Leave it as it is")];
        if (_preview is not null) return [(names.B, "Back")];
        if (_programs is not null) return FocusedProgram is { Added: false } ? [(names.A, "Add to the library"), (names.B, "Back")] : [(names.B, "Back")];
        if (_interrupters is not null) return FocusedInterrupter is { CanOpen: true } ? [(names.A, "Open its place in Windows' settings"), (names.B, "Back")] : [(names.B, "Back")];
        if (!_inItems) return [(names.A, "Open"), (names.B, "Home")];
        return Focused is { Kind: SettingKind.Info } ? [(names.B, "Back")] : [(names.A, Focused is { Kind: SettingKind.Choice } ? "Change" : "Choose"), (names.B, "Back")];
    }

    public override void Step(float dt, Vector2 view, bool reducedMotion)
    {
        // Stores sign in and out, and updates arrive, while this screen is open.
        if (_seen != Context.LibraryVersion || _seenMedia != Context.MediaVersion) Fill();
        const float left = 84, top = 150;
        var groupsWidth = 430f;
        var itemsLeft = left + groupsWidth + 40;
        var itemsWidth = Mathf.Min(view.X - itemsLeft - left, 1160);
        var aboutHeight = 150 * Styles.TextScale;
        var listHeight = Mathf.Max(124, view.Y - top - 130 - aboutHeight);
        _groups.Active = !_inItems;
        _items.Active = _inItems && _capturing is null;
        _groups.Step(dt, new(left - 22, top, groupsWidth, view.Y - top - 130), reducedMotion);
        _items.Step(dt, new(itemsLeft, top, itemsWidth, listHeight), reducedMotion);
        _about.Text = _preview is not null ? "This is everything a diagnostics file would contain. Names of users and all keys are removed before it is written."
            : _programs is not null ? "The programs in this PC's Start menu. The one you choose becomes a game in the library. It can be taken off again on its own page."
            : _interrupters is not null ? FocusedInterrupter is { } i ? $"{i.Does}\n{i.TurnOff}" : "Nothing known to interrupt games is running on this PC."
            : _inItems ? Focused?.About ?? "" : "";
        _about.Position = new(itemsLeft + 24, top + _items.Size.Y + 22);
        _about.Size = new(itemsWidth - 48, 0);
        _capture.Visible = _capturing is not null;
        if (_capturing is { } action)
        {
            var title = ButtonMap.Actions.First(a => a.Action == action).Title;
            _capture.Text = $"Press the controller button for: {title}";
            _capture.Position = new(itemsLeft + 24, top + _items.Size.Y + 22);
            _about.Text = "";
        }
    }
}
