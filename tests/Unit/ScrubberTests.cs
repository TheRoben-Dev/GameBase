using App.Core.Diagnostics;

namespace App.Tests.Unit;

public class ScrubberTests
{
    private static readonly Scrubber Scrub = new("Roberta", "LIVINGROOM-PC", ["s3cr3t-value-from-the-store"]);

    [Theory]
    [InlineData(@"C:\Users\Roberta\AppData\Local\GameMode\logs", @"C:\Users\<user>\AppData\Local\GameMode\logs")]
    [InlineData(@"c:\users\anna maria\Saved Games\x.sav", @"c:\users\<user>\Saved Games\x.sav")]
    [InlineData("""{"path":"C:\\Users\\Jo\\Desktop\\game.exe"}""", """{"path":"C:\\Users\\<user>\\Desktop\\game.exe"}""")]
    [InlineData("D:/Users/Jo/Games/x.exe", "D:/Users/<user>/Games/x.exe")]
    [InlineData(@"C:\Users\Jo", @"C:\Users\<user>")]
    [InlineData(@"C:\Documents and Settings\Jo\x", @"C:\Documents and Settings\<user>\x")]
    [InlineData("/home/jo/.local/share/GameMode", "/home/<user>/.local/share/GameMode")]
    [InlineData("/Users/jo/Library/x", "/Users/<user>/Library/x")]
    public void The_user_part_of_folder_paths_goes(string text, string expected) => Assert.Equal(expected, Scrub.Clean(text));

    [Theory]
    [InlineData(@"C:\Users\Public\Documents\x")]
    [InlineData(@"C:\Users\Default\x")]
    [InlineData(@"C:\Program Files (x86)\Steam\steamapps\common\Game\game.exe")]
    [InlineData("https://example.com/home/page")]
    [InlineData("""{"t":"2026-01-01T00:00:00.000Z","session":"a1b2c3d4e5f6","event":"game.phase","phase":"Running"}""")]
    [InlineData("""{"flags":{"input.blockKeys":"on","input.exitShortcut":"ctrl+alt+backspace"}}""")]
    [InlineData("51000000-0000-4000-8000-000000000001")]
    [InlineData("""{"processName":"5000","className":"SimGame","title":"Hollow Harbor","pid":10000001}""")]
    public void Ordinary_text_stays(string text) => Assert.Equal(text, Scrub.Clean(text));

    [Theory]
    [InlineData("Welcome back, Roberta!", "Welcome back, <user>!")]
    [InlineData("owner=ROBERTA;", "owner=<user>;")]
    [InlineData(@"\\LIVINGROOM-PC\share", @"\\<pc>\share")]
    [InlineData("Robertas and Robertaville", "Robertas and Robertaville")]
    public void The_user_and_pc_names_go_as_whole_words(string text, string expected) => Assert.Equal(expected, Scrub.Clean(text));

    [Theory]
    [InlineData("""{"apiKey":"0123456789ABCDEF0123456789ABCDEF"}""")]
    [InlineData("https://api.steampowered.com/IPlayerService/GetOwnedGames/v1/?key=0123456789ABCDEF0123456789ABCDEF&steamid=1")]
    [InlineData("the key is 0123456789abcdef0123456789abcdef here")]
    [InlineData("Authorization: Bearer abcDEF123456_-.xyz")]
    [InlineData("access_token=ya29.a0AfH6SMBx-long-token-value")]
    [InlineData("""{"refreshToken": "1//0gabcdefghijkl"}""")]
    [InlineData("password: hunter2hunter2")]
    [InlineData("eyJhbGciOiJIUzI1NiJ9.eyJzdWIiOiIxMjM0NTY3ODkwIn0.SflKxwRJSMeKKF2QT4fwpMeJf36POk6yJV_adQssw5c")]
    [InlineData("it leaked: s3cr3t-value-from-the-store, sadly")]
    [InlineData("steamLoginSecure=76561198000000000%7C%7CeyAidHlwIjogIkpXVCIgfQ")]
    public void Keys_and_tokens_go(string text)
    {
        var cleaned = Scrub.Clean(text);
        Assert.Contains(Scrubber.Removed, cleaned);
        foreach (var secret in (string[])["0123456789ABCDEF0123456789ABCDEF", "0123456789abcdef0123456789abcdef", "abcDEF123456", "ya29", "1//0g", "hunter2",
            "eyJhbGci", "s3cr3t", "eyAidHlwIjog"])
            Assert.DoesNotContain(secret, cleaned);
    }

    [Fact]
    public void Account_identifiers_and_mail_addresses_go()
    {
        Assert.Equal("owner <sid> wrote to <email>", Scrub.Clean("owner S-1-5-21-1004336348-1177238915-682003330-1001 wrote to some.one+tag@example.co.uk"));
        // Well-known identifiers name no one.
        Assert.Equal("S-1-5-18 and S-1-5-32-544", Scrub.Clean("S-1-5-18 and S-1-5-32-544"));
    }

    [Fact]
    public void Short_names_are_only_removed_from_paths()
    {
        var scrub = new Scrubber("al", "pc");
        Assert.Equal(@"normal text, also in C:\Users\<user>\x", scrub.Clean(@"normal text, also in C:\Users\al\x"));
    }

    [Fact]
    public void Cleaning_twice_changes_nothing_more()
    {
        var once = Scrub.Clean(@"C:\Users\Roberta\x key=0123456789ABCDEF0123456789ABCDEF Bearer abcdefgh12345678");
        Assert.Equal(once, Scrub.Clean(once));
    }
}
