// Shows a window and dies without any cleanup shortly after. Usage: CrashingApp [--after MS]
var after = Array.IndexOf(args, "--after") is >= 0 and var i ? int.Parse(args[i + 1]) : 1000;
using var form = new Form { Text = "About to crash", Width = 800, Height = 600 };
using var timer = new System.Windows.Forms.Timer { Interval = after };
timer.Tick += (_, _) => System.Diagnostics.Process.GetCurrentProcess().Kill();
timer.Start();
Application.Run(form);
