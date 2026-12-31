using Asukey.App.Services;
using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Controls;
using Microsoft.UI.Xaml.Input;
using Microsoft.UI.Xaml.Media;

namespace Asukey.App.Views;

/// <summary>
/// Barre de défilement fine (0.3.1) : une pastille gris clair de 6 px aux bouts arrondis, toujours visible quand il y a
/// de quoi défiler, sans flèches ni piste ; elle s'élargit à 8 px et s'éclaircit au survol, et se fait glisser à la
/// souris. La barre de Windows est masquée, mais la molette, le pavé tactile, le clavier et le Narrateur font défiler
/// comme avant (c'est toujours le ScrollViewer qui défile).
/// </summary>
internal static class SlimScroll
{
    private const double Inset = 8;      // marge en haut et en bas de la piste
    private const double MinThumb = 20;  // hauteur minimale de la pastille
    private const double MaxShare = 0.1; // la pastille ne dépasse pas le dixième de la piste (0.3.1, courte)
    private const double MaxThumb = 48;  // ni 48 px

    /// <summary>Entoure <paramref name="sv"/> d'une grille qui porte la pastille ; à placer là où allait le ScrollViewer.</summary>
    public static Grid Wrap(ScrollViewer sv)
    {
        sv.VerticalScrollBarVisibility = ScrollBarVisibility.Hidden;
        var host = new Grid();
        // Le ScrollViewer garde son placement (ligne, colonne) dans son parent : il le transmet à la grille.
        Grid.SetRow(host, Grid.GetRow(sv)); Grid.SetColumn(host, Grid.GetColumn(sv));
        Grid.SetRowSpan(host, Grid.GetRowSpan(sv)); Grid.SetColumnSpan(host, Grid.GetColumnSpan(sv));
        Grid.SetRow(sv, 0); Grid.SetColumn(sv, 0); Grid.SetRowSpan(sv, 1); Grid.SetColumnSpan(sv, 1);
        host.Children.Add(sv);

        var idle = Brush(Theme.Dark ? (byte)0x80 : (byte)0x5C);
        var hot = Brush(Theme.Dark ? (byte)0xC8 : (byte)0x8C);
        var thumb = new Border { Width = 6, CornerRadius = new CornerRadius(3), Background = idle, HorizontalAlignment = HorizontalAlignment.Center };
        var move = new TranslateTransform();
        // Zone de prise plus large que la pastille (14 px), transparente, au bord droit.
        var grip = new Border
        {
            Width = 14, HorizontalAlignment = HorizontalAlignment.Right, VerticalAlignment = VerticalAlignment.Top,
            Background = new SolidColorBrush(Microsoft.UI.Colors.Transparent), Child = thumb, RenderTransform = move, Visibility = Visibility.Collapsed,
        };
        host.Children.Add(grip);
        // Visible dès que le contenu dépasse (revue design) : plus seulement au survol, sinon on ne voit pas qu'il reste
        // de quoi défiler sous le pied d'une boîte. Le survol élargit encore la pastille.
        thumb.Opacity = 1;
        try { thumb.OpacityTransition = new ScalarTransition { Duration = TimeSpan.FromMilliseconds(150) }; }
        catch (Exception e) { Diagnostics.Log("Barre de défilement, fondu : " + e.Message); } // sans fondu, la pastille marche quand même
        if (!double.IsPositiveInfinity(sv.MaxHeight)) host.MaxHeight = sv.MaxHeight;
        sv.RegisterPropertyChangedCallback(FrameworkElement.MaxHeightProperty, (_, _) =>
        {
            host.MaxHeight = sv.MaxHeight;
        });

        double Track() => Math.Max(0, host.ActualHeight - 2 * Inset);
        void Update()
        {
            var extent = sv.ExtentHeight; var view = sv.ViewportHeight; var track = Track();
            if (extent <= view + 1 || track <= MinThumb) { grip.Visibility = Visibility.Collapsed; return; }
            grip.Visibility = Visibility.Visible;
            // Hauteur proportionnelle à la part visible, mais bornée : une pastille courte, comme dans les apps de Windows.
            var h = Math.Clamp(track * view / extent, MinThumb, Math.Max(MinThumb, Math.Min(MaxThumb, track * MaxShare)));
            thumb.Height = h; grip.Height = h;
            var max = extent - view;
            move.Y = Inset + (track - h) * Math.Clamp(sv.VerticalOffset / max, 0, 1);
        }
        sv.ViewChanged += (_, _) => Update();
        sv.SizeChanged += (_, _) => Update();
        host.SizeChanged += (_, _) => Update();
        sv.RegisterPropertyChangedCallback(ScrollViewer.ExtentHeightProperty, (_, _) => Update());
        sv.RegisterPropertyChangedCallback(ScrollViewer.ViewportHeightProperty, (_, _) => Update());

        // Survol : pastille plus large et plus claire.
        void Hot(bool on) { thumb.Width = on ? 8 : 6; thumb.CornerRadius = new CornerRadius(on ? 4 : 3); thumb.Background = on ? hot : idle; }
        var dragging = false;
        grip.PointerEntered += (_, _) => Hot(true);
        grip.PointerExited += (_, _) => { if (!dragging) Hot(false); };

        // Glisser la pastille : le contenu suit, sans animation.
        double startY = 0, startOffset = 0;
        grip.PointerPressed += (_, e) =>
        {
            if (!grip.CapturePointer(e.Pointer)) return;
            dragging = true; Hot(true);
            startY = e.GetCurrentPoint(host).Position.Y; startOffset = sv.VerticalOffset;
            e.Handled = true;
        };
        grip.PointerMoved += (_, e) =>
        {
            if (!dragging) return;
            var free = Track() - thumb.Height;
            if (free <= 0) return;
            var max = sv.ExtentHeight - sv.ViewportHeight;
            var offset = startOffset + (e.GetCurrentPoint(host).Position.Y - startY) * max / free;
            sv.ChangeView(null, Math.Clamp(offset, 0, max), null, disableAnimation: true);
            e.Handled = true;
        };
        void EndDrag(PointerRoutedEventArgs e) { if (!dragging) return; dragging = false; grip.ReleasePointerCapture(e.Pointer); Hot(false); }
        grip.PointerReleased += (_, e) => EndDrag(e);
        grip.PointerCaptureLost += (_, _) => { dragging = false; Hot(false); };
        return host;
    }

    /// <summary>
    /// Au premier affichage, le bas de la zone s'arrête entre deux blocs : une ligne à moitié coupée au-dessus du pied
    /// est masquée, et le défilement la montre ensuite en entier.
    /// </summary>
    public static void EndAbovePartialLine(ScrollViewer sv)
    {
        var snapping = false;
        void Snap()
        {
            if (snapping || sv.VerticalOffset > 1 || sv.Content is not FrameworkElement content) return;
            var view = sv.ViewportHeight;
            if (view < 80) return;
            var panel = ContentPanel(content);
            if (panel == null) return;
            double? cut = null;
            foreach (var child in panel.Children)
            {
                if (child is not FrameworkElement fe || fe.Visibility != Visibility.Visible || fe.ActualHeight < 1) continue;
                Windows.Foundation.Point pt;
                try { pt = fe.TransformToVisual(sv).TransformPoint(new Windows.Foundation.Point(0, 0)); }
                catch (Exception) { return; }
                var y0 = pt.Y;
                var y1 = y0 + fe.ActualHeight;
                if (y0 > 24 && y0 < view - 1 && y1 > view + 1)
                    cut = cut is null ? y0 : Math.Min(cut.Value, y0);
            }
            if (cut is not { } top) return;
            var next = sv.ActualHeight - (view - top);
            if (next < 80) return;
            if (Math.Abs(sv.MaxHeight - next) < 1) return;
            snapping = true;
            sv.MaxHeight = next;
            snapping = false;
        }
        void Queue() => sv.DispatcherQueue?.TryEnqueue(Snap);
        sv.Loaded += (_, _) => Queue();
        sv.SizeChanged += (_, _) => Queue();
        if (sv.Content is FrameworkElement body) body.SizeChanged += (_, _) => Queue();
    }

    private static Panel? ContentPanel(FrameworkElement content)
    {
        if (content is Panel panel) return panel;
        if (content is Border { Child: FrameworkElement inner }) return ContentPanel(inner);
        return null;
    }

    private static SolidColorBrush Brush(byte alpha)
    {
        if (Theme.HighContrast) return Theme.Ink;
        var c = Theme.Dark ? Microsoft.UI.Colors.White : Microsoft.UI.Colors.Black;
        return new SolidColorBrush(Windows.UI.Color.FromArgb(alpha, c.R, c.G, c.B));
    }
}
