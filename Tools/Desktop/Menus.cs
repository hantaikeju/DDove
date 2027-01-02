using System.Windows;
using System.Windows.Controls;
using System.Windows.Controls.Primitives;
using System.Windows.Input;

namespace DDove.Desktop;

public static class Menus
{
    public static void AppearanceMenu(Button sender, bool above, Action<Action> run, Action<Appearance> select) =>
        Open(sender, above, run, ("Moon", "深色", () => select(Appearance.Dark)),
            ("Sun", "浅色", () => select(Appearance.Light)), ("Monitor", "跟随系统", () => select(Appearance.System)));

    public static void Open(FrameworkElement anchor, bool above, Action<Action> run, params (string Icon, string Text, Action Run)[] entries)
    {
        var buttons = new StackPanel();
        KeyboardNavigation.SetTabNavigation(buttons, KeyboardNavigationMode.Cycle);
        KeyboardNavigation.SetDirectionalNavigation(buttons, KeyboardNavigationMode.Cycle);
        var popup = new Popup
        {
            PlacementTarget = anchor,
            Placement = above ? PlacementMode.Top : PlacementMode.Bottom,
            AllowsTransparency = true,
            StaysOpen = false,
            VerticalOffset = above ? -4 : 4,
            Child = new Border
            {
                Child = buttons,
                CornerRadius = new CornerRadius(12),
                BorderThickness = new Thickness(1),
                Padding = new Thickness(5),
                MinWidth = 174
            }
        };
        var frame = (Border)popup.Child;
        frame.SetResourceReference(Border.BackgroundProperty, "Panel");
        frame.SetResourceReference(Border.BorderBrushProperty, "Line");
        foreach (var entry in entries)
        {
            var b = new Button { Tag = entry.Icon, Content = entry.Text, Style = (Style)anchor.FindResource("Nav") };
            b.Click += (_, _) => { popup.IsOpen = false; run(entry.Run); };
            buttons.Children.Add(b);
        }
        buttons.PreviewKeyDown += (_, e) =>
        {
            if (e.Key != Key.Escape) return;
            e.Handled = true;
            popup.IsOpen = false;
            anchor.Focus();
        };
        popup.Opened += (_, _) => buttons.MoveFocus(new TraversalRequest(FocusNavigationDirection.First));
        popup.IsOpen = true;
    }
}
