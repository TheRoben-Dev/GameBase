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
    /// PresentMon by itself, listening to the whole machine for a few seconds and writing a file: what does it see
    /// here at all? Nothing is required of it. What it did is written down, so that a meter that reads nothing can be
    /// told apart from a machine where nothing can be read.
    /// </summary>
    [Fact]
    public async Task What_PresentMon_sees_on_this_machine_is_written_down()
    {
        var tool = Environment.GetEnvironmentVariable("PRESENTMON_EXE");
        Assert.SkipWhen(string.IsNullOrEmpty(tool) || !File.Exists(tool), "PresentMon was not fetched on this runner");
        var folder = Directory.CreateTempSubdirectory("gm-probe-").FullName;
        var file = Path.Combine(folder, "all.csv");
        try
        {
            var info = new ProcessStartInfo(tool!) { UseShellExecute = false, CreateNoWindow = true, RedirectStandardOutput = true, RedirectStandardError = true };
            foreach (var argument in new[] { "--output_file", file, "--no_console_stats", "--v1_metrics", "--timed", "6", "--terminate_after_timed", "--session_name", "GameBaseProbe", "--stop_existing_session" })
                info.ArgumentList.Add(argument);
            using var probe = Process.Start(info)!;
            var output = probe.StandardOutput.ReadToEndAsync(TestContext.Current.CancellationToken);
            var errors = probe.StandardError.ReadToEndAsync(TestContext.Current.CancellationToken);
            var ended = probe.WaitForExit(40_000);
            if (!ended) probe.Kill();
            var text = ended ? (await output + " " + await errors).Trim() : "";
            var lines = File.Exists(file) ? File.ReadAllLines(file) : [];
            var programs = lines.Skip(1).Select(l => l.Split(',')[0]).Where(n => n.Length > 0).GroupBy(n => n, StringComparer.OrdinalIgnoreCase)
                .Select(g => $"{g.Key} ({g.Count()})").Take(8).ToList();
            var said = text;
            Support.Report($"PresentMon listening to the whole machine for 6 s: {(ended ? $"ended with code {probe.ExitCode}" : "did not end by itself")}; " +
                           $"file written: {File.Exists(file)}; lines: {lines.Length}; frames per program: {(programs.Count > 0 ? string.Join(", ", programs) : "none")}" +
                           (said.Length > 0 ? $"; it said: {(said.Length > 300 ? said[..300] : said)}" : ""));
        }
        finally { Directory.Delete(folder, recursive: true); }
    }

    /// <summary>
    /// The real PresentMon against a window of our own. Whether it sees frames depends on how that window draws,
    /// so this writes down what happened and proves only what it saw: that the tool starts, is read and is ended.
    /// </summary>
    [Theory]
    [InlineData("stdout")]
    [InlineData("file")]
    public void The_real_PresentMon_is_started_read_and_ended_again(string output)
    {
        var tool = Environment.GetEnvironmentVariable("PRESENTMON_EXE");
        Assert.SkipWhen(string.IsNullOrEmpty(tool) || !File.Exists(tool), "PresentMon was not fetched on this runner");
        using var game = Process.Start(new ProcessStartInfo(Support.DummyApp("FakeGame"), "--lifetime 30000") { UseShellExecute = false })!;
        try
        {
            Assert.True(Support.WaitUntil(() => { game.Refresh(); return game.MainWindowHandle != IntPtr.Zero; }, 20));
            var folder = Directory.CreateTempSubdirectory("gm-frames-").FullName;
            using var meter = new PresentMonMeter(tool, NullLog.Instance, output, folder);
            meter.Watch(game.Id);
            var name = Path.GetFileNameWithoutExtension(tool!);
            var started = Support.WaitUntil(() => Process.GetProcessesByName(name).Length > 0, 15);
            var seen = Support.WaitFor(() => meter.Read(), 12);
            Support.Report($"PresentMon as a program, read from its {output}: started: {started}; frames of a plain window seen: {(seen is null ? "no" : $"{seen.Fps:0} fps")}; problem: {meter.Problem ?? "none"}; {meter.Detail}");
            Assert.True(started, "PresentMon did not start");
            meter.Watch(null);
            Assert.True(Support.WaitUntil(() => Process.GetProcessesByName(name).Length == 0, 20), "PresentMon was still running after the meter let go");
            Assert.Null(meter.Read());
            // Nothing of it is left on disk.
            Assert.Empty(Directory.GetFiles(folder));
        }
        finally
        {
            if (!game.HasExited) game.Kill();
        }
    }

    /// <summary>
    /// Letting go and leaving at once, as the Host does when it ends: PresentMon and its trace session in Windows are
    /// both gone when Dispose returns. (Found on the runner: the session of a first measurement was still there when a
    /// second one started.)
    /// </summary>
    [Fact]
    public void Leaving_right_after_letting_go_leaves_no_trace_session_behind()
    {
        var tool = Environment.GetEnvironmentVariable("PRESENTMON_EXE");
        Assert.SkipWhen(string.IsNullOrEmpty(tool) || !File.Exists(tool), "PresentMon was not fetched on this runner");
        using var game = Process.Start(new ProcessStartInfo(Support.DummyApp("FakeGame"), "--lifetime 30000") { UseShellExecute = false })!;
        try
        {
            var name = Path.GetFileNameWithoutExtension(tool!);
            var meter = new PresentMonMeter(tool, NullLog.Instance);
            meter.Watch(game.Id);
            Assert.True(Support.WaitUntil(() => Process.GetProcessesByName(name).Length > 0, 15), "PresentMon did not start");
            Assert.True(Support.WaitUntil(() => TraceSession(PresentMonMeter.SessionName), 15), "PresentMon's trace session never showed in Windows' list");
            meter.Watch(null);
            meter.Dispose();
            var left = TraceSession(PresentMonMeter.SessionName);
            var running = Process.GetProcessesByName(name).Length;
            Support.Report($"PresentMon after letting go and leaving at once: programs still running: {running}; its trace session still listed: {left}");
            Assert.Equal((0, false), (running, left));
        }
        finally
        {
            if (!game.HasExited) game.Kill();
        }
    }

    /// <summary>Whether Windows lists a running trace session of this name (`logman query NAME -ets`).</summary>
    private static bool TraceSession(string name)
    {
        var info = new ProcessStartInfo("logman.exe") { UseShellExecute = false, CreateNoWindow = true, RedirectStandardOutput = true, RedirectStandardError = true };
        foreach (var argument in new[] { "query", name, "-ets" }) info.ArgumentList.Add(argument);
        using var logman = Process.Start(info)!;
        logman.StandardOutput.ReadToEnd();
        logman.StandardError.ReadToEnd();
        logman.WaitForExit();
        return logman.ExitCode == 0;
    }
}
