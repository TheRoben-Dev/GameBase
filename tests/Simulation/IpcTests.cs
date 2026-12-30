using System.IO.Pipes;
using App.Core;
using App.Core.Diagnostics;
using App.Core.Focus;
using App.Core.Safety;
using App.Core.Session;
using App.Host;
using App.Platform.Sim;
using App.Protocol;

namespace App.Tests.Simulation;

/// <summary>The host over a real pipe, in real time.</summary>
public sealed class IpcTests : IAsyncLifetime
{
    private readonly string _pipe = "gm-test-" + Guid.NewGuid().ToString("N")[..8];
    private readonly CancellationTokenSource _stop = new();
    private readonly string _home = Directory.CreateTempSubdirectory("gm-ipc-").FullName;
    private Task _host = Task.CompletedTask;
    private readonly SimUpdates _updates = new("1.4.2", TimeSpan.FromMilliseconds(50), TimeSpan.FromMilliseconds(50));
    private App.Core.Updates.Updater _updater = null!;
    private App.Core.Updates.UpdateChoice? _saved;
    private volatile bool _demoAsked;
    private static CancellationToken Ct => TestContext.Current.CancellationToken;

    public async ValueTask InitializeAsync()
    {
        var world = new SimWorld(TimeProvider.System);
        var platform = SimPlatform.Create(world);
        var store = new SnapshotStore(Path.Combine(_home, "snapshot.json"));
        var engine = new SessionEngine(platform, new DirectSafetyNet(store, platform, NullLog.Instance), new("test"), new(),
            new(WindowClassifier.BuiltInRules()), TimeProvider.System, NullLog.Instance);
        var server = new HostServer(_pipe, "test", platform.Name, engine, [new SimStore(world)], NullLog.Instance, _ =>
        {
            var ui = world.StartProcess("ui");
            return (world.OpenWindow(ui.Pid, "UI").Handle, ui.Pid);
        }, world.Signal, new DiagnosticsExport(new(_home), platform, new(), TimeProvider.System),
            _updater = new(_updates, () => _saved ?? App.Core.Updates.UpdateChoice.Ask, choice => _saved = choice, NullLog.Instance),
            () => _demoAsked = true);
        await server.LoadLibraryAsync(_stop.Token);
        _host = Task.WhenAll(server.RunAsync(_stop.Token), SessionLoop.RunAsync(engine, world.Step, _stop.Token));
    }

    public async ValueTask DisposeAsync()
    {
        await _stop.CancelAsync();
        await _host.WaitAsync(TimeSpan.FromSeconds(10));
        Directory.Delete(_home, recursive: true);
    }

    private Task<HostClient> Connect(Action<HostMessage>? received = null) =>
        HostClient.ConnectAsync(_pipe, "test", 1, TimeSpan.FromSeconds(10), Ct, received);

    [Fact]
    public async Task Updates_wait_for_the_users_yes_and_then_report_each_step()
    {
        var seen = new List<UpdatesChanged>();
        var ready = new TaskCompletionSource();
        await using var client = await Connect(m =>
        {
            if (m is not UpdatesChanged u) return;
            lock (seen) seen.Add(u);
            if (u.Ready) ready.TrySetResult();
        });
        Assert.Equal(["demo", "updates"], client.Welcome.Features);
        var before = Assert.IsType<UpdatesChanged>(await client.SendAsync(new GetUpdates(), Ct));
        Assert.Equal(("ask", "1.4.2", null, false), (before.Choice, before.Current, before.Available, before.Ready));
        // Nothing was asked of anyone yet. Give it time to prove that.
        await Task.Delay(200, Ct);
        Assert.Empty(seen);

        var answer = Assert.IsType<UpdatesChanged>(await client.SendAsync(new ChooseUpdates(true), Ct));
        Assert.Equal("on", answer.Choice);
        await ready.Task.WaitAsync(TimeSpan.FromSeconds(10), Ct);
        Assert.Equal(App.Core.Updates.UpdateChoice.On, _saved);
        lock (seen) Assert.Equal(("on", "1.5.0", true), (seen[^1].Choice, seen[^1].Available, seen[^1].Ready));
        Assert.False(_updates.InstallRequested);
        Assert.True(_updater.InstallOnExit());
        Assert.True(_updates.InstallRequested);
    }

    [Fact]
    public async Task A_no_to_updates_is_remembered_and_nothing_is_looked_up()
    {
        await using var client = await Connect();
        var answer = Assert.IsType<UpdatesChanged>(await client.SendAsync(new ChooseUpdates(false), Ct));
        Assert.Equal(("off", null), (answer.Choice, answer.Available));
        await Task.Delay(300, Ct);
        Assert.Equal(App.Core.Updates.UpdateChoice.Off, _saved);
        Assert.Null(_updater.Status.Available);
        Assert.False(_updater.InstallOnExit());
    }

    [Fact]
    public async Task A_frame_report_is_accepted_and_nonsense_is_refused()
    {
        await using var client = await Connect();
        Assert.IsType<Ack>(await client.SendAsync(new ReportFrames("idle", 600, 0, 16.7, 0.9, 0.2, 60), Ct));
        foreach (var nonsense in new[] { new ReportFrames("whenever", 600, 0, 16.7, 0.9, 0.2, 60), new ReportFrames("idle", -1, 0, 16.7, 0.9, 0.2, 60), new ReportFrames("idle", 600, 0, -16.7, 0.9, 0.2, 60) })
            Assert.StartsWith("invalid", (await Assert.ThrowsAsync<ProtocolException>(() => client.SendAsync(nonsense, Ct))).Message);
        // The connection is still good after a refusal.
        Assert.IsType<Ack>(await client.SendAsync(new ReportFrames("leaving", 10, 1, 33.3, 2, 0.5, 144), Ct));
    }

    [Fact]
    public async Task The_demo_can_be_asked_for_where_the_host_offers_it()
    {
        await using var client = await Connect();
        Assert.IsType<Ack>(await client.SendAsync(new StartDemo(), Ct));
        Assert.True(_demoAsked);
    }

    [Fact]
    public async Task Diagnostics_can_be_previewed_and_written_over_the_pipe()
    {
        await using var client = await Connect();
        var preview = Assert.IsType<DiagnosticsData>(await client.SendAsync(new ExportDiagnostics(Preview: true), Ct));
        Assert.Null(preview.Path);
        Assert.Contains(preview.Entries, e => e is { Name: "system.json", Bytes: > 0, Contains.Length: > 0 });
        Assert.False(Directory.Exists(Path.Combine(_home, "exports")));

        var written = Assert.IsType<DiagnosticsData>(await client.SendAsync(new ExportDiagnostics(Preview: false), Ct));
        Assert.True(File.Exists(written.Path));
        Assert.StartsWith(Path.Combine(_home, "exports"), written.Path);
        Assert.Equal(preview.Entries.Select(e => e.Name), written.Entries.Select(e => e.Name));
    }

    [Fact]
    public async Task Full_launch_over_the_pipe()
    {
        var states = new List<string>();
        var inGame = new TaskCompletionSource();
        await using var client = await Connect(m =>
        {
            if (m is not SessionChanged s) return;
            lock (states) states.Add(s.State);
            if (s.State == "inGame") inGame.TrySetResult();
        });
        Assert.Equal((AppInfo.Name, "simulator"), (client.Welcome.Product, client.Welcome.Platform));
        var library = Assert.IsType<LibraryData>(await client.SendAsync(new GetLibrary(), Ct));
        Assert.Equal(240, library.Games.Count);
        await client.SendAsync(new EnterSession(), Ct);
        await client.SendAsync(new LaunchGame(library.Games[0].Id), Ct);
        await inGame.Task.WaitAsync(TimeSpan.FromSeconds(20), Ct);
        lock (states) Assert.Contains("launching", states);
        await client.SendAsync(new ExitSession(), Ct);
    }

    [Fact]
    public async Task Invalid_requests_are_refused_and_the_connection_survives()
    {
        await using var client = await Connect();
        foreach (var bad in new Request[] { new LaunchGame("nope"), new LaunchGame(new('x', 5000)), new ChooseLaunch("format"), new SimControl("nope") })
            await Assert.ThrowsAsync<ProtocolException>(() => client.SendAsync(bad, Ct));
        Assert.IsType<Ack>(await client.SendAsync(new SimControl(SimScenarios.Crash), Ct));
    }

    [Fact]
    public async Task Hello_must_come_first_and_match_the_version()
    {
        foreach (var first in new Request[] { new ExitSession { Seq = 1 }, new Hello(999, "old", 1, 0) { Seq = 1 } })
        {
            await using var pipe = new NamedPipeClientStream(".", _pipe, PipeDirection.InOut, PipeOptions.Asynchronous);
            await pipe.ConnectAsync(10_000, Ct);
            await Frames.WriteAsync(pipe, first, ProtocolJson.Default.Request, Ct);
            var reply = await Frames.ReadAsync(pipe, ProtocolJson.Default.HostMessage, ProtocolInfo.MaxEventBytes, Ct);
            Assert.Equal("protocol", Assert.IsType<Failure>(reply).Code);
            Assert.Null(await Frames.ReadAsync(pipe, ProtocolJson.Default.HostMessage, ProtocolInfo.MaxEventBytes, Ct));
        }
    }

    [Fact]
    public async Task Garbage_only_ends_its_own_connection()
    {
        await using var good = await Connect();
        await using (var pipe = new NamedPipeClientStream(".", _pipe, PipeDirection.InOut, PipeOptions.Asynchronous))
        {
            await pipe.ConnectAsync(10_000, Ct);
            // The host may hang up while the rest is still being written. That is the expected outcome.
            try
            {
                await pipe.WriteAsync(new byte[] { 255, 255, 255, 255, 1, 2, 3 }, Ct);
                Assert.Equal("protocol", Assert.IsType<Failure>(
                    await Frames.ReadAsync(pipe, ProtocolJson.Default.HostMessage, ProtocolInfo.MaxEventBytes, Ct)).Code);
            }
            catch (IOException) { }
        }
        Assert.IsType<LibraryData>(await good.SendAsync(new GetLibrary(), Ct));
    }
}
