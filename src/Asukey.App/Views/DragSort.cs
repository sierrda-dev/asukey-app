using System.Numerics;
using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Automation;
using Microsoft.UI.Xaml.Controls;
using Microsoft.UI.Xaml.Input;
using Windows.System;
using static Asukey.Core.L10n.Strings;

namespace Asukey.App.Views;

/// <summary>
/// Ranger des tuiles en les glissant (1.0.1) : la tuile suit la souris, les autres s'écartent, et elle se pose à sa place.
/// Souris et stylet ; au doigt, glisser fait défiler la page. Au clavier : Ctrl+Maj+flèches. Échap annule.
/// Rien n'est reconstruit : seules les cases de la grille changent.
/// </summary>
internal sealed class DragSort
{
    private const double Threshold = 8;

    private readonly Grid _grid;
    private readonly List<FrameworkElement> _tiles;
    private readonly int _columns;
    private readonly bool _backed; // un fond sous la tuile en main ; inutile quand elle est déjà pleine
    private readonly Action<IReadOnlyList<FrameworkElement>> _sorted;

    private FrameworkElement? _held;
    private Vector2 _start, _delta;
    private Vector2[] _slots = [];
    private int _from, _to;
    private bool _moving;
    private Border? _plate; // sous la tuile en main, pour la détacher des autres

    /// <summary>Une tuile est en main : le clic qui suit le relâchement ne compte pas.</summary>
    public static bool Busy { get; private set; }

    public DragSort(Grid grid, IEnumerable<FrameworkElement> tiles, int columns, Action<IReadOnlyList<FrameworkElement>> sorted, bool plate = true)
    {
        _grid = grid; _tiles = [.. tiles]; _columns = columns; _sorted = sorted; _backed = plate;
        if (_tiles.Count < 2) return;
        foreach (var tile in _tiles) Watch(tile);
#if CAPTURES
        Made.Add(this);
#endif
    }

    private Vector2 At(PointerRoutedEventArgs e) { var p = e.GetCurrentPoint(_grid).Position; return new((float)p.X, (float)p.Y); }

    private void Watch(FrameworkElement tile)
    {
        AutomationProperties.SetHelpText(tile, T("Ctrl+Maj+flèches pour déplacer"));
        tile.AddHandler(UIElement.PointerPressedEvent, new PointerEventHandler((_, e) =>
        {
            if (e.Pointer.PointerDeviceType == Microsoft.UI.Input.PointerDeviceType.Touch || !e.GetCurrentPoint(tile).Properties.IsLeftButtonPressed) return;
            _held = tile; _start = At(e); _moving = false;
        }), handledEventsToo: true);
        tile.PointerMoved += (_, e) =>
        {
            if (!ReferenceEquals(_held, tile)) return;
            var delta = At(e) - _start;
            if (!_moving) { if (delta.Length() < Threshold) return; Lift(); }
            Drag(delta);
        };
        tile.AddHandler(UIElement.PointerReleasedEvent, new PointerEventHandler((_, _) => Drop()), handledEventsToo: true);
        tile.PointerCaptureLost += (_, _) => Drop();
        tile.KeyDown += (_, e) =>
        {
            if (e.Key == VirtualKey.Escape && _moving) { e.Handled = true; Drop(cancel: true); return; }
            var by = e.Key switch { VirtualKey.Left => -1, VirtualKey.Right => 1, VirtualKey.Up => -_columns, VirtualKey.Down => _columns, _ => 0 };
            if (by == 0 || _held != null || !ShellView.IsKeyDown(VirtualKey.Control) || !ShellView.IsKeyDown(VirtualKey.Shift)) return;
            e.Handled = true;
            var from = _tiles.IndexOf(tile);
            if (from + by < 0 || from + by >= _tiles.Count) return;
            var before = _tiles.ToDictionary(t => t, t => t.ActualOffset);
            Place(from, from + by);
            foreach (var (t, at) in before) if (at != t.ActualOffset) Motion.Move(t, at - t.ActualOffset);
            _sorted(_tiles);
        };
    }

    private void Lift()
    {
        _moving = Busy = true;
        _slots = _tiles.Select(t => new Vector2(t.ActualOffset.X, t.ActualOffset.Y)).ToArray();
        _from = _to = _tiles.IndexOf(_held!);
        if (_plate != null) _grid.Children.Remove(_plate);
        var round = _held is Control c ? c.CornerRadius.TopLeft : 0;
        _plate = new Border { Background = _backed ? Theme.Surface : Theme.Transparent, BorderBrush = Theme.Line, BorderThickness = new Thickness(_backed ? 1 : 0), CornerRadius = new CornerRadius(round + 4), Margin = new Thickness(-4), IsHitTestVisible = false };
        Under(_from); _grid.Children.Add(_plate);
        Canvas.SetZIndex(_plate, 1); Canvas.SetZIndex(_held, 2);
        Motion.Bump(_plate, 1, 1.04f);
        Motion.Bump(_held!, 1, 1.04f);
    }

    private void Under(int slot) { Grid.SetColumn(_plate, slot % _columns); Grid.SetRow(_plate, slot / _columns); }

    private void Drag(Vector2 delta)
    {
        var tile = _held!;
        // La tuile reste dans sa rubrique : elle n'a pas d'autre endroit où se poser.
        var (home, size) = (_slots[_from], tile.ActualSize);
        _delta = Vector2.Clamp(delta, -home - new Vector2(6), Vector2.Max(-home, new Vector2((float)_grid.ActualWidth, (float)_grid.ActualHeight) - size - home + new Vector2(6)));
        Motion.Put(tile, new Vector3(_delta, 0)); Motion.Put(_plate!, new Vector3(_delta, 0));
        var near = home + _delta;
        var to = Enumerable.Range(0, _slots.Length).MinBy(i => Vector2.DistanceSquared(_slots[i], near));
        if (to == _to) return;
        _to = to;
        for (var i = 0; i < _tiles.Count; i++)
        {
            if (i == _from) continue;
            var n = i > _from && i <= _to ? i - 1 : i < _from && i >= _to ? i + 1 : i; // elles s'écartent
            Motion.SlideTo(_tiles[i], new Vector3(_slots[n] - _slots[i], 0));
        }
    }

    private void Drop(bool cancel = false)
    {
        if (_held is not { } tile) return;
        _held = null;
        if (!_moving) return;
        _moving = false;
        var seen = _slots[_from] + _delta;
        if (cancel)
        {
            foreach (var t in _tiles) if (!ReferenceEquals(t, tile)) Motion.SlideTo(t, Vector3.Zero);
            Motion.Move(tile, new Vector3(_delta, 0)); Motion.Move(_plate!, new Vector3(_delta, 0));
        }
        else
        {
            Under(_to); Place(_from, _to);
            foreach (var t in _tiles) if (!ReferenceEquals(t, tile)) Motion.Put(t, Vector3.Zero); // déjà à cet endroit à l'écran
            var left = new Vector3(seen - new Vector2(tile.ActualOffset.X, tile.ActualOffset.Y), 0);
            Motion.Move(tile, left); Motion.Move(_plate!, left);
            if (_from != _to) _sorted(_tiles);
        }
        Motion.Bump(tile, 1.04f);
        _ = SettleAsync(tile, _plate!);
        if (!tile.DispatcherQueue.TryEnqueue(Microsoft.UI.Dispatching.DispatcherQueuePriority.Low, () => Busy = false)) Busy = false;
    }

    /// <summary>Une fois la tuile posée, elle rentre dans le rang.</summary>
    private async Task SettleAsync(FrameworkElement tile, Border plate)
    {
        await Task.Delay(Motion.MoveMs);
        _grid.Children.Remove(plate);
        if (ReferenceEquals(_plate, plate)) _plate = null;
        if (!ReferenceEquals(_held, tile) || !_moving) Canvas.SetZIndex(tile, 0);
    }

    private void Place(int from, int to)
    {
        var tile = _tiles[from];
        _tiles.RemoveAt(from); _tiles.Insert(to, tile);
        if (from != to) _grid.Children.Move((uint)from, (uint)to); // l'ordre de tabulation suit
        for (var i = 0; i < _tiles.Count; i++) { Grid.SetColumn(_tiles[i], i % _columns); Grid.SetRow(_tiles[i], i / _columns); }
        _grid.UpdateLayout();
    }

#if CAPTURES
    private static readonly List<DragSort> Made = [];
    internal static DragSort Pins => Made.Last(d => d._grid.Tag is "pins");
    internal static DragSort Rows => Made.Last(d => d._grid.Tag is not "pins");
    internal void CaptureHold(int tile, float x, float y) { _held = _tiles[tile]; Lift(); Drag(new Vector2(x, y)); }
    internal void CaptureDrop() => Drop();
#endif
}
