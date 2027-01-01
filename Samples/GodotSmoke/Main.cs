using Godot;

public partial class Main : Node
{
    [Signal]
    public delegate void CheckedValueEventHandler(int value);

    public int Counter { get; set; }

    public int Add(int amount) => Counter + amount;

    public static int DoubleValue(int value) => value * 2;

    public override void _Ready()
    {
        int received = 0;
        CheckedValue += value => received = value;
        var script = GetScript().AsGodotObject();
        int initial = script.Call(MethodName.DoubleValue, 20).AsInt32();
        Set(PropertyName.Counter, initial);
        int result = Call(MethodName.Add, 2).AsInt32();
        EmitSignal(SignalName.CheckedValue, result);
        if (Get(PropertyName.Counter).AsInt32() != 40 || result != 42 || received != 42)
        {
            GD.PushError("C# bridge round trip failed");
            GetTree().Quit(1);
            return;
        }
        GD.Print("DDOVE_GODOT_CSHARP_OK");
        GetTree().Quit();
    }
}
