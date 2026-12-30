// Starts the program given as arguments, then exits, as store launchers do. Usage: FakeLauncher PROGRAM [ARGS]
using System.Diagnostics;

Thread.Sleep(300);
Process.Start(new ProcessStartInfo(args[0], args[1..]) { UseShellExecute = false });
Thread.Sleep(300);
