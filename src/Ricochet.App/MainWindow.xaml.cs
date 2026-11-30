using H.NotifyIcon;
using H.NotifyIcon.Core;
using Microsoft.UI;
using Microsoft.UI.Windowing;
using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Controls;
using Microsoft.UI.Xaml.Input;
using Microsoft.UI.Xaml.Media;
using Microsoft.UI.Xaml.Shapes;
using Ricochet.App.Services;
using Ricochet.App.ViewModels;
using Ricochet.Core.Infrastructure;
using Windows.UI;

namespace Ricochet.App;

/// <summary>
/// The window: a drawn title bar, the rail, and the pages. Closing it hides
/// it to the tray (unless that is switched off), because downloads carry on
/// without a window.
/// </summary>
public sealed partial class MainWindow : Window
{
    private TaskbarIcon? _tray;
    private bool _quitting;

    public MainWindow()
    {
        InitializeComponent();

        Shell = new ShellViewModel(RunOnUi);
        Shell.ShowDownloadsRequested += () => DownloadsTab.IsChecked = true;
        Shell.AddOpened += () => AddSheet.FocusInput();
        Shell.Ticked += () => RailSpark.Update(Shell.SpeedHistory);
        Shell.Notifications.Invoked += (action, value) => RunOnUi(() => OnNotification(action, value));
        Shell.Notifications.Register();

        Title = "Ricochet Download Manager";
        AppWindow.SetIcon("Assets\\ricochet.ico");

        ExtendsContentIntoTitleBar = true;
        SetTitleBar(TitleBar);
        AppWindow.TitleBar.ButtonBackgroundColor = Colors.Transparent;
        AppWindow.TitleBar.ButtonInactiveBackgroundColor = Colors.Transparent;
        AppWindow.TitleBar.ButtonForegroundColor = Color.FromArgb(255, 0xA6, 0xAC, 0xC0);
        AppWindow.TitleBar.ButtonInactiveForegroundColor = Color.FromArgb(255, 0x6E, 0x74, 0x8C);
        AppWindow.TitleBar.ButtonHoverBackgroundColor = Color.FromArgb(0x16, 0xFF, 0xFF, 0xFF);
        AppWindow.TitleBar.ButtonHoverForegroundColor = Color.FromArgb(255, 0xF5, 0xF7, 0xFC);
        AppWindow.TitleBar.ButtonPressedBackgroundColor = Color.FromArgb(0x1F, 0xFF, 0xFF, 0xFF);
        AppWindow.TitleBar.ButtonPressedForegroundColor = Color.FromArgb(255, 0xF5, 0xF7, 0xFC);

        AppWindow.Resize(new Windows.Graphics.SizeInt32(1320, 860));
        if (AppWindow.Presenter is OverlappedPresenter presenter)
        {
            presenter.PreferredMinimumWidth = 1180;
            presenter.PreferredMinimumHeight = 640;
        }
        Center();

        Root.SizeChanged += (_, args) =>
        {
            Canvas.SetLeft(AuroraCompanion, args.NewSize.Width - 820);
            DrawGrid(args.NewSize.Width, args.NewSize.Height);
        };

        AppWindow.Closing += OnClosing;
        Closed += OnClosed;
        Activated += (_, args) =>
        {
            if (args.WindowActivationState != WindowActivationState.Deactivated) Shell.WindowVisible = true;
        };

        Integration.RegisterProtocol();
        CreateTray();
        _ = CheckForUpdatesAsync();
    }

    public ShellViewModel Shell { get; }

    private void RunOnUi(Action work)
    {
        if (DispatcherQueue.HasThreadAccess) work();
        else DispatcherQueue.TryEnqueue(() => work());
    }

    private void Center()
    {
        var area = DisplayArea.GetFromWindowId(AppWindow.Id, DisplayAreaFallback.Primary)?.WorkArea;
        if (area is not { } work) return;
        AppWindow.Move(new Windows.Graphics.PointInt32(
            work.X + Math.Max(0, (work.Width - AppWindow.Size.Width) / 2),
            work.Y + Math.Max(0, (work.Height - AppWindow.Size.Height) / 2)));
    }

    /// <summary>Started with --tray (with Windows): the tray icon only.</summary>
    public void StartHidden()
    {
        Shell.WindowVisible = false;
        AppWindow.Hide();
    }

    public void ShowAndFocus()
    {
        Shell.WindowVisible = true;
        AppWindow.Show();
        if (AppWindow.Presenter is OverlappedPresenter { State: OverlappedPresenterState.Minimized } presenter) presenter.Restore();
        Activate();
        AppWindow.MoveInZOrderAtTop();
    }

    public void HandleArguments(IReadOnlyList<string> arguments, bool fromRedirect)
    {
        var sources = Activation.Sources(arguments);
        if (fromRedirect || sources.Count > 0) ShowAndFocus();
        Shell.AddFromArguments(sources);
    }

    private void CreateTray()
    {
        try
        {
            var menu = new MenuFlyout();
            menu.Items.Add(new MenuFlyoutItem { Text = "Open Ricochet", Command = new Command(ShowAndFocus) });
            menu.Items.Add(new MenuFlyoutItem { Text = "Add download…", Command = new Command(() => { ShowAndFocus(); Shell.OpenAdd(null); }) });
            menu.Items.Add(new MenuFlyoutItem { Text = "Pause or resume all", Command = Shell.PauseAll });
            menu.Items.Add(new MenuFlyoutSeparator());
            menu.Items.Add(new MenuFlyoutItem { Text = "Quit", Command = new Command(Quit) });

            _tray = new TaskbarIcon
            {
                ToolTipText = "Ricochet Download Manager",
                ContextMenuMode = ContextMenuMode.PopupMenu,
                ContextFlyout = menu,
                LeftClickCommand = new Command(ShowAndFocus),
                NoLeftClickDelay = true,
                Icon = new System.Drawing.Icon(System.IO.Path.Combine(AppContext.BaseDirectory, "Assets", "tray.ico")),
            };
            _tray.ForceCreate(enablesEfficiencyMode: false);
            Shell.Notifications.Fallback = (title, text) => _tray?.ShowNotification(title, text);
            Shell.Ticked += () =>
            {
                if (_tray is not null) _tray.ToolTipText = "Ricochet Download Manager · " + Shell.Status;
            };
        }
        catch (Exception error)
        {
            Log.Warn("The tray icon could not be created: " + error.Message);
            _tray = null;
        }
    }

    private void OnClosing(AppWindow sender, AppWindowClosingEventArgs args)
    {
        if (_quitting || !Shell.Settings.CloseToTray || _tray is null) return;
        args.Cancel = true;
        Shell.WindowVisible = false;
        AppWindow.Hide();
    }

    public void Quit()
    {
        _quitting = true;
        Close();
    }

    private async void OnClosed(object sender, WindowEventArgs args)
    {
        _tray?.Dispose();
        _tray = null;
        await Shell.DisposeAsync();
        Application.Current.Exit();
    }

    private async Task CheckForUpdatesAsync()
    {
        if (!Shell.Settings.CheckForUpdates || !Shell.Updater.CanUpdate) return;
        await Task.Delay(TimeSpan.FromSeconds(8));
        await Shell.SettingsPage.CheckUpdatesAsync();
        if (Shell.SettingsPage.HasNewVersion && Shell.Settings.Notifications)
            Shell.Notifications.Message("A Ricochet update is ready", "Install it from Settings, Updates.");
    }

    private void OnNotification(string action, string value)
    {
        var item = Guid.TryParse(value, out var id) ? Shell.Manager.Find(id) : null;
        switch (action)
        {
            case "open" when item is not null:
                ShellOpen.File(item.FullPath);
                break;
            case "folder" when item is not null:
                ShellOpen.Reveal(item.FullPath);
                break;
            case "retry" when item is not null:
                Shell.Manager.Start(item.Id);
                ShowAndFocus();
                break;
            case "add":
                ShowAndFocus();
                Shell.OpenAdd(value);
                break;
            default:
                ShowAndFocus();
                break;
        }
    }

    /// <summary>The 72 pixel hairline grid, fading out towards the bottom.</summary>
    private void DrawGrid(double width, double height)
    {
        const double step = 72;
        GridLines.Children.Clear();

        var fade = new LinearGradientBrush { StartPoint = new(0, 0), EndPoint = new(0, 1) };
        fade.GradientStops.Add(new GradientStop { Color = Color.FromArgb(0x0C, 0xFF, 0xFF, 0xFF), Offset = 0 });
        fade.GradientStops.Add(new GradientStop { Color = Color.FromArgb(0x05, 0xFF, 0xFF, 0xFF), Offset = 0.45 });
        fade.GradientStops.Add(new GradientStop { Color = Color.FromArgb(0x00, 0xFF, 0xFF, 0xFF), Offset = 0.8 });

        for (var x = step; x < width; x += step)
        {
            var line = new Rectangle { Width = 1, Height = height, Fill = fade };
            Canvas.SetLeft(line, Math.Round(x));
            GridLines.Children.Add(line);
        }

        for (var y = step; y < height * 0.8; y += step)
        {
            var strength = 1 - y / (height * 0.8);
            var alpha = (byte)Math.Round(0x0C * strength);
            var line = new Rectangle { Width = width, Height = 1, Fill = new SolidColorBrush(Color.FromArgb(alpha, 0xFF, 0xFF, 0xFF)) };
            Canvas.SetTop(line, Math.Round(y));
            GridLines.Children.Add(line);
        }
    }

    private void OnTabChecked(object sender, RoutedEventArgs args)
    {
        if (sender is not RadioButton tab || tab.Tag is not string which) return;
        if (DownloadsView is null || TorrentsView is null || VideoView is null || SchedulerView is null || SettingsView is null) return;

        DownloadsView.Visibility = which == "downloads" ? Visibility.Visible : Visibility.Collapsed;
        TorrentsView.Visibility = which == "torrents" ? Visibility.Visible : Visibility.Collapsed;
        VideoView.Visibility = which == "video" ? Visibility.Visible : Visibility.Collapsed;
        SchedulerView.Visibility = which == "scheduler" ? Visibility.Visible : Visibility.Collapsed;
        SettingsView.Visibility = which == "settings" ? Visibility.Visible : Visibility.Collapsed;
    }

    private void OnAddAccelerator(KeyboardAccelerator sender, KeyboardAcceleratorInvokedEventArgs args)
    {
        args.Handled = true;
        Shell.OpenAdd(null);
    }

    private void OnEscape(KeyboardAccelerator sender, KeyboardAcceleratorInvokedEventArgs args)
    {
        if (!Shell.AddOpen) return;
        args.Handled = true;
        Shell.AddOpen = false;
    }

    private void OnScrimTapped(object sender, TappedRoutedEventArgs args) => Shell.AddOpen = false;
}
