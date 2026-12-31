using System.Runtime.CompilerServices;
using System.Text.RegularExpressions;
using App.Core.Diagnostics;
using App.Core.Platform;
using App.Core.Stores;

namespace App.Stores.BattleNet;

/// <param name="ProductId">The name the Battle.net program starts the game by.</param>
/// <param name="InternalId">How the game's uninstall entry names it. For the old games that came on discs, the entry's display name.</param>
/// <param name="ClassicProgram">For games from before the launcher: the program in the game's folder, started directly.</param>
public sealed record BattleNetProduct(string ProductId, string InternalId, string Name, string? ClassicProgram = null);

public sealed record BattleNetGame(BattleNetProduct Product, string Folder);

/// <summary>
/// Installed Battle.net games. The launcher's games are in Windows' list of installed programs, each with an
/// uninstall command that names the game ("--uid=..."). The names the launcher starts them by are not written
/// anywhere on the PC, so they are a table here, taken from Playnite's Battle.net plugin
/// (MIT, Copyright (c) 2020 Josef Nemec, see THIRD_PARTY_NOTICES.md). A game missing from it is not listed.
/// </summary>
public static partial class BattleNetFiles
{
    public static IReadOnlyList<BattleNetProduct> Products { get; } =
    [
        new("WoW", "wow", "World of Warcraft"), new("D3", "diablo3", "Diablo III"), new("S2", "s2", "StarCraft II"), new("S1", "s1", "StarCraft"),
        new("WTCG", "hs_beta", "Hearthstone"), new("Hero", "heroes", "Heroes of the Storm"), new("Pro", "prometheus", "Overwatch 2"),
        new("VIPR", "viper", "Call of Duty: Black Ops 4"), new("ODIN", "odin", "Call of Duty: Modern Warfare"), new("W3", "w3", "Warcraft III: Reforged"),
        new("LAZR", "lazarus", "Call of Duty: Modern Warfare 2 Campaign Remastered"), new("ZEUS", "zeus", "Call of Duty: Black Ops Cold War"),
        new("WLBY", "wlby", "Crash Bandicoot 4"), new("OSI", "osi", "Diablo II: Resurrected"), new("RTRO", "rtro", "Blizzard Arcade Collection"),
        new("FORE", "fore", "Call of Duty: Vanguard"), new("ANBS", "anbs", "Diablo Immortal"), new("AUKS", "auks", "Call of Duty: Modern Warfare II"),
        new("Fen", "Fen", "Diablo IV"), new("D1", "D1", "Diablo"), new("W1R", "w1r", "Warcraft: Remastered"), new("W2R", "w2r", "Warcraft II: Remastered"),
        new("W1", "w1", "Warcraft: Orcs & Humans"), new("W2", "w2", "Warcraft II: Battle.net Edition"), new("GRY", "gryphon", "Warcraft Rumble"),
        new("ARIS", "aris", "Doom: The Dark Ages"), new("SCOR", "scorpio", "Sea of Thieves"), new("ARK", "arkansas", "The Outer Worlds 2"),
        new("LBRA", "libra", "Tony Hawk's Pro Skater 3 + 4"), new("PNTA", "pinta", "Call of Duty: Modern Warfare III"), new("AQUA", "aqua", "Avowed"),
        new("D2", "Diablo II", "Diablo II", "Diablo II.exe"), new("W3C", "Warcraft III", "Warcraft III: Reign of Chaos", "Warcraft III.exe"),
    ];

    [GeneratedRegex(@"Battle\.net.*--uid=(\S+)", RegexOptions.IgnoreCase)]
    private static partial Regex GameUid();

    public static IReadOnlyList<BattleNetGame> Installed(IEnumerable<InstalledProgram> programs, Action<string>? unknown = null)
    {
        var games = new Dictionary<string, BattleNetGame>(StringComparer.OrdinalIgnoreCase);
        foreach (var program in programs)
        {
            if (!StoreFolders.Exists(program.InstallLocation)) continue;
            if (program.UninstallString is { } uninstall && GameUid().Match(uninstall) is { Success: true } match)
            {
                var uid = match.Groups[1].Value.Trim('"');
                // The launcher itself, and test versions of games, which the launcher starts by other names.
                if (uid.Equals("battle.net", StringComparison.OrdinalIgnoreCase) || program.Name.EndsWith("Test", StringComparison.Ordinal) || program.Name.EndsWith("Beta", StringComparison.Ordinal)) continue;
                // The longest name that the uid begins with, so that "w3" is not taken for "w1r"'s neighbor or "w1" for "w1r".
                var product = Products.Where(p => p.ClassicProgram is null && uid.StartsWith(p.InternalId, StringComparison.OrdinalIgnoreCase)).OrderByDescending(p => p.InternalId.Length).FirstOrDefault();
                if (product is null) { unknown?.Invoke(uid); continue; }
                games.TryAdd(product.ProductId, new(product, program.InstallLocation!));
            }
            else if (program.Publisher == "Blizzard Entertainment" && Products.FirstOrDefault(p => p.ClassicProgram is not null && p.InternalId == program.Name) is { } classic
                     && StoreFolders.Inside(program.InstallLocation!, classic.ClassicProgram) is not null)
            {
                games.TryAdd(classic.ProductId, new(classic, program.InstallLocation!));
            }
        }
        return [.. games.Values];
    }

    /// <summary>The launcher's program, from the launcher's own entry in the list of installed programs.</summary>
    public static string? Client(IEnumerable<InstalledProgram> programs) =>
        programs.FirstOrDefault(p => p.UninstallString?.Contains("-uid=battle.net", StringComparison.OrdinalIgnoreCase) == true && StoreFolders.Exists(p.InstallLocation)) is { } entry
            ? StoreFolders.Inside(entry.InstallLocation!, "Battle.net.exe") : null;
}

public sealed class BattleNetStore(StorePlaces places) : IStoreProvider, IStoreClient
{
    private readonly HashSet<string> _reported = new(StringComparer.OrdinalIgnoreCase);

    public string Id => StoreIds.BattleNet;
    public StoreFeatures Features => StoreFeatures.None;
    public bool ClientInstalled => BattleNetFiles.Client(places.Programs()) is not null;

    /// <summary>How long the launcher gets to come up before it is asked to start a game. It ignores the request while it is still starting.</summary>
    public TimeSpan ClientStartTime { get; init; } = TimeSpan.FromSeconds(12);

    public async IAsyncEnumerable<Game> GetInstalledAsync([EnumeratorCancellation] CancellationToken ct)
    {
        var games = await Task.Run(() => BattleNetFiles.Installed(places.Programs(), uid =>
        {
            // Once per run: a game the table does not know yet is worth a line for whoever reads the diagnostics.
            lock (_reported) if (_reported.Add(uid)) places.Log.Warn("battlenet.unknown-product", ("uid", uid));
        }), ct).ConfigureAwait(false);
        foreach (var game in games)
            yield return new() { Store = Id, StoreGameId = game.Product.ProductId, Title = game.Product.Name, Installed = true, State = InstallState.Ready, InstallDir = game.Folder };
    }

#pragma warning disable CS1998 // Nothing to await: installed games only.
    public async IAsyncEnumerable<Game> GetOwnedAsync([EnumeratorCancellation] CancellationToken ct) { yield break; }
#pragma warning restore CS1998

    public async Task<LaunchSession> LaunchAsync(Game game, CancellationToken ct)
    {
        var programs = places.Programs();
        if (game.Store != Id || BattleNetFiles.Installed(programs).FirstOrDefault(g => g.Product.ProductId == game.StoreGameId) is not { } installed)
            throw new InvalidOperationException("The game is no longer installed.");
        if (installed.Product.ClassicProgram is { } classic)
        {
            var program = StoreFolders.Inside(installed.Folder, classic) ?? throw new InvalidOperationException("The game's program is missing.");
            var (root, job) = places.Start(Id, new ProcessLaunch(program, [], installed.Folder));
            return new() { Game = game, Root = root, JobId = job, InstallDirs = [installed.Folder] };
        }
        var client = BattleNetFiles.Client(programs) ?? throw new InvalidOperationException("The Battle.net program is not installed.");
        var running = places.Processes.Snapshot().Any(p => p.Name.StartsWith("Battle.net", StringComparison.OrdinalIgnoreCase));
        if (!running)
        {
            places.Processes.StartTracked(new ProcessLaunch(client, [], Path.GetDirectoryName(client)));
            await Task.Delay(ClientStartTime, ct).ConfigureAwait(false);
        }
        // The launcher's own command for starting a game: Battle.net.exe --exec="launch <name>".
        places.Processes.StartTracked(new ProcessLaunch(client, [$"--exec=launch {installed.Product.ProductId}"], Path.GetDirectoryName(client)));
        places.Log.Info("battlenet.launch", ("game", game.Id), ("clientWasRunning", running));
        // The launcher starts the game. The game is whatever then runs from its folder.
        return new() { Game = game, InstallDirs = [installed.Folder] };
    }
}
