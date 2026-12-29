using System.Numerics;
using Asukey.App.Services;
using Microsoft.UI.Composition;
using Microsoft.UI.Dispatching;
using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Automation;
using Microsoft.UI.Xaml.Automation.Peers;
using Microsoft.UI.Xaml.Controls;
using Microsoft.UI.Xaml.Hosting;
using Microsoft.UI.Xaml.Media;

namespace Asukey.App.Views;

/// <summary>
/// Signe d'une copie (1.0.1) : le signe « Copier » devient une coche, et l'anneau autour se vide jusqu'à ce qu'asukey efface
/// le presse-papiers. Une autre copie, ou l'effacement, le remet au repos. Sans signe au repos (<c>idle</c> nul), il disparaît.
/// </summary>
internal sealed partial class CopyMark : Grid
{
    private const float Ring = 26, Line = 2;

    private readonly AppHost _host;
    private readonly string? _idle;
    private readonly Brush _ink, _done;
    private DispatcherQueueTimer? _back;
    private bool _on;

    public CopyMark(AppHost host, string? idle, Brush ink, Brush done)
    {
        _host = host; _idle = idle; _ink = ink; _done = done;
        Width = Height = Ring; IsHitTestVisible = false;
        AutomationProperties.SetAccessibilityView(this, AccessibilityView.Raw); // la copie est déjà annoncée
        Rest();
        Unloaded += (_, _) => Rest();
    }

    /// <summary>La copie vient de réussir.</summary>
    public void Done()
    {
        Rest();
        _on = true; Visibility = Visibility.Visible;
        var check = Sign("\uE73E", 13, _done);
        Motion.Bump(check, 0.3f);
        _host.ClipboardOver += Rest;
        var seconds = _host.Settings.ClipboardSeconds;
        var ring = seconds > 0 && Motion.Enabled && Drain(seconds);
        _back = DispatcherQueue.CreateTimer(); _back.IsRepeating = false;
        _back.Interval = ring ? TimeSpan.FromSeconds(seconds + 1) : TimeSpan.FromMilliseconds(1500); // l'effacement le remet au repos avant
        _back.Tick += (_, _) => Rest();
        _back.Start();
    }

    private void Rest()
    {
        _back?.Stop(); _back = null;
        if (_on) { _host.ClipboardOver -= Rest; ElementCompositionPreview.SetElementChildVisual(this, null); }
        _on = false;
        if (_idle != null) Sign(_idle, 16, _ink);
        else { Children.Clear(); Visibility = Visibility.Collapsed; }
    }

    private FontIcon Sign(string glyph, double size, Brush ink)
    {
        var icon = Ui.Icon(glyph, size, ink);
        icon.HorizontalAlignment = HorizontalAlignment.Center; icon.VerticalAlignment = VerticalAlignment.Center;
        Children.Clear(); Children.Add(icon);
        return icon;
    }

    /// <summary>L'anneau se vide sur le fil de composition : rien à redessiner pendant ces trente secondes.</summary>
    private bool Drain(int seconds)
    {
        try
        {
            var c = ElementCompositionPreview.GetElementVisual(this).Compositor;
            var circle = c.CreateEllipseGeometry();
            circle.Center = new Vector2(Ring / 2); circle.Radius = new Vector2((Ring - Line) / 2);
            var line = c.CreateSpriteShape(circle);
            line.StrokeBrush = c.CreateColorBrush(((SolidColorBrush)_done).Color); line.StrokeThickness = Line;
            line.StrokeStartCap = line.StrokeEndCap = CompositionStrokeCap.Round;
            line.CenterPoint = new Vector2(Ring / 2); line.RotationAngleInDegrees = -90; // il part du haut
            var drawing = c.CreateShapeVisual();
            drawing.Size = new Vector2(Ring); drawing.Shapes.Add(line);
            ElementCompositionPreview.SetElementChildVisual(this, drawing);
            var drain = c.CreateScalarKeyFrameAnimation();
            drain.InsertKeyFrame(0f, 0f); drain.InsertKeyFrame(1f, 1f, c.CreateLinearEasingFunction());
            drain.Duration = TimeSpan.FromSeconds(seconds);
            circle.StartAnimation("TrimStart", drain);
            return true;
        }
        catch (Exception ex) { Diagnostics.Log("Anneau : " + ex.Message); return false; }
    }
}
