using Avalonia;
using Avalonia.Controls;
using Avalonia.Controls.ApplicationLifetimes;
using Avalonia.Controls.Primitives;
using Avalonia.Layout;
using Avalonia.Media;
using Avalonia.Threading;
using Avalonia.VisualTree;
using Keen.Game2.Client.UI.HUD.Toolbar.ToolbarTiles;

namespace SE2ToolbarStates.Game;

/// <summary>
/// Always-visible state labels drawn on top of the toolbar buttons. A hit-test-transparent Canvas
/// in the window's OverlayLayer holds one small label per slot, placed over the slot's control
/// (found in the visual tree by its DataContext). UI thread only.
/// </summary>
internal static class SlotOverlay
{
    private static DispatcherTimer? _timer;
    private static Canvas? _canvas;
    private static OverlayLayer? _layer;
    private static readonly List<Border> Labels = new();
    private static List<(Control Tile, ToolbarActionTileViewModel Vm)> _tiles = new();
    private static int _frames;

    /// <summary>State text per slot view model, or null to show nothing on it.</summary>
    public static Func<ToolbarActionTileViewModel, string?> TextFor = _ => null;

    /// <summary>UI thread. Starts the 5 Hz placement loop once.</summary>
    public static void EnsureStarted(Action<Action> guard)
    {
        if (_timer != null)
            return;
        _timer = new DispatcherTimer { Interval = TimeSpan.FromMilliseconds(200) };
        _timer.Tick += (_, _) => guard(Update);
        _timer.Start();
    }

    private static void Update()
    {
        var window = (Application.Current?.ApplicationLifetime as IClassicDesktopStyleApplicationLifetime)?.MainWindow;
        if (window == null)
            return;
        if (!EnsureCanvas(window))
            return;

        // Re-scan the tree once a second, or sooner if a cached slot left the tree.
        if (_frames++ % 5 == 0 || _tiles.Any(t => !t.Tile.IsAttachedToVisualTree()))
        {
            int before = _tiles.Count;
            _tiles = FindTiles(window);
            if (_tiles.Count != before)
                SE2Core.Log.Write($"Slot overlay: {_tiles.Count} toolbar slots on screen.");
        }

        int used = 0;
        foreach (var (tile, vm) in _tiles)
        {
            if (!tile.IsEffectivelyVisible || tile.Bounds.Width < 4)
                continue;
            string? text = TextFor(vm);
            if (text == null)
                continue;
            var at = tile.TranslatePoint(new Point(0, 0), _layer!);
            if (at == null)
                continue;
            var label = LabelAt(used++);
            ((TextBlock)label.Child!).Text = text;
            label.Width = tile.Bounds.Width;
            Canvas.SetLeft(label, at.Value.X);
            Canvas.SetTop(label, at.Value.Y);
            label.IsVisible = true;
        }
        for (int i = used; i < Labels.Count; i++)
            Labels[i].IsVisible = false;
    }

    private static bool EnsureCanvas(Window window)
    {
        if (_canvas != null && _canvas.IsAttachedToVisualTree())
            return true;
        _layer = OverlayLayer.GetOverlayLayer(window);
        if (_layer == null)
            return false;
        _canvas = new Canvas { IsHitTestVisible = false };
        Labels.Clear();
        _layer.Children.Add(_canvas);
        SE2Core.Log.Write("Slot overlay attached.");
        return true;
    }

    private static Border LabelAt(int i)
    {
        while (Labels.Count <= i)
        {
            var label = new Border
            {
                Background = new SolidColorBrush(Color.FromArgb(190, 0, 0, 0)),
                IsHitTestVisible = false,
                Child = new TextBlock
                {
                    FontSize = 11,
                    Foreground = new SolidColorBrush(Color.FromRgb(230, 235, 240)),
                    HorizontalAlignment = HorizontalAlignment.Center,
                    TextAlignment = TextAlignment.Center,
                },
            };
            Labels.Add(label);
            _canvas!.Children.Add(label);
        }
        return Labels[i];
    }

    /// <summary>Outermost control per slot view model (its DataContext), in tree order.</summary>
    private static List<(Control, ToolbarActionTileViewModel)> FindTiles(Visual root)
    {
        var found = new List<(Control, ToolbarActionTileViewModel)>();
        var stack = new Stack<Visual>();
        stack.Push(root);
        while (stack.Count > 0)
        {
            var v = stack.Pop();
            if (v is Control c && c.DataContext is ToolbarActionTileViewModel vm
                && (c.GetVisualParent() as Control)?.DataContext != vm)
            {
                found.Add((c, vm));
                continue;
            }
            if (ReferenceEquals(v, _canvas))
                continue;
            foreach (var child in v.GetVisualChildren())
                stack.Push(child);
        }
        return found;
    }
}
