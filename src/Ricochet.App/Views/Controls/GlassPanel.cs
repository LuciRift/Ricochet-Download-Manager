using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Controls;
using Microsoft.UI.Xaml.Media;

namespace Ricochet.App.Views.Controls;

/// <summary>
/// A pane of Aurora glass: a translucent fill, a hairline border, and a lit
/// top edge.
/// </summary>
/// <remarks>
/// <para>
/// The lit edge is the reason this is a control rather than a Style on Border.
/// The website draws it with <c>inset 0 1px 0 0 rgb(255 255 255 / 0.09)</c>,
/// an inset shadow, which follows the corner radius and is what makes a pane
/// read as lit from above instead of as a flat rectangle. XAML has no inset
/// shadow, and a one-pixel Rectangle laid along the top would cut straight
/// across between the two corner arcs and miss the curve entirely.
/// </para>
/// <para>
/// So the edge is a second border, one pixel wide, painted with a vertical
/// gradient that is bright at the top and transparent a third of the way
/// down. A border follows the radius, so the highlight hugs the curve and
/// fades down the sides, which is both closer to the stylesheet and closer to
/// how a real edge catches light.
/// </para>
/// <para>
/// <see cref="EdgeBrush"/> is separate from <c>BorderBrush</c> because the
/// two ladders in tokens.css do different jobs: the border is the pane's
/// outline, the edge is the light on it, and on an accent fill the edge has
/// to be much brighter to show at all.
/// </para>
/// </remarks>
public partial class GlassPanel : ContentControl
{
    public static readonly DependencyProperty EdgeBrushProperty =
        DependencyProperty.Register(
            nameof(EdgeBrush),
            typeof(Brush),
            typeof(GlassPanel),
            new PropertyMetadata(null));

    /// <summary>The lit top edge. Null draws no edge, for a nested pane that
    /// should read as recessed rather than raised.</summary>
    public Brush? EdgeBrush
    {
        get => (Brush?)GetValue(EdgeBrushProperty);
        set => SetValue(EdgeBrushProperty, value);
    }

    public static readonly DependencyProperty SheenBrushProperty =
        DependencyProperty.Register(
            nameof(SheenBrush),
            typeof(Brush),
            typeof(GlassPanel),
            new PropertyMetadata(null));

    /// <summary>The faint diagonal wash the site's .card carries under its
    /// content. Null for a nested pane, which should not catch light of its
    /// own.</summary>
    public Brush? SheenBrush
    {
        get => (Brush?)GetValue(SheenBrushProperty);
        set => SetValue(SheenBrushProperty, value);
    }

    public GlassPanel()
    {
        DefaultStyleKey = typeof(GlassPanel);
    }
}
