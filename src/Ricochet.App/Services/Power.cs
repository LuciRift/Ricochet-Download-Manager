using System.Diagnostics;
using System.Runtime.InteropServices;
using Ricochet.Core.Infrastructure;
using Ricochet.Core.Model;

namespace Ricochet.App.Services;

/// <summary>What happens when the queue runs dry, if anything.</summary>
public static partial class Power
{
    public static void After(AfterQueue action)
    {
        try
        {
            switch (action)
            {
                case AfterQueue.Sleep:
                    Log.Info("Queue finished: sleeping.");
                    SetSuspendState(false, false, false);
                    break;
                case AfterQueue.Shutdown:
                    // A minute's grace, cancellable with shutdown /a.
                    Log.Info("Queue finished: shutting down in 60 seconds.");
                    Process.Start(new ProcessStartInfo("shutdown", "/s /t 60 /c \"Ricochet finished its downloads.\"") { CreateNoWindow = true, UseShellExecute = false });
                    break;
            }
        }
        catch (Exception error)
        {
            Log.Warn("After-queue action failed: " + error.Message);
        }
    }

    [LibraryImport("powrprof.dll")]
    [return: MarshalAs(UnmanagedType.Bool)]
    private static partial bool SetSuspendState([MarshalAs(UnmanagedType.Bool)] bool hibernate, [MarshalAs(UnmanagedType.Bool)] bool force, [MarshalAs(UnmanagedType.Bool)] bool disableWakeEvent);
}
