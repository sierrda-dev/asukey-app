using Android.App;
using Android.Content;
using Android.OS;
using AndroidX.Core.App;
using Asukey.Core.Security;
using static Asukey.Droid.L10n;

namespace Asukey.Droid;

/// <summary>Notification des échéances (cartes, pièces d'identité, clés d'API), une fois par jour au déverrouillage, comme sur Windows.</summary>
static class Notifications
{
    const string Channel = "echeances";

    public static void CreateChannels(Context c)
    {
        if (Build.VERSION.SdkInt < BuildVersionCodes.O) return;
        var nm = (NotificationManager)c.GetSystemService(Context.NotificationService)!;
        nm.CreateNotificationChannel(new NotificationChannel(Channel, T("Échéances"), NotificationImportance.Default) { Description = T("Cartes et documents qui expirent bientôt") });
    }

    public static void CheckExpiry()
    {
        if (!App.Settings.ExpiryNotifications || App.Session is not { } s) return;
        var today = DateTime.Now.ToString("yyyy-MM-dd");
        if (App.Settings.LastExpiryNotice == today) return;
        var soon = Watchtower.Upcoming(s.Items, 30);
        if (soon.Count == 0) return;
        App.Settings.LastExpiryNotice = today;
        App.SaveSettings();
        if (Build.VERSION.SdkInt >= BuildVersionCodes.Tiramisu &&
            App.Context.CheckSelfPermission("android.permission.POST_NOTIFICATIONS") != Android.Content.PM.Permission.Granted) return;
        var first = soon[0];
        var text = soon.Count == 1 ? T("{0} expire le {1:d MMMM}.", first.Item.Title, first.When) : T("{0} et {1} autres éléments expirent dans les 30 jours.", first.Item.Title, soon.Count - 1);
        var open = PendingIntent.GetActivity(App.Context, 0, new Intent(App.Context, typeof(UI.MainActivity)).PutExtra("page", "watchtower"), PendingIntentFlags.Immutable | PendingIntentFlags.UpdateCurrent);
        var n = new NotificationCompat.Builder(App.Context, Channel)!
            .SetSmallIcon(Resource.Drawable.ms_schedule)!
            .SetContentTitle(T("Échéances à venir"))!
            .SetContentText(text)!
            .SetContentIntent(open)!
            .SetAutoCancel(true)!
            .Build()!;
        NotificationManagerCompat.From(App.Context)!.Notify(1, n);
    }
}
