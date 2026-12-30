using Asukey.App.Services;
using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Automation;
using Microsoft.UI.Xaml.Automation.Peers;
using Microsoft.UI.Xaml.Controls;
using static Asukey.Core.L10n.Strings;

namespace Asukey.App.Views;

/// <summary>Tous les raccourcis clavier sur une page (1.0.1) : Maj+F1, ou Réglages › À propos.</summary>
internal static class ShortcutsDialog
{
    public static async Task ShowAsync(AppHost host)
    {
        var panel = new StackPanel { MinWidth = 420 };
        void Group(string title, params (string Does, string Keys)[] rows)
        {
            var head = new TextBlock { Text = title, FontSize = Theme.Body, FontWeight = Microsoft.UI.Text.FontWeights.SemiBold, Foreground = Theme.Ink, Margin = new Thickness(0, panel.Children.Count == 0 ? 0 : 18, 0, 4) };
            AutomationProperties.SetHeadingLevel(head, AutomationHeadingLevel.Level2);
            panel.Children.Add(head);
            foreach (var (does, keys) in rows) panel.Children.Add(Line(does, keys));
        }
        string shift = T("Maj"), enter = T("Entrée"), delete = T("Suppr"), arrows = T("flèches");
        Group(T("Fiche ouverte"),
            (T("Copier l'identifiant"), "Ctrl+C"), (T("Copier le mot de passe"), $"Ctrl+{shift}+C"), (T("Copier le code 2FA"), "Ctrl+Alt+C"), (T("Modifier"), "Ctrl+E"));
        Group(T("Rechercher"),
            (T("Aller à la recherche"), "Ctrl+F"), (T("Ouvrir le premier résultat"), enter), (T("Copier son identifiant"), $"{shift}+{enter}"), (T("Copier son mot de passe"), $"Ctrl+{shift}+C"));
        Group(T("Liste et accueil"),
            (T("Tout sélectionner"), "Ctrl+A"), (T("Mettre à la corbeille"), delete), (T("Ranger un favori ou un champ épinglé"), $"Ctrl+{shift}+{arrows}"));
        Group("asukey",
            (T("Nouvel élément"), "Ctrl+N"), (T("Revenir en arrière"), "Alt+←"), (T("Réglages"), "Ctrl+,"), (T("Verrouiller"), "Ctrl+L"),
            (T("Agrandir ou réduire l'affichage"), "Ctrl+ +  /  −"), (T("Guide de démarrage"), "F1"), (T("Raccourcis clavier"), $"{shift}+F1"), (T("Quitter asukey"), "Ctrl+Q"));
        if (Native.ParseHotKey(host.Settings.QuickAccessHotKey) != null)
            Group(T("Depuis n'importe quelle application"),
                (T("Demander à asukey"), host.Settings.QuickAccessHotKey.Replace("Shift", shift, StringComparison.OrdinalIgnoreCase).Replace("Space", T("Espace"), StringComparison.OrdinalIgnoreCase)));
        await Dialogs.ShowAsync(new ContentDialog { Title = T("Raccourcis clavier"), Content = Ui.DialogScroll(panel), CloseButtonText = T("Fermer") });
    }

    private static Grid Line(string does, string keys)
    {
        var g = new Grid { MinHeight = 36, ColumnSpacing = 16, BorderBrush = Theme.Hairline, BorderThickness = new Thickness(0, 1, 0, 0) };
        g.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1, GridUnitType.Star) });
        g.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });
        g.Children.Add(new TextBlock { Text = does, FontSize = Theme.Body, Foreground = Theme.Ink, TextWrapping = TextWrapping.Wrap, VerticalAlignment = VerticalAlignment.Center });
        var k = new TextBlock { Text = keys, FontSize = Theme.Body, FontWeight = Microsoft.UI.Text.FontWeights.SemiBold, Foreground = Theme.Ink2, VerticalAlignment = VerticalAlignment.Center };
        Grid.SetColumn(k, 1); g.Children.Add(k);
        return g;
    }
}
