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

#if CAPTURES
    /// <summary>La machine des captures coupe les animations : les rejouer quand même pour les voir.</summary>
    internal static bool Force;
#endif

    public static bool Enabled
    {
        get
        {
#if CAPTURES
            if (Force) return true;
#endif
            try { return Settings.AnimationsEnabled; } catch { return true; }
        }
    }

    /// <summary>
    /// Fait entrer <paramref name="e"/> : opacité 0 → 1 et montée de <paramref name="rise"/> px, courbe qui freine en
    /// fin de course (comme Windows 11). Sans danger sur un élément qui a un RenderTransform : la montée passe par la
    /// propriété Translation du visuel, pas par la transformation XAML.
    /// </summary>
    public static void Enter(UIElement? e, int ms = PageMs, float rise = 6, int delay = 0)
    {
        if (e == null || !Enabled) return;
        Visual? visual = null;
        try
        {
            visual = ElementCompositionPreview.GetElementVisual(e);
            visual.Opacity = 0; // pas d'image pleine avant le début du fondu
            if (e is FrameworkElement { IsLoaded: false } fe)
            {
                void OnLoaded(object s, RoutedEventArgs a) { fe.Loaded -= OnLoaded; Play(e, visual, ms, rise, delay); }
                fe.Loaded += OnLoaded;
            }
            else Play(e, visual, ms, rise, delay);
        }
        catch (Exception ex)
        {
            if (visual != null) visual.Opacity = 1;
            Diagnostics.Log("Transition : " + ex.Message);
        }
    }

    private static void Play(UIElement e, Visual visual, int ms, float rise, int delay = 0)
    {
        try
        {
            var c = visual.Compositor;
            var ease = c.CreateCubicBezierEasingFunction(new Vector2(0.1f, 0.9f), new Vector2(0.2f, 1f));
            var fade = c.CreateScalarKeyFrameAnimation();
            fade.InsertKeyFrame(0f, 0f);
            fade.InsertKeyFrame(1f, 1f, ease);
            fade.Duration = TimeSpan.FromMilliseconds(ms);
            fade.DelayTime = TimeSpan.FromMilliseconds(delay); fade.DelayBehavior = AnimationDelayBehavior.SetInitialValueBeforeDelay;
            visual.StartAnimation("Opacity", fade);
            if (rise != 0)
            {
                ElementCompositionPreview.SetIsTranslationEnabled(e, true);
                var slide = c.CreateVector3KeyFrameAnimation();
                slide.InsertKeyFrame(0f, new Vector3(0, rise, 0));
                slide.InsertKeyFrame(1f, Vector3.Zero, ease);
                slide.Duration = TimeSpan.FromMilliseconds(ms + 40); // la montée finit juste après le fondu : plus doux
                slide.DelayTime = fade.DelayTime; slide.DelayBehavior = fade.DelayBehavior;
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

    /// <summary>Déroulement d'un volet (options de la fiche, historique) : assez lent pour suivre le mouvement.</summary>
    public const int UnrollMs = 240;

    /// <summary>Chevron de <paramref name="size"/> px qui pivote d'un demi-tour quand son volet s'ouvre.</summary>
    public static void Turn(FrameworkElement chevron, bool open, float size)
    {
        try
        {
            chevron.Width = chevron.Height = size;
            chevron.CenterPoint = new Vector3(size / 2, size / 2, 0);
            chevron.RotationTransition = Enabled ? new ScalarTransition { Duration = TimeSpan.FromMilliseconds(UnrollMs) } : null;
            chevron.Rotation = open ? 180 : 0;
        }
        catch (Exception ex) { Diagnostics.Log("Chevron : " + ex.Message); }
    }

    /// <summary>
    /// Pilule qui sort d'un bouton (1.0.0) : elle grandit avec un léger rebond depuis un point de son bord haut (ou
    /// bas), à <paramref name="inset"/> px de la droite (ou de la gauche), et y retourne en se fermant.
    /// </summary>
    public static void Pop(FrameworkElement e, bool open, float inset, bool fromLeft = false, bool fromBottom = false)
    {
        Visual? visual = null;
        try
        {
            visual = ElementCompositionPreview.GetElementVisual(e);
            visual.StopAnimation("Scale"); visual.StopAnimation("Opacity");
            if (!Enabled) { visual.Scale = Vector3.One; visual.Opacity = 1; return; }
            var c = visual.Compositor;
            // La largeur n'est connue qu'après la mise en page : le point de départ la suit.
            var center = c.CreateExpressionAnimation($"Vector3({(fromLeft ? "r" : "this.Target.Size.X - r")}, {(fromBottom ? "this.Target.Size.Y" : "0")}, 0)");
            center.SetScalarParameter("r", inset);
            visual.StartAnimation("CenterPoint", center);
            var small = new Vector3(0.25f, 0.25f, 1);
            if (open)
            {
                visual.Opacity = 1;
                var spring = c.CreateSpringVector3Animation();
                spring.InitialValue = small; spring.FinalValue = Vector3.One;
                spring.DampingRatio = 0.72f; spring.Period = TimeSpan.FromMilliseconds(60);
                visual.StartAnimation("Scale", spring);
                return;
            }
            var ease = c.CreateCubicBezierEasingFunction(new Vector2(0.4f, 0f), new Vector2(1f, 1f));
            var shrink = c.CreateVector3KeyFrameAnimation();
            shrink.InsertKeyFrame(1f, small, ease); shrink.Duration = TimeSpan.FromMilliseconds(UnrollMs - 60);
            var fade = c.CreateScalarKeyFrameAnimation();
            fade.InsertKeyFrame(1f, 0f, ease); fade.Duration = TimeSpan.FromMilliseconds(UnrollMs - 60);
            visual.StartAnimation("Scale", shrink); visual.StartAnimation("Opacity", fade);
        }
        catch (Exception ex)
        {
            if (visual != null) { visual.Scale = Vector3.One; visual.Opacity = 1; }
            Diagnostics.Log("Pilule : " + ex.Message);
        }
    }
}

/// <summary>
/// Volet qui se déroule (1.0.0) : sa hauteur passe de 0 à celle de son contenu, et ce qui suit descend avec lui.
/// Fermé, le contenu est retiré de la tabulation. Immédiat quand Windows coupe les animations.
/// </summary>
internal sealed class Unroll : Grid
{
    private readonly FrameworkElement _content;
    private Microsoft.UI.Xaml.Media.Animation.Storyboard? _running;

    public bool IsOpen { get; private set; }

    public Unroll(FrameworkElement content)
    {
        _content = content;
        content.VerticalAlignment = VerticalAlignment.Top;
        content.Visibility = Visibility.Collapsed;
        Height = 0;
        Children.Add(content);
        var clip = new Microsoft.UI.Xaml.Media.RectangleGeometry();
        Clip = clip;
        // 12 px de marge de chaque côté : la teinte de survol des lignes déborde du texte.
        SizeChanged += (_, e) => clip.Rect = new Windows.Foundation.Rect(-12, 0, e.NewSize.Width + 24, e.NewSize.Height);
    }

    public void Toggle()
    {
        IsOpen = !IsOpen;
        var from = ActualHeight;
        _running?.Stop(); _running = null;
        if (IsOpen) _content.Visibility = Visibility.Visible;
        if (!Motion.Enabled || !IsLoaded) { Finish(); return; }
        double to = 0;
        if (IsOpen)
        {
            _content.Measure(new Windows.Foundation.Size(ActualWidth, double.PositiveInfinity));
            to = _content.DesiredSize.Height;
        }
        Height = from;
        var a = new Microsoft.UI.Xaml.Media.Animation.DoubleAnimation
        {
            From = from, To = to, Duration = TimeSpan.FromMilliseconds(Motion.UnrollMs), EnableDependentAnimation = true, // la hauteur déplace la suite de la page
            EasingFunction = new Microsoft.UI.Xaml.Media.Animation.CubicEase { EasingMode = Microsoft.UI.Xaml.Media.Animation.EasingMode.EaseOut },
        };
        Microsoft.UI.Xaml.Media.Animation.Storyboard.SetTarget(a, this);
        Microsoft.UI.Xaml.Media.Animation.Storyboard.SetTargetProperty(a, "Height");
        var sb = new Microsoft.UI.Xaml.Media.Animation.Storyboard { Children = { a } };
        sb.Completed += (_, _) => { if (!ReferenceEquals(_running, sb)) return; _running = null; Finish(); sb.Stop(); };
        _running = sb;
        sb.Begin();
        if (IsOpen) Motion.Enter(_content, Motion.UnrollMs, 0);
    }

    private void Finish()
    {
        Height = IsOpen ? double.NaN : 0;
        if (!IsOpen) _content.Visibility = Visibility.Collapsed;
    }
}
