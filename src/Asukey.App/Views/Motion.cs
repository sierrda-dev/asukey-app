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

    /// <summary>Un élément qui glisse jusqu'à sa nouvelle place (1.0.1).</summary>
    public const int MoveMs = 280;

    /// <summary>
    /// Une seule courbe partout (1.0.1) : ce qui arrive ou se déplace part vite et se pose doucement, ce qui s'en va accélère.
    /// <see cref="Glide"/> est la même courbe pour les animations XAML.
    /// </summary>
    public static CompositionEasingFunction Out(Compositor c) => c.CreateCubicBezierEasingFunction(new Vector2(0.1f, 0.9f), new Vector2(0.2f, 1f));
    public static CompositionEasingFunction In(Compositor c) => c.CreateCubicBezierEasingFunction(new Vector2(0.4f, 0f), new Vector2(1f, 1f));
    public static Microsoft.UI.Xaml.Media.Animation.EasingFunctionBase Glide() =>
        new Microsoft.UI.Xaml.Media.Animation.ExponentialEase { Exponent = 6, EasingMode = Microsoft.UI.Xaml.Media.Animation.EasingMode.EaseOut };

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
            var ease = Out(c);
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

    /// <summary>Fait glisser <paramref name="e"/> depuis un décalage jusqu'à sa vraie place (1.0.1) : la mise en page, elle, est déjà faite.</summary>
    public static void Move(UIElement e, Vector3 from, int ms = MoveMs) => Slide(e, from, Vector3.Zero, ms);

    /// <summary>Décale <paramref name="e"/> en douceur, d'où qu'il soit, sans toucher à la mise en page.</summary>
    public static void SlideTo(UIElement e, Vector3 to, int ms = 220) => Slide(e, null, to, ms);

    private static void Slide(UIElement e, Vector3? from, Vector3 to, int ms)
    {
        try
        {
            if (!Enabled) { Put(e, to); return; }
            ElementCompositionPreview.SetIsTranslationEnabled(e, true);
            var visual = ElementCompositionPreview.GetElementVisual(e);
            var slide = visual.Compositor.CreateVector3KeyFrameAnimation();
            if (from is { } start) slide.InsertKeyFrame(0f, start);
            slide.InsertKeyFrame(1f, to, Out(visual.Compositor));
            slide.Duration = TimeSpan.FromMilliseconds(ms);
            visual.StartAnimation("Translation", slide);
        }
        catch (Exception ex) { Diagnostics.Log("Glissement : " + ex.Message); }
    }

    /// <summary>Pose <paramref name="e"/> à ce décalage, tout de suite.</summary>
    public static void Put(UIElement e, Vector3 at)
    {
        try
        {
            ElementCompositionPreview.SetIsTranslationEnabled(e, true);
            var visual = ElementCompositionPreview.GetElementVisual(e);
            visual.StopAnimation("Translation");
            visual.Properties.InsertVector3("Translation", at);
        }
        catch (Exception ex) { Diagnostics.Log("Glissement : " + ex.Message); }
    }

    /// <summary>Petit rebond d'un signe qui vient de changer (la coche d'une copie) ou d'une tuile qu'on soulève.</summary>
    public static void Bump(FrameworkElement e, float from, float to = 1)
    {
        try
        {
            var visual = ElementCompositionPreview.GetElementVisual(e);
            var c = visual.Compositor;
            visual.StartAnimation("CenterPoint", c.CreateExpressionAnimation("Vector3(this.Target.Size.X / 2, this.Target.Size.Y / 2, 0)"));
            if (!Enabled) { visual.StopAnimation("Scale"); visual.Scale = Vector3.One; return; }
            var spring = c.CreateSpringVector3Animation();
            spring.InitialValue = new Vector3(from, from, 1); spring.FinalValue = new Vector3(to, to, 1);
            spring.DampingRatio = 0.6f; spring.Period = TimeSpan.FromMilliseconds(50);
            visual.StartAnimation("Scale", spring);
        }
        catch (Exception ex) { Diagnostics.Log("Rebond : " + ex.Message); }
    }

    /// <summary>Un chiffre en remplace un autre : l'ancien sort par le haut, le nouveau monte. <paramref name="done"/> retire l'ancien.</summary>
    public static void Roll(UIElement old, UIElement fresh, float height, int delay, Action done)
    {
        try
        {
            var c = ElementCompositionPreview.GetElementVisual(fresh).Compositor;
            var batch = c.CreateScopedBatch(CompositionBatchTypes.Animation);
            foreach (var (e, from, to) in new[] { (old, 0f, -height), (fresh, height, 0f) })
            {
                ElementCompositionPreview.SetIsTranslationEnabled(e, true);
                var visual = ElementCompositionPreview.GetElementVisual(e);
                var slide = c.CreateVector3KeyFrameAnimation();
                slide.InsertKeyFrame(0f, new Vector3(0, from, 0)); slide.InsertKeyFrame(1f, new Vector3(0, to, 0), Out(c));
                slide.Duration = TimeSpan.FromMilliseconds(420);
                slide.DelayTime = TimeSpan.FromMilliseconds(delay); slide.DelayBehavior = AnimationDelayBehavior.SetInitialValueBeforeDelay;
                visual.StartAnimation("Translation", slide);
            }
            batch.End();
            batch.Completed += (_, _) => done();
        }
        catch (Exception ex) { Diagnostics.Log("Chiffre : " + ex.Message); done(); Put(fresh, Vector3.Zero); }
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
    public const int UnrollMs = 280;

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
    public static void Pop(FrameworkElement e, bool open, float inset, bool fromLeft = false, bool fromBottom = false, bool fromMiddle = false)
    {
        Visual? visual = null;
        try
        {
            visual = ElementCompositionPreview.GetElementVisual(e);
            visual.StopAnimation("Scale"); visual.StopAnimation("Opacity");
            if (!Enabled) { visual.Scale = Vector3.One; visual.Opacity = 1; return; }
            var c = visual.Compositor;
            // La largeur n'est connue qu'après la mise en page : le point de départ la suit.
            var center = c.CreateExpressionAnimation($"Vector3({(fromLeft ? "r" : "this.Target.Size.X - r")}, {(fromMiddle ? "this.Target.Size.Y / 2" : fromBottom ? "this.Target.Size.Y" : "0")}, 0)");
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
            var ease = In(c);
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

    /// <summary>Un menu qui s'ouvre sous (ou sur) son bouton : il grandit un peu depuis le coin du bouton, en fondu.</summary>
    public static void Drop(FrameworkElement e, bool fromLeft, bool fromBottom)
    {
        if (!Enabled) return;
        try
        {
            var visual = ElementCompositionPreview.GetElementVisual(e);
            var c = visual.Compositor;
            visual.StartAnimation("CenterPoint", c.CreateExpressionAnimation($"Vector3({(fromLeft ? "24" : "this.Target.Size.X - 24")}, {(fromBottom ? "this.Target.Size.Y" : "0")}, 0)"));
            var grow = c.CreateVector3KeyFrameAnimation();
            grow.InsertKeyFrame(0f, new Vector3(0.88f, 0.8f, 1)); grow.InsertKeyFrame(1f, Vector3.One, Out(c)); grow.Duration = TimeSpan.FromMilliseconds(260);
            visual.StartAnimation("Scale", grow);
            var fade = c.CreateScalarKeyFrameAnimation();
            fade.InsertKeyFrame(0f, 0f); fade.InsertKeyFrame(1f, 1f, Out(c)); fade.Duration = TimeSpan.FromMilliseconds(160);
            visual.StartAnimation("Opacity", fade);
        }
        catch (Exception ex) { Diagnostics.Log("Menu : " + ex.Message); }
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
            EasingFunction = Motion.Glide(),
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
