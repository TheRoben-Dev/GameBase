// A small popup that takes focus again whenever it loses it. Usage: FocusThief [--steals N]
var steals = Array.IndexOf(args, "--steals") is >= 0 and var i ? int.Parse(args[i + 1]) : 1;
using var form = new Form { Text = "Update available", Width = 480, Height = 320, StartPosition = FormStartPosition.CenterScreen };
using var timer = new System.Windows.Forms.Timer { Interval = 100 };
timer.Tick += (_, _) => { timer.Stop(); form.Activate(); };
form.Deactivate += (_, _) => { if (steals-- > 0) timer.Start(); };
using var end = new System.Windows.Forms.Timer { Interval = 60_000 };
end.Tick += (_, _) => form.Close();
end.Start();
Application.Run(form);
