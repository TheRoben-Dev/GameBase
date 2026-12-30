// A borderless fullscreen window. Usage: FakeGame [--delay MS] [--lifetime MS] [--restart]
// --restart exits after its lifetime and starts itself again once, like games that apply settings.
using System.Diagnostics;

int Value(string name, int fallback) =>
    Array.IndexOf(args, name) is >= 0 and var i && i + 1 < args.Length ? int.Parse(args[i + 1]) : fallback;

Thread.Sleep(Value("--delay", 0));
using var form = new Form
{
    Text = "Fake Game", FormBorderStyle = FormBorderStyle.None, WindowState = FormWindowState.Maximized,
    BackColor = Color.DarkSlateBlue, StartPosition = FormStartPosition.Manual,
};
using var timer = new System.Windows.Forms.Timer { Interval = Math.Max(1, Value("--lifetime", 60_000)) };
timer.Tick += (_, _) => form.Close();
timer.Start();
Application.Run(form);
if (args.Contains("--restart"))
    Process.Start(new ProcessStartInfo(Environment.ProcessPath!, ["--delay", "500", "--lifetime", "60000"]) { UseShellExecute = false });
