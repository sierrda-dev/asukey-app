using Asukey.App.Services;
using Microsoft.UI.Composition;
using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Media;

namespace Asukey.App.Views;

/// <summary>Fond entièrement transparent (1.0.1) : la fenêtre de Suki prend la forme de sa pilule.</summary>
internal sealed partial class ClearBackdrop : SystemBackdrop
{
    private static Windows.UI.Composition.Compositor? _compositor;

    protected override void OnTargetConnected(ICompositionSupportsSystemBackdrop connectedTarget, XamlRoot xamlRoot)
    {
        base.OnTargetConnected(connectedTarget, xamlRoot);
        Native.EnsureSystemQueue();
        _compositor ??= new Windows.UI.Composition.Compositor();
        connectedTarget.SystemBackdrop = _compositor.CreateColorBrush(Windows.UI.Color.FromArgb(0, 0, 0, 0));
    }

    protected override void OnTargetDisconnected(ICompositionSupportsSystemBackdrop disconnectedTarget)
    {
        var brush = disconnectedTarget.SystemBackdrop;
        disconnectedTarget.SystemBackdrop = null;
        brush?.Dispose();
        base.OnTargetDisconnected(disconnectedTarget);
    }
}
