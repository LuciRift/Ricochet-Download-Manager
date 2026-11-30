using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Controls;
using Ricochet.App.ViewModels;

namespace Ricochet.App.Views;

/// <summary>When downloads run, and how fast.</summary>
public sealed partial class SchedulerPage : UserControl
{
    public SchedulerPage()
    {
        InitializeComponent();
        Loaded += (_, _) => Bindings.Update();
    }

    public static readonly DependencyProperty ShellProperty =
        DependencyProperty.Register(nameof(Shell), typeof(ShellViewModel), typeof(SchedulerPage), new PropertyMetadata(null, (s, _) => ((SchedulerPage)s).Bindings.Update()));

    public ShellViewModel? Shell
    {
        get => (ShellViewModel?)GetValue(ShellProperty);
        set => SetValue(ShellProperty, value);
    }
}
