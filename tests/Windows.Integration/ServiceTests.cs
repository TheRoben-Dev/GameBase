using App.Platform.Windows;

namespace App.Tests.Windows;

public class ServiceTests
{
    [Fact]
    public void Secrets_are_encrypted_on_disk()
    {
        var folder = Directory.CreateTempSubdirectory().FullName;
        var store = new SecretStore(folder);
        Assert.Null(store.Get("steam-key"));
        store.Set("steam-key", "ABCDEF-secret");
        Assert.Equal("ABCDEF-secret", store.Get("steam-key"));
        Assert.DoesNotContain("secret", File.ReadAllText(Path.Combine(folder, "steam-key.bin")));
        File.WriteAllBytes(Path.Combine(folder, "steam-key.bin"), [1, 2, 3]);
        Assert.Null(store.Get("steam-key"));
        store.Delete("steam-key");
        Assert.Throws<ArgumentException>(() => store.Set("../escape", "x"));
    }

    [Fact]
    public void Power_plan_can_be_read_and_set_to_itself()
    {
        var power = new PowerController();
        Assert.SkipWhen(power.ActivePlan is null, "The runner has no active power plan");
        Assert.True(power.SetActivePlan(power.ActivePlan!.Value));
    }

    [Fact]
    public void Display_state_is_readable_and_applying_it_changes_nothing()
    {
        var display = new DisplayController();
        var before = display.Capture();
        Assert.SkipWhen(before.Count == 0, "The runner has no display");
        Assert.All(before, d => Assert.True(d is { Width: > 0, Height: > 0 }));
        Assert.All(before, d => Assert.True(display.Apply(d)));
        Assert.Equal(before, display.Capture());
    }

    [Fact]
    public void Steam_state_is_absent_without_steam() => Assert.Null(new SteamRuntime().RunningAppId);
}
