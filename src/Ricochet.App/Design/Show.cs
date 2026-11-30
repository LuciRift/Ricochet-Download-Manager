using Microsoft.UI.Xaml;

namespace Ricochet.App.Design;

/// <summary>
/// Visibility from a flag, as functions rather than converters.
/// </summary>
/// <remarks>
/// MainWindow is rooted on a Window, and a Window is not a FrameworkElement,
/// so the XAML compiler cannot give an x:Bind there anywhere to look a
/// converter up from. Function binding does not need one. The pages are
/// UserControls and use the converters in Design/Converters.cs, which read
/// better in a template.
/// </remarks>
public static class Show
{
    public static Visibility If(bool condition) => condition ? Visibility.Visible : Visibility.Collapsed;

    public static Visibility Not(bool condition) => condition ? Visibility.Collapsed : Visibility.Visible;
}
