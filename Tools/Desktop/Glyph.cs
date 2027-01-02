using System.Windows;
using System.Windows.Controls;
using System.Windows.Media;

namespace DDove.Desktop;

// A 24-unit stroke grid keeps the same weight at different DPI settings.
public sealed class Glyph : Control
{
    public static readonly DependencyProperty KindProperty = DependencyProperty.Register(
        nameof(Kind), typeof(string), typeof(Glyph), new FrameworkPropertyMetadata("", FrameworkPropertyMetadataOptions.AffectsRender));
    public string Kind { get => (string)GetValue(KindProperty); set => SetValue(KindProperty, value); }
    static readonly Dictionary<string, Geometry> Shapes = new Dictionary<string, string>
    {
        ["Layers"] = "M2,7 L12,2 22,7 12,12 Z M2,12 L12,17 22,12 M2,17 L12,22 22,17",
        ["Sidebar"] = "M5,3 H19 Q22,3 22,6 V18 Q22,21 19,21 H5 Q2,21 2,18 V6 Q2,3 5,3 Z M9,4 V20",
        ["Folder"] = "M2,7 Q2,5 4,5 H9 L11,7 H20 Q22,7 22,9 V18 Q22,20 20,20 H4 Q2,20 2,18 Z M2,10 H22",
        ["Table"] = "M5,3 H19 Q21,3 21,5 V19 Q21,21 19,21 H5 Q3,21 3,19 V5 Q3,3 5,3 Z M3,9 H21 M3,15 H21 M10,9 V21",
        ["Columns"] = "M5,4 H19 Q22,4 22,7 V17 Q22,20 19,20 H5 Q2,20 2,17 V7 Q2,4 5,4 Z M9,4 V20 M15,4 V20",
        ["Rows"] = "M4,5 H20 M4,12 H20 M4,19 H20",
        ["Search"] = "M18,10.5 A7.5,7.5 0 1 1 3,10.5 A7.5,7.5 0 1 1 18,10.5 M16,16 L21,21",
        ["Refresh"] = "M20,10 A8.4,8.4 0 1 0 19,17 M20,4 V10 H14",
        ["Save"] = "M5,3 H16 L21,8 V19 Q21,21 19,21 H5 Q3,21 3,19 V5 Q3,3 5,3 Z M8,3 V9 H15 V3 M8,21 V14 H16 V21",
        ["External"] = "M14,3 H21 V10 M21,3 L11,13 M10,5 H6 Q3,5 3,8 V18 Q3,21 6,21 H16 Q19,21 19,18 V14",
        ["Export"] = "M12,3 V16 M7,11 L12,16 17,11 M3,15 V19 Q3,21 5,21 H19 Q21,21 21,19 V15",
        ["Check"] = "M21,12 A9,9 0 1 1 3,12 A9,9 0 1 1 21,12 M8,12 L11,15 16,9",
        ["Terminal"] = "M3,5 L10,12 3,19 M12,19 H21",
        ["File"] = "M6,2 H14 L20,8 V20 Q20,22 18,22 H6 Q4,22 4,20 V4 Q4,2 6,2 Z M14,2 V8 H20 M8,13 H16 M8,17 H14",
        ["Braces"] = "M9,3 Q6,3 6,6 V9 Q6,12 3,12 Q6,12 6,15 V18 Q6,21 9,21 M15,3 Q18,3 18,6 V9 Q18,12 21,12 Q18,12 18,15 V18 Q18,21 15,21",
        ["Code"] = "M7,6 L1,12 7,18 M17,6 L23,12 17,18 M14,3 L10,21",
        ["Enum"] = "M9,5 H21 M9,12 H21 M9,19 H21 M3,5 H4 M3,12 H4 M3,19 H4",
        ["Box"] = "M12,2 L21,7 V17 L12,22 3,17 V7 Z M3,7 L12,12 21,7 M12,12 V22 M7.5,4.5 L16.5,9.5",
        ["Plus"] = "M5,12 H19 M12,5 V19",
        ["Minus"] = "M5,12 H19",
        ["Max"] = "M5,5 H19 V19 H5 Z",
        ["Close"] = "M5,5 L19,19 M5,19 L19,5",
        ["Arrow"] = "M6,9 L12,15 18,9",
        ["Next"] = "M9,6 L15,12 9,18",
        ["Moon"] = "M20,15 A9,9 0 1 1 9,4 A8,8 0 0 0 20,15 Z",
        ["Sun"] = "M17,12 A5,5 0 1 1 7,12 A5,5 0 1 1 17,12 M12,1 V3 M12,21 V23 M1,12 H3 M21,12 H23 M4,4 L6,6 M18,18 L20,20 M20,4 L18,6 M4,20 L6,18",
        ["Monitor"] = "M5,3 H19 Q22,3 22,6 V15 Q22,17 19,17 H5 Q2,17 2,15 V6 Q2,3 5,3 Z M12,17 V21 M8,21 H16",
        ["More"] = "M4,12 H5 M11.5,12 H12.5 M19,12 H20",
        ["Key"] = "M13,10 A5.5,5.5 0 1 1 17,14 L10,21 H3 V16 L9,10 Z M17,7 h0.1",
        ["Hash"] = "M10,4 L6,20 M18,4 L14,20 M4,9 H21 M3,15 H20",
        ["Type"] = "M4,8 V5 H20 V8 M12,5 V20 M8,20 H16",
        ["Edit"] = "M4,16 L16,4 Q18,2 20,4 Q22,6 20,8 L8,20 3,21 Z M14,6 L18,10",
        ["Trash"] = "M3,6 H21 M9,6 V3 H15 V6 M6,6 L7,21 H17 L18,6 M10,10 V17 M14,10 V17",
        ["Restore"] = "M4,5 V11 H10 M4,11 A8,8 0 1 1 6,18",
        ["Play"] = "M7,4 L20,12 7,20 Z",
        ["Tune"] = "M3,7 H8 M14,7 H21 M3,17 H12 M18,17 H21 M8,7 A3,3 0 1 0 14,7 A3,3 0 1 0 8,7 M12,17 A3,3 0 1 0 18,17 A3,3 0 1 0 12,17",
        ["Switch"] = "M8,9 L12,5 16,9 M8,15 L12,19 16,15"
    }.ToDictionary(pair => pair.Key, pair => Geometry.Parse(pair.Value));

    public Glyph() { Width = Height = 16; Focusable = false; IsHitTestVisible = false; }
    protected override void OnRender(DrawingContext dc)
    {
        if (Kind == null || !Shapes.TryGetValue(Kind, out var shape)) return;
        var pen = new Pen(Foreground, Kind == "More" ? 3 : 1.75)
        { StartLineCap = PenLineCap.Round, EndLineCap = PenLineCap.Round, LineJoin = PenLineJoin.Round };
        dc.PushTransform(new ScaleTransform(ActualWidth / 24, ActualHeight / 24));
        dc.DrawGeometry(null, pen, shape);
        dc.Pop();
    }
}
