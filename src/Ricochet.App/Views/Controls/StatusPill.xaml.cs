using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Controls;
using Microsoft.UI.Xaml.Media;

namespace Ricochet.App.Views.Controls;

/// <summary>
/// A small state badge: a coloured dot and the state in words.
/// </summary>
/// <remarks>
/// Both, always. A dot on its own puts the whole meaning in a hue, which is
/// unreadable to anybody who cannot separate the two colours it uses and
/// ambiguous to everybody else, since a console could be connecting,
/// reconnecting or signed out and none of those is simply "not green".
/// </remarks>
public sealed partial class StatusPill : UserControl
{
    public StatusPill() => InitializeComponent();

    public static readonly DependencyProperty LabelProperty =
        DependencyProperty.Register(
            nameof(Label), typeof(string), typeof(StatusPill),
            new PropertyMetadata(string.Empty, OnChanged));

    public static readonly DependencyProperty IsGoodProperty =
        DependencyProperty.Register(
            nameof(IsGood), typeof(bool), typeof(StatusPill),
            new PropertyMetadata(false, OnChanged));

    public string Label
    {
        get => (string)GetValue(LabelProperty);
        set => SetValue(LabelProperty, value);
    }

    public bool IsGood
    {
        get => (bool)GetValue(IsGoodProperty);
        set => SetValue(IsGoodProperty, value);
    }

    private static void OnChanged(DependencyObject sender, DependencyPropertyChangedEventArgs args) =>
        ((StatusPill)sender).Paint();

    private void Paint()
    {
        Caption.Text = Label;
        var colour = (Brush)Application.Current.Resources[IsGood ? "OkBrush" : "Fg3Brush"];
        Dot.Fill = colour;
        Ring.Fill = colour;
        Microsoft.UI.Xaml.Automation.AutomationProperties.SetName(this, Label);
    }
}
