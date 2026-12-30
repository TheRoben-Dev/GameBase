using System.Diagnostics;
using System.Net.NetworkInformation;
using System.Security.Cryptography;
using System.Text;
using App.Core.Platform;
using Microsoft.Win32;
using Windows.Win32;
using Windows.Win32.Foundation;
using Windows.Win32.Graphics.Gdi;
using Windows.Win32.Security;

namespace App.Platform.Windows;

public sealed class SteamRuntime : ISteamRuntime
{
    public uint? RunningAppId
    {
        get
        {
            using var key = Registry.CurrentUser.OpenSubKey(@"Software\Valve\Steam");
            return key?.GetValue("RunningAppID") is int id ? unchecked((uint)id) : null;
        }
    }
}

public sealed class PowerController : IPowerController
{
    public unsafe Guid? ActivePlan
    {
        get
        {
            Guid* plan;
            if (PInvoke.PowerGetActiveScheme(null, out plan) != WIN32_ERROR.ERROR_SUCCESS) return null;
            try { return *plan; }
            finally { PInvoke.LocalFree((HLOCAL)plan); }
        }
    }

    public bool SetActivePlan(Guid plan) => PInvoke.PowerSetActiveScheme(null, plan) == WIN32_ERROR.ERROR_SUCCESS;

    public void Perform(PowerAction action)
    {
        if (action == PowerAction.Sleep) { PInvoke.SetSuspendState(false, false, false); return; }
        // shutdown.exe asks for the needed privilege itself and lets apps save their data.
        Process.Start(new ProcessStartInfo(Path.Combine(Environment.SystemDirectory, "shutdown.exe"))
        { UseShellExecute = false, CreateNoWindow = true, ArgumentList = { action == PowerAction.Restart ? "/r" : "/s", "/t", "0" } })?.Dispose();
    }
}

/// <summary>One DPAPI-encrypted file per secret, readable only by the current Windows user.</summary>
public sealed class SecretStore(string directory) : ISecretStore
{
    private string PathOf(string name) => name.Length > 0 && name.All(c => char.IsAsciiLetterOrDigit(c) || c is '-' or '_')
        ? Path.Combine(directory, name + ".bin") : throw new ArgumentException("Invalid secret name", nameof(name));

    public void Set(string name, string secret)
    {
        var path = PathOf(name);
        Directory.CreateDirectory(directory);
        var temporary = path + ".tmp";
        File.WriteAllBytes(temporary, ProtectedData.Protect(Encoding.UTF8.GetBytes(secret), Encoding.UTF8.GetBytes(name), DataProtectionScope.CurrentUser));
        File.Move(temporary, path, overwrite: true);
    }

    public string? Get(string name)
    {
        try { return Encoding.UTF8.GetString(ProtectedData.Unprotect(File.ReadAllBytes(PathOf(name)), Encoding.UTF8.GetBytes(name), DataProtectionScope.CurrentUser)); }
        catch (Exception e) when (e is IOException or CryptographicException) { return null; }
    }

    public void Delete(string name) => File.Delete(PathOf(name));

    public IReadOnlyList<string> Names => Directory.Exists(directory)
        ? [.. Directory.EnumerateFiles(directory, "*.bin").Select(f => Path.GetFileNameWithoutExtension(f)!)] : [];
}

/// <summary>Read from the registry and the display list, without WMI: both are there on every Windows and answer at once.</summary>
public sealed class SystemInfo : ISystemInfo
{
    public unsafe SystemSummary Describe()
    {
        using var windows = Registry.LocalMachine.OpenSubKey(@"SOFTWARE\Microsoft\Windows NT\CurrentVersion");
        using var cpu = Registry.LocalMachine.OpenSubKey(@"HARDWARE\DESCRIPTION\System\CentralProcessor\0");
        var build = Environment.OSVersion.Version.Build;
        // The registry still says "Windows 10" on Windows 11. The build number is what tells them apart.
        var product = (windows?.GetValue("ProductName") as string ?? "Windows").Replace("Windows 10", build >= 22000 ? "Windows 11" : "Windows 10");
        var os = $"{product} {windows?.GetValue("DisplayVersion") as string}".Trim();

        var gpus = new List<string>();
        var device = new DISPLAY_DEVICEW { cb = (uint)sizeof(DISPLAY_DEVICEW) };
        for (uint i = 0; PInvoke.EnumDisplayDevices(null, i, ref device, 0); i++)
        {
            var name = device.DeviceString.ToString();
            if (name.Length > 0 && !gpus.Contains(name)) gpus.Add(name);
        }
        return new(os, $"{build}.{windows?.GetValue("UBR") as int? ?? 0}", (cpu?.GetValue("ProcessorNameString") as string ?? "unknown").Trim(),
            Environment.ProcessorCount, GC.GetGCMemoryInfo().TotalAvailableMemoryBytes / (1024 * 1024), gpus);
    }
}

public sealed class NetworkStatus : INetworkStatus
{
    private volatile bool _online = NetworkInterface.GetIsNetworkAvailable();
    public NetworkStatus() => NetworkChange.NetworkAvailabilityChanged += (_, e) => _online = e.IsAvailable;
    public bool IsOnline => _online;
}

public static class Elevation
{
    /// <summary>
    /// True when this process holds the elevated half of a UAC split token, so it has more rights than the desktop.
    /// An account without a split token (standard user, or UAC turned off) is not elevated in this sense.
    /// </summary>
    public static unsafe bool IsElevated()
    {
        if (!PInvoke.OpenProcessToken(PInvoke.GetCurrentProcess_SafeHandle(), TOKEN_ACCESS_MASK.TOKEN_QUERY, out var token)) return false;
        using (token)
        {
            TOKEN_ELEVATION_TYPE type;
            return PInvoke.GetTokenInformation(token, TOKEN_INFORMATION_CLASS.TokenElevationType, &type, sizeof(TOKEN_ELEVATION_TYPE), out _)
                && type == TOKEN_ELEVATION_TYPE.TokenElevationTypeFull;
        }
    }
}

public static class WindowsPlatform
{
    public static PlatformServices Create(string dataFolder) => new("windows", new ForegroundGuard(new(FocusHelperClient.DefaultPath)), new ProcessTracker(), new SteamRuntime(),
        new ShellController(), new DisplayController(), new PowerController(), new SecretStore(Path.Combine(dataFolder, "secrets")), new NetworkStatus(), new InputGuard(), new SystemInfo())
    { Elevated = Elevation.IsElevated() };
}
