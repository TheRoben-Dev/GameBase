using System.Runtime.CompilerServices;
using App.Core.Diagnostics;
using App.Core.Platform;
using App.Core.Stores;

namespace App.Stores.Manual;

/// <summary>
/// The games the user added themselves: programs picked from the Start menu, and the files in the folders of
/// emulators. Each is started directly, as a job of this program, which is the best case for following it.
/// </summary>
public sealed class ManualStore(ManualList list, StorePlaces places) : IStoreProvider, IStoreUserList
{
    public string Id => StoreIds.Manual;
    public StoreFeatures Features => StoreFeatures.None;
    public ManualList List => list;

    public async IAsyncEnumerable<Game> GetInstalledAsync([EnumeratorCancellation] CancellationToken ct)
    {
        var (games, roms) = await Task.Run(() => (list.Games.Where(g => Exists(g.Program)).ToList(), list.Roms()), ct).ConfigureAwait(false);
        foreach (var game in games)
            yield return new() { Store = Id, StoreGameId = game.Id, Title = game.Title, Installed = true, State = InstallState.Ready, InstallDir = Path.GetDirectoryName(game.Program) };
        foreach (var rom in roms)
            yield return new() { Store = Id, StoreGameId = rom.Id, Title = rom.Title, Installed = true, State = InstallState.Ready, InstallDir = Path.GetDirectoryName(rom.Emulator.Program) };
    }

#pragma warning disable CS1998 // Nothing to await: the user's list has no account behind it.
    public async IAsyncEnumerable<Game> GetOwnedAsync([EnumeratorCancellation] CancellationToken ct) { yield break; }
#pragma warning restore CS1998

    public Task<LaunchSession> LaunchAsync(Game game, CancellationToken ct)
    {
        ProcessLaunch launch;
        if (list.Games.FirstOrDefault(g => g.Id == game.StoreGameId) is { } own)
            launch = new(own.Program, Arguments.Split(own.Arguments), StoreFolders.Exists(own.WorkingDirectory) ? own.WorkingDirectory : Path.GetDirectoryName(own.Program));
        else if (list.Roms().FirstOrDefault(r => r.Id == game.StoreGameId) is { } rom)
            launch = new(rom.Emulator.Program, ManualList.RomArguments(rom.Emulator, rom.File), Path.GetDirectoryName(rom.Emulator.Program));
        else throw new InvalidOperationException("The game is no longer on the list.");
        if (!Exists(launch.FileName)) throw new InvalidOperationException("The program is no longer where it was.");
        var (root, job) = places.Start(Id, launch);
        places.Log.Info("manual.launch", ("game", game.Id));
        var folder = Path.GetDirectoryName(launch.FileName);
        return Task.FromResult(new LaunchSession { Game = game, Root = root, JobId = job, InstallDirs = folder is null ? [] : [folder] });
    }

    public string IdFor(StartMenuProgram program) => ManualList.IdFor(program.Target, program.Arguments);

    public string? Add(StartMenuProgram program) => list.Add(program.Name, program.Target, program.Arguments, program.WorkingDirectory)?.Id;

    /// <summary>Takes a program off the list. Game files of emulators are not on it; they go when the file goes.</summary>
    public bool Remove(Game game) => game.Store == Id && list.Remove(game.StoreGameId);

    private static bool Exists(string program)
    {
        try { return File.Exists(program); }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException or ArgumentException) { return false; }
    }
}
