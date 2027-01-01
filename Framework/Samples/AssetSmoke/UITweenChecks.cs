using System;
using DDove.UI;
using Godot;

internal static class UITweenChecks
{
    public static void Run(Node parent)
    {
        var root = new Control();
        var panel = new Control();
        var other = new Control();
        var icon = new TextureRect();
        parent.AddChild(root);
        root.AddChild(panel);
        panel.AddChild(icon);
        parent.AddChild(other);

        var first = panel.CreateUITween();
        first.TweenProperty(icon, "modulate:a", 0.25f, 0.1);
        first.CustomStep(0.2);
        Check(Mathf.IsEqualApprox(icon.Modulate.A, 0.25f) && UITweens.ActiveCount(panel) == 0,
              "Natural completion did not unregister the tween");

        var loop = panel.CreateUITween().SetLoops();
        loop.TweenInterval(1);
        var paused = panel.CreateUITween();
        paused.TweenInterval(1);
        paused.Pause();
        var independent = other.CreateUITween();
        independent.TweenInterval(1);
        root.Hide();
        Check(!loop.IsValid() && !paused.IsValid() && UITweens.ActiveCount(panel) == 0,
              "Ancestor hide left a live tween");
        Check(independent.IsValid(), "Unrelated window stopped");
        try { panel.CreateUITween(); throw new Exception("Hidden window accepted a tween"); }
        catch (InvalidOperationException) { }

        root.Show();
        var replay = panel.CreateUITween();
        replay.TweenInterval(1);
        panel.Hide();
        Check(!replay.IsValid(), "Direct hide did not stop the replay");
        panel.Show();
        var killed = panel.CreateUITween();
        killed.TweenInterval(1);
        killed.Kill();
        var next = panel.CreateUITween();
        next.TweenInterval(1);
        Check(UITweens.ActiveCount(panel) == 1, "Killed tween was retained");
        panel.StopUITweens();
        panel.StopUITweens();
        Check(!next.IsValid() && UITweens.ActiveCount(panel) == 0, "Stop failed");

        var detached = panel.CreateUITween();
        detached.TweenInterval(1);
        root.RemoveChild(panel);
        Check(!detached.IsValid() && UITweens.ActiveCount(panel) == 0, "Detached tween survived");
        root.AddChild(panel);
        var final = panel.CreateUITween();
        final.TweenInterval(1);
        root.Free();
        other.Free();
        Check(!final.IsValid() && !independent.IsValid(), "Destroyed windows retained tweens");
        GD.Print("DDOVE_UI_TWEEN_OK");
    }

    private static void Check(bool ok, string message)
    {
        if (!ok) throw new Exception(message);
    }
}
