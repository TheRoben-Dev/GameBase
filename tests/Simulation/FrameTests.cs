using App.Core.Platform;
using App.Core.Session;
using App.Platform.Sim;

namespace App.Tests.Simulation;

public class FrameTests
{
    [Fact]
    public void A_steady_game_reads_as_its_rate_and_its_lows_as_its_slowest_frames()
    {
        var time = new ManualTime();
        var window = new FrameWindow(time);
        Assert.Null(window.Read());
        // Three seconds at 100 frames per second, with a 50 ms hitch every 100 frames.
        for (var i = 0; i < 300; i++)
        {
            var ms = i % 100 == 99 ? 50 : 10;
            time.Advance(ms);
            window.Add(ms);
        }
        var stats = window.Read()!;
        Assert.InRange(stats.Fps, 70, 100);
        Assert.Equal(20, stats.LowFps);
    }

    [Fact]
    public void Old_frames_are_forgotten_and_a_game_that_stands_still_has_no_rate()
    {
        var time = new ManualTime();
        var window = new FrameWindow(time);
        for (var i = 0; i < 120; i++) { time.Advance(33.3); window.Add(33.3); }
        Assert.Equal(30, window.Read()!.Fps, 0);
        // Nothing for two seconds: a loading screen that does not draw, or the game is gone.
        time.Advance(2000);
        Assert.Null(window.Read());
        // It runs again, faster. The old, slow frames are out of the window by then.
        time.Advance(4000);
        for (var i = 0; i < 120; i++) { time.Advance(8); window.Add(8); }
        Assert.Equal(new FrameStats(125, 125), window.Read());
        window.Clear();
        Assert.Null(window.Read());
    }

    [Fact]
    public void Lines_that_make_no_sense_are_not_frames()
    {
        var time = new ManualTime();
        var window = new FrameWindow(time);
        foreach (var ms in new[] { double.NaN, double.PositiveInfinity, -5, 0, 5000 }) window.Add(ms);
        for (var i = 0; i < 4; i++) { time.Advance(10); window.Add(10); }
        // Four frames are no rate yet.
        Assert.Null(window.Read());
        time.Advance(10);
        window.Add(10);
        Assert.Equal(100, window.Read()!.Fps);
    }

    [Fact]
    public void A_game_at_a_thousand_frames_per_second_does_not_fill_memory()
    {
        var time = new ManualTime();
        var window = new FrameWindow(time, seconds: 3600);
        for (var i = 0; i < 100_000; i++) { time.Advance(0.1); window.Add(0.1); }
        Assert.NotNull(window.Read());
    }

    [Theory]
    // PresentMon 2.x with --v1_metrics.
    [InlineData("Application,ProcessID,SwapChainAddress,Runtime,SyncInterval,PresentFlags,Dropped,TimeInSeconds,msInPresentAPI,msBetweenPresents",
        "game.exe,4242,0x000001F3A5C0,DXGI,0,512,0,1.2345,0.1021,6.9444", 6.9444)]
    // Its own newer columns, in another order.
    [InlineData("Application,ProcessID,SwapChainAddress,PresentRuntime,SyncInterval,PresentFlags,AllowsTearing,PresentMode,CPUStartTime,MsBetweenPresents,MsCPUBusy",
        "game.exe,4242,0x1,DXGI,1,0,0,Hardware: Independent Flip,3.21,16.667,4.2", 16.667)]
    [InlineData("Application,ProcessID,SwapChainAddress,PresentRuntime,SyncInterval,PresentFlags,AllowsTearing,PresentMode,CPUStartTime,FrameTime,CPUBusy",
        "game.exe,4242,0x1,DXGI,1,0,0,Composed: Flip,3.21,8.3,4.2", 8.3)]
    public void The_frame_time_is_found_by_the_name_of_its_column(string header, string frame, double expected)
    {
        var csv = new PresentMonCsv();
        Assert.Null(csv.Line("warning: something PresentMon says before it starts", 4242));
        Assert.False(csv.HasHeader);
        Assert.Null(csv.Line(header, 4242));
        Assert.True(csv.HasHeader);
        Assert.Equal(expected, csv.Line(frame, 4242));
        // Another process, a line cut short, a name with a comma in it, words where numbers belong.
        Assert.Null(csv.Line(frame.Replace(",4242,", ",77,"), 4242));
        Assert.Null(csv.Line(frame[..(frame.Length / 2)], 4242));
        Assert.Null(csv.Line("my,game.exe" + frame[8..], 4242));
        Assert.Null(csv.Line(string.Join(',', frame.Split(',').Select((p, i) => i >= 8 ? "NA" : p)), 4242));
        Assert.Null(csv.Line("", 4242));
    }

    [Fact]
    public void The_meter_follows_the_games_process_and_lets_go_when_the_game_ends()
    {
        using var rig = new SimRig();
        Assert.Null(rig.Screen.Measured);
        rig.Launch(SimScenarios.Crash);
        rig.Run(5000);
        Assert.Equal(SessionState.InGame, rig.View.State);
        var game = rig.World.Windows.Single(w => w.Handle == rig.World.Foreground);
        Assert.Equal(game.Pid, rig.Screen.Measured);
        Assert.NotNull(rig.Os.Frames!.Read());
        rig.Run(6000);
        Assert.Equal((SessionState.Home, null), (rig.View.State, rig.Screen.Measured));
        Assert.Null(rig.Os.Frames.Read());
    }

    [Fact]
    public void The_meter_keeps_measuring_under_the_quick_menu_and_stops_when_the_session_is_left()
    {
        using var rig = new SimRig();
        rig.Launch(SimScenarios.Normal);
        rig.Run(5000);
        rig.World.Signal(App.Core.Input.InputSignal.Menu);
        rig.Run(500);
        Assert.Equal(SessionState.Overlay, rig.View.State);
        Assert.NotNull(rig.Screen.Measured);
        rig.Engine.Exit("test");
        rig.Run(200);
        Assert.Equal((SessionState.Desktop, null), (rig.View.State, rig.Screen.Measured));
    }
}
