using Microsoft.Windows.AppNotifications;
using Microsoft.Windows.AppNotifications.Builder;
using Ricochet.Core.Infrastructure;
using Ricochet.Core.Model;

namespace Ricochet.App.Services;

/// <summary>
/// Windows notifications: a download finished or failed, or a link was
/// copied while the window was hidden. Buttons come back through
/// <see cref="Invoked"/> as (action, id or url).
/// </summary>
public sealed class Notifications : IDisposable
{
    private bool _registered;

    public event Action<string, string>? Invoked;

    /// <summary>Used when Windows will not register this app for
    /// notifications (some unpackaged setups): the tray icon's own balloon.</summary>
    public Action<string, string>? Fallback { get; set; }

    public void Register()
    {
        try
        {
            AppNotificationManager.Default.NotificationInvoked += OnInvoked;
            AppNotificationManager.Default.Register();
            _registered = true;
        }
        catch (Exception error)
        {
            Log.Info("Windows notifications are unavailable here (" + error.Message.ReplaceLineEndings(" ").Trim() + "); using the tray instead.");
        }
    }

    private void OnInvoked(AppNotificationManager sender, AppNotificationActivatedEventArgs args)
    {
        args.Arguments.TryGetValue("action", out var action);
        args.Arguments.TryGetValue("value", out var value);
        Invoked?.Invoke(action ?? "show", value ?? string.Empty);
    }

    public void Finished(DownloadItem item)
    {
        var id = item.Id.ToString();
        Show(new AppNotificationBuilder()
            .AddArgument("action", "show").AddArgument("value", id)
            .AddText("Download complete")
            .AddText(item.FileName)
            .AddButton(new AppNotificationButton("Open").AddArgument("action", "open").AddArgument("value", id))
            .AddButton(new AppNotificationButton("Show in folder").AddArgument("action", "folder").AddArgument("value", id)),
            "Download complete", item.FileName);
    }

    public void Failed(DownloadItem item)
    {
        var id = item.Id.ToString();
        Show(new AppNotificationBuilder()
            .AddArgument("action", "show").AddArgument("value", id)
            .AddText("Download failed")
            .AddText(item.FileName)
            .AddText(item.Error ?? string.Empty)
            .AddButton(new AppNotificationButton("Retry").AddArgument("action", "retry").AddArgument("value", id)),
            "Download failed", item.FileName + (item.Error is { } e ? " Â· " + e : string.Empty));
    }

    public void LinkCopied(string url, string name)
    {
        Show(new AppNotificationBuilder()
            .AddArgument("action", "add").AddArgument("value", url)
            .AddText("Download this with Ricochet?")
            .AddText(name)
            .AddButton(new AppNotificationButton("Add").AddArgument("action", "add").AddArgument("value", url)),
            "Download this with Ricochet?", name);
    }

    public void Message(string title, string text) =>
        Show(new AppNotificationBuilder().AddArgument("action", "show").AddText(title).AddText(text), title, text);

    private void Show(AppNotificationBuilder builder, string title, string text)
    {
        if (!_registered)
        {
            Fallback?.Invoke(title, text);
            return;
        }
        try
        {
            AppNotificationManager.Default.Show(builder.BuildNotification());
        }
        catch (Exception error)
        {
            Log.Warn("Could not show a notification: " + error.Message);
            Fallback?.Invoke(title, text);
        }
    }

    public void Dispose()
    {
        if (!_registered) return;
        try { AppNotificationManager.Default.Unregister(); } catch (Exception) { }
        _registered = false;
    }
}
