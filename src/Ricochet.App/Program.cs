using Microsoft.UI.Dispatching;
using Microsoft.UI.Xaml;
using Microsoft.Windows.AppLifecycle;
using Ricochet.App.Services;
using Velopack;

namespace Ricochet.App;

/// <summary>
/// The entry point, written out rather than generated.
/// </summary>
/// <remarks>
/// Two things must happen before any window exists. Velopack runs install and
/// uninstall hooks through this executable and expects it to exit after them.
/// And Ricochet is single-instance: a second launch (a ricochet:// link, a
/// magnet, a URL on the command line) hands its arguments to the copy that is
/// already running and leaves.
/// </remarks>
public static class Program
{
    public const string InstanceKey = "Ricochet-Download-Manager";

    [STAThread]
    public static int Main(string[] args)
    {
        VelopackApp.Build()
            .OnAfterInstallFastCallback(_ => Integration.RegisterProtocol())
            .OnAfterUpdateFastCallback(_ => Integration.RegisterProtocol())
            .OnBeforeUninstallFastCallback(_ => Integration.RemoveAll())
            .Run();

        global::WinRT.ComWrappersSupport.InitializeComWrappers();

        if (RedirectedToRunningCopy()) return 0;

        Application.Start(_ =>
        {
            var context = new DispatcherQueueSynchronizationContext(DispatcherQueue.GetForCurrentThread());
            SynchronizationContext.SetSynchronizationContext(context);
            new App();
        });
        return 0;
    }

    private static bool RedirectedToRunningCopy()
    {
        var key = AppInstance.FindOrRegisterForKey(InstanceKey);
        if (key.IsCurrent)
        {
            key.Activated += (_, activation) => App.QueueActivation(activation);
            return false;
        }

        var activation = AppInstance.GetCurrent().GetActivatedEventArgs();
        // Redirected from a worker thread and waited for here, so this STA
        // thread keeps pumping while the running copy receives it.
        var done = new ManualResetEventSlim();
        _ = Task.Run(async () =>
        {
            try
            {
                await key.RedirectActivationToAsync(activation);
            }
            finally
            {
                done.Set();
            }
        });
        done.Wait(TimeSpan.FromSeconds(10));
        return true;
    }
}
