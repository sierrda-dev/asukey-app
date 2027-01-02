using Asukey.Core.Model;
using Asukey.Core.Security;
using Asukey.Core.Tools;
using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Automation;
using Microsoft.UI.Xaml.Controls;
using Microsoft.UI.Xaml.Media;
using static Asukey.Core.L10n.Strings;

namespace Asukey.App.Views;

/// <summary>Carte « Sécurité de connexion », libellés d'alerte et pastille de robustesse d'une fiche.</summary>
public sealed partial class ItemDetail
{
    /// <summary>Le site accepte les clés d'accès (catalogue intégré ou liste publique) : page où en créer une, sinon le site.</summary>
    internal static (bool Accepts, Uri? Go) PasskeyOffer(VaultItem it)
    {
        var url = it.Field("url");
        var known = ServiceCatalog.ForUrl(url);
        var listed = PasskeyDirectory.ForUrl(url);
        if (known?.Passkey != true && listed == null) return (false, null);
        var target = listed?.Documentation ?? listed?.Url ?? url;
        if (target.Length == 0) return (true, null);
        if (!target.Contains("://", StringComparison.Ordinal)) target = "https://" + target;
        return (true, Uri.TryCreate(target, UriKind.Absolute, out var go) ? go : null);
    }

    private StackPanel? SignInSecurity(VaultItem it, bool canEdit)
    {
        if (it.Category != Categories.Login || it.DeletedAt != null) return null;
        var hasPw = it.Field("password").Length > 0;
        var hasPk = (it.Passkeys?.Count ?? 0) > 0;
        var has2fa = it.Field("totp").Length > 0 || it.Custom.Any(c => c.Type == "totp" && c.Value.Length > 0);
        if (!hasPw && !hasPk) return null;
        var level = hasPk ? 3 : has2fa ? 2 : 1;
        var (pkAccepted, pkGo) = PasskeyOffer(it);
        var pkOpen = !hasPk && pkAccepted && it.Ignore?.Contains("passkey") != true;
        var tfaOpen = !has2fa && _shell.CurrentReport()?.TwoFactor.Contains(it.Id) == true && it.Ignore?.Contains("twofa") != true;

        var (title, line) = level switch
        {
            3 => (T("Connexion maximale"), T("Windows Hello suffit, rien à retenir ni à voler.")),
            2 => (T("Connexion renforcée"), T("Un code à usage unique protège ton mot de passe.")),
            _ => (T("Connexion simple"), T("Seul le mot de passe protège ce compte.")),
        };
        var hc = Theme.HighContrast;

        var actionAt = level < 3 && pkOpen && pkGo != null ? 2 : level < 2 && tfaOpen && canEdit ? 1 : -1;

        string PkState() => hasPk ? T("Clé d'accès : enregistrée") : pkOpen ? T("Clé d'accès : possible sur ce site") : T("Clé d'accès : non proposée");
        string TfaState() => has2fa ? T("2FA : activée") : tfaOpen ? T("2FA : possible sur ce site") : T("2FA : non configurée");
        var detail = string.Join("\n", line, "", PkState(), TfaState());

        var steps = new (string Label, string Glyph, bool On, SolidColorBrush Color, string State)[]
        {
            (T("Mot de passe"), "\uE72E", hasPw, Theme.StepPassword, hasPw ? T("En place") : T("Aucun")),
            (T("Code 2FA"), "\uE916", has2fa, Theme.StepTwoFactor, has2fa ? T("En place") : tfaOpen ? T("Possible ici") : T("Aucun")),
            (T("Clé d'accès"), "\uE8D7", hasPk, Theme.StepPasskey, hasPk ? T("En place") : pkOpen ? T("Possible ici") : T("Aucune")),
        };

        var sectionLabel = new TextBlock { Text = T("Sécurité de connexion"), FontSize = Theme.Caption, FontWeight = Microsoft.UI.Text.FontWeights.SemiBold, Foreground = Theme.Muted, VerticalAlignment = VerticalAlignment.Center };
        var levelChip = Ui.Chip(title,
            fg: level == 3 ? Theme.Good : level == 2 ? Theme.Warn : Theme.Muted,
            bg: level == 3 ? Theme.GoodBg : level == 2 ? Theme.WarnBg : Theme.Tonal);
        levelChip.HorizontalAlignment = HorizontalAlignment.Right;
        var topRow = new Grid { ColumnSpacing = 12 };
        topRow.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1, GridUnitType.Star) });
        topRow.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });
        topRow.Children.Add(sectionLabel);
        Grid.SetColumn(levelChip, 1); topRow.Children.Add(levelChip);
        var head = Ui.V(4, topRow, new TextBlock { Text = line, FontSize = Theme.Caption, Foreground = Theme.Muted, TextWrapping = TextWrapping.Wrap });
        ToolTipService.SetToolTip(head, detail);
        AutomationProperties.SetHeadingLevel(sectionLabel, Microsoft.UI.Xaml.Automation.Peers.AutomationHeadingLevel.Level2);
        AutomationProperties.SetName(sectionLabel, T("Sécurité de connexion") + " : " + title);
        var signs = new List<FrameworkElement>();

        FrameworkElement Step(int i)
        {
            var s = steps[i];
            var isAction = i == actionAt;
            var bar = new Border { Height = 4, CornerRadius = Theme.Pill(4), Background = s.On ? s.Color : Theme.IdleBar, Margin = new Thickness(0, 0, 0, 12) };
            var sign = new Border
            {
                Width = 32, Height = 32, CornerRadius = Theme.RadiusSmall, VerticalAlignment = VerticalAlignment.Center, Margin = new Thickness(0, 0, 10, 0),
                Background = hc ? Theme.Transparent : s.On ? Theme.Soft(s.Color, Theme.Dark ? (byte)0x33 : (byte)0x2E) : Theme.Tonal,
                Child = Ui.Icon(s.Glyph, 16, s.On ? Theme.Ink : isAction ? Theme.AccentText : Theme.Muted),
            };
            signs.Add(sign);
            var name = new TextBlock { Text = s.Label, FontSize = Theme.Body, FontWeight = s.On || isAction ? Microsoft.UI.Text.FontWeights.SemiBold : Microsoft.UI.Text.FontWeights.Normal, Foreground = s.On || isAction ? Theme.Ink : Theme.Muted, TextTrimming = TextTrimming.CharacterEllipsis };
            var state = new TextBlock { Text = isAction ? T("Ajouter") : s.State, FontSize = Theme.Caption, Foreground = isAction ? Theme.AccentText : Theme.Muted, FontWeight = isAction ? Microsoft.UI.Text.FontWeights.SemiBold : Microsoft.UI.Text.FontWeights.Normal, TextTrimming = TextTrimming.CharacterEllipsis };
            var words = Ui.V(0, name, state); words.VerticalAlignment = VerticalAlignment.Center;
            var line2 = new Grid { ColumnDefinitions = { new ColumnDefinition { Width = GridLength.Auto }, new ColumnDefinition { Width = new GridLength(1, GridUnitType.Star) } }, Children = { sign, words } };
            Grid.SetColumn(words, 1);
            var col = new StackPanel { Children = { bar, line2 } };
            if (!isAction)
            {
                AutomationProperties.SetName(name, s.Label + ", " + s.State); AutomationProperties.SetAccessibilityView(state, Microsoft.UI.Xaml.Automation.Peers.AccessibilityView.Raw);
                return col;
            }

            var kind = i == 2 ? "passkey" : "twofa";
            var b = new Button { Content = col, Padding = new Thickness(6), Margin = new Thickness(-6), CornerRadius = Theme.RadiusControl, BorderThickness = new Thickness(0), HorizontalAlignment = HorizontalAlignment.Stretch, HorizontalContentAlignment = HorizontalAlignment.Stretch };
            Ui.Paint(b, Theme.Transparent, Theme.Hover, Theme.Ink);
            if (kind == "passkey" && pkGo is { } go)
            {
                b.Click += (_, _) => _ = Windows.System.Launcher.LaunchUriAsync(go);
                ToolTipService.SetToolTip(b, T("Crée-la dans les réglages de sécurité du site : l'extension asukey l'enregistrera ici."));
                AutomationProperties.SetName(b, T("Ajouter une clé d'accès"));
            }
            else
            {
                b.Click += (_, _) => _host.Run(_shell.EditAsync(it));
                ToolTipService.SetToolTip(b, T("Active la 2FA dans les réglages du site, puis ajoute son code dans cet élément."));
                AutomationProperties.SetName(b, T("Activer le 2FA"));
            }
            if (canEdit)
            {
                var id = it.Id;
                var menu = new MenuFlyout();
                var stop = new MenuFlyoutItem { Text = T("Ne plus proposer"), Icon = Ui.Icon("") };
                stop.Click += (_, _) =>
                {
                    _host.Run(IgnoreAlertAsync(id, kind, true));
                    _host.NotifyUndo(T("Suggestion ignorée."), () => _host.Run(IgnoreAlertAsync(id, kind, false)));
                };
                menu.Items.Add(stop);
                b.ContextFlyout = menu;
            }
            return b;
        }

        var track = new Grid { ColumnSpacing = 14, Margin = new Thickness(0, 14, 0, 0) };
        for (var i = 0; i < steps.Length; i++)
        {
            track.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1, GridUnitType.Star) });
            var part = Step(i);
            Grid.SetColumn(part, i); track.Children.Add(part);
        }
        var card = new Border
        {
            Background = Theme.CardBg, BorderBrush = Theme.LayerStroke, BorderThickness = new Thickness(1), CornerRadius = Theme.RadiusCard,
            Padding = new Thickness(18, 16, 18, 16), Margin = new Thickness(0, 22, 0, 26), Child = Ui.V(0, head, track),
        };
        card.SizeChanged += (_, e) => { foreach (var sign in signs) sign.Visibility = e.NewSize.Width < 440 ? Visibility.Collapsed : Visibility.Visible; };
        return new StackPanel { Children = { card } };
    }

    private static string IssueLabel(string code) => code switch
    {
        "breached" => T("trouvé dans une fuite de données"), "weak" => T("mot de passe faible"), "reused" => T("mot de passe réutilisé"),
        "predictable" => T("mot de passe prévisible"), "similar" => T("proche d'un autre mot de passe"),
        "twofa" => T("2FA disponible sur ce site"), "insecure" => T("adresse non sécurisée (http)"), "old" => T("plus d'un an sans changement"),
        "expiring" => T("expire bientôt"), "duplicate" => T("doublon d'un autre élément"), _ => code,
    };

    private static Border StrengthBadge(string pw)
    {
        var s = Strength.Evaluate(pw);
        var ink = s.Score <= 1 ? Theme.Bad : s.Score == 2 ? Theme.Warn : Theme.Good;
        var fill = s.Score <= 1 ? Theme.BadFill : s.Score == 2 ? Theme.WarnFill : Theme.GoodFill;
        var gauge = new StackPanel { Orientation = Orientation.Horizontal, Spacing = 3, VerticalAlignment = VerticalAlignment.Center };
        var lit = Math.Clamp(s.Score, 1, 4);
        for (var i = 0; i < 4; i++)
            gauge.Children.Add(new Border { Width = 11, Height = 4, CornerRadius = new CornerRadius(2), Background = i < lit ? fill : Theme.Soft(Theme.Ink, Theme.Dark ? (byte)0x40 : (byte)0x2A) });
        var label = new TextBlock { Text = T(s.Label), FontSize = Theme.Caption, FontWeight = Microsoft.UI.Text.FontWeights.SemiBold, Foreground = ink, VerticalAlignment = VerticalAlignment.Center, TextLineBounds = TextLineBounds.Tight };
        var badge = new Border
        {
            Child = Ui.H(8, label, gauge), Padding = new Thickness(10, 4, 10, 4), CornerRadius = Theme.Pill(24), VerticalAlignment = VerticalAlignment.Center,
            Background = Theme.HighContrast ? Theme.Transparent : Theme.Soft(fill, Theme.Dark ? (byte)0x33 : (byte)0x1F),
            BorderBrush = Theme.Ink, BorderThickness = new Thickness(Theme.HighContrast ? 1 : 0),
        };
        ToolTipService.SetToolTip(badge, $"{s.Bits} bits · {Strength.CrackTime(s.Bits)}");
        AutomationProperties.SetName(badge, T(s.Label));
        return badge;
    }
}
