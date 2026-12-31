using System.Runtime.InteropServices;
using App.Core.Platform;
using Windows.Win32;
using Windows.Win32.Devices.Display;
using Windows.Win32.Foundation;
using Windows.Win32.Graphics.Gdi;

namespace App.Platform.Windows;

/// <summary>Reads and restores resolution, refresh rate and HDR per display.</summary>
public sealed class DisplayController : IDisplayController
{
    public unsafe IReadOnlyList<DisplayState> Capture()
    {
        var hdr = HdrTargets();
        var result = new List<DisplayState>();
        var device = new DISPLAY_DEVICEW { cb = (uint)sizeof(DISPLAY_DEVICEW) };
        for (uint i = 0; PInvoke.EnumDisplayDevices(null, i, ref device, 0); i++)
        {
            if (!device.StateFlags.HasFlag(DISPLAY_DEVICE_STATE_FLAGS.DISPLAY_DEVICE_ATTACHED_TO_DESKTOP)) continue;
            var name = device.DeviceName.ToString();
            var mode = new DEVMODEW { dmSize = (ushort)sizeof(DEVMODEW) };
            if (!PInvoke.EnumDisplaySettings(name, ENUM_DISPLAY_SETTINGS_MODE.ENUM_CURRENT_SETTINGS, ref mode)) continue;
            result.Add(new(name, (int)mode.dmPelsWidth, (int)mode.dmPelsHeight, (int)mode.dmDisplayFrequency,
                hdr.TryGetValue(name, out var target) ? target.Enabled : null,
                device.StateFlags.HasFlag(DISPLAY_DEVICE_STATE_FLAGS.DISPLAY_DEVICE_PRIMARY_DEVICE)));
        }
        return result;
    }

    /// <summary>
    /// EnumDisplaySettings with a rising mode number lists what the adapter and the monitor both support. The same
    /// size and rate come several times (colour depth, scaling), so they are folded together; interlaced modes are left out.
    /// </summary>
    public unsafe IReadOnlyList<DisplayMode> Modes(string device)
    {
        const uint Interlaced = 0x2; // DM_INTERLACED in dmDisplayFlags
        var result = new HashSet<DisplayMode>();
        var mode = new DEVMODEW { dmSize = (ushort)sizeof(DEVMODEW) };
        for (uint i = 0; i < 4096 && PInvoke.EnumDisplaySettings(device, (ENUM_DISPLAY_SETTINGS_MODE)i, ref mode); i++)
        {
            if (mode.dmBitsPerPel < 32 || ((uint)mode.Anonymous2.dmDisplayFlags & Interlaced) != 0) continue;
            result.Add(new((int)mode.dmPelsWidth, (int)mode.dmPelsHeight, (int)mode.dmDisplayFrequency));
        }
        return [.. result.OrderBy(m => m.Width).ThenBy(m => m.Height).ThenBy(m => m.RefreshHz)];
    }

    /// <summary>Changes only what differs, because every mode change blanks the screen for a moment.</summary>
    public unsafe bool Apply(DisplayState state)
    {
        if (Capture().FirstOrDefault(d => d.Device == state.Device) is not { } now) return false;
        var ok = true;
        if ((now.Width, now.Height, now.RefreshHz) != (state.Width, state.Height, state.RefreshHz))
        {
            var mode = new DEVMODEW
            {
                dmSize = (ushort)sizeof(DEVMODEW), dmPelsWidth = (uint)state.Width, dmPelsHeight = (uint)state.Height, dmDisplayFrequency = (uint)state.RefreshHz,
                dmFields = DEVMODE_FIELD_FLAGS.DM_PELSWIDTH | DEVMODE_FIELD_FLAGS.DM_PELSHEIGHT | DEVMODE_FIELD_FLAGS.DM_DISPLAYFREQUENCY,
            };
            // Without CDS_UPDATEREGISTRY the change is temporary, so even a hard power-off can't make it permanent.
            fixed (char* device = state.Device)
                ok = PInvoke.ChangeDisplaySettingsEx(device, &mode, HWND.Null, 0, null) == DISP_CHANGE.DISP_CHANGE_SUCCESSFUL;
        }
        if (state.Hdr is { } wanted && now.Hdr is { } current && wanted != current && HdrTargets().TryGetValue(state.Device, out var target))
        {
            var request = new DISPLAYCONFIG_SET_ADVANCED_COLOR_STATE { header = target.Header };
            request.header.type = DISPLAYCONFIG_DEVICE_INFO_TYPE.DISPLAYCONFIG_DEVICE_INFO_SET_ADVANCED_COLOR_STATE;
            request.header.size = (uint)sizeof(DISPLAYCONFIG_SET_ADVANCED_COLOR_STATE);
            // enableAdvancedColor is the lowest bit of the union.
            request.Anonymous.value = wanted ? 1u : 0u;
            ok &= PInvoke.DisplayConfigSetDeviceInfo(&request.header) == 0;
        }
        return ok;
    }

    /// <summary>HDR belongs to the display target, so this maps GDI device names to targets that support it.</summary>
    private static unsafe Dictionary<string, (DISPLAYCONFIG_DEVICE_INFO_HEADER Header, bool Enabled)> HdrTargets()
    {
        var result = new Dictionary<string, (DISPLAYCONFIG_DEVICE_INFO_HEADER, bool)>();
        const QUERY_DISPLAY_CONFIG_FLAGS Active = QUERY_DISPLAY_CONFIG_FLAGS.QDC_ONLY_ACTIVE_PATHS;
        if (PInvoke.GetDisplayConfigBufferSizes(Active, out var pathCount, out var modeCount) != WIN32_ERROR.ERROR_SUCCESS || pathCount == 0) return result;
        var paths = new DISPLAYCONFIG_PATH_INFO[pathCount];
        var modes = new DISPLAYCONFIG_MODE_INFO[modeCount];
        fixed (DISPLAYCONFIG_PATH_INFO* p = paths)
        fixed (DISPLAYCONFIG_MODE_INFO* m = modes)
            if (PInvoke.QueryDisplayConfig(Active, &pathCount, p, &modeCount, m, null) != WIN32_ERROR.ERROR_SUCCESS) return result;

        foreach (var path in paths.AsSpan(0, (int)pathCount))
        {
            var source = new DISPLAYCONFIG_SOURCE_DEVICE_NAME();
            source.header.type = DISPLAYCONFIG_DEVICE_INFO_TYPE.DISPLAYCONFIG_DEVICE_INFO_GET_SOURCE_NAME;
            source.header.size = (uint)sizeof(DISPLAYCONFIG_SOURCE_DEVICE_NAME);
            source.header.adapterId = path.sourceInfo.adapterId;
            source.header.id = path.sourceInfo.id;
            var color = new DISPLAYCONFIG_GET_ADVANCED_COLOR_INFO();
            color.header.type = DISPLAYCONFIG_DEVICE_INFO_TYPE.DISPLAYCONFIG_DEVICE_INFO_GET_ADVANCED_COLOR_INFO;
            color.header.size = (uint)sizeof(DISPLAYCONFIG_GET_ADVANCED_COLOR_INFO);
            color.header.adapterId = path.targetInfo.adapterId;
            color.header.id = path.targetInfo.id;
            if (PInvoke.DisplayConfigGetDeviceInfo(&source.header) != 0 || PInvoke.DisplayConfigGetDeviceInfo(&color.header) != 0) continue;
            // Bit 0: supported, bit 1: enabled.
            if ((color.Anonymous.value & 1) != 0)
                result[source.viewGdiDeviceName.ToString()] = (color.header, (color.Anonymous.value & 2) != 0);
        }
        return result;
    }
}
