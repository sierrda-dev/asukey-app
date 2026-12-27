#if CAPTURES
using Asukey.Core.Vault;
using Microsoft.UI.Xaml;
using Windows.Graphics;

namespace Asukey.App.Views;

/// <summary>Suki partout, dans le mode captures : chaque page de la pilule, sans toucher au navigateur.</summary>
internal sealed partial class SukiWindow
{
    internal RectInt32 CaptureBounds => new(AppWindow.Position.X, AppWindow.Position.Y, AppWindow.Size.Width, AppWindow.Size.Height);
    internal string CaptureState => $"{_page}, clavier : {HasKeyboard}, {CaptureBounds.Width} x {CaptureBounds.Height}, échelle {Scale}";

    internal async Task CaptureAskAsync(string text)
    {
        if (_page != Page.Ask) Call(null);
        await Task.Delay(300);
        if (_box != null) _box.Text = text;
    }

    internal void CaptureMission(string id)
    {
        if (_host.Session?.Get(id) is { } it) Follow(it, Services.ChangePassword.Propose(_host, it));
    }

    internal Task CaptureMissionCopyAsync(bool old) => MissionCopyAsync(old ? Field.Old : Field.New);
    internal Task CaptureMissionDoneAsync() => MissionDoneAsync();
}
#endif
