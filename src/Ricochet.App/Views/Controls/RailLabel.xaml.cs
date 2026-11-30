using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Controls;

namespace Ricochet.App.Views.Controls;

/// <summary>One entry on the navigation rail: an icon, a name, and what is
/// waiting there.</summary>
public sealed partial class RailLabel : UserControl
{
    public RailLabel() => InitializeComponent();

    public static readonly DependencyProperty GlyphProperty =
        DependencyProperty.Register(
            nameof(Glyph), typeof(string), typeof(RailLabel),
            new PropertyMetadata(string.Empty, OnChanged));

    public static readonly DependencyProperty TextProperty =
        DependencyProperty.Register(
            nameof(Text), typeof(string), typeof(RailLabel),
            new PropertyMetadata(string.Empty, OnChanged));

    public static readonly DependencyProperty CountProperty =
        DependencyProperty.Register(
            nameof(Count), typeof(int), typeof(RailLabel),
            new PropertyMetadata(0, OnChanged));

    public string Glyph
    {
        get => (string)GetValue(GlyphProperty);
        set => SetValue(GlyphProperty, value);
    }

    public string Text
    {
        get => (string)GetValue(TextProperty);
        set => SetValue(TextProperty, value);
    }

    public int Count
    {
        get => (int)GetValue(CountProperty);
        set => SetValue(CountProperty, value);
    }

    private static void OnChanged(DependencyObject sender, DependencyPropertyChangedEventArgs args) =>
        ((RailLabel)sender).Paint();

    private void Paint()
    {
        Icon.Glyph = Glyph;
        Caption.Text = Text;
        BadgeText.Text = Count > 99 ? "99+" : Count.ToString();
        // A badge reading zero draws the eye to say nothing.
        Badge.Visibility = Count > 0 ? Visibility.Visible : Visibility.Collapsed;
        AutomationName();
    }

    private void AutomationName()
    {
        /*
         * The rail is read aloud as "Live chat, 3 waiting" rather than as two
         * unrelated pieces, because the count is the reason somebody would go
         * there.
         */
        var name = Count > 0 ? $"{Text}, {Count} waiting" : Text;
        Microsoft.UI.Xaml.Automation.AutomationProperties.SetName(this, name);
    }
}
