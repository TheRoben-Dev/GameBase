using System.Diagnostics;
using App.Core.Diagnostics;
using App.Platform.Windows;

namespace App.Tests.Windows;

public class FrameMeterTests
{
    [Fact]
    public void PresentMon_is_taken_only_from_the_tools_folder_or_from_the_path_that_was_given()
    {
        var tools = Directory.CreateTempSubdirectory("gm-tools-").FullName;
        try
        {
            Assert.Null(PresentMonMeter.Find("auto", tools));
            Assert.Null(PresentMonMeter.Find("auto", Path.Combine(tools, "missing")));
            File.WriteAllText(Path.Combine(tools, "PresentMon-2.5.1-x64.exe"), "");
            File.WriteAllText(Path.Combine(tools, "PresentMon-2.6.1-x64.exe"), "");
            File.WriteAllText(Path.Combine(tools, "SomethingElse.exe"), "");
            File.WriteAllText(Path.Combine(tools, "PresentMon-notes.txt"), "");
            Assert.Equal(Path.Combine(tools, "PresentMon-2.6.1-x64.exe"), PresentMonMeter.Find("auto", tools));
            Assert.Null(PresentMonMeter.Find("off", tools));
            Assert.Equal(Path.Combine(tools, "SomethingElse.exe"), PresentMonMeter.Find(Path.Combine(tools, "SomethingElse.exe"), tools));
            // Only a program, and only one that is there.
            Assert.Null(PresentMonMeter.Find(Path.Combine(tools, "PresentMon-notes.txt"), tools));
            Assert.Null(PresentMonMeter.Find(Path.Combine(tools, "gone.exe"), tools));
            using var none = new PresentMonMeter(null, NullLog.Instance);
            none.Watch(Environment.ProcessId);
            Assert.Equal(("no-tool", null), (none.Problem, none.Read()));
        }
        finally { Directory.Delete(tools, recursive: true); }
    }

    /// <summary>
    /// The real PresentMon against a window of our own. Whether it sees frames depends on how that window draws,
    /// so this writes down what happened and proves only what it saw: that the tool starts, is read and is ended.
    /// </summary>
    [Fact]
    public void The_real_PresentMon_is_started_read_and_ended_again()
    {
        var tool = Environment.GetEnvironmentVariable("PRESENTMON_EXE");
        Assert.SkipWhen(string.IsNullOrEmpty(tool) || !File.Exists(tool), "PresentMon was not fetched on this runner");
        using var game = Process.Start(new ProcessStartInfo(Support.DummyApp("FakeGame"), "--lifetime 30000") { UseShellExecute = false })!;
        try
        {
            Assert.True(Support.WaitUntil(() => { game.Refresh(); return game.MainWindowHandle != IntPtr.Zero; }, 20));
            using var meter = new PresentMonMeter(tool, NullLog.Instance);
            meter.Watch(game.Id);
            var name = Path.GetFileNameWithoutExtension(tool!);
            var started = Support.WaitUntil(() => Process.GetProcessesByName(name).Length > 0, 15);
            var seen = Support.WaitFor(() => meter.Read(), 12);
            Support.Report($"PresentMon as a program: started: {started}; frames of a plain window seen: {(seen is null ? "no" : $"{seen.Fps:0} fps")}; problem: {meter.Problem ?? "none"}; {meter.Detail}");
            Assert.True(started, "PresentMon did not start");
            meter.Watch(null);
            Assert.True(Support.WaitUntil(() => Process.GetProcessesByName(name).Length == 0, 20), "PresentMon was still running after the meter let go");
            Assert.Null(meter.Read());
        }
        finally
        {
            if (!game.HasExited) game.Kill();
        }
    }
}
