using System.Management;
using App.Core.Diagnostics;
using App.Core.Platform;
using Windows.Devices.Radios;
using Windows.Win32;
using Windows.Win32.Devices.Display;
using Windows.Win32.Foundation;
using Windows.Win32.Graphics.Gdi;
using RadioKind = App.Core.Platform.RadioKind;

namespace App.Platform.Windows;

/// <summary>
/// Brightness, Wi-Fi and Bluetooth for the quick menu.
///
/// Brightness has two documented routes, and which one a screen answers to depends on how it is connected. A
/// built-in panel answers WMI (WmiMonitorBrightness and WmiMonitorBrightnessMethods in root\wmi, which Microsoft
/// names as the replacement for the old backlight control codes). A monitor on a cable may answer DDC/CI, through
/// the monitor configuration functions. <paramref name="method"/> picks: auto (WMI first, then DDC/CI), wmi, ddc or off.
///
/// The radios are the ones Windows' own quick settings switch, through Windows.Devices.Radios.
///
/// Reading is slow on some hardware (a monitor answers DDC/CI in tens of milliseconds, sometimes not at all), so
/// <see cref="Read"/> hands out what was last known and looks again in the background.
/// </summary>
/// <param name="radios">False leaves Wi-Fi and Bluetooth alone and unasked.</param>
public sealed class QuickSettings(string method, bool radios, ILog log) : IQuickSettings
{
    private static readonly TimeSpan Fresh = TimeSpan.FromSeconds(3);
    private readonly Lock _gate = new();
    private QuickFacts _known = QuickFacts.None;
    private long _readAt = long.MinValue;
    private int _reading;
    private string? _brightnessBy;

    public QuickFacts Read()
    {
        var age = Environment.TickCount64 - Volatile.Read(ref _readAt);
        if ((_readAt == long.MinValue || age > Fresh.TotalMilliseconds) && Interlocked.Exchange(ref _reading, 1) == 0)
            _ = Task.Run(Refresh);
        lock (_gate) return _known;
    }

    /// <summary>Asks the hardware now and waits for it. For a check; the menu uses <see cref="Read"/>.</summary>
    public QuickFacts ReadNow()
    {
        Refresh();
        lock (_gate) return _known;
    }

    private void Refresh()
    {
        try
        {
            var brightness = ReadBrightness();
            var (wifi, bluetooth) = ReadRadios();
            lock (_gate) _known = new(brightness, wifi, bluetooth);
        }
        catch (Exception e) { log.Warn("quick.read-failed", ("error", e.Message)); }
        finally
        {
            Volatile.Write(ref _readAt, Environment.TickCount64);
            Volatile.Write(ref _reading, 0);
        }
    }

    // Brightness

    private double? ReadBrightness()
    {
        double? level = null;
        var by = "none";
        if (method is "auto" or "wmi" && (level = Try("wmi", WmiRead)) is not null) by = "wmi";
        else if (method is "auto" or "ddc" && (level = Try("ddc", () => Ddc(null))) is not null) by = "ddc";
        // Said once, and again only when it changes: which route this PC's screen answers to.
        if (_brightnessBy != by) log.Info("quick.brightness", ("method", _brightnessBy = by), ("asked", method));
        return level;
    }

    public bool SetBrightness(double level)
    {
        if (!double.IsFinite(level)) return false;
        level = Math.Clamp(level, 0, 1);
        var ok = _brightnessBy switch
        {
            "wmi" => Try("wmi", () => WmiSet(level) ? level : (double?)null) is not null,
            "ddc" => Try("ddc", () => Ddc(level)) is not null,
            _ => false,
        };
        if (ok) lock (_gate) _known = _known with { Brightness = level };
        log.Write(ok ? LogLevel.Info : LogLevel.Warn, "quick.brightness-set", ("ok", ok), ("method", _brightnessBy), ("level", Math.Round(level, 2)));
        return ok;
    }

    private double? Try(string route, Func<double?> act)
    {
        try { return act(); }
        catch (Exception e) when (e is ManagementException or System.Runtime.InteropServices.COMException or UnauthorizedAccessException or InvalidOperationException or InvalidCastException)
        {
            // A PC without a built-in panel answers WMI with "not supported". That is the usual case, not a fault.
            log.Write(LogLevel.Debug, "quick.brightness-route", ("route", route), ("error", e.Message));
            return null;
        }
    }

    private static double? WmiRead()
    {
        using var searcher = new ManagementObjectSearcher(@"root\wmi", "SELECT Active, CurrentBrightness FROM WmiMonitorBrightness");
        using var found = searcher.Get();
        foreach (var o in found)
            using (o)
                if (o["Active"] is true && o["CurrentBrightness"] is byte percent) return Math.Clamp(percent / 100.0, 0, 1);
        return null;
    }

    private static bool WmiSet(double level)
    {
        using var methods = new ManagementClass(@"root\wmi", "WmiMonitorBrightnessMethods", null);
        using var instances = methods.GetInstances();
        var set = false;
        foreach (var o in instances)
            using (o)
                if (o is ManagementObject monitor && o["Active"] is true)
                {
                    // WmiSetBrightness(Timeout in seconds, Brightness in percent). Zero means success.
                    var result = monitor.InvokeMethod("WmiSetBrightness", [(uint)1, (byte)Math.Round(level * 100)]);
                    set |= result is null || Convert.ToUInt32(result, System.Globalization.CultureInfo.InvariantCulture) == 0;
                }
        return set;
    }

    /// <summary>The main monitor over DDC/CI. With a level it sets, without one it reads.</summary>
    /// <returns>The level that holds afterwards, or null when the monitor does not answer.</returns>
    private static unsafe double? Ddc(double? set)
    {
        var monitor = PInvoke.MonitorFromPoint(default, MONITOR_FROM_FLAGS.MONITOR_DEFAULTTOPRIMARY);
        if (monitor.IsNull || !PInvoke.GetNumberOfPhysicalMonitorsFromHMONITOR(monitor, out var count) || count == 0) return null;
        var physical = new PHYSICAL_MONITOR[count];
        if (!PInvoke.GetPhysicalMonitorsFromHMONITOR(monitor, physical)) return null;
        try
        {
            double? result = null;
            foreach (var one in physical)
            {
                uint min, now, max;
                if (PInvoke.GetMonitorBrightness(one.hPhysicalMonitor, &min, &now, &max) == 0 || max <= min) continue;
                if (set is { } level)
                {
                    var wanted = (uint)Math.Round(min + level * (max - min));
                    if (PInvoke.SetMonitorBrightness(one.hPhysicalMonitor, wanted) == 0) continue;
                    now = wanted;
                }
                result ??= Math.Clamp((now - min) / (double)(max - min), 0, 1);
            }
            return result;
        }
        finally { PInvoke.DestroyPhysicalMonitors(physical); }
    }

    // Radios

    private (bool? Wifi, bool? Bluetooth) ReadRadios()
    {
        if (!radios) return (null, null);
        try
        {
            var radios = Radio.GetRadiosAsync().AsTask().GetAwaiter().GetResult();
            return (State(radios, global::Windows.Devices.Radios.RadioKind.WiFi), State(radios, global::Windows.Devices.Radios.RadioKind.Bluetooth));
        }
        catch (Exception e) when (e is not OutOfMemoryException)
        {
            log.Write(LogLevel.Debug, "quick.radios-failed", ("error", e.Message));
            return (null, null);
        }
    }

    /// <summary>On when any radio of the kind is on. A radio that a switch on the device holds off can't be changed, so it is not offered.</summary>
    private static bool? State(IReadOnlyList<Radio> radios, global::Windows.Devices.Radios.RadioKind kind)
    {
        var mine = radios.Where(r => r.Kind == kind && r.State is RadioState.On or RadioState.Off).ToList();
        return mine.Count == 0 ? null : mine.Any(r => r.State == RadioState.On);
    }

    public bool SetRadio(RadioKind kind, bool on)
    {
        if (!radios) return false;
        var ok = false;
        string? problem = null;
        try
        {
            // Windows wants to be asked first. A desktop program is normally allowed without a question to the user.
            var access = Radio.RequestAccessAsync().AsTask().GetAwaiter().GetResult();
            if (access != RadioAccessStatus.Allowed) problem = access.ToString();
            else
            {
                var wanted = kind == RadioKind.Wifi ? global::Windows.Devices.Radios.RadioKind.WiFi : global::Windows.Devices.Radios.RadioKind.Bluetooth;
                var radios = Radio.GetRadiosAsync().AsTask().GetAwaiter().GetResult().Where(r => r.Kind == wanted && r.State is RadioState.On or RadioState.Off).ToList();
                ok = radios.Count > 0;
                foreach (var radio in radios)
                {
                    var answer = radio.SetStateAsync(on ? RadioState.On : RadioState.Off).AsTask().GetAwaiter().GetResult();
                    if (answer != RadioAccessStatus.Allowed) (ok, problem) = (false, answer.ToString());
                }
            }
        }
        catch (Exception e) when (e is not OutOfMemoryException) { problem = e.Message; }
        if (ok) lock (_gate) _known = kind == RadioKind.Wifi ? _known with { Wifi = on } : _known with { Bluetooth = on };
        log.Write(ok ? LogLevel.Info : LogLevel.Warn, "quick.radio-set", ("radio", kind), ("on", on), ("ok", ok), ("problem", problem));
        return ok;
    }
}
