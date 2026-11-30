using System.Collections.Concurrent;
using Microsoft.UI.Xaml;
using Microsoft.Windows.AppLifecycle;
using Ricochet.App.Services;
using Ricochet.Core.Infrastructure;

namespace Ricochet.App;

public partial class App : Application
{
    private static readonly ConcurrentQueue<AppActivationArguments> Pending = new();

    /// <summary>The one window.</summary>
    public static MainWindow? Window { get; private set; }

    public App()
    {
        InitializeComponent();
        Log.Prune();

        // A failure on the UI thread is logged and the window is left
        // standing: downloads run on their own and should not die with it.
        UnhandledException += (_, args) =>
        {
            Log.Error("Unhandled: " + args.Exception);
            args.Handled = true;
        };
    }

    /// <summary>A second launch redirected here, from a pool thread.</summary>
    public static void QueueActivation(AppActivationArguments activation)
    {
        Pending.Enqueue(activation);
        Window?.DispatcherQueue.TryEnqueue(DrainActivations);
    }

    private static void DrainActivations()
    {
        while (Pending.TryDequeue(out var activation))
        {
            Window?.HandleArguments(Activation.ArgumentsOf(activation), fromRedirect: true);
        }
    }

    protected override void OnLaunched(LaunchActivatedEventArgs args)
    {
        Design.ThemeBrushes.Apply(Design.AccentPalette.Derive(null));

        try
        {
            if (!new Windows.UI.ViewManagement.UISettings().AnimationsEnabled)
            {
                Resources["MotionLift"] = 0d;
                Resources["MotionPressScale"] = 1d;
            }
        }
        catch (Exception)
        {
            // A setting that cannot be read leaves the default motion on.
        }

        var startup = Activation.ArgumentsOf(AppInstance.GetCurrent().GetActivatedEventArgs());
        Window = new MainWindow();
        if (startup.Contains("--tray", StringComparer.OrdinalIgnoreCase)) Window.StartHidden();
        else Window.Activate();
        Window.HandleArguments(startup, fromRedirect: false);
        DrainActivations();
    }
}
