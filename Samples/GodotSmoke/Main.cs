using Godot;

public partial class Main : Node
{
    public override void _Ready()
    {
        GD.Print("DDOVE_GODOT_CSHARP_OK");
        GetTree().Quit();
    }
}
