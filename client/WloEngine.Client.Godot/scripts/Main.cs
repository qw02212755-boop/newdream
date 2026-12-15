using Godot;

namespace WloEngine.Client.Godot;

/// <summary>客戶端入口：只負責呈現與輸入，遊戲結果以伺服器事件為準。</summary>
public partial class Main : Node2D
{
    private Label? _status;

    public override void _Ready()
    {
        _status = GetNode<Label>("Status");
        _status.Text = "WloEngine 客戶端骨架：等待連接權威伺服器";
        GD.Print("WloEngine client skeleton ready.");
    }

    public override void _UnhandledInput(InputEvent @event)
    {
        if (@event is InputEventKey { Pressed: true, Keycode: Key.Escape })
            GetTree().Quit();
    }
}
