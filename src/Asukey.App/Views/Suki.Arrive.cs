using System.Numerics;
using Asukey.App.Services;
using Microsoft.UI.Xaml.Hosting;
using Windows.Foundation;

namespace Asukey.App.Views;

/// <summary>Après le réveil sur l'écran de verrouillage (1.0.0), Suki glisse jusqu'à sa place en bas à droite.</summary>
internal sealed partial class Suki
{
    private const int ArriveMs = 560;
    private (Rect From, long At)? _arrival;
    private bool _arriving; // en route : elle garde son sourire

    /// <summary>D'où elle part (position dans la fenêtre), juste avant que le coffre s'affiche.</summary>
    public void ArriveFrom(Rect? from) => _arrival = from is { } r ? (r, Environment.TickCount64) : null;

    /// <summary>Vrai si elle vient de l'écran de verrouillage : elle n'a alors pas à surgir sur place.</summary>
    private bool Arrive()
    {
        if (_arrival is not { } a) return false;
        _arrival = null;
        if (!Motion.Enabled || Environment.TickCount64 - a.At > 2000) return false; // coffre affiché sans elle : trop tard
        try
        {
            _coin.UpdateLayout();
            if (_coin.ActualWidth <= 0) return false;
            var to = _coin.TransformToVisual(null).TransformBounds(new Rect(0, 0, _coin.ActualWidth, _coin.ActualHeight));
            var zoom = to.Width / _coin.ActualWidth;
            var start = new Vector3((float)((a.From.X + a.From.Width / 2 - to.X - to.Width / 2) / zoom), (float)((a.From.Y + a.From.Height / 2 - to.Y - to.Height / 2) / zoom), 0);
            var big = (float)(a.From.Width / to.Width);

            ElementCompositionPreview.SetIsTranslationEnabled(_coin, true);
            var visual = ElementCompositionPreview.GetElementVisual(_coin);
            visual.StopAnimation("Scale"); visual.StopAnimation("Opacity"); visual.StopAnimation("CenterPoint");
            visual.Opacity = 1; visual.CenterPoint = new Vector3((float)_coin.ActualWidth / 2, (float)_coin.ActualHeight / 2, 0);
            var c = visual.Compositor;
            var ease = c.CreateCubicBezierEasingFunction(new Vector2(0.45f, 0f), new Vector2(0.15f, 1f));
            var slide = c.CreateVector3KeyFrameAnimation();
            slide.InsertKeyFrame(0f, start); slide.InsertKeyFrame(1f, Vector3.Zero, ease); slide.Duration = TimeSpan.FromMilliseconds(ArriveMs);
            var shrink = c.CreateVector3KeyFrameAnimation();
            shrink.InsertKeyFrame(0f, new Vector3(big, big, 1)); shrink.InsertKeyFrame(1f, Vector3.One, ease); shrink.Duration = slide.Duration;
            visual.StartAnimation("Translation", slide); visual.StartAnimation("Scale", shrink);
            _ = SettleFaceAsync(ArriveMs + 60);
            return true;
        }
        catch (Exception e) { Diagnostics.Log("Suki : " + e.Message); return false; }
    }

    /// <summary>Elle sourit pendant le trajet, puis reprend son expression au repos.</summary>
    private async Task SettleFaceAsync(int ms)
    {
        var face = new SukiFace(84, Mood.Happy); // neuf : pas de clignement au départ
        _coin.Content = face; _arriving = true;
        await Task.Delay(ms);
        _arriving = false;
        if (ReferenceEquals(_coin.Content, face)) face.Set(_rest);
    }
}
