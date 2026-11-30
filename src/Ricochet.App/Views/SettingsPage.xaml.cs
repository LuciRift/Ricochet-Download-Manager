using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Controls;
using Ricochet.App.ViewModels;

namespace Ricochet.App.Views;

/// <summary>Settings, saved as they change.</summary>
public sealed partial class SettingsPage : UserControl
{
    public SettingsPage()
    {
        InitializeComponent();
        Loaded += (_, _) => Bindings.Update();
    }

    public static readonly DependencyProperty ShellProperty =
        DependencyProperty.Register(nameof(Shell), typeof(ShellViewModel), typeof(SettingsPage), new PropertyMetadata(null, (s, _) => ((SettingsPage)s).Bindings.Update()));

    public ShellViewModel? Shell
    {
        get => (ShellViewModel?)GetValue(ShellProperty);
        set => SetValue(ShellProperty, value);
    }

    private async void OnChangeFolder(object sender, RoutedEventArgs args)
    {
        var folder = await Pickers.PickFolderAsync();
        if (folder is not null) Shell?.SettingsPage.SetDownloadFolder(folder);
    }
}
