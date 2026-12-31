using System.Text.Json.Serialization;

namespace App.Protocol;

// The message catalog. docs/PROTOCOL.md describes the rules; change both together and raise
// ProtocolInfo.Version when an old peer could misread a message.

public static class ProtocolInfo
{
    public const int Version = 1;
    /// <summary>The host accepts only small requests. Its own replies can carry a whole library.</summary>
    public const int MaxRequestBytes = 64 * 1024;
    public const int MaxEventBytes = 8 * 1024 * 1024;
    public const int MaxIdLength = 256;
}

/// <summary>Sent by the UI.</summary>
[JsonPolymorphic(TypeDiscriminatorPropertyName = "type")]
[JsonDerivedType(typeof(Hello), "hello")]
[JsonDerivedType(typeof(GetLibrary), "getLibrary")]
[JsonDerivedType(typeof(EnterSession), "enterSession")]
[JsonDerivedType(typeof(ExitSession), "exitSession")]
[JsonDerivedType(typeof(LaunchGame), "launchGame")]
[JsonDerivedType(typeof(ChooseLaunch), "chooseLaunch")]
[JsonDerivedType(typeof(OpenUi), "openUi")]
[JsonDerivedType(typeof(ReturnToGame), "returnToGame")]
[JsonDerivedType(typeof(CloseGame), "closeGame")]
[JsonDerivedType(typeof(ResolveAttention), "resolveAttention")]
[JsonDerivedType(typeof(ExportDiagnostics), "exportDiagnostics")]
[JsonDerivedType(typeof(StartDemo), "startDemo")]
[JsonDerivedType(typeof(GetUpdates), "getUpdates")]
[JsonDerivedType(typeof(ChooseUpdates), "chooseUpdates")]
[JsonDerivedType(typeof(ReportFrames), "reportFrames")]
[JsonDerivedType(typeof(ReportPad), "reportPad")]
[JsonDerivedType(typeof(RefreshLibrary), "refreshLibrary")]
[JsonDerivedType(typeof(InstallGame), "installGame")]
[JsonDerivedType(typeof(UninstallGame), "uninstallGame")]
[JsonDerivedType(typeof(GetAchievements), "getAchievements")]
[JsonDerivedType(typeof(GetFriends), "getFriends")]
[JsonDerivedType(typeof(OpenInStore), "openInStore")]
[JsonDerivedType(typeof(SignInStore), "signInStore")]
[JsonDerivedType(typeof(SignOutStore), "signOutStore")]
[JsonDerivedType(typeof(GetSettings), "getSettings")]
[JsonDerivedType(typeof(SetSetting), "setSetting")]
[JsonDerivedType(typeof(SetGameCollection), "setGameCollection")]
[JsonDerivedType(typeof(SetGameOption), "setGameOption")]
[JsonDerivedType(typeof(ChooseCopy), "chooseCopy")]
[JsonDerivedType(typeof(SetGameMatch), "setGameMatch")]
[JsonDerivedType(typeof(GetDisplayModes), "getDisplayModes")]
[JsonDerivedType(typeof(SetGameDisplay), "setGameDisplay")]
[JsonDerivedType(typeof(GetPrograms), "getPrograms")]
[JsonDerivedType(typeof(AddProgram), "addProgram")]
[JsonDerivedType(typeof(RemoveGame), "removeGame")]
[JsonDerivedType(typeof(GetSystem), "getSystem")]
[JsonDerivedType(typeof(SetVolume), "setVolume")]
[JsonDerivedType(typeof(SetBrightness), "setBrightness")]
[JsonDerivedType(typeof(SetRadio), "setRadio")]
[JsonDerivedType(typeof(SetPowerPlan), "setPowerPlan")]
[JsonDerivedType(typeof(SetProcessorLimit), "setProcessorLimit")]
[JsonDerivedType(typeof(TypeText), "typeText")]
[JsonDerivedType(typeof(GetInterrupters), "getInterrupters")]
[JsonDerivedType(typeof(OpenInterrupterSettings), "openInterrupterSettings")]
[JsonDerivedType(typeof(PowerOff), "powerOff")]
[JsonDerivedType(typeof(GetHiddenLock), "getHiddenLock")]
[JsonDerivedType(typeof(UnlockHidden), "unlockHidden")]
[JsonDerivedType(typeof(LockHidden), "lockHidden")]
[JsonDerivedType(typeof(SetHiddenPin), "setHiddenPin")]
[JsonDerivedType(typeof(SimControl), "simControl")]
public abstract record Request
{
    /// <summary>Echoed in the reply. Zero means that no reply is wanted.</summary>
    public int Seq { get; init; }
}

/// <summary>Must be the first message on every connection.</summary>
public sealed record Hello(int Protocol, string Client, int ProcessId, long WindowHandle) : Request;
public sealed record GetLibrary : Request;
public sealed record EnterSession : Request;
public sealed record ExitSession : Request;
public sealed record LaunchGame(string GameId) : Request;
/// <param name="Choice">keepWaiting, showWindows or cancel.</param>
public sealed record ChooseLaunch(string Choice) : Request;
public sealed record OpenUi : Request;
public sealed record ReturnToGame : Request;
public sealed record CloseGame(bool Force) : Request;
public sealed record ResolveAttention(string Id, bool Show) : Request;
/// <summary>
/// The answer to the signal "type": what the user wrote on the UI's keyboard for the window that was in front. The
/// Host brings that window back and types the text into it. It may be a password; the Host never logs it.
/// </summary>
/// <param name="Text">One line, at most 256 characters, no control characters. Null when the user gave up: the window still comes back.</param>
public sealed record TypeText(string? Text) : Request;
/// <summary>Asks which programs known to draw over games or pop up during them are on this PC now. Only where welcome lists the feature "interrupters".</summary>
public sealed record GetInterrupters : Request;
/// <summary>Opens the place in Windows' settings where one of them is turned off. Only for an entry that says it can be opened.</summary>
public sealed record OpenInterrupterSettings(string Id) : Request;
/// <summary>Lists what a diagnostics export contains (preview), or writes the zip file into the data folder.</summary>
public sealed record ExportDiagnostics(bool Preview) : Request;
/// <summary>Ends the session and opens the demo: the simulator with its fake library. Only where welcome lists the feature "demo".</summary>
public sealed record StartDemo : Request;
public sealed record GetUpdates : Request;
/// <summary>The user's answer to "look for new versions automatically?". Only where welcome lists the feature "updates".</summary>
public sealed record ChooseUpdates(bool Automatic) : Request;
/// <summary>
/// How smoothly the UI ran since its last report. The Host writes it into its log, so that "smooth" is a number
/// a diagnostics export carries, measured on the PC in question.
/// </summary>
/// <param name="When">startup, idle (a game took the screen) or leaving.</param>
/// <param name="Missed">Screen refreshes that passed without a new picture.</param>
/// <summary>
/// What the UI sees on controllers the Host cannot read itself. Buttons use the bit values of XInput; the sticks
/// run from -1 to 1 with up and right positive. Sent only while something is held or moved, and once more at rest.
/// </summary>
public sealed record ReportPad(int Buttons, double LeftX, double LeftY, double RightX, double RightY) : Request;
public sealed record ReportFrames(string When, int Frames, int Missed, double WorstFrameMs, double WorstWorkMs, double AverageWorkMs, double RefreshHz) : Request;
/// <summary>Asks every store again what is installed and owned. The answer is an ack; the library follows as an event.</summary>
public sealed record RefreshLibrary : Request;
/// <summary>Asks the game's store client to install it. The client does the work and may show a window of its own.</summary>
public sealed record InstallGame(string GameId) : Request;
public sealed record UninstallGame(string GameId) : Request;
public sealed record GetAchievements(string GameId) : Request;
public sealed record GetFriends : Request;
/// <summary>Hands something to the store's own client.</summary>
/// <param name="What">storePage, workshop, hub (need GameId), downloads, friends, or chat (needs FriendId).</param>
public sealed record OpenInStore(string Store, string What, string? GameId = null, string? FriendId = null) : Request;
/// <param name="Secret">What the store needs from the user. For Steam: the user's own Web API key.</param>
/// <param name="Account">The account it is for, where needed. For Steam: a SteamID64, or null for the account signed in on this PC.</param>
public sealed record SignInStore(string Store, string Secret, string? Account = null) : Request;
public sealed record SignOutStore(string Store) : Request;
/// <summary>Asks for the settings a user may change from the UI. Only where welcome lists the feature "settings".</summary>
public sealed record GetSettings : Request;
/// <summary>Changes one of them. Only offered names and values are taken. It is written to config.json and holds from the next start.</summary>
public sealed record SetSetting(string Name, string Value) : Request;
/// <summary>Puts a game into a collection or takes it out. A collection exists for as long as a game is in it. Only where welcome lists the feature "choices".</summary>
/// <param name="Collection">Its name, at most 40 characters.</param>
public sealed record SetGameCollection(string GameId, string Collection, bool Member) : Request;
/// <summary>Changes one of a game's own settings.</summary>
/// <param name="Option">keepShell: keep the Windows shell running while this game runs. hidden: keep the game out of the library until the PIN is entered.</param>
public sealed record SetGameOption(string GameId, string Option, bool On) : Request;
/// <summary>Asks what the main display can do and how it is set now. Only where welcome lists the feature "gameDisplay".</summary>
public sealed record GetDisplayModes : Request;
/// <summary>
/// Says how the main display is to be set while this game runs: resolution (both or neither), refresh rate, HDR.
/// Each part that is null is left as it is; all null leaves the display alone, which is the default. Only sizes
/// and rates the display lists are taken. It is set when the game starts and put back when it ends.
/// </summary>
public sealed record SetGameDisplay(string GameId, int? Width = null, int? Height = null, int? RefreshHz = null, bool? Hdr = null) : Request;
/// <summary>
/// Of a game that several stores have, makes this copy the one that is shown and started. The library follows
/// as an event. Only where welcome lists the feature "copies".
/// </summary>
public sealed record ChooseCopy(string GameId) : Request;
/// <summary>Corrects which entries are the same game. Titles decide until the user says otherwise.</summary>
/// <param name="SameAs">The id of another store's entry that is the same game as this one; null to say nothing.</param>
/// <param name="Separate">True takes this copy out of the game it was put together with.</param>
public sealed record SetGameMatch(string GameId, string? SameAs, bool Separate) : Request;
/// <summary>Asks for the programs in the Start menu, to add one as a game. Only where welcome lists the feature "programs".</summary>
public sealed record GetPrograms : Request;
/// <summary>Adds one of them to the user's own games. Only ids from the list are taken; a path is never sent.</summary>
public sealed record AddProgram(string ProgramId) : Request;
/// <summary>Takes a game off the user's own list. Nothing on the PC is removed.</summary>
public sealed record RemoveGame(string GameId) : Request;
/// <summary>Asks for what the quick menu shows about the PC. Only where welcome lists the feature "system".</summary>
public sealed record GetSystem : Request;
/// <summary>Sets the volume of the device that plays sound by default.</summary>
/// <param name="Level">0 to 1.</param>
public sealed record SetVolume(double Level) : Request;
/// <summary>Sets the screen's brightness, 0 to 1. Only where system carries a brightness. The answer is the system as it is afterwards.</summary>
public sealed record SetBrightness(double Level) : Request;
/// <summary>Switches a radio on or off. Only one that system carries.</summary>
/// <param name="Radio">wifi or bluetooth.</param>
public sealed record SetRadio(string Radio, bool On) : Request;
/// <summary>Makes one of the PC's power plans the active one until the session ends. Only an id that system lists.</summary>
public sealed record SetPowerPlan(string Id) : Request;
/// <summary>Limits how fast the processor may run until the session ends. Only where system carries a processor limit.</summary>
/// <param name="Percent">100 (no limit), 90, 80, 70, 60 or 50. Nothing else is taken.</param>
public sealed record SetProcessorLimit(int Percent) : Request;
/// <summary>Puts the PC to sleep, or ends the session, puts the desktop back and then restarts or shuts down.</summary>
/// <param name="Action">sleep, restart or shutDown.</param>
public sealed record PowerOff(string Action) : Request;
/// <summary>Asks how the hidden games are locked. Only where welcome lists the feature "hidden". The answer is hiddenLock.</summary>
public sealed record GetHiddenLock : Request;
/// <summary>
/// Asks for the hidden games with the PIN. With the right one the answer is hiddenLock, and the library follows
/// with the hidden games in it, each marked. A wrong one is a failure "wrong-pin"; after too many, "wait".
/// The PIN is never logged.
/// </summary>
public sealed record UnlockHidden(string Pin) : Request;
/// <summary>Takes the hidden games out of the library again. Also happens by itself when a UI connects.</summary>
public sealed record LockHidden : Request;
/// <summary>Chooses the PIN, or another one. A PIN is four or six digits.</summary>
/// <param name="Old">The PIN so far. Null only while there is none.</param>
public sealed record SetHiddenPin(string? Old, string New) : Request;
/// <summary>Simulator only. Forces a scenario for later launches (null clears it), or plays a reserved input: menu, exit, pointer or type.</summary>
public sealed record SimControl(string? Scenario, string? Signal = null) : Request;

/// <summary>Sent by the host, either as a reply (Seq set) or on its own (Seq zero).</summary>
[JsonPolymorphic(TypeDiscriminatorPropertyName = "type")]
[JsonDerivedType(typeof(Welcome), "welcome")]
[JsonDerivedType(typeof(Ack), "ack")]
[JsonDerivedType(typeof(Failure), "failure")]
[JsonDerivedType(typeof(LibraryData), "library")]
[JsonDerivedType(typeof(SessionChanged), "session")]
[JsonDerivedType(typeof(InputSignaled), "input")]
[JsonDerivedType(typeof(DiagnosticsData), "diagnostics")]
[JsonDerivedType(typeof(UpdatesChanged), "updates")]
[JsonDerivedType(typeof(AchievementsData), "achievements")]
[JsonDerivedType(typeof(FriendsData), "friends")]
[JsonDerivedType(typeof(SignedIn), "signedIn")]
[JsonDerivedType(typeof(SettingsData), "settings")]
[JsonDerivedType(typeof(SystemData), "system")]
[JsonDerivedType(typeof(InterruptersData), "interrupters")]
[JsonDerivedType(typeof(DisplayModes), "displayModes")]
[JsonDerivedType(typeof(ProgramsData), "programs")]
[JsonDerivedType(typeof(GameAdded), "gameAdded")]
[JsonDerivedType(typeof(HiddenLock), "hiddenLock")]
public abstract record HostMessage
{
    public int Seq { get; init; }
}

/// <param name="Features">What this Host can do beyond the basics: demo, updates.</param>
public sealed record Welcome(int Protocol, string Product, string Version, string SessionId, string Platform, IReadOnlyList<string> Scenarios,
    IReadOnlyList<string> Features) : HostMessage;
public sealed record Ack : HostMessage;
/// <param name="Code">Stable identifier the UI can act on: protocol, invalid, not-found, unsupported or failed.</param>
public sealed record Failure(string Code, string Message) : HostMessage;
/// <param name="PinSet">A PIN was chosen. Without one, the first thing to do is to choose it.</param>
/// <param name="Unlocked">The library carries the hidden games right now.</param>
/// <param name="WaitSeconds">After too many wrong PINs: how long until the next try is taken. Zero otherwise.</param>
public sealed record HiddenLock(bool PinSet, bool Unlocked, int WaitSeconds = 0) : HostMessage;
/// <summary>A reply to getLibrary, and an event whenever the library changed.</summary>
public sealed record LibraryData(IReadOnlyList<GameDto> Games, IReadOnlyList<StoreDto>? Stores = null) : HostMessage;
/// <param name="State">notInstalled, ready, updateWaiting, working, paused, needsRepair or uninstalling.</param>
/// <param name="Progress">0 to 1 while working or paused, approximate; null when unknown.</param>
/// <param name="Owned">The signed-in account owns it. False for installed games the account does not list.</param>
/// <param name="Cover">A picture file on this PC, upright (2:3); null when there is none yet.</param>
/// <param name="Hero">A wide background picture file on this PC; null when there is none yet.</param>
/// <param name="PlaytimeMinutes">Played in all copies together.</param>
/// <param name="HiddenBy">Null for a game that is shown. "user" for one the user hid here, otherwise the store whose own program hides it. Hidden games are only sent while they are unlocked.</param>
/// <param name="Copies">Every store's copy of this game, when more than one store has it; null otherwise. The entry itself describes the copy that is shown.</param>
public sealed record GameDto(string Id, string Store, string Title, bool Installed, int PlaytimeMinutes, DateTimeOffset? LastPlayed,
    string State = "ready", double? Progress = null, bool Owned = false, long SizeBytes = 0, string? Cover = null, string? Hero = null,
    IReadOnlyList<string>? Collections = null, bool KeepShell = false, IReadOnlyList<CopyDto>? Copies = null, GameDisplayDto? Display = null,
    string? HiddenBy = null);
/// <summary>What a game asks of the display while it runs. Null parts are left as they are.</summary>
public sealed record GameDisplayDto(int? Width = null, int? Height = null, int? RefreshHz = null, bool? Hdr = null);
public sealed record DisplayModeDto(int Width, int Height, int RefreshHz);
/// <param name="Modes">Every size and rate the main display lists, smallest first.</param>
/// <param name="Hdr">How HDR is set now; null for a display without HDR.</param>
public sealed record DisplayModes(IReadOnlyList<DisplayModeDto> Modes, int Width, int Height, int RefreshHz, bool? Hdr) : HostMessage;
/// <summary>One store's copy of a game. Its id is a game id for every request that takes one.</summary>
public sealed record CopyDto(string Id, string Store, bool Installed, string State);
/// <param name="Features">ownedGames, install, playtime, achievements, friends, and userList for the store that holds what the user added.</param>
/// <param name="ClientInstalled">The store's own program is on this PC.</param>
/// <param name="Problem">Why account data could not be fetched last time: notSignedIn, keyRefused, private, offline, busy, dailyLimit or failed. Null when all is well.</param>
public sealed record StoreDto(string Id, IReadOnlyList<string> Features, bool ClientInstalled, bool SignedIn, string? Problem);
/// <param name="Fresh">False when the store could not answer and this is what was fetched last time.</param>
public sealed record AchievementsData(string GameId, IReadOnlyList<AchievementDto> Achievements, string? Problem, bool Fresh) : HostMessage;
public sealed record AchievementDto(string Id, string Name, string? Description, bool Unlocked, DateTimeOffset? UnlockedAt, string? IconUrl, bool Hidden);
public sealed record FriendsData(IReadOnlyList<FriendDto> Friends, string? Problem, bool Fresh) : HostMessage;
/// <param name="Status">offline, online, busy, away, snooze, lookingToTrade or lookingToPlay.</param>
/// <param name="GameId">The store's own id of the game being played, where the store says it.</param>
/// <param name="AvatarFile">The friend's picture as a file on this PC, once it was fetched.</param>
public sealed record FriendDto(string Store, string Id, string Name, string Status, string? GameTitle, string? GameId, string? AvatarUrl, DateTimeOffset? LastSeen,
    string? AvatarFile = null);
/// <summary>A reply to getSettings and setSetting: the settings as they are stored now.</summary>
/// <param name="SessionUndecided">Nobody has chosen yet between the full session and safe mode. Until then sessions run in safe mode, and the setup asks.</param>
public sealed record SettingsData(IReadOnlyList<SettingDto> Settings, bool SessionUndecided = false) : HostMessage;
/// <param name="Name">The flag's name in config.json.</param>
/// <param name="Allowed">The values the Host takes for it from the UI.</param>
public sealed record SettingDto(string Name, string Value, IReadOnlyList<string> Allowed);
/// <summary>The store accepted what the user entered.</summary>
/// <param name="Account">The account's display name, as the store gave it.</param>
public sealed record SignedIn(string Store, string Account) : HostMessage;
/// <summary>A reply to getPrograms.</summary>
public sealed record ProgramsData(IReadOnlyList<ProgramDto> Programs) : HostMessage;
/// <param name="Id">What addProgram takes. It stays the same for as long as the program is where it is.</param>
/// <param name="GameId">The id the program has as a game once it is added.</param>
/// <param name="Added">It is among the user's own games already.</param>
public sealed record ProgramDto(string Id, string Name, string GameId, bool Added);
/// <summary>A reply to addProgram.</summary>
public sealed record GameAdded(string GameId) : HostMessage;
/// <param name="Volume">0 to 1, or null when there is no device that plays sound.</param>
/// <param name="Power">The power actions this Host can carry out: sleep, restart, shutDown.</param>
/// <param name="Brightness">0 to 1; null where no screen lets it be set.</param>
/// <param name="Wifi">On or off; null where there is none to switch.</param>
/// <param name="Plans">The PC's power plans, when there is more than one and the session puts the old one back at its end; null otherwise.</param>
/// <param name="Plan">The id of the plan that is active.</param>
/// <param name="ProcessorLimit">How fast the processor may run, in percent (100 is no limit); null where that is not offered.</param>
/// <param name="Fps">The running game's frames per second, where the Host can measure them; null otherwise.</param>
/// <param name="LowFps">The rate of the slowest hundredth of the last seconds' frames.</param>
public sealed record SystemData(double? Volume, bool Muted, IReadOnlyList<string> Power, double? Brightness = null, bool? Wifi = null, bool? Bluetooth = null,
    IReadOnlyList<PowerPlanDto>? Plans = null, string? Plan = null, double? Fps = null, double? LowFps = null, int? ProcessorLimit = null) : HostMessage;
public sealed record PowerPlanDto(string Id, string Name);
/// <param name="State">desktop, entering, home, launching, inGame, overlay or exiting.</param>
/// <param name="Phase">starting, running, exitPending or exited; null without a game.</param>
/// <param name="Guarded">False in safe mode, and after the session had to stop changing the system.</param>
public sealed record SessionChanged(string State, string? GameId, string? Phase, bool LaunchTimedOut, bool Online,
    IReadOnlyList<AttentionDto> Attention, string? Error, bool Guarded, IReadOnlyList<string> Notices) : HostMessage;
/// <summary>The user gave one of the Host's reserved inputs. Sent after the session state reacted to it.</summary>
/// <param name="Signal">menu, exit, pointer or type.</param>
/// <param name="Detail">With type: what the window is called that the text is for.</param>
public sealed record InputSignaled(string Signal, string? Detail = null) : HostMessage;
/// <param name="Path">The written zip file. Null for a preview.</param>
public sealed record DiagnosticsData(string? Path, IReadOnlyList<DiagnosticsEntryDto> Entries) : HostMessage;
/// <param name="Bytes">Size after names and secrets were removed.</param>
public sealed record DiagnosticsEntryDto(string Name, long Bytes, string Contains);
/// <summary>A reply to getUpdates, and an event whenever something about updates changes.</summary>
/// <param name="Choice">ask, on or off.</param>
/// <param name="Available">A newer version that was found, or null.</param>
/// <param name="Ready">It is downloaded and checked, and installs when the program ends.</param>
/// <param name="Problem">Why the last look came to nothing: check-failed, download-failed or not-newer. Null when all is well.</param>
public sealed record UpdatesChanged(string Choice, string Current, string? Available, bool Ready, string? Problem = null) : HostMessage;
public sealed record AttentionDto(string Id, string Process, string Title, string Reason);
public sealed record InterruptersData(IReadOnlyList<InterrupterDto> Programs) : HostMessage;
/// <param name="Kind">overlay, chat, sync or windows.</param>
/// <param name="Does">What it does during a game.</param>
/// <param name="TurnOff">Where the user turns that off.</param>
/// <param name="Running">It is running now. What is part of Windows is listed either way.</param>
/// <param name="CanOpen">openInterrupterSettings opens the place.</param>
public sealed record InterrupterDto(string Id, string Name, string Kind, string Does, string TurnOff, bool Running, bool CanOpen);

[JsonSourceGenerationOptions(PropertyNamingPolicy = JsonKnownNamingPolicy.CamelCase,
    AllowOutOfOrderMetadataProperties = true, RespectNullableAnnotations = true, RespectRequiredConstructorParameters = true)]
[JsonSerializable(typeof(Request))]
[JsonSerializable(typeof(HostMessage))]
public sealed partial class ProtocolJson : JsonSerializerContext;
