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
/// <summary>Lists what a diagnostics export contains (preview), or writes the zip file into the data folder.</summary>
public sealed record ExportDiagnostics(bool Preview) : Request;
/// <summary>Simulator only. Forces a scenario for later launches (null clears it), or plays a reserved input: menu or exit.</summary>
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
public abstract record HostMessage
{
    public int Seq { get; init; }
}

public sealed record Welcome(int Protocol, string Product, string Version, string SessionId, string Platform, IReadOnlyList<string> Scenarios) : HostMessage;
public sealed record Ack : HostMessage;
/// <param name="Code">Stable identifier the UI can act on: protocol, invalid, not-found, unsupported or failed.</param>
public sealed record Failure(string Code, string Message) : HostMessage;
public sealed record LibraryData(IReadOnlyList<GameDto> Games) : HostMessage;
public sealed record GameDto(string Id, string Store, string Title, bool Installed, int PlaytimeMinutes, DateTimeOffset? LastPlayed);
/// <param name="State">desktop, entering, home, launching, inGame, overlay or exiting.</param>
/// <param name="Phase">starting, running, exitPending or exited; null without a game.</param>
/// <param name="Guarded">False in safe mode, and after the session had to stop changing the system.</param>
public sealed record SessionChanged(string State, string? GameId, string? Phase, bool LaunchTimedOut, bool Online,
    IReadOnlyList<AttentionDto> Attention, string? Error, bool Guarded, IReadOnlyList<string> Notices) : HostMessage;
/// <summary>The user gave one of the Host's reserved inputs. Sent after the session state reacted to it.</summary>
/// <param name="Signal">menu or exit.</param>
public sealed record InputSignaled(string Signal) : HostMessage;
/// <param name="Path">The written zip file. Null for a preview.</param>
public sealed record DiagnosticsData(string? Path, IReadOnlyList<DiagnosticsEntryDto> Entries) : HostMessage;
/// <param name="Bytes">Size after names and secrets were removed.</param>
public sealed record DiagnosticsEntryDto(string Name, long Bytes, string Contains);
public sealed record AttentionDto(string Id, string Process, string Title, string Reason);

[JsonSourceGenerationOptions(PropertyNamingPolicy = JsonKnownNamingPolicy.CamelCase,
    AllowOutOfOrderMetadataProperties = true, RespectNullableAnnotations = true, RespectRequiredConstructorParameters = true)]
[JsonSerializable(typeof(Request))]
[JsonSerializable(typeof(HostMessage))]
public sealed partial class ProtocolJson : JsonSerializerContext;
