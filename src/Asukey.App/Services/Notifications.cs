using System.Security;
using Microsoft.Windows.AppNotifications;

namespace Asukey.App.Services;

/// <summary>
/// Notifications Windows (centre de notifications), via le Windows App SDK. Elles ne contiennent jamais de secret :
/// seulement des titres d'éléments et des dates. Toute erreur (notifications désactivées, application non empaquetée…) est ignorée.
/// </summary>
internal static class Notifications
{
    private static bool _registered;

    public static void Register()
    {
        try
        {
            AppNotificationManager.Default.NotificationInvoked += (_, _) => App.Window?.DispatcherQueue.TryEnqueue(App.Window.BringToFront);
            AppNotificationManager.Default.Register();
            _registered = true;
        }
        catch (Exception e) { Diagnostics.Log("Notifications : " + e.Message); }
    }

    public static void Unregister()
    {
        if (!_registered) return;
        try { AppNotificationManager.Default.Unregister(); } catch (Exception e) { Diagnostics.Log("Notifications : " + e.Message); }
    }

    public static void Show(string title, string text)
    {
        if (!_registered) return;
        try
        {
            var xml = $"<toast><visual><binding template=\"ToastGeneric\"><text>{SecurityElement.Escape(title)}</text><text>{SecurityElement.Escape(text)}</text></binding></visual></toast>";
            AppNotificationManager.Default.Show(new AppNotification(xml));
        }
        catch (Exception e) { Diagnostics.Log("Notifications : " + e.Message); }
    }
}
