using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Controls;

namespace Ricochet.App.Design;

/// <summary>
/// Makes an element a true pill: ends that are exact semicircles.
/// </summary>
/// <remarks>
/// <para>
/// The site writes <c>rounded-full</c>, a radius far larger than the element,
/// and a browser clamps that to half the height, which gives straight sides
/// and round ends. WinUI does not clamp: it scales every corner down in
/// proportion until they fit, so a radius of 999 on a button four times as
/// wide as it is tall draws an ellipse. That is why every button, chip and
/// badge in the console used to be an oval.
/// </para>
/// <para>
/// This sets the radius to half the shorter side whenever the element is
/// sized, which is what the browser does. Set it in markup or from a style:
/// <c>design:Pill.Round="True"</c>.
/// </para>
/// </remarks>
public static class Pill
{
    public static readonly DependencyProperty RoundProperty =
        DependencyProperty.RegisterAttached(
            "Round", typeof(bool), typeof(Pill), new PropertyMetadata(false, OnRoundChanged));

    public static bool GetRound(DependencyObject element) => (bool)element.GetValue(RoundProperty);

    public static void SetRound(DependencyObject element, bool value) => element.SetValue(RoundProperty, value);

    private static void OnRoundChanged(DependencyObject sender, DependencyPropertyChangedEventArgs args)
    {
        if (sender is not FrameworkElement element) return;

        element.SizeChanged -= OnSizeChanged;
        if (args.NewValue is true)
        {
            element.SizeChanged += OnSizeChanged;
            Apply(element, element.ActualWidth, element.ActualHeight);
        }
    }

    private static void OnSizeChanged(object sender, SizeChangedEventArgs args) =>
        Apply((FrameworkElement)sender, args.NewSize.Width, args.NewSize.Height);

    /// <summary>Half the shorter side, the radius a browser clamps
    /// rounded-full to.</summary>
    public static double Radius(double width, double height) =>
        Math.Max(0, Math.Min(width, height) / 2);

    private static void Apply(FrameworkElement element, double width, double height)
    {
        if (width <= 0 || height <= 0) return;
        var radius = new CornerRadius(Radius(width, height));

        switch (element)
        {
            case Border border: border.CornerRadius = radius; break;
            case Control control: control.CornerRadius = radius; break;
            case Grid grid: grid.CornerRadius = radius; break;
            case StackPanel stack: stack.CornerRadius = radius; break;
            case ContentPresenter presenter: presenter.CornerRadius = radius; break;
        }
    }
}
