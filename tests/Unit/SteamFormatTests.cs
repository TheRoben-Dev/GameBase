using App.Core.Platform;
using App.Stores.Steam;

namespace App.Tests.Unit;

public class VdfTests
{
    [Fact]
    public void Reads_nested_blocks_quotes_escapes_and_comments()
    {
        var root = Vdf.Parse("""
            // written by a client
            "AppState"
            {
            	"appid"		"620"
            	"name"		"Portal \"2\""
            	"path"		"D:\\Games\\Steam"
            	unquoted	value
            	"UserConfig"
            	{
            		"language"		"english"
            	}
            	"empty"		""
            }
            """);
        var state = root!["appstate"]!;
        Assert.Equal(620, state.Number("APPID"));
        Assert.Equal("Portal \"2\"", state.Text("name"));
        Assert.Equal(@"D:\Games\Steam", state.Text("path"));
        Assert.Equal("value", state.Text("unquoted"));
        Assert.Equal("english", root.Find("AppState", "UserConfig", "language")!.Value);
        Assert.Equal("", state.Text("empty"));
        Assert.Null(root.Find("AppState", "nothing", "below"));
    }

    [Fact]
    public void Skips_conditions_and_keeps_keys_that_repeat()
    {
        var root = Vdf.Parse("\"a\" { \"k\" \"1\" [$WIN32] \"k\" \"2\" }")!;
        Assert.Equal(["1", "2"], root["a"]!.Children.Select(c => c.Value.Value));
    }

    [Theory]
    [InlineData("\"a\" { \"k\" \"1\"")]        // never closed
    [InlineData("\"a\" { \"k\" \"1\" } }")]    // closed twice
    [InlineData("\"a\" { \"k\" }")]            // a key without a value
    [InlineData("{ }")]                        // a block without a name
    public void Refuses_text_that_is_not_a_complete_file(string text) => Assert.Null(Vdf.Parse(text));

    [Fact]
    public void Refuses_nesting_without_end()
    {
        var deep = string.Concat(Enumerable.Repeat("\"a\" { ", 200)) + string.Concat(Enumerable.Repeat("} ", 200));
        Assert.Null(Vdf.Parse(deep));
        Assert.NotNull(Vdf.Parse(""));
    }
}

public class SteamLinkTests
{
    [Fact]
    public void Every_address_this_program_builds_is_accepted()
    {
        foreach (var action in Enum.GetValues<SteamAction>())
            Assert.True(SteamLinks.IsValid(SteamLinks.For(action, 76561197960269970)), action.ToString());
        Assert.Equal("steam://rungameid/620", SteamLinks.For(SteamAction.Run, 620));
    }

    [Theory]
    [InlineData("steam://rungameid/620 -silent")]
    [InlineData("steam://run/620//-novid/")]
    [InlineData("steam://rungameid/620\n")]
    [InlineData("steam://exit")]
    [InlineData("steam://open/console")]
    [InlineData("https://example.com/steam://rungameid/620")]
    [InlineData("C:\\Windows\\System32\\cmd.exe")]
    [InlineData("steam://rungameid/")]
    [InlineData("")]
    public void Nothing_else_is(string address) => Assert.False(SteamLinks.IsValid(address));
}

public class SteamAppStateTests
{
    private static SteamApp App(int flags, long toDownload = 0, long downloaded = 0, long toStage = 0, long staged = 0) =>
        new(1, "x", "f", (SteamAppFlags)flags, 0, toDownload, downloaded, toStage, staged, null, null, "m");

    [Theory]
    [InlineData(4, SteamInstallState.Ready)]
    [InlineData(6, SteamInstallState.UpdateWaiting)]       // installed, update required
    [InlineData(2, SteamInstallState.UpdateWaiting)]       // queued, nothing there yet
    [InlineData(1026, SteamInstallState.Working)]          // update required and started
    [InlineData(1048578, SteamInstallState.Working)]       // downloading
    [InlineData(518, SteamInstallState.Paused)]            // installed, update required, paused
    [InlineData(36, SteamInstallState.NeedsRepair)]        // installed, files missing
    [InlineData(2052, SteamInstallState.Uninstalling)]
    public void State_follows_the_flags(int flags, SteamInstallState expected) => Assert.Equal(expected, App(flags).State);

    [Fact]
    public void Progress_counts_download_and_installation_and_is_absent_without_numbers()
    {
        Assert.Null(App(4, 100, 100).Progress);
        Assert.Null(App(1026).Progress);
        Assert.Equal(0.25, App(1026, 1000, 500, 1000, 0).Progress);
        Assert.Equal(1, App(1026, 1000, 5000, 1000, 5000).Progress);
    }
}

public class SteamCallBudgetTests
{
    private sealed class Clock : TimeProvider
    {
        public DateTimeOffset Now = new(2026, 12, 30, 23, 59, 0, TimeSpan.Zero);
        public override DateTimeOffset GetUtcNow() => Now;
    }

    [Fact]
    public void Refuses_beyond_the_day_s_allowance_remembers_it_and_starts_afresh_the_next_day()
    {
        var clock = new Clock();
        (string Day, int Count)? stored = null;
        SteamCallBudget New() => new(3, clock, () => stored, (day, count) => stored = (day, count));

        var budget = New();
        Assert.True(budget.TryTake() && budget.TryTake());
        // A restart does not hand out a fresh allowance.
        budget = New();
        Assert.Equal(2, budget.UsedToday);
        Assert.True(budget.TryTake());
        Assert.False(budget.TryTake());
        Assert.Equal(("2026-12-30", 3), stored);

        clock.Now = clock.Now.AddMinutes(2);
        Assert.True(budget.TryTake());
        Assert.Equal(("2026-12-31", 1), stored);
    }

    [Fact]
    public void The_allowance_can_never_be_set_near_steam_s_own_limit()
    {
        Assert.Equal(90_000, new SteamCallBudget(5_000_000, TimeProvider.System, () => null, (_, _) => { }).PerDay);
        Assert.False(new SteamCallBudget(0, TimeProvider.System, () => null, (_, _) => { }).TryTake());
    }
}

public class PaletteFromPictureTests
{
    private static byte[] Picture(int width, int height, Func<int, int, (byte, byte, byte)> color)
    {
        var data = new byte[width * height * 4];
        for (var y = 0; y < height; y++)
            for (var x = 0; x < width; x++)
            {
                var (r, g, b) = color(x, y);
                var i = (y * width + x) * 4;
                (data[i], data[i + 1], data[i + 2], data[i + 3]) = (r, g, b, 255);
            }
        return data;
    }

    [Fact]
    public void A_cover_s_own_colors_set_the_mood_within_readable_lightness()
    {
        // Orange above, blue below, with grey noise that must not wash the colors out.
        var palette = App.Ui.Logic.Palette.FromPicture(Picture(200, 300, (x, y) => (x + y) % 3 == 0 ? ((byte)128, (byte)128, (byte)128) : y < 150 ? ((byte)230, (byte)120, (byte)20) : ((byte)20, (byte)60, (byte)220)), 200, 300);
        var (h1, s1, l1) = App.Ui.Logic.Palette.ToHsl(palette.Primary);
        var (h2, s2, l2) = App.Ui.Logic.Palette.ToHsl(palette.Secondary);
        Assert.InRange(h1, 15, 40);
        Assert.InRange(h2, 215, 240);
        Assert.True(s1 > 0.5f && s2 > 0.5f);
        Assert.InRange(l1, 0.38f, 0.42f);
        Assert.InRange(l2, 0.52f, 0.56f);
        Assert.True(App.Ui.Logic.Palette.ToHsl(palette.Deep).L < 0.1f);
    }

    [Fact]
    public void A_colorless_picture_gets_a_quiet_grey_and_nonsense_gets_the_neutral_palette()
    {
        var grey = App.Ui.Logic.Palette.FromPicture(Picture(64, 64, (x, _) => ((byte)(x * 4), (byte)(x * 4), (byte)(x * 4))), 64, 64);
        Assert.True(App.Ui.Logic.Palette.ToHsl(grey.Primary).S < 0.2f);
        Assert.Equal(App.Ui.Logic.Palette.Neutral, App.Ui.Logic.Palette.FromPicture([1, 2, 3], 10, 10));
        Assert.Equal(App.Ui.Logic.Palette.Neutral, App.Ui.Logic.Palette.FromPicture([], 0, 0));
    }
}
