using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Controls;
using static Asukey.Core.L10n.Strings;

namespace Asukey.App.Views;

/// <summary>Astuces de première ouverture (0.4.2) : trois bulles au plus, une seule fois, qu'on peut passer.</summary>
public sealed partial class ShellView
{
    private Button? _pinButton;

    private static bool OnScreen(FrameworkElement e) => e.XamlRoot != null && e.ActualWidth > 0 && e.Visibility == Visibility.Visible;

    private void ShowNavTips()
    {
        if (_host.Settings.NavTipsShown || _host.Session == null) return;
        _host.Settings.NavTipsShown = true;
        _host.SaveSettings();

        var steps = new List<(FrameworkElement Target, string Title, string Text)>();
        if (OnScreen(Search))
            steps.Add((Search, T("Une seule recherche"), T("Elle couvre tous tes coffres. Tape plusieurs mots pour affiner, par exemple « box famille ».")));
        if (_pinButton is { } pin && OnScreen(pin))
            steps.Add((pin, T("Épinglés"), T("Épingle un tag ou une catégorie pour l'avoir toujours à un clic.")));
        if (OnScreen(_categoryButton))
            steps.Add((_categoryButton, T("Des filtres qui restent"), T("La catégorie choisie reste quand tu changes de rubrique. Dans un coffre, sa puce te ramène à tous les coffres.")));
        if (steps.Count > 0) Show(0);

        void Show(int i)
        {
            var (target, title, text) = steps[i];
            var last = i == steps.Count - 1;
            var tip = new TeachingTip
            {
                Target = target, Title = title, Subtitle = text, IsLightDismissEnabled = false,
                PreferredPlacement = TeachingTipPlacementMode.Auto,
                CloseButtonContent = last ? T("OK") : T("Passer"),
                ActionButtonContent = last ? null : T("Suivant"),
            };
            if (steps.Count > 1) tip.Title = T("{0} · {1} sur {2}", title, i + 1, steps.Count);
            var next = false;
            tip.ActionButtonClick += (_, _) => { next = true; tip.IsOpen = false; };
            tip.Closed += (_, _) =>
            {
                Children.Remove(tip);
                if (next && _host.Session != null) Show(i + 1);
            };
            Children.Add(tip);
            tip.IsOpen = true;
        }
    }
}
