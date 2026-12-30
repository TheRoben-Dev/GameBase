using App.Core;
using App.Core.Focus;

namespace App.Tests.Unit;

public class FocusHelperTests
{
    private static (string[] Answers, List<nint> Focused, int Served) Serve(string requests, bool uiAccess = true, Func<nint, bool>? focus = null)
    {
        var focused = new List<nint>();
        var answers = new StringWriter { NewLine = "\n" };
        var served = FocusHelperProtocol.Serve(new StringReader(requests), answers, uiAccess,
            w => { focused.Add(w); return focus?.Invoke(w) ?? true; });
        return (answers.ToString().Split('\n', StringSplitOptions.RemoveEmptyEntries), focused, served);
    }

    [Fact]
    public void Ping_and_focus_are_answered()
    {
        var (answers, focused, served) = Serve("ping\nfocus 66052\r\nfocus 4294967295\n", focus: w => w == 66052);
        Assert.Equal(["pong uiaccess=1", "ok", "no"], answers);
        Assert.Equal([66052, unchecked((nint)4294967295)], focused);
        Assert.Equal(3, served);
        Assert.Equal(["pong uiaccess=0"], Serve("ping\n", uiAccess: false).Answers);
    }

    [Theory]
    [InlineData("focus")]
    [InlineData("focus ")]
    [InlineData("focus 0")]
    [InlineData("focus -5")]
    [InlineData("focus +5")]
    [InlineData("focus 0x1F")]
    [InlineData("focus 12 34")]
    [InlineData("focus  12")]
    [InlineData("focus 12 ")]
    [InlineData("focus 4294967296")]
    [InlineData("focus 99999999999")]
    [InlineData("focus ١٢٣")]
    [InlineData("FOCUS 12")]
    [InlineData("ping ")]
    [InlineData("run C:\\Windows\\System32\\cmd.exe")]
    [InlineData("close 12")]
    [InlineData("")]
    public void Everything_else_is_refused_and_touches_no_window(string request)
    {
        var (answers, focused, served) = Serve(request + "\n");
        Assert.Equal(["bad"], answers);
        Assert.Empty(focused);
        Assert.Equal(0, served);
    }

    [Fact]
    public void A_few_bad_requests_end_the_helper()
    {
        var (answers, focused, _) = Serve("x\ny\nfocus 12\nz\nfocus 13\nping\n");
        Assert.Equal(["bad", "bad", "ok", "bad"], answers);
        Assert.Equal([12], focused);
    }

    [Fact]
    public void An_overlong_line_ends_the_helper_without_an_answer()
    {
        var (answers, focused, _) = Serve("focus 1" + new string('1', 100_000) + "\nfocus 12\n");
        Assert.Empty(answers);
        Assert.Empty(focused);
    }

    [Fact]
    public void Requests_and_answers_match_what_the_host_sends_and_reads()
    {
        var (answers, focused, _) = Serve($"{FocusHelperProtocol.Ping}\n{FocusHelperProtocol.Focus(0x10204)}\n");
        Assert.True(FocusHelperProtocol.ReadPong(answers[0]));
        Assert.Equal(FocusHelperProtocol.Ok, answers[1]);
        Assert.Equal([0x10204], focused);
        Assert.Null(FocusHelperProtocol.ReadPong("pong"));
        Assert.Null(FocusHelperProtocol.ReadPong(null));
    }

    [Fact]
    public void Only_generated_pipe_names_are_accepted()
    {
        Assert.True(FocusHelperProtocol.IsPipeName(FocusHelperProtocol.NewPipeName()));
        Assert.NotEqual(FocusHelperProtocol.NewPipeName(), FocusHelperProtocol.NewPipeName());
        foreach (var name in (string?[])[null, "", AppInfo.Name, $"{AppInfo.Name}.focus.", $"{AppInfo.Name}.focus.{new string('a', 31)}",
            $"{AppInfo.Name}.focus.{new string('A', 32)}", $"{AppInfo.Name}.focus.{new string('a', 32)}x", $@"..\{AppInfo.Name}.focus.{new string('a', 32)}",
            $@"{AppInfo.Name}.focus.{new string('a', 27)}\..\x", $"Other.focus.{new string('a', 32)}"])
            Assert.False(FocusHelperProtocol.IsPipeName(name), name);
    }
}
