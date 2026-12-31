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

    /// <summary>
    /// The client writes its folder to HKCU\Software\Valve\Steam ("SteamPath", with forward slashes) each time
    /// it starts. The installer's own entry under HKLM is the fallback for a client that never ran for this user.
    /// </summary>
    public string? InstallFolder
    {
        get
        {
            foreach (var (hive, path, name) in new[]
            {
                (Registry.CurrentUser, @"Software\Valve\Steam", "SteamPath"),
                (Registry.LocalMachine, @"SOFTWARE\WOW6432Node\Valve\Steam", "InstallPath"),
                (Registry.LocalMachine, @"SOFTWARE\Valve\Steam", "InstallPath"),
            })
            {
                try
                {
                    using var key = hive.OpenSubKey(path);
                    if (key?.GetValue(name) is not string folder || string.IsNullOrWhiteSpace(folder)) continue;
                    folder = Path.GetFullPath(folder.Replace('/', '\\'));
                    if (File.Exists(Path.Combine(folder, "steam.exe"))) return folder;
                }
                catch (Exception e) when (e is System.Security.SecurityException or UnauthorizedAccessException or IOException or ArgumentException or NotSupportedException) { }
            }
            return null;
        }
    }

    /// <summary>The client keeps its process id under ActiveProcess while it runs, and leaves the old one there after a crash.</summary>
    public bool ClientRunning
    {
        get
        {
            try
            {
                using var key = Registry.CurrentUser.OpenSubKey(@"Software\Valve\Steam\ActiveProcess");
                if (key?.GetValue("pid") is not int pid || pid <= 0) return false;
                using var process = Process.GetProcessById(pid);
                return !process.HasExited && process.ProcessName.StartsWith("steam", StringComparison.OrdinalIgnoreCase);
            }
            catch (Exception e) when (e is ArgumentException or InvalidOperationException or System.ComponentModel.Win32Exception or System.Security.SecurityException) { return false; }
        }
    }

    public bool StartSilently() => Start("-silent");

    /// <summary>
    /// Asks the running client to end, with the client's own "-shutdown" option
    /// (https://developer.valvesoftware.com/wiki/Command_line_options_(Steam): "Shuts down (exits) Steam"), and waits for it to be gone.
    /// </summary>
    /// <param name="desktop">The session desktop the client runs on, or null for the desktop of this process.</param>
    public bool Shutdown(string? desktop, TimeSpan patience)
    {
        if (!ClientRunning) return true;
        if (desktop is null) { if (!Start("-shutdown")) return false; }
        else
        {
            if (InstallFolder is not { } folder) return false;
            SessionDesktop.Start(desktop, Path.Combine(folder, "steam.exe"), ["-shutdown"], null).Process.Dispose();
        }
        var until = Environment.TickCount64 + (long)patience.TotalMilliseconds;
        while (ClientRunning && Environment.TickCount64 < until) Thread.Sleep(250);
        return !ClientRunning;
    }

    public bool Open(string address, bool throughShell)
    {
        if (!SteamLinks.IsValid(address)) return false;
        if (!throughShell) return Start(address);
        try
        {
            // Windows starts whatever is registered for steam://, which is the client: "steam.exe" -- "%1".
            using var process = Process.Start(new ProcessStartInfo(address) { UseShellExecute = true });
            return true;
        }
        catch (Exception e) when (e is System.ComponentModel.Win32Exception or InvalidOperationException or FileNotFoundException) { return false; }
    }

    // A second steam.exe hands its arguments to the running client and ends; with no client running it becomes the client.
    private bool Start(string argument)
    {
        if (InstallFolder is not { } folder) return false;
        try
        {
            var start = new ProcessStartInfo(Path.Combine(folder, "steam.exe")) { UseShellExecute = false, WorkingDirectory = folder };
            start.ArgumentList.Add(argument);
            using var process = Process.Start(start);
            return process is not null;
        }
        catch (Exception e) when (e is System.ComponentModel.Win32Exception or InvalidOperationException or FileNotFoundException) { return false; }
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

    /// <summary>
    /// PowerDuplicateScheme copies the plan under our own id, PowerWriteACValueIndex and PowerWriteDCValueIndex set
    /// "maximum processor state" (a percentage) in the copy, and the copy becomes the active plan. The plan it was
    /// copied from is not changed.
    /// </summary>
    public unsafe bool ActivateLimited(Guid basePlan, int maxProcessorPercent)
    {
        if (basePlan == PowerLimit.Plan || maxProcessorPercent is < PowerLimit.Least or > 100) return false;
        // The copy can't be replaced while it is the active plan.
        if (ActivePlan == PowerLimit.Plan && !SetActivePlan(basePlan)) return false;
        PInvoke.PowerDeleteScheme(null, PowerLimit.Plan);
        var id = PowerLimit.Plan;
        var target = &id;
        if (PInvoke.PowerDuplicateScheme(null, basePlan, ref target) != WIN32_ERROR.ERROR_SUCCESS) return false;
        var name = System.Text.Encoding.Unicode.GetBytes($"{App.Core.AppInfo.Name}: processor limited to {maxProcessorPercent} %\0");
        PInvoke.PowerWriteFriendlyName(null, PowerLimit.Plan, null, null, name);
        var percent = (uint)maxProcessorPercent;
        // Both answer zero for success; the metadata gives one of them as a plain number.
        var written = (uint)PInvoke.PowerWriteACValueIndex(null, PowerLimit.Plan, PInvoke.GUID_PROCESSOR_SETTINGS_SUBGROUP, PInvoke.GUID_PROCESSOR_THROTTLE_MAXIMUM, percent) == 0
            && (uint)PInvoke.PowerWriteDCValueIndex(null, PowerLimit.Plan, PInvoke.GUID_PROCESSOR_SETTINGS_SUBGROUP, PInvoke.GUID_PROCESSOR_THROTTLE_MAXIMUM, percent) == 0;
        if (written && SetActivePlan(PowerLimit.Plan)) return true;
        // Half done is not left behind.
        PInvoke.PowerDeleteScheme(null, PowerLimit.Plan);
        return false;
    }

    public void RemoveLimited()
    {
        if (ActivePlan != PowerLimit.Plan) PInvoke.PowerDeleteScheme(null, PowerLimit.Plan);
    }

    /// <summary>The "maximum processor state" of a plan on mains power, in percent. For checks.</summary>
    public static uint? MaxProcessorPercent(Guid plan) =>
        PInvoke.PowerReadACValueIndex(null, plan, PInvoke.GUID_PROCESSOR_SETTINGS_SUBGROUP, PInvoke.GUID_PROCESSOR_THROTTLE_MAXIMUM, out var percent) == WIN32_ERROR.ERROR_SUCCESS ? percent : null;

    /// <summary>PowerEnumerate with ACCESS_SCHEME lists the plans one index at a time; PowerReadFriendlyName gives each its name as Windows shows it.</summary>
    public IReadOnlyList<PowerPlan> Plans()
    {
        var plans = new List<PowerPlan>();
        Span<byte> raw = stackalloc byte[16];
        for (uint i = 0; i < 64; i++)
        {
            var size = (uint)raw.Length;
            if (PInvoke.PowerEnumerate(null, null, null, global::Windows.Win32.System.Power.POWER_DATA_ACCESSOR.ACCESS_SCHEME, i, raw, ref size) != WIN32_ERROR.ERROR_SUCCESS) break;
            var id = new Guid(raw);
            // The name comes as wide characters; the size is in bytes and counts the closing zero.
            uint bytes = 0;
            PInvoke.PowerReadFriendlyName(null, id, null, null, default, ref bytes);
            var name = "";
            if (bytes is > 0 and < 2048)
            {
                var buffer = new byte[bytes];
                if (PInvoke.PowerReadFriendlyName(null, id, null, null, buffer, ref bytes) == WIN32_ERROR.ERROR_SUCCESS)
                    name = System.Text.Encoding.Unicode.GetString(buffer, 0, (int)Math.Min(bytes, (uint)buffer.Length)).TrimEnd('\0').Trim();
            }
            plans.Add(new(id, name.Length > 0 ? name : "Power plan " + (plans.Count + 1)));
        }
        return plans;
    }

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

/// <summary>
/// The master volume of the default playback device, through Core Audio's endpoint volume (the same control the
/// volume keys and the taskbar's slider change). The device is looked up on every call, because the default
/// device changes when a headset or a TV is plugged in.
/// </summary>
public sealed class AudioControl : IAudioControl
{
    public unsafe AudioLevel? Read() => With<AudioLevel?>(volume =>
    {
        volume.GetMasterVolumeLevelScalar(out var level);
        BOOL muted;
        volume.GetMute(&muted);
        return new AudioLevel(Math.Clamp(level, 0, 1), muted);
    });

    public unsafe bool Set(float level) => With<bool?>(volume =>
    {
        if (!float.IsFinite(level)) return false;
        volume.SetMasterVolumeLevelScalar(Math.Clamp(level, 0, 1), null);
        if (level > 0) volume.SetMute(false, null);
        return true;
    }) ?? false;

    private static unsafe T? With<T>(Func<global::Windows.Win32.Media.Audio.Endpoints.IAudioEndpointVolume, T?> use)
    {
        object? enumerator = null, device = null, endpoint = null;
        try
        {
            enumerator = new global::Windows.Win32.Media.Audio.MMDeviceEnumerator();
            ((global::Windows.Win32.Media.Audio.IMMDeviceEnumerator)enumerator).GetDefaultAudioEndpoint(
                global::Windows.Win32.Media.Audio.EDataFlow.eRender, global::Windows.Win32.Media.Audio.ERole.eMultimedia, out var found);
            device = found;
            var iid = typeof(global::Windows.Win32.Media.Audio.Endpoints.IAudioEndpointVolume).GUID;
            found.Activate(&iid, global::Windows.Win32.System.Com.CLSCTX.CLSCTX_ALL, null, out endpoint);
            return use((global::Windows.Win32.Media.Audio.Endpoints.IAudioEndpointVolume)endpoint);
        }
        // No playback device at all (a PC with nothing plugged in, a server) answers "element not found".
        catch (Exception e) when (e is System.Runtime.InteropServices.COMException or InvalidCastException or NotSupportedException or UnauthorizedAccessException) { return default; }
        finally
        {
            foreach (var o in new[] { endpoint, device, enumerator })
                if (o is not null && System.Runtime.InteropServices.Marshal.IsComObject(o)) System.Runtime.InteropServices.Marshal.ReleaseComObject(o);
        }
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
    public static PlatformServices Create(string dataFolder)
    {
        var strict = SessionDesktop.IsOurs(SessionDesktop.Own());
        return new("windows", new ForegroundGuard(new(FocusHelperClient.DefaultPath)), new ProcessTracker(), new SteamRuntime(),
            Shell(), new DisplayController(), new PowerController(), new SecretStore(Path.Combine(dataFolder, "secrets")), new NetworkStatus(), new InputGuard(), new SystemInfo())
        {
            Elevated = Elevation.IsElevated(), Audio = new AudioControl(), Registry = new RegistryReader(), Apps = new PackagedApps(),
            Programs = App.Core.Stores.StartMenuList.ForThisPc(), SessionDesktop = strict, StrictProbe = new SessionDesktopProbe(),
        };
    }

    /// <summary>
    /// The shell as this process has to treat it. A process that was started on a session desktop (strict mode)
    /// shows and leaves that desktop; every other one closes and starts Explorer.
    /// </summary>
    public static IShellController Shell() => SessionDesktop.IsOurs(SessionDesktop.Own()) ? new SessionDesktopShell() : new ShellController();
}
