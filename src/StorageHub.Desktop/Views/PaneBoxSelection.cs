using Avalonia;
using Avalonia.Controls;
using Avalonia.Controls.Presenters;
using Avalonia.Input;
using Avalonia.Interactivity;
using Avalonia.VisualTree;

namespace StorageHub.Desktop.Views;

/// <summary>Selects file rows by dragging from empty space in the listing.</summary>
internal sealed class PaneBoxSelection
{
    private readonly TableView _table;
    private readonly Border _box;
    private (IPointer Pointer, ScrollContentPresenter Viewport, BrowserPaneModel Pane, Point Start)? _drag;

    public PaneBoxSelection(TableView table, Border box)
    {
        _table = table;
        _box = box;
        table.AddHandler(InputElement.PointerPressedEvent, Pressed, RoutingStrategies.Tunnel);
        table.AddHandler(InputElement.PointerMovedEvent, Moved, RoutingStrategies.Tunnel);
        table.AddHandler(InputElement.PointerReleasedEvent, Released, RoutingStrategies.Tunnel);
        table.PointerCaptureLost += (_, _) => Reset();
        table.DetachedFromVisualTree += (_, _) => Reset();
        table.DataContextChanged += (_, _) => Reset();
    }

    private void Pressed(object? sender, PointerPressedEventArgs e)
    {
        // Rows still start file drags. Only empty space inside the scrolled listing starts a box.
        if (e.Pointer.Type != PointerType.Mouse || e.KeyModifiers != KeyModifiers.None ||
            e.GetCurrentPoint(_table).Properties.PointerUpdateKind != PointerUpdateKind.LeftButtonPressed ||
            _table.DataContext is not BrowserPaneModel pane ||
            e.Source is not Visual source ||
            source.FindAncestorOfType<TableViewRow>(includeSelf: true) is not null ||
            source.FindAncestorOfType<ScrollContentPresenter>(includeSelf: true) is not { } viewport ||
            viewport.FindAncestorOfType<TableView>() != _table)
            return;

        _table.Focus();
        _table.Selection.Clear();
        _drag = (e.Pointer, viewport, pane, e.GetPosition(viewport));
        e.Pointer.Capture(_table);
        e.Handled = true;
    }

    private void Moved(object? sender, PointerEventArgs e)
    {
        if (e.Pointer != _drag?.Pointer) return;
        if (!e.GetCurrentPoint(_table).Properties.IsLeftButtonPressed || !_table.IsEffectivelyVisible)
        {
            Reset();
            return;
        }

        UpdateSelection(e);
        e.Handled = true;
    }

    private void UpdateSelection(PointerEventArgs e)
    {
        if (_drag is not { } drag) return;
        var position = e.GetPosition(drag.Viewport);
        var distance = position - drag.Start;
        if (!_box.IsVisible && Math.Abs(distance.X) < 4 && Math.Abs(distance.Y) < 4) return;
        var rectangle = new Rect(drag.Start, position).Normalize();
        var area = new Rect(rectangle.Position, new Size(Math.Max(1, rectangle.Width), Math.Max(1, rectangle.Height)))
            .Intersect(new Rect(drag.Viewport.Bounds.Size));
        if (_box.Parent is not Canvas canvas || drag.Viewport.TranslatePoint(area.TopLeft, canvas) is not { } topLeft)
            return;

        Canvas.SetLeft(_box, topLeft.X);
        Canvas.SetTop(_box, topLeft.Y);
        _box.Width = area.Width;
        _box.Height = area.Height;
        _box.IsVisible = true;

        var chosen = new HashSet<BrowserListItem>();
        foreach (var container in _table.GetRealizedContainers().OfType<TableViewRow>())
        {
            if (_table.ItemFromContainer(container) is BrowserListItem { IsParentNavigation: false } row &&
                container.TranslatePoint(default, drag.Viewport) is { } origin &&
                area.Intersects(new Rect(origin, container.Bounds.Size)))
            {
                chosen.Add(row);
            }
        }

        // Keep covered rows in the shared selection as the box grows or shrinks.
        // Re-selecting them through the index model changes the table's selection anchor.
        var selected = drag.Pane.SelectedRows;
        for (var index = selected.Count - 1; index >= 0; index--)
        {
            if (!chosen.Remove(selected[index])) selected.RemoveAt(index);
        }
        foreach (var row in chosen) selected.Add(row);
    }

    private void Released(object? sender, PointerReleasedEventArgs e)
    {
        if (e.Pointer != _drag?.Pointer || e.InitialPressMouseButton != MouseButton.Left) return;
        UpdateSelection(e);
        Reset();
        e.Handled = true;
    }

    private void Reset()
    {
        var pointer = _drag?.Pointer;
        _drag = null;
        _box.IsVisible = false;
        if (pointer?.Captured == _table) pointer.Capture(null);
    }
}
