using System.Windows;
using System.Windows.Controls;
using System.Windows.Data;
using System.Windows.Media;
using System.Windows.Shapes;

namespace DDVT.Toolset;

internal static class DdvtActionIcons
{
    internal static Viewbox Save() => Create("M 4,3 L 17,3 L 21,7 L 21,21 L 3,21 L 3,4 Z M 7,3 L 7,10 L 16,10 L 16,3 M 7,21 L 7,14 L 17,14 L 17,21");
    internal static Viewbox Reset() => Create("M 4,12 A 8,8 0 1 1 7,18 M 4,5 L 4,12 L 11,12");
    private static Viewbox Create(string geometry)
    {
        var path = new System.Windows.Shapes.Path { Data = Geometry.Parse(geometry), StrokeThickness = 1.8,
            StrokeStartLineCap = PenLineCap.Round, StrokeEndLineCap = PenLineCap.Round,
            StrokeLineJoin = PenLineJoin.Round, Stretch = Stretch.Uniform };
        path.SetBinding(Shape.StrokeProperty, new Binding("Foreground") {
            RelativeSource = new RelativeSource(RelativeSourceMode.FindAncestor, typeof(Button), 1) });
        return new Viewbox { Width = 24, Height = 24, Child = path };
    }
}