using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Controls;
using Microsoft.UI.Xaml.Input;
using Ricochet.App.ViewModels;
using Windows.System;

namespace Ricochet.App.Views;

/// <summary>A list of downloads beside the one being looked at.</summary>
public sealed partial class DownloadsPage : UserControl
{
    public DownloadsPage()
    {
        InitializeComponent();
        Loaded += (_, _) => Bindings.Update();
    }

    public static readonly DependencyProperty ListProperty =
        DependencyProperty.Register(nameof(List), typeof(DownloadListViewModel), typeof(DownloadsPage), new PropertyMetadata(null, OnListChanged));

    public DownloadListViewModel? List
    {
        get => (DownloadListViewModel?)GetValue(ListProperty);
        set => SetValue(ListProperty, value);
    }

    private static void OnListChanged(DependencyObject sender, DependencyPropertyChangedEventArgs args)
    {
        var page = (DownloadsPage)sender;
        if (args.OldValue is DownloadListViewModel old) old.DetailTicked -= page.DrawDetail;
        if (args.NewValue is DownloadListViewModel next) next.DetailTicked += page.DrawDetail;
        page.Bindings.Update();
    }

    /// <summary>The segment map and the speed graph are drawn, not bound.</summary>
    private void DrawDetail()
    {
        if (Visibility != Visibility.Visible || List?.Selected is not { } row) return;
        Segments.Update(row.Item.SnapshotSegments(), row.Item.TotalBytes, row.Progress / 100);
        Speed.Update(row.History);
    }

    private void OnTabChecked(object sender, RoutedEventArgs args)
    {
        if (List is null || sender is not RadioButton tab || tab.Tag is not string which) return;
        List.Tab = which;
    }

    private void OnLimitKey(object sender, KeyRoutedEventArgs args)
    {
        if (args.Key != VirtualKey.Enter) return;
        args.Handled = true;
        List?.ApplyLimit.Execute(null);
    }
}
