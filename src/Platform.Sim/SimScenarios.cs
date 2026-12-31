using App.Core.Platform;
using App.Core.Stores;

namespace App.Platform.Sim;

/// <summary>Scripted launches. Each one reproduces a behavior that real games and launchers show.</summary>
public static class SimScenarios
{
    public const string Normal = "normal", Slow = "slow", Handoff = "handoff", Restart = "restart",
        FocusSteal = "focus-steal", RequiredDialog = "required-dialog", Crash = "crash", NetworkLoss = "network-loss",
        Detached = "detached", LauncherClick = "launcher-click", LauncherSignIn = "launcher-sign-in";

    public static IReadOnlyList<string> All { get; } =
        [Normal, Slow, Handoff, Restart, FocusSteal, RequiredDialog, Crash, NetworkLoss, Detached, LauncherClick, LauncherSignIn];

    public static LaunchSession Start(SimWorld world, Game game, string scenario)
    {
        var dir = game.InstallDir ?? $@"C:\Games\{game.StoreGameId}";
        var exe = $@"{dir}\{game.StoreGameId}.exe";
        var appId = uint.Parse(game.StoreGameId);
        world.RunningAppId = appId;

        ProcessInfo Run(int parent = 0) => world.StartProcess(game.StoreGameId, exe, parent);
        void Window(ProcessInfo p) => world.OpenWindow(p.Pid, game.Title, "SimGame");
        void End(ProcessInfo p) { world.EndProcess(p.Pid); world.RunningAppId = 0; }

        switch (scenario)
        {
            case Normal:
                world.After(400, () => { var p = Run(); world.After(1800, () => Window(p)); });
                break;
            case Slow:
                world.After(3000, () => { var p = Run(); world.After(60_000, () => Window(p)); });
                break;
            case Handoff:
                // The launcher lives outside the game folder and exits as soon as the game runs.
                world.After(300, () =>
                {
                    var launcher = world.StartProcess("publisherlauncher", @"C:\Program Files\Publisher\publisherlauncher.exe");
                    world.After(2500, () =>
                    {
                        var p = Run(launcher.Pid);
                        world.After(200, () => world.EndProcess(launcher.Pid));
                        world.After(2000, () => Window(p));
                    });
                });
                break;
            case Restart:
                world.After(400, () =>
                {
                    var first = Run();
                    world.After(1500, () => Window(first));
                    world.After(4000, () => End(first));
                    world.After(5200, () => { world.RunningAppId = appId; var second = Run(); world.After(500, () => Window(second)); });
                });
                break;
            case FocusSteal:
                world.After(400, () => { var p = Run(); world.After(1500, () => Window(p)); });
                world.After(5000, () => Popup(world, "discord", "Update available", steals: 1));
                world.After(8000, () => Popup(world, "mysterytool", "Hello", steals: 0));
                world.After(11_000, () => Popup(world, "pushyupdater", "Update now", steals: 50));
                break;
            case RequiredDialog:
                world.After(500, () =>
                {
                    var steam = world.StartProcess("steam", @"C:\Program Files (x86)\Steam\steam.exe");
                    var dialog = world.OpenWindow(steam.Pid, "Steam - Cloud Sync Conflict", "SDL_app", width: 700, height: 400);
                    // Answered by "the user" after a while, and only then does the game start.
                    world.After(6000, () =>
                    {
                        world.CloseWindow(dialog.Handle);
                        var p = Run();
                        world.After(1500, () => Window(p));
                    });
                });
                break;
            case Crash:
                world.After(400, () => { var p = Run(); world.After(1500, () => Window(p)); world.After(6000, () => End(p)); });
                break;
            case NetworkLoss:
                world.After(400, () => { var p = Run(); world.After(1500, () => Window(p)); });
                world.After(4000, () => world.Online = false);
                world.After(12_000, () => world.Online = true);
                break;
            case Detached:
                // The game belongs to another launcher: started by its service, from its folder. Nothing ties it to the launch.
                world.After(1500, () =>
                {
                    var p = world.StartProcess("othergame", @"C:\Program Files\Other Launcher\Games\Other\othergame.exe");
                    world.After(1500, () => Window(p));
                    world.After(9000, () => End(p));
                });
                break;
            case LauncherClick:
                // A launcher that was already running opens a window with a Play button and waits. Windows does not
                // let a background program come to the front by itself, so the window opens behind everything.
                world.After(600, () =>
                {
                    var launcher = world.StartProcess("eadesktop", @"C:\Program Files\Electronic Arts\EA Desktop\EADesktop.exe");
                    var window = world.OpenWindow(launcher.Pid, "Launcher", "LauncherWindow", activate: false, width: 1280, height: 720);
                    // "The user" presses Play two seconds after the window reached the front.
                    world.When(() => world.Foreground == window.Handle, () => world.After(2000, () =>
                    {
                        world.CloseWindow(window.Handle);
                        var p = Run();
                        world.After(1200, () => Window(p));
                    }));
                });
                break;
            case LauncherSignIn:
                // A launcher that wants a name before it starts the game, and waits for it as long as it takes.
                world.After(600, () =>
                {
                    var launcher = world.StartProcess("eadesktop", @"C:\Program Files\Electronic Arts\EA Desktop\EADesktop.exe");
                    var window = world.OpenWindow(launcher.Pid, "Sign in", "LauncherWindow", activate: false, width: 1280, height: 720);
                    world.When(() => world.Typed.Any(t => t.Window == window.Handle), () => world.After(1000, () =>
                    {
                        world.CloseWindow(window.Handle);
                        var p = Run();
                        world.After(1200, () => Window(p));
                    }));
                });
                break;
            default:
                throw new ArgumentException($"Unknown scenario '{scenario}'");
        }
        return new() { Game = game, InstallDirs = [dir], SteamAppId = appId };
    }

    private static void Popup(SimWorld world, string process, string title, int steals)
    {
        var p = world.StartProcess(process, $@"C:\Program Files\{process}\{process}.exe");
        world.OpenWindow(p.Pid, title, "Popup", steals: steals, width: 480, height: 320);
    }
}
