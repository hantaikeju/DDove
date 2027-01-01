#nullable enable
using System;
using System.Collections.Generic;
using Godot;

namespace DDove.UI;

/// <summary>Manage native tweens for one visible lifetime of a Control. Main thread only.</summary>
public static class UITweens
{
    private static readonly Dictionary<Control, Window> Windows = new();

    public static Tween CreateUITween(this Control window)
    {
        if (!GodotObject.IsInstanceValid(window) || !window.IsInsideTree() ||
            !window.IsVisibleInTree() || window.IsQueuedForDeletion())
            throw new InvalidOperationException("Create a UI tween on a visible window in the scene tree.");

        if (!Windows.TryGetValue(window, out var group))
        {
            group = new Window(window);
            Windows.Add(window, group);
        }
        return group.Create();
    }

    public static void StopUITweens(this Control window)
    {
        if (Windows.TryGetValue(window, out var group)) group.Stop();
    }

    internal static int ActiveCount(Control window) =>
        Windows.TryGetValue(window, out var group) ? group.Count : 0;

    private sealed class Window
    {
        private readonly Control _owner;
        private readonly Dictionary<Tween, Action> _active = new();
        public int Count => _active.Count;

        public Window(Control owner)
        {
            _owner = owner;
            owner.VisibilityChanged += OnVisibilityChanged;
            owner.TreeExiting += Stop;
        }

        public Tween Create()
        {
            // Native Kill() skips Finished. Prune on demand without a per-frame driver.
            foreach (var (previous, handler) in _active)
            {
                if (previous.IsValid()) continue;
                previous.Finished -= handler;
                _active.Remove(previous);
            }

            var tween = _owner.CreateTween();
            void OnFinished()
            {
                tween.Finished -= OnFinished;
                _active.Remove(tween);
                if (_active.Count == 0) Detach();
            }
            _active.Add(tween, OnFinished);
            tween.Finished += OnFinished;
            return tween;
        }

        private void OnVisibilityChanged()
        {
            if (!_owner.IsVisibleInTree()) Stop();
        }

        public void Stop()
        {
            Detach();
            foreach (var (tween, handler) in _active)
            {
                tween.Finished -= handler;
                if (tween.IsValid()) tween.Kill();
            }
            _active.Clear();
        }

        private void Detach()
        {
            Windows.Remove(_owner);
            _owner.VisibilityChanged -= OnVisibilityChanged;
            _owner.TreeExiting -= Stop;
        }
    }
}
