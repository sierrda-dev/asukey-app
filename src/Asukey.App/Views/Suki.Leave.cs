using System.Numerics;
using Asukey.App.Services;
using Microsoft.UI.Composition;
using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Hosting;

namespace Asukey.App.Views;

/// <summary>Réglages (1.0.1) : Suki glisse sous le bord de la fenêtre en y entrant, et remonte en souriant quand on revient.</summary>
internal sealed partial class Suki
{
    private const int LeaveMs = 220, SmileMs = 800;
    private static readonly double CoinHeight = Math.Round(SukiFace.HeightOf(CoinWidth, whole: true));
    private static readonly float Below = (float)(CoinHeight + Theme.DockBottom) + 4; // juste sous le bord de la fenêtre

    private bool _away;     // page des réglages : ni pilule ni visage, seuls les messages restent
    private bool _back;     // elle en revient : elle remonte au lieu de surgir sur place
    private bool _leaving;  // en train de descendre : encore dessinée, déjà partie
    private bool _held;
    private int _exit;      // descente en cours : la fin d'une précédente ne la cache pas

    /// <summary>Plusieurs pages d'affilée (apparence changée depuis les réglages) : seule la dernière compte.</summary>
    public void Hold(Action work)
    {
        _held = true;
        try { work(); } finally { _held = false; Refresh(); }
    }

    private void Leave()
    {
        _leaving = true; _coin.IsHitTestVisible = false; _coin.Visibility = Visibility.Visible;
        var turn = ++_exit;
        if (!Motion.Enabled) { Gone(); return; }
        try
        {
            var visual = Still();
            var c = visual.Compositor;
            var slide = c.CreateVector3KeyFrameAnimation();
            slide.InsertKeyFrame(1f, new Vector3(0, Below, 0), c.CreateCubicBezierEasingFunction(new Vector2(0.4f, 0f), new Vector2(1f, 1f)));
            slide.Duration = TimeSpan.FromMilliseconds(LeaveMs);
            var batch = c.CreateScopedBatch(CompositionBatchTypes.Animation);
            visual.StartAnimation("Translation", slide);
            batch.Completed += (_, _) => { if (_leaving && turn == _exit) Gone(); };
            batch.End();
        }
        catch (Exception e) { Diagnostics.Log("Suki : " + e.Message); Gone(); }
    }

    /// <summary>Elle n'est plus là : cachée, et remise à sa place pour la prochaine fois.</summary>
    private void Gone()
    {
        _leaving = false; _coin.Visibility = Visibility.Collapsed; _coin.IsHitTestVisible = true;
        try { Still().Properties.InsertVector3("Translation", Vector3.Zero); }
        catch (Exception e) { Diagnostics.Log("Suki : " + e.Message); }
    }

    /// <summary>Vrai si elle revient des réglages : elle remonte, sourit, puis reprend son expression.</summary>
    private bool Return()
    {
        if (!_back || !Motion.Enabled) return false;
        try
        {
            var visual = Still();
            var rise = visual.Compositor.CreateSpringVector3Animation(); // dépasse un peu sa place, puis s'y pose
            rise.InitialValue = new Vector3(0, Below, 0); rise.FinalValue = Vector3.Zero;
            rise.DampingRatio = 0.62f; rise.Period = TimeSpan.FromMilliseconds(70);
            visual.StartAnimation("Translation", rise);
            _ = SettleFaceAsync(SmileMs);
            return true;
        }
        catch (Exception e) { Diagnostics.Log("Suki : " + e.Message); return false; }
    }

    private bool _smiling; // elle vient de revenir

    /// <summary>Elle sourit, puis reprend son expression au repos.</summary>
    private async Task SettleFaceAsync(int ms)
    {
        var face = new SukiFace(CoinWidth, Mood.Happy, whole: true, left: true); // neuf : pas de clignement au départ
        _coin.Content = face; _smiling = true;
        await Task.Delay(ms);
        _smiling = false;
        if (ReferenceEquals(_coin.Content, face)) face.Set(_rest);
    }

    /// <summary>La pilule à sa taille, sans l'animation d'avant.</summary>
    private Visual Still()
    {
        ElementCompositionPreview.SetIsTranslationEnabled(_coin, true);
        var visual = ElementCompositionPreview.GetElementVisual(_coin);
        visual.StopAnimation("Translation"); visual.StopAnimation("Scale"); visual.StopAnimation("Opacity");
        visual.Scale = Vector3.One; visual.Opacity = 1;
        return visual;
    }
}
