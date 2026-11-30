using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Data;

namespace Ricochet.App.Design;

/// <summary>Shows an element when a bound flag is true.</summary>
public sealed class ShowWhen : IValueConverter
{
    public object Convert(object value, Type targetType, object parameter, string language) =>
        value is true ? Visibility.Visible : Visibility.Collapsed;

    public object ConvertBack(object value, Type targetType, object parameter, string language) =>
        value is Visibility.Visible;
}

/// <summary>Shows an element when a bound flag is false.</summary>
public sealed class HideWhen : IValueConverter
{
    public object Convert(object value, Type targetType, object parameter, string language) =>
        value is true ? Visibility.Collapsed : Visibility.Visible;

    public object ConvertBack(object value, Type targetType, object parameter, string language) =>
        value is Visibility.Collapsed;
}

/// <summary>Shows an element when a bound string has something in it, so an
/// empty line does not leave a gap where a label would be.</summary>
public sealed class ShowWhenText : IValueConverter
{
    public object Convert(object value, Type targetType, object parameter, string language) =>
        string.IsNullOrWhiteSpace(value as string) ? Visibility.Collapsed : Visibility.Visible;

    public object ConvertBack(object value, Type targetType, object parameter, string language) =>
        throw new NotSupportedException();
}

/// <summary>
/// Shows an element when a count is greater than zero.
/// </summary>
/// <remarks>
/// For the unread badges on the navigation rail. A badge reading zero is
/// worse than no badge: it draws the eye to say nothing.
/// </remarks>
public sealed class ShowWhenAny : IValueConverter
{
    public object Convert(object value, Type targetType, object parameter, string language) =>
        value is int count && count > 0 ? Visibility.Visible : Visibility.Collapsed;

    public object ConvertBack(object value, Type targetType, object parameter, string language) =>
        throw new NotSupportedException();
}
