namespace App.Core.Config;

/// <param name="Values">What the settings screen offers, in the order it steps through them.</param>
public sealed record OfferedSetting(FlagDefinition Flag, params string[] Values);

/// <param name="Allowed">The offered values. A value written into config.json by hand may be none of them and is still shown.</param>
public sealed record SettingValue(string Name, string Value, IReadOnlyList<string> Allowed);

/// <summary>
/// The few flags a user changes from the settings screen. Everything else in config.json stays a matter for
/// people who edit that file. Only these names and these values are accepted from the UI, whatever it sends.
/// </summary>
public static class UserSettings
{
    private static readonly string[] OnOff = ["on", "off"];

    public static IReadOnlyList<OfferedSetting> Offered { get; } =
    [
        new(FeatureFlags.SafeMode, OnOff),
        new(FeatureFlags.ExplorerClose, "auto", "hide"),
        new(FeatureFlags.StrictDesktop, OnOff),
        new(FeatureFlags.GuardEnabled, OnOff),
        new(FeatureFlags.BlockKeys, OnOff),
        new(FeatureFlags.SurfaceWindows, OnOff),
        new(FeatureFlags.PointerAuto, OnOff),
        new(FeatureFlags.ReportedPads, OnOff),
        new(FeatureFlags.MenuHoldMs, "0", "400", "600", "1000"),
        new(FeatureFlags.GuideMenu, OnOff),
        // No "off" here: the settings screen must not be able to take away a controller's way out of a frozen game.
        new(FeatureFlags.ExitHoldMs, "2000", "3000", "5000"),
        new(FeatureFlags.SteamStartSilently, OnOff),
        new(FeatureFlags.SteamArtDownload, OnOff),
        new(FeatureFlags.StoreArtDownload, OnOff),
        new(FeatureFlags.GogLaunch, "direct", "galaxy"),
        new(FeatureFlags.FrameRate, "auto", "off"),
        new(FeatureFlags.ProcessorLimit, OnOff),
    ];

    /// <summary>The settings as config.json has them now, which is what the next start will use.</summary>
    /// <param name="safeModeUnlessSet">A session is in safe mode until the user says otherwise. Not so in the simulator, where nothing real can be changed.</param>
    public static IReadOnlyList<SettingValue> Read(string configPath, bool safeModeUnlessSet)
    {
        var flags = FeatureFlags.Load(configPath);
        return
        [
            .. Offered.Select(o => new SettingValue(o.Flag.Name,
                o.Flag == FeatureFlags.SafeMode && !flags.IsSet(o.Flag) ? safeModeUnlessSet ? "on" : "off" : flags.Get(o.Flag), o.Values)),
        ];
    }

    /// <summary>Whether the user ever chose between the full session and safe mode.</summary>
    public static bool SessionDecided(string configPath) => FeatureFlags.Load(configPath).IsSet(FeatureFlags.SafeMode);

    /// <returns>False for a name or a value that is not offered. Nothing is written then.</returns>
    public static bool TrySet(string configPath, string name, string value)
    {
        if (Offered.FirstOrDefault(o => o.Flag.Name == name) is not { } offered || !offered.Values.Contains(value)) return false;
        FeatureFlags.Save(configPath, offered.Flag, value);
        return true;
    }
}
