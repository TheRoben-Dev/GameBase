using System.Globalization;
using System.Runtime.InteropServices;
using App.Core.Platform;
using Microsoft.Win32;
using Windows.Win32.UI.Shell;

namespace App.Platform.Windows;

/// <summary>Reads the registry and never writes to it.</summary>
public sealed class RegistryReader : IRegistryReader
{
    public IReadOnlyList<string> SubKeys(RegistryRoot root, string path, bool wow32 = false)
    {
        try
        {
            using var key = Open(root, path, wow32);
            return key?.GetSubKeyNames() ?? [];
        }
        catch (Exception e) when (IsRefusal(e)) { return []; }
    }

    public string? Value(RegistryRoot root, string path, string name, bool wow32 = false)
    {
        try
        {
            using var key = Open(root, path, wow32);
            return key?.GetValue(name) switch
            {
                string text => text,
                int number => number.ToString(CultureInfo.InvariantCulture),
                long number => number.ToString(CultureInfo.InvariantCulture),
                _ => null,
            };
        }
        catch (Exception e) when (IsRefusal(e)) { return null; }
    }

    private static RegistryKey? Open(RegistryRoot root, string path, bool wow32)
    {
        using var hive = RegistryKey.OpenBaseKey(root == RegistryRoot.LocalMachine ? RegistryHive.LocalMachine : RegistryHive.CurrentUser,
            wow32 ? RegistryView.Registry32 : RegistryView.Registry64);
        return hive.OpenSubKey(path, writable: false);
    }

    private static bool IsRefusal(Exception e) =>
        e is System.Security.SecurityException or UnauthorizedAccessException or IOException or ArgumentException or ObjectDisposedException;
}

/// <summary>
/// Starts packaged apps the way the Start menu does, through the shell's activation manager.
/// https://learn.microsoft.com/windows/win32/api/shobjidl_core/nn-shobjidl_core-iapplicationactivationmanager
/// </summary>
public sealed class PackagedApps : IPackagedApps
{
    public unsafe int? Activate(string appUserModelId)
    {
        int? result = null;
        // The shell's objects want a thread that is theirs alone, which a thread from the pool is not.
        var thread = new Thread(() =>
        {
            object? manager = null;
            try
            {
                manager = new ApplicationActivationManager();
                fixed (char* id = appUserModelId)
                {
                    ((IApplicationActivationManager)manager).ActivateApplication(id, null, ACTIVATEOPTIONS.AO_NONE, out var pid);
                    result = (int)pid;
                }
            }
            catch (Exception e) when (e is COMException or InvalidCastException or UnauthorizedAccessException or FileNotFoundException or ArgumentException) { }
            finally
            {
                if (manager is not null && Marshal.IsComObject(manager)) Marshal.ReleaseComObject(manager);
            }
        }) { IsBackground = true, Name = "packaged app start" };
        thread.SetApartmentState(ApartmentState.STA);
        thread.Start();
        // Windows answers at once in the good case. A package that hangs while starting must not hang this program.
        return thread.Join(TimeSpan.FromSeconds(20)) ? result : null;
    }
}
