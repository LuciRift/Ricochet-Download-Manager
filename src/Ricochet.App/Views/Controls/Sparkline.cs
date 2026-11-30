using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Controls;
using Microsoft.UI.Xaml.Media;
using Microsoft.UI.Xaml.Shapes;
using Windows.Foundation;

namespace Ricochet.App.Views.Controls;

/// <summary>The last minute of speed as a line over a soft fill.</summary>
public sealed partial class Sparkline : Grid
{
    private readonly Polyline _line = new() { StrokeThickness = 1.5, StrokeLineJoin = PenLineJoin.Round };
    private readonly Polygon _area = new();
    private double[] _values = [];

    public Sparkline()
    {
        _line.Stroke = (Brush)Application.Current.Resources["AccentStrongBrush"];
        _area.Fill = (Brush)Application.Current.Resources["AccentSoftBrush"];
        Children.Add(_area);
        Children.Add(_line);
        SizeChanged += (_, _) => Redraw();
    }

    /// <summary>How many samples the width stands for.</summary>
    public int Span { get; set; } = 60;

    public void Update(IEnumerable<double> values)
    {
        _values = values.ToArray();
        Redraw();
    }

    private void Redraw()
    {
        var w = ActualWidth;
        var h = ActualHeight;
        _line.Points.Clear();
        _area.Points.Clear();
        if (w <= 0 || h <= 0 || _values.Length < 2) return;

        var peak = Math.Max(_values.Max(), 1);
        var step = w / Math.Max(1, Span - 1);
        var offset = w - (_values.Length - 1) * step;
        for (var i = 0; i < _values.Length; i++)
        {
            var point = new Point(offset + i * step, h - 2 - (h - 4) * _values[i] / peak);
            _line.Points.Add(point);
            _area.Points.Add(point);
        }
        _area.Points.Add(new Point(w, h));
        _area.Points.Add(new Point(offset, h));
    }
}
