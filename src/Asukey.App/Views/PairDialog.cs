using System.Runtime.InteropServices.WindowsRuntime;
using Asukey.App.Services;
using Asukey.Core.Sync;
using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Automation;
using Microsoft.UI.Xaml.Controls;
using Microsoft.UI.Xaml.Media.Imaging;
using static Asukey.Core.L10n.Strings;

namespace Asukey.App.Views;

/// <summary>Code à donner à un nouvel appareil (1.0.2) : QR code, et la même chose à recopier. Cinq minutes, une seule fois.</summary>
internal static class PairDialog
{
    /// <param name="sample">Code d'exemple (captures) : rien n'est ouvert sur le réseau.</param>
    public static async Task ShowAsync(AppHost host, PairInvite? sample = null)
    {
        var d = new ContentDialog { Title = T("Ajouter un appareil"), PrimaryButtonText = T("Nouveau code"), CloseButtonText = T("Fermer") };
        var code = new StackPanel { Spacing = 14, HorizontalAlignment = HorizontalAlignment.Center };
        var left = Ui.Text("", Theme.Body, muted: true); left.HorizontalAlignment = HorizontalAlignment.Center;
        var until = DateTime.UtcNow;
        void Renew()
        {
            code.Children.Clear();
            if ((sample ?? host.Direct?.BeginPairing()) is not { } invite)
            {
                code.Children.Add(Ui.Text(T("Ce PC n'arrive pas à écouter le réseau local. Désactive puis réactive la synchronisation par le réseau local."), Theme.Body));
                left.Text = ""; d.IsPrimaryButtonEnabled = false;
                return;
            }
            until = DateTime.UtcNow + DirectService.PairLifetime;
            var (pixels, size) = QrImage.Draw(invite.ToUri(), 8);
            var image = new WriteableBitmap(size, size);
            pixels.CopyTo(image.PixelBuffer);
            var qr = new Border { Child = new Image { Source = image, Width = 216, Height = 216 }, CornerRadius = new CornerRadius(26), HorizontalAlignment = HorizontalAlignment.Center };
            AutomationProperties.SetName(qr.Child, T("QR code d'association"));
            var text = Ui.Text(invite.Display, 21, bold: true, select: true);
            text.FontFamily = Theme.Mono; text.HorizontalAlignment = HorizontalAlignment.Center; text.TextWrapping = TextWrapping.NoWrap;
            code.Children.Add(qr); code.Children.Add(text);
            Count();
        }
        void Count()
        {
            var rest = until - DateTime.UtcNow;
            left.Text = code.Children.Count < 2 ? "" : rest <= TimeSpan.Zero ? T("Ce code a expiré.") : T("Valable encore {0}, une seule fois.", rest.ToString(@"m\:ss", Culture));
        }
        Renew();
        var timer = App.Window.DispatcherQueue.CreateTimer();
        timer.Interval = TimeSpan.FromSeconds(1);
        timer.Tick += (_, _) => Count();
        timer.Start();
        d.PrimaryButtonClick += (_, e) => { e.Cancel = true; Renew(); };
        void Joined() => d.Hide();
        host.DirectJoined += Joined;
        host.Locked += Joined;

        d.Content = Ui.DialogScroll(Ui.V(18,
            Ui.Text(T("Sur l'autre appareil, ouvre asukey pour la première fois, réponds « Oui, sur un autre appareil », puis « En Wi-Fi, avec un code »."), Theme.Body, muted: true),
            code, left,
            Ui.Text(T("Ne montre ce code à personne : il donne ton coffre chiffré. Ton mot de passe maître reste nécessaire pour l'ouvrir et n'est jamais envoyé."), Theme.Caption, muted: true)));
        try { await Dialogs.ShowAsync(d); }
        finally { timer.Stop(); host.DirectJoined -= Joined; host.Locked -= Joined; host.Direct?.EndPairing(); }
    }
}
