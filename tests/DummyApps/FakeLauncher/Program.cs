// Starts the program given as arguments, then exits, as store launchers do.
// Usage: FakeLauncher PROGRAM [ARGS]
//        FakeLauncher --wait-click [--no-activate] PROGRAM [ARGS]
// With --wait-click it shows a window with a Play button first and starts the program only when that is pressed,
// like launchers that stop for an update notice or a choice. --no-activate opens that window without taking focus.
//        FakeLauncher --ask-name FILE PROGRAM [ARGS]
// With --ask-name it shows a window with a text box, like a launcher that wants a sign-in. Enter writes what the box
// holds into FILE and starts the program.
using System.Diagnostics;

if (args.Length > 2 && args[0] == "--ask-name")
{
    using var form = new LauncherForm(false) { Text = "Fake Launcher sign-in", Width = 640, Height = 200, StartPosition = FormStartPosition.CenterScreen };
    var name = new TextBox { Dock = DockStyle.Top };
    var go = new Button { Text = "Sign in", Dock = DockStyle.Bottom };
    go.Click += (_, _) =>
    {
        File.WriteAllText(args[1], name.Text);
        Process.Start(new ProcessStartInfo(args[2], args[3..]) { UseShellExecute = false });
        form.Close();
    };
    form.Controls.Add(name);
    form.Controls.Add(go);
    form.AcceptButton = go;
    form.Shown += (_, _) => name.Focus();
    Application.Run(form);
    return;
}

if (args.Length > 0 && args[0] == "--wait-click")
{
    var rest = args[1..];
    var quiet = rest.Length > 0 && rest[0] == "--no-activate";
    if (quiet) rest = rest[1..];
    using var form = new LauncherForm(quiet) { Text = "Fake Launcher", Width = 640, Height = 360, StartPosition = FormStartPosition.CenterScreen };
    var play = new Button { Text = "Play", Dock = DockStyle.Fill };
    play.Click += (_, _) =>
    {
        Process.Start(new ProcessStartInfo(rest[0], rest[1..]) { UseShellExecute = false });
        form.Close();
    };
    form.Controls.Add(play);
    form.AcceptButton = play;
    Application.Run(form);
    return;
}

Thread.Sleep(300);
Process.Start(new ProcessStartInfo(args[0], args[1..]) { UseShellExecute = false });
Thread.Sleep(300);

internal sealed class LauncherForm(bool quiet) : Form
{
    protected override bool ShowWithoutActivation => quiet;
}
