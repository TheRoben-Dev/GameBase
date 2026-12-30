using Windows.Win32;
using Windows.Win32.Foundation;
using Windows.Win32.Storage.FileSystem;
using Windows.Win32.System.Console;
using Windows.Win32.UI.WindowsAndMessaging;

namespace App.Platform.Windows;

/// <summary>Plain message windows, for the rare moment when something must be said and there is no UI to say it.</summary>
public static class UserNotice
{
    /// <summary>
    /// True when nobody could read what the program prints: no console window, and its error output goes nowhere.
    /// A program started from a terminal or by a test prints instead of opening a window.
    /// </summary>
    public static bool NobodyReadsOutput => PInvoke.GetConsoleWindow().IsNull && GoesNowhere(STD_HANDLE.STD_ERROR_HANDLE);

    private static unsafe bool GoesNowhere(STD_HANDLE which)
    {
        var handle = PInvoke.GetStdHandle(which);
        return handle == HANDLE.Null || handle.Value == (void*)-1 || PInvoke.GetFileType(handle) == FILE_TYPE.FILE_TYPE_UNKNOWN;
    }

    private const uint AttachParentProcess = unchecked((uint)-1);

    /// <summary>Shows the message and waits until the user closes it.</summary>
    public static void Show(string title, string message) =>
        PInvoke.MessageBox(HWND.Null, message, title, MESSAGEBOX_STYLE.MB_OK | MESSAGEBOX_STYLE.MB_ICONWARNING | MESSAGEBOX_STYLE.MB_SETFOREGROUND);

    /// <summary>
    /// Lets a program without a console of its own print into the terminal it was started from. Needed because the
    /// installed Host is built without a console window. https://learn.microsoft.com/windows/console/attachconsole
    /// </summary>
    public static void UseParentConsole()
    {
        if (!PInvoke.GetConsoleWindow().IsNull) return;
        // Output that was sent to a file or to another program stays exactly as it is.
        bool noOut = GoesNowhere(STD_HANDLE.STD_OUTPUT_HANDLE), noError = GoesNowhere(STD_HANDLE.STD_ERROR_HANDLE);
        if (!noOut && !noError) return;
        if (!PInvoke.AttachConsole(AttachParentProcess)) return;
        // The process was started without output handles, so the console is opened by its name.
        var console = PInvoke.CreateFile("CONOUT$", 0xC0000000 /* read and write */,
            FILE_SHARE_MODE.FILE_SHARE_READ | FILE_SHARE_MODE.FILE_SHARE_WRITE, null, FILE_CREATION_DISPOSITION.OPEN_EXISTING, 0, null);
        if (console.IsInvalid) return;
        var writer = new StreamWriter(new FileStream(console, FileAccess.Write)) { AutoFlush = true };
        if (noOut) Console.SetOut(writer);
        if (noError) Console.SetError(writer);
    }
}
