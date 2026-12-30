using App.Core.Platform;
using App.Core.Stores;

namespace App.Core.Games;

/// <summary>
/// Finds the processes that belong to a launch. A process belongs when it is in the launch's job, descends from
/// the launched process, or runs from the game's install folder. Launchers often exit after starting the game,
/// so membership is remembered: a child of a known member stays a member after its parent is gone.
/// </summary>
public sealed class GameProcessMatcher(LaunchSession session)
{
    // Tools that ship inside game folders and can outlive the game. They never count as the game itself.
    private static readonly string[] Helpers =
        ["crashhandler", "crashreport", "crashpad", "vc_redist", "vcredist", "dxsetup", "dotnetfx", "unins", "easyanticheat_setup"];

    private readonly HashSet<ProcessKey> _known = [];
    private readonly string[] _dirs = [.. session.InstallDirs.Append(session.Game.InstallDir ?? "")
        .Where(d => d.Length > 0).Select(Normalize).Distinct()];

    /// <summary>Makes a process part of the game although nothing ties it to the launch. Its children follow.</summary>
    public void Adopt(ProcessKey process) => _known.Add(process);

    public IReadOnlyList<ProcessInfo> Match(IReadOnlyList<ProcessInfo> snapshot)
    {
        var byPid = new Dictionary<int, ProcessInfo>();
        foreach (var p in snapshot) byPid[p.Pid] = p;

        bool changed;
        var members = new Dictionary<ProcessKey, ProcessInfo>();
        foreach (var p in snapshot)
            if (_known.Contains(p.Key) || IsDirectMember(p)) members[p.Key] = p;
        do
        {
            changed = false;
            foreach (var p in snapshot)
            {
                if (members.ContainsKey(p.Key) || !byPid.TryGetValue(p.ParentPid, out var parent)) continue;
                // A parent that started after its child is an unrelated process that reused the PID.
                if (parent.Key.StartedTicks > p.Key.StartedTicks || !members.ContainsKey(parent.Key)) continue;
                members[p.Key] = p;
                changed = true;
            }
        } while (changed);

        foreach (var key in members.Keys) _known.Add(key);
        _known.IntersectWith(snapshot.Select(p => p.Key));
        return [.. members.Values.Where(p => !IsHelper(p))];
    }

    private bool IsDirectMember(ProcessInfo p)
    {
        if (session.Root is { } root && p.Key == root) return true;
        if (session.JobId is not null && p.JobId == session.JobId) return true;
        if (p.Path is null) return false;
        var path = Normalize(p.Path);
        return _dirs.Any(d => path.StartsWith(d, StringComparison.OrdinalIgnoreCase));
    }

    private static bool IsHelper(ProcessInfo p) =>
        Helpers.Any(h => p.Name.Contains(h, StringComparison.OrdinalIgnoreCase));

    // Keeps "C:\Games\Foo" from matching "C:\Games\Foobar".
    private static string Normalize(string path)
    {
        path = path.Replace('/', '\\');
        return path.EndsWith('\\') || path.EndsWith(".exe", StringComparison.OrdinalIgnoreCase) ? path : path + "\\";
    }
}
