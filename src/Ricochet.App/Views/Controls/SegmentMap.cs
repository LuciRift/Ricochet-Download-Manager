using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Controls;
using Microsoft.UI.Xaml.Media;
using Microsoft.UI.Xaml.Shapes;
using Ricochet.Core.Model;

namespace Ricochet.App.Views.Controls;

/// <summary>
/// The file as a bar, one block per connection's byte range: dim for what is
/// still to come, accent for what has arrived. Shows the split-and-steal at
/// work as ranges divide.
/// </summary>
public sealed partial class SegmentMap : Grid
{
    private readonly Canvas _canvas = new();
    private Segment[] _segments = [];
    private long _total;
    private double _fraction;

    public SegmentMap()
    {
        Height = 14;
        CornerRadius = new CornerRadius(7);
        Background = (Brush)Application.Current.Resources["Film2Brush"];
        BorderBrush = (Brush)Application.Current.Resources["LineSoftBrush"];
        BorderThickness = new Thickness(1);
        Children.Add(_canvas);
        SizeChanged += (_, _) => Redraw();
    }

    /// <summary>Draws ranges, or a plain bar when there are none (finished,
    /// or an engine that does not work in ranges).</summary>
    public void Update(Segment[] segments, long? total, double fraction)
    {
        _segments = segments;
        _total = total ?? 0;
        _fraction = fraction;
        Redraw();
    }

    private void Redraw()
    {
        _canvas.Children.Clear();
        var width = ActualWidth - 2;
        var height = ActualHeight - 2;
        if (width <= 0 || height <= 0) return;

        var done = (Brush)Application.Current.Resources["AccentBrush"];
        var pending = (Brush)Application.Current.Resources["AccentSoftBrush"];
        var gap = (Brush)Application.Current.Resources["InkBrush"];

        if (_segments.Length == 0 || _total <= 0)
        {
            Add(0, width * Math.Clamp(_fraction, 0, 1), height, done);
            return;
        }

        foreach (var s in _segments)
        {
            var end = s.End < 0 ? _total - 1 : s.End;
            var x = width * s.Start / _total;
            var w = width * (end - s.Start + 1) / _total;
            Add(x, w, height, pending);
            Add(x, width * Math.Min(s.Done, end - s.Start + 1) / _total, height, done);
            if (s.Start > 0) Add(x, 1, height, gap);
        }
    }

    private void Add(double x, double w, double h, Brush brush)
    {
        if (w <= 0) return;
        var rect = new Rectangle { Width = Math.Max(1, w), Height = h, Fill = brush };
        Canvas.SetLeft(rect, x);
        _canvas.Children.Add(rect);
    }
}
