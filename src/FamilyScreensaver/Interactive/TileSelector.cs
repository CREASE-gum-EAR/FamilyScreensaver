using System.Windows;
using System.Windows.Media;
using System.Windows.Media.Imaging;
using FamilyScreensaver.Core.Input;
using FamilyScreensaver.Core.Layouts;
using FamilyScreensaver.Core.Media;
using FamilyScreensaver.Interop;
using FamilyScreensaver.Layouts;
using FamilyScreensaver.Windows;

namespace FamilyScreensaver.Interactive;

/// <summary>
/// Tracks the selected tile across monitors and handles arrow-key / pointer hit-testing. UI thread only.
/// </summary>
internal sealed class TileSelector
{
    internal readonly record struct TileBounds(SelectableTile Tile, Rect Bounds);

    private readonly IReadOnlyList<SaverWindow> _windows;
    private readonly Action<SaverWindow, MediaItem, Rect> _onShowSelected;

    public TileSelector(IReadOnlyList<SaverWindow> windows, Action<SaverWindow, MediaItem, Rect> onShowSelected)
    {
        _windows = windows;
        _onShowSelected = onShowSelected;
    }

    public SaverWindow? SelectedWindow { get; private set; }
    public MediaItem? Selected { get; private set; }
    public Rect SelectedBounds { get; private set; }

    public static List<TileBounds> VisibleTiles(SaverWindow window)
    {
        var result = new List<TileBounds>();
        if (window.Host is null)
            return result;
        var screen = new Rect(0, 0, window.ActualWidth, window.ActualHeight);
        foreach (SelectableTile tile in window.Host.GetSelectableTiles())
        {
            if (BoundsIn(window, tile.Element) is { } bounds && bounds.IntersectsWith(screen))
                result.Add(new TileBounds(tile, bounds));
        }
        return result;
    }

    public static BitmapSource? FindSelectedImage(SaverWindow window, MediaItem item) =>
        VisibleTiles(window)
            .Where(t => MediaItem.SamePath(t.Tile.Item, item))
            .Select(t => FindImage(t.Tile.Element))
            .FirstOrDefault();

    public void Select(SaverWindow window, TileBounds tile)
    {
        if (SelectedWindow is not null && SelectedWindow != window)
        {
            SelectedWindow.ShowSelection(null, false);
            SelectedWindow.ShowInfo(null, null);
        }
        SelectedWindow = window;
        Selected = tile.Tile.Item;
        SelectedBounds = tile.Bounds;
        _onShowSelected(window, Selected, SelectedBounds);
    }

    public void SetSelectionWithoutBounds(SaverWindow window, MediaItem item)
    {
        SelectedWindow?.ShowSelection(null, false);
        SelectedWindow = window;
        Selected = item;
    }

    public void Clear()
    {
        SelectedWindow?.ShowSelection(null, false);
        SelectedWindow?.ShowInfo(null, null);
        SelectedWindow = null;
        Selected = null;
    }

    public void SelectAt(SaverWindow window, Point point)
    {
        List<TileBounds> tiles = VisibleTiles(window);
        // Later tiles are drawn on top (the newest photo stack print), so search from the end.
        for (int i = tiles.Count - 1; i >= 0; i--)
        {
            if (tiles[i].Bounds.Contains(point))
            {
                if (!(MediaItem.SamePath(tiles[i].Tile.Item, Selected) && window == SelectedWindow))
                    Select(window, tiles[i]);
                return;
            }
        }
    }

    public bool SelectNearest(SaverWindow window, double x, double y)
    {
        List<TileBounds> tiles = VisibleTiles(window);
        int nearest = SpatialNavigator.Nearest(tiles.Select(t => ToCell(t.Bounds)).ToList(), x, y);
        if (nearest < 0)
            return false;
        Select(window, tiles[nearest]);
        return true;
    }

    /// <summary>Follows the selected tile as it moves; drops the selection when it leaves the screen.</summary>
    public void Update(bool skipIfOpen)
    {
        if (Selected is null || SelectedWindow is null || skipIfOpen)
            return;
        TileBounds? tile = VisibleTiles(SelectedWindow).Cast<TileBounds?>().FirstOrDefault(t => MediaItem.SamePath(t!.Value.Tile.Item, Selected));
        if (tile is null)
        {
            Clear();
            return;
        }
        if (tile.Value.Bounds != SelectedBounds)
        {
            SelectedBounds = tile.Value.Bounds;
            _onShowSelected(SelectedWindow, Selected, SelectedBounds);
        }
    }

    /// <summary>
    /// Moves selection in <paramref name="direction"/>, crossing onto a neighboring monitor if needed.
    /// Returns true if selection changed.
    /// </summary>
    public bool Navigate(NavDirection direction, SaverWindow fallbackWindow)
    {
        if (Selected is null || SelectedWindow is null)
        {
            if (SelectNearest(fallbackWindow, fallbackWindow.ActualWidth / 2, fallbackWindow.ActualHeight / 2))
                return true;
            fallbackWindow.ShowToast("Nothing to select yet");
            return false;
        }

        SaverWindow fromWindow = SelectedWindow;
        List<TileBounds> tiles = VisibleTiles(fromWindow);
        var rects = tiles.Select(t => ToCell(t.Bounds)).ToList();
        int current = tiles.FindIndex(t => MediaItem.SamePath(t.Tile.Item, Selected));
        if (current < 0)
        {
            rects.Add(ToCell(SelectedBounds));
            current = rects.Count - 1;
        }

        int next = SpatialNavigator.Next(rects, current, direction);
        if (next >= 0 && next < tiles.Count)
        {
            Select(fromWindow, tiles[next]);
            return true;
        }

        if (NeighborWindow(fromWindow, direction) is not { } other)
            return false;

        // Off the edge of this screen: carry on onto the next monitor that way.
        List<TileBounds> otherTiles = VisibleTiles(other);
        Rect from = SelectedBounds;
        double along = direction is NavDirection.Left or NavDirection.Right
            ? (from.Y + from.Height / 2) / Math.Max(1, fromWindow.ActualHeight) * other.ActualHeight
            : (from.X + from.Width / 2) / Math.Max(1, fromWindow.ActualWidth) * other.ActualWidth;
        int entry = SpatialNavigator.EnterFrom(otherTiles.Select(t => ToCell(t.Bounds)).ToList(), direction,
            other.ActualWidth, other.ActualHeight, along);
        if (entry < 0)
            return false;

        Select(other, otherTiles[entry]);
        return true;
    }

    private SaverWindow? NeighborWindow(SaverWindow window, NavDirection direction)
    {
        PixelRect from = window.MonitorBounds;
        double fx = from.Left + from.Width / 2.0, fy = from.Top + from.Height / 2.0;
        SaverWindow? best = null;
        double bestDistance = double.MaxValue;
        foreach (SaverWindow other in _windows)
        {
            if (other == window)
                continue;
            PixelRect to = other.MonitorBounds;
            double tx = to.Left + to.Width / 2.0, ty = to.Top + to.Height / 2.0;
            bool inDirection = direction switch
            {
                NavDirection.Left => to.Left + to.Width <= from.Left + 1,
                NavDirection.Right => to.Left >= from.Left + from.Width - 1,
                NavDirection.Up => to.Top + to.Height <= from.Top + 1,
                _ => to.Top >= from.Top + from.Height - 1,
            };
            double distance = (tx - fx) * (tx - fx) + (ty - fy) * (ty - fy);
            if (inDirection && distance < bestDistance)
            {
                bestDistance = distance;
                best = other;
            }
        }
        return best;
    }

    private static Rect? BoundsIn(SaverWindow window, FrameworkElement element)
    {
        if (!element.IsVisible || element.ActualWidth <= 0)
            return null;
        try
        {
            return element.TransformToAncestor(window).TransformBounds(new Rect(element.RenderSize));
        }
        catch (InvalidOperationException)
        {
            return null; // no longer in this window
        }
    }

    private static CellRect ToCell(Rect r) => new(r.X, r.Y, r.Width, r.Height);

    private static BitmapSource? FindImage(DependencyObject root)
    {
        if (root is System.Windows.Controls.Image { Source: BitmapSource source })
            return source;
        for (int i = 0; i < VisualTreeHelper.GetChildrenCount(root); i++)
        {
            if (FindImage(VisualTreeHelper.GetChild(root, i)) is { } found)
                return found;
        }
        return null;
    }
}
