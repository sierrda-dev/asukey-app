using System.Numerics;
using Asukey.App.Services;
using Microsoft.UI.Composition;
using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Controls;
using Microsoft.UI.Xaml.Hosting;

namespace Asukey.App.Views;

/// <summary>
/// Transitions douces (0.4.2) : un fondu court avec une montée de quelques pixels, joué sur le fil de composition.
/// Remplace les transitions de thème de WinUI (EntranceThemeTransition, ContentThemeTransition), plus longues et qui
/// faisaient glisser le contenu de 12 à 16 px à chaque clic, et rejouaient l'entrée en cascade des réglages après
/// chaque action. Rien quand Windows coupe les animations (Paramètres > Accessibilité > Effets visuels).
/// </summary>
internal static class Motion
{
    /// <summary>Changement de page (Sentinelle, Partage, Réglages, retour à la liste).</summary>
    public const int PageMs = 200;
    /// <summary>Changement de fiche ou de rubrique des réglages : plus court, on y passe souvent.</summary>
    public const int SwapMs = 150;
    /// <summary>Survol : apparition des actions d'une ligne, teinte du fond.</summary>
    public const int HoverMs = 120;

    private static readonly Windows.UI.ViewManagement.UISettings Settings = new();

    public static bool Enabled
    {
        get { try { return Settings.AnimationsEnabled; } catch { return true; } }
    }

    /// <summary>
    /// Fait entrer <paramref name="e"/> : opacité 0 → 1 et montée de <paramref name="rise"/> px, courbe qui freine en
    /// fin de course (comme Windows 11). Sans danger sur un élément qui a un RenderTransform : la montée passe par la
    /// propriété Translation du visuel, pas par la transformation XAML.
    /// </summary>
    public static void Enter(UIElement? e, int ms = PageMs, float rise = 6)
    {
        if (e == null || !Enabled) return;
        Visual? visual = null;
        try
        {
            visual = ElementCompositionPreview.GetElementVisual(e);
            visual.Opacity = 0; // pas d'image pleine avant le début du fondu
            if (e is FrameworkElement { IsLoaded: false } fe)
            {
                void OnLoaded(object s, RoutedEventArgs a) { fe.Loaded -= OnLoaded; Play(e, visual, ms, rise); }
                fe.Loaded += OnLoaded;
            }
            else Play(e, visual, ms, rise);
        }
        catch (Exception ex)
        {
            if (visual != null) visual.Opacity = 1;
            Diagnostics.Log("Transition : " + ex.Message);
        }
    }

    private static void Play(UIElement e, Visual visual, int ms, float rise)
    {
        try
        {
            var c = visual.Compositor;
            var ease = c.CreateCubicBezierEasingFunction(new Vector2(0.1f, 0.9f), new Vector2(0.2f, 1f));
            var fade = c.CreateScalarKeyFrameAnimation();
            fade.InsertKeyFrame(0f, 0f);
            fade.InsertKeyFrame(1f, 1f, ease);
            fade.Duration = TimeSpan.FromMilliseconds(ms);
            visual.StartAnimation("Opacity", fade);
            if (rise != 0)
            {
                ElementCompositionPreview.SetIsTranslationEnabled(e, true);
                var slide = c.CreateVector3KeyFrameAnimation();
                slide.InsertKeyFrame(0f, new Vector3(0, rise, 0));
                slide.InsertKeyFrame(1f, Vector3.Zero, ease);
                slide.Duration = TimeSpan.FromMilliseconds(ms + 40); // la montée finit juste après le fondu : plus doux
                visual.StartAnimation("Translation", slide);
            }
        }
        catch (Exception ex)
        {
            visual.Opacity = 1;
            Diagnostics.Log("Transition : " + ex.Message);
        }
    }

    /// <summary>
    /// Fondu des changements d'opacité de <paramref name="e"/> (actions qui apparaissent au survol).
    /// Jamais sur un élément qui a un RenderTransform : WinUI refuse alors OpacityTransition (« Access denied »).
    /// </summary>
    public static void SoftOpacity(UIElement e, int ms = HoverMs)
    {
        if (e.RenderTransform != null) return;
        try { e.OpacityTransition = new ScalarTransition { Duration = TimeSpan.FromMilliseconds(ms) }; }
        catch (Exception ex) { Diagnostics.Log("Fondu : " + ex.Message); }
    }

    /// <summary>Fondu des changements de fond d'un panneau (teinte de survol). Couleurs unies seulement.</summary>
    public static void SoftBackground(Panel p, int ms = HoverMs)
    {
        try { p.BackgroundTransition = new BrushTransition { Duration = TimeSpan.FromMilliseconds(ms) }; }
        catch (Exception ex) { Diagnostics.Log("Fondu du fond : " + ex.Message); }
    }
}
