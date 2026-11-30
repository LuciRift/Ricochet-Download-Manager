using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Controls;
using Microsoft.UI.Xaml.Media;

namespace Ricochet.App.Views.Controls;

/// <summary>What kind of thing a <see cref="Notice"/> is saying.</summary>
public enum NoticeKind
{
    /// <summary>Worth knowing; nothing is wrong.</summary>
    Info,
    /// <summary>A setting or a state that explains something odd.</summary>
    Warn,
    /// <summary>Something failed.</summary>
    Bad,
}

/// <summary>A tinted line of text with a glyph that says what kind it is.</summary>
public sealed partial class Notice : UserControl
{
    public Notice()
    {
        InitializeComponent();
        Paint();
    }

    public static readonly DependencyProperty KindProperty =
        DependencyProperty.Register(nameof(Kind), typeof(NoticeKind), typeof(Notice), new PropertyMetadata(NoticeKind.Info, OnChanged));

    public static readonly DependencyProperty TextProperty =
        DependencyProperty.Register(nameof(Text), typeof(string), typeof(Notice), new PropertyMetadata(string.Empty, OnChanged));

    public NoticeKind Kind
    {
        get => (NoticeKind)GetValue(KindProperty);
        set => SetValue(KindProperty, value);
    }

    public string Text
    {
        get => (string)GetValue(TextProperty);
        set => SetValue(TextProperty, value);
    }

    private static void OnChanged(DependencyObject sender, DependencyPropertyChangedEventArgs args) =>
        ((Notice)sender).Paint();

    private void Paint()
    {
        Brush Find(string key) => (Brush)Application.Current.Resources[key];

        var (glyph, ink, soft, edge) = Kind switch
        {
            NoticeKind.Warn => ("", "WarnBrush", "WarnSoftBrush", "WarnEdgeBrush"),
            NoticeKind.Bad => ("", "BadBrush", "BadSoftBrush", "BadEdgeBrush"),
            _ => ("", "AccentStrongBrush", "AccentSoftBrush", "AccentEdgeBrush"),
        };

        Icon.Glyph = glyph;
        Icon.Foreground = Find(ink);
        Tile.Background = Find(soft);
        Frame.Background = Find(Kind == NoticeKind.Info ? "Film1Brush" : soft);
        Frame.BorderBrush = Find(edge);
        Words.Text = Text;
        Microsoft.UI.Xaml.Automation.AutomationProperties.SetName(this, Text);
    }
}
