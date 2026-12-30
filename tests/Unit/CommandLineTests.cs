using App.Core.Platform;

namespace App.Tests.Unit;

public class CommandLineTests
{
    [Theory]
    [InlineData("plain", "plain")]
    [InlineData("", "\"\"")]
    [InlineData("two words", "\"two words\"")]
    [InlineData(@"C:\dir\", @"C:\dir\")]
    [InlineData(@"C:\my dir\", "\"C:\\my dir\\\\\"")]
    [InlineData("say \"hi\"", "\"say \\\"hi\\\"\"")]
    [InlineData("a\\\"b", "\"a\\\\\\\"b\"")]
    public void Quotes_as_windows_expects(string argument, string expected) =>
        Assert.Equal($"\"C:\\a b.exe\" {expected}", CommandLine.Build(@"C:\a b.exe", [argument]));

    [Fact]
    public void Quotes_in_the_program_are_refused() =>
        Assert.Throws<ArgumentException>(() => CommandLine.Build("a\" & calc", []));
}
