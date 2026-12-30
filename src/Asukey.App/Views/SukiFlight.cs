using Asukey.App.Services;
using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Controls;
using Microsoft.UI.Xaml.Media;
using Microsoft.UI.Xaml.Media.Animation;
using Windows.Foundation;

namespace Asukey.App.Views;

/// <summary>
/// Le coffre s'ouvre (1.0.1) : à la fin du premier démarrage, Suki glisse jusqu'à sa place,
/// en bas à droite.
/// </summary>
internal sealed partial class Suki
{
    private const int FlightMs = 560;
    private (Rect From, long At)? _arrival;

    /// <summary>D'où elle part (son dessin entier, position dans la fenêtre), juste avant que le coffre s'affiche.</summary>
    public void ArriveFrom(Rect? from) => _arrival = from is { Width: > 0 } r ? (r, Environment.TickCount64) : null;

    /// <summary>L'accueil vient de s'afficher : si elle arrive du premier démarrage, elle rejoint sa place et sourit un instant.</summary>
    public void Land(Grid root)
    {
        if (_arrival == null || _coin.Visibility != Visibility.Visible || _coin.Content is not SukiFace) return;
        _ = SettleFaceAsync(1300);
        _coin.UpdateLayout();
        LandOn((SukiFace)_coin.Content, root);
    }

    /// <summary>Elle rejoint <paramref name="to"/>. Faux si elle n'arrive de nulle part.</summary>
    private bool LandOn(SukiFace to, Grid root)
    {
        if (_arrival is not { } a) return false;
        _arrival = null;
        if (!Motion.Enabled || Environment.TickCount64 - a.At > 2000) return false; // coffre affiché sans elle : trop tard
        SukiFace? traveller = null;
        void Land() { if (traveller != null) root.Children.Remove(traveller); to.Opacity = 1; }
        try
        {
            var place = to.TransformToVisual(root).TransformBounds(new Rect(0, 0, to.ActualWidth, to.ActualHeight));
            if (place.Width <= 0) return false;
            var move = new CompositeTransform { TranslateX = a.From.X, TranslateY = a.From.Y };
            traveller = new SukiFace(a.From.Width, Mood.Happy, bare: true) { HorizontalAlignment = HorizontalAlignment.Left, VerticalAlignment = VerticalAlignment.Top, RenderTransform = move };
            to.Opacity = 0;
            root.Children.Add(traveller);
            var sb = new Storyboard();
            foreach (var (property, end) in new[] { ("TranslateX", place.X), ("TranslateY", place.Y), ("ScaleX", place.Width / a.From.Width), ("ScaleY", place.Width / a.From.Width) })
            {
                var part = new DoubleAnimation { To = end, Duration = TimeSpan.FromMilliseconds(FlightMs), EasingFunction = new CubicEase { EasingMode = EasingMode.EaseInOut } };
                Storyboard.SetTarget(part, move); Storyboard.SetTargetProperty(part, property);
                sb.Children.Add(part);
            }
            sb.Completed += (_, _) => Land();
            sb.Begin();
            return true;
        }
        catch (Exception e) { Diagnostics.Log("Suki, trajet : " + e.Message); Land(); return false; }
    }

    /// <summary>Elle revient des réglages : à prendre en compte une fois par la page qui a son visage.</summary>
    public bool TakeReturn() { var back = _back; _back = false; return back; }
}
