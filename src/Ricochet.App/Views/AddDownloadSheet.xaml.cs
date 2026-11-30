using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Controls;
using Ricochet.App.ViewModels;
using Windows.Storage.Pickers;

namespace Ricochet.App.Views;

/// <summary>The Add download sheet.</summary>
public sealed partial class AddDownloadSheet : UserControl
{
    public AddDownloadSheet()
    {
        InitializeComponent();
        Loaded += (_, _) => Bindings.Update();
    }

    public static readonly DependencyProperty AddProperty =
        DependencyProperty.Register(nameof(Add), typeof(AddDownloadViewModel), typeof(AddDownloadSheet), new PropertyMetadata(null, (s, _) => ((AddDownloadSheet)s).Bindings.Update()));

    public AddDownloadViewModel? Add
    {
        get => (AddDownloadViewModel?)GetValue(AddProperty);
        set => SetValue(AddProperty, value);
    }

    /// <summary>Puts the caret in the links box, once it is on screen.</summary>
    public void FocusInput()
    {
        DispatcherQueue.TryEnqueue(Microsoft.UI.Dispatching.DispatcherQueuePriority.Low, () =>
        {
            Links.Focus(FocusState.Programmatic);
            Links.SelectionStart = Links.Text.Length;
        });
    }

    private async void OnBrowseFolder(object sender, RoutedEventArgs args)
    {
        if (Add is null) return;
        var folder = await Pickers.PickFolderAsync();
        if (folder is not null) Add.Folder = folder;
    }

    private async void OnBrowseTorrent(object sender, RoutedEventArgs args)
    {
        if (Add is null) return;
        var picker = new FileOpenPicker { SuggestedStartLocation = PickerLocationId.Downloads };
        picker.FileTypeFilter.Add(".torrent");
        Pickers.Attach(picker);
        var files = await picker.PickMultipleFilesAsync();
        if (files is null || files.Count == 0) return;
        var lines = string.Join(Environment.NewLine, files.Select(f => f.Path));
        Add.Text = string.IsNullOrWhiteSpace(Add.Text) ? lines : Add.Text.TrimEnd() + Environment.NewLine + lines;
    }
}

/// <summary>The system pickers, tied to the window, as an unpackaged app needs.</summary>
public static class Pickers
{
    public static void Attach(object picker)
    {
        if (App.Window is null) return;
        var hwnd = WinRT.Interop.WindowNative.GetWindowHandle(App.Window);
        WinRT.Interop.InitializeWithWindow.Initialize(picker, hwnd);
    }

    public static async Task<string?> PickFolderAsync()
    {
        var picker = new FolderPicker { SuggestedStartLocation = PickerLocationId.Downloads };
        picker.FileTypeFilter.Add("*");
        Attach(picker);
        var folder = await picker.PickSingleFolderAsync();
        return folder?.Path;
    }
}
