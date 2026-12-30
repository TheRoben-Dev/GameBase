using Godot;

namespace App.Ui;

public partial class Main : Node
{
    public override void _Ready()
    {
        GD.Print($"ui ready, protocol {App.Protocol.ProtocolInfo.Version}");
        if (OS.GetCmdlineUserArgs().Contains("--quit")) GetTree().Quit();
    }
}
