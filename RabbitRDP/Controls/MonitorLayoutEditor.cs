using System;
using System.Collections.Generic;
using System.Globalization;
using System.Linq;
using Avalonia;
using Avalonia.Controls;
using Avalonia.Input;
using Avalonia.Media;
using Avalonia.Rendering;
using RabbitRDP.Localization;

namespace RabbitRDP.Controls;

/// <summary>
/// Interactive monitor-layout canvas: drag monitors with the mouse, resize from
/// the bottom-right grip, and edges magnetically snap to other monitors.
/// Coordinates stay in real desktop pixels; the canvas only scales them.
/// </summary>
internal sealed class MonitorLayoutEditor : Control, ICustomHitTest
{
    private const int MinSide = 200;
    private const int MaxSide = 8192;
    private const double SnapScreenPx = 11;
    private const double CanvasPadding = 22;
    private const double GripSize = 17;
    private const double GripMargin = 4;

    private static readonly IBrush CanvasBrush = new SolidColorBrush(Color.Parse("#17171C"));
    private static readonly IBrush DotBrush = new SolidColorBrush(Color.Parse("#272730"));
    private static readonly IBrush CardBrush = new SolidColorBrush(Color.Parse("#25252C"));
    private static readonly IBrush CardSelectedBrush = new SolidColorBrush(Color.Parse("#28332C"));
    private static readonly IBrush CardBorderBrush = new SolidColorBrush(Color.Parse("#3A3A45"));
    private static readonly IBrush CardHoverBrush = new SolidColorBrush(Color.Parse("#4B4B57"));
    private static readonly IBrush AccentBrush = new SolidColorBrush(Color.Parse("#46E36B"));
    private static readonly IBrush CaptionBrush = new SolidColorBrush(Color.Parse("#C9C9D2"));
    private static readonly IBrush MutedBrush = new SolidColorBrush(Color.Parse("#6E6E7A"));
    private static readonly IBrush GripBrush = new SolidColorBrush(Color.Parse("#32323C"));
    private static readonly IBrush GripGlyphBrush = new SolidColorBrush(Color.Parse("#8A8A96"));
    private static readonly Typeface CaptionTypeface = new(new FontFamily("Consolas"));
    private static readonly Typeface EmptyTypeface = new(FontFamily.Default);

    private IReadOnlyList<MonitorRow> _items = Array.Empty<MonitorRow>();
    private double _scale = 1;
    private double _offsetX, _offsetY;
    private bool _frozen;

    private MonitorRow? _dragRow;
    private bool _resizing;
    private Point _dragStart;
    private int _dragX, _dragY, _dragW, _dragH;
    private MonitorRow? _hoverRow;

    public MonitorLayoutEditor()
    {
ClipToBounds = true;

        PointerPressed += OnPointerPressedHandler;
        PointerMoved += OnPointerMovedHandler;
        PointerReleased += OnPointerReleasedHandler;
        PointerExited += (_, _) =>
        {
            _hoverRow = null;
            InvalidateVisual();
        };
    }

    public bool HitTest(Point point) => new Rect(0, 0, Bounds.Width, Bounds.Height).Contains(point);

    public MonitorRow? Selected { get; private set; }

    public event Action? SelectionChanged;
    public event Action? LayoutChanged;

    public void Attach(IReadOnlyList<MonitorRow> items)
    {
        _items = items;
        Refresh();
    }

    public void Refresh() => InvalidateVisual();

    public void Select(MonitorRow? row)
    {
        if (ReferenceEquals(Selected, row))
        {
            SelectionChanged?.Invoke();
            return;
        }

        Selected = row;
        SelectionChanged?.Invoke();
        InvalidateVisual();
    }

    /// <summary>Shifts the whole group so min(x)=min(y)=0.</summary>
    public void NormalizeCoordinates()
    {
        if (_items.Count == 0)
        {
            InvalidateVisual();
            return;
        }

        var minX = _items.Min(m => m.X);
        var minY = _items.Min(m => m.Y);
        if (minX == 0 && minY == 0)
        {
            InvalidateVisual();
            return;
        }

        foreach (var item in _items)
        {
            item.X -= minX;
            item.Y -= minY;
        }

        InvalidateVisual();
    }

    // ------------------------------------------------------------------
    // mapping / rendering

    private bool ComputeMapping()
    {
        if (_items.Count == 0)
            return false;

        var minX = _items.Min(m => m.X);
        var minY = _items.Min(m => m.Y);
        var maxX = _items.Max(m => m.X + Math.Max(1, m.Width));
        var maxY = _items.Max(m => m.Y + Math.Max(1, m.Height));
        var w = Math.Max(1, maxX - minX);
        var h = Math.Max(1, maxY - minY);

        var availW = Math.Max(40, Bounds.Width - CanvasPadding * 2);
        var availH = Math.Max(40, Bounds.Height - CanvasPadding * 2);
        _scale = Math.Min(availW / w, availH / h);
        if (double.IsNaN(_scale) || double.IsInfinity(_scale) || _scale <= 0)
            _scale = 0.1;
        _scale = Math.Min(_scale, 1.0);

        _offsetX = (Bounds.Width - w * _scale) / 2 - minX * _scale;
        _offsetY = (Bounds.Height - h * _scale) / 2 - minY * _scale;
        return true;
    }

    public override void Render(DrawingContext context)
    {
        base.Render(context);

        context.DrawRectangle(CanvasBrush, null, new Rect(Bounds.Size));
        DrawDotGrid(context);

        if (_items.Count == 0)
        {
            DrawEmpty(context);
            return;
        }

        if (!_frozen && !ComputeMapping())
            return;

        for (var i = 0; i < _items.Count; i++)
            DrawMonitor(context, _items[i], i);
    }

    private void DrawDotGrid(DrawingContext context)
    {
        for (double y = 0; y < Bounds.Height; y += 15)
        {
            for (double x = 0; x < Bounds.Width; x += 15)
                context.DrawEllipse(DotBrush, null, new Point(x + 1, y + 1), 1, 1);
        }
    }

    private void DrawEmpty(DrawingContext context)
    {
        var text = new FormattedText(
            Loc.T("Нет мониторов — добавьте хотя бы один"),
            CultureInfo.CurrentCulture,
            FlowDirection.LeftToRight,
            EmptyTypeface,
            12,
            MutedBrush);

        context.DrawText(text, new Point(
            (Bounds.Width - text.Width) / 2,
            (Bounds.Height - text.Height) / 2));
    }

    private void DrawMonitor(DrawingContext context, MonitorRow row, int index)
    {
        var rect = RectOf(row);
        var selected = ReferenceEquals(Selected, row);
        var hovered = ReferenceEquals(_hoverRow, row);

        var bg = selected ? CardSelectedBrush : CardBrush;
        var border = selected ? AccentBrush : (hovered ? CardHoverBrush : CardBorderBrush);
        var borderWidth = selected ? 2.0 : 1.0;

        context.DrawRectangle(bg, new Pen(border, borderWidth), new RoundedRect(rect, 9));

        var caption = new FormattedText(
            $"{index + 1} · {row.Width}×{row.Height}",
            CultureInfo.CurrentCulture,
            FlowDirection.LeftToRight,
            CaptionTypeface,
            11,
            CaptionBrush);
        context.DrawText(caption, new Point(rect.X + 9, rect.Y + 7));

        if (row.Primary)
        {
            context.DrawEllipse(AccentBrush, null,
                new Point(rect.Right - 12, rect.Y + 12), 3, 3);
        }

        var grip = new Rect(rect.Right - GripSize - GripMargin,
                            rect.Bottom - GripSize - GripMargin,
                            GripSize, GripSize);
        context.DrawRectangle(GripBrush, null, new RoundedRect(grip, 4));

        var glyph = new FormattedText(
            "◢",
            CultureInfo.CurrentCulture,
            FlowDirection.LeftToRight,
            CaptionTypeface,
            9,
            GripGlyphBrush);
        context.DrawText(glyph, new Point(
            grip.X + (grip.Width - glyph.Width) / 2,
            grip.Y + (grip.Height - glyph.Height) / 2));
    }

    private Rect RectOf(MonitorRow row)
    {
        var w = Math.Max(10, row.Width * _scale);
        var h = Math.Max(10, row.Height * _scale);
        return new Rect(_offsetX + row.X * _scale, _offsetY + row.Y * _scale, w, h);
    }

    // ------------------------------------------------------------------
    // pointer input

    private void OnPointerPressedHandler(object? sender, PointerPressedEventArgs e)
    {
        var point = e.GetCurrentPoint(this);
        if (!point.Properties.IsLeftButtonPressed)
            return;

        if (!_frozen)
            ComputeMapping();

        var position = e.GetPosition(this);
        var hit = HitTest(position, out var resizing);
        if (hit is null)
        {
            Select(null);
            return;
        }

        if (e.ClickCount == 2)
        {
            hit.Primary = !hit.Primary;
            Select(hit);
            LayoutChanged?.Invoke();
            InvalidateVisual();
            e.Handled = true;
            return;
        }

        Select(hit);
        _dragRow = hit;
        _resizing = resizing;
        _dragStart = position;
        _dragX = hit.X;
        _dragY = hit.Y;
        _dragW = hit.Width;
        _dragH = hit.Height;
        _frozen = true;
        e.Pointer.Capture(this);
        e.Handled = true;
    }

    private void OnPointerMovedHandler(object? sender, PointerEventArgs e)
    {
        var position = e.GetPosition(this);

        if (_dragRow is not { } row)
        {
            if (!_frozen)
                ComputeMapping();
            var hover = HitTest(position, out var resizing);
            if (!ReferenceEquals(hover, _hoverRow))
            {
                _hoverRow = hover;
                InvalidateVisual();
            }

            Cursor = hover is null
                ? Cursor.Default
                : new Cursor(resizing ? StandardCursorType.BottomRightCorner : StandardCursorType.SizeAll);
            return;
        }

        var point = e.GetCurrentPoint(this);
        if (!point.Properties.IsLeftButtonPressed)
        {
            EndDrag();
            return;
        }

        var dx = (position.X - _dragStart.X) / _scale;
        var dy = (position.Y - _dragStart.Y) / _scale;
        var threshold = (int)Math.Max(2, SnapScreenPx / _scale);

        if (_resizing)
        {
            var newW = (int)Math.Round(_dragW + dx);
            var newH = (int)Math.Round(_dragH + dy);
            newW = Math.Clamp(newW, MinSide, MaxSide);
            newH = Math.Clamp(newH, MinSide, MaxSide);
            var snappedRight = SnapAxis(_dragX + newW, row, horizontal: true, threshold, isStart: false);
            var snappedBottom = SnapAxis(_dragY + newH, row, horizontal: false, threshold, isStart: false);
            row.Width = Math.Clamp(snappedRight - _dragX, MinSide, MaxSide);
            row.Height = Math.Clamp(snappedBottom - _dragY, MinSide, MaxSide);
        }
        else
        {
            var newX = (int)Math.Round(_dragX + dx);
            var newY = (int)Math.Round(_dragY + dy);
            row.X = SnapAxis(newX, row, horizontal: true, threshold, isStart: true);
            row.Y = SnapAxis(newY, row, horizontal: false, threshold, isStart: true);
        }

        InvalidateVisual();
    }

    private void OnPointerReleasedHandler(object? sender, PointerReleasedEventArgs e)
    {
        if (_dragRow is null)
            return;

        EndDrag();
        e.Pointer.Capture(null);
    }

    private void EndDrag()
    {
        _dragRow = null;
        _resizing = false;
        _frozen = false;
        NormalizeCoordinates();
        LayoutChanged?.Invoke();
        InvalidateVisual();
    }

    private MonitorRow? HitTest(Point position, out bool resizing)
    {
        resizing = false;
        for (var i = _items.Count - 1; i >= 0; i--)
        {
            var row = _items[i];
            var rect = RectOf(row);
            if (!rect.Contains(position))
                continue;

            var grip = new Rect(rect.Right - GripSize - GripMargin,
                                rect.Bottom - GripSize - GripMargin,
                                GripSize, GripSize);
            resizing = grip.Contains(position);
            return row;
        }

        return null;
    }

    /// <summary>Snaps an edge to the edges of the other monitors.</summary>
    private int SnapAxis(int value, MonitorRow self, bool horizontal, int threshold, bool isStart)
    {
        var size = horizontal ? self.Width : self.Height;
        var best = value;
        var bestDist = threshold + 1;

        foreach (var other in _items)
        {
            if (ReferenceEquals(other, self))
                continue;

            var otherPos = horizontal ? other.X : other.Y;
            var otherSize = horizontal ? other.Width : other.Height;

            var candidates = isStart
                ? new[] { otherPos, otherPos + otherSize, otherPos - size, otherPos + otherSize - size }
                : new[] { otherPos, otherPos + otherSize };

            foreach (var candidate in candidates)
            {
                var dist = Math.Abs(value - candidate);
                if (dist < bestDist)
                {
                    bestDist = dist;
                    best = candidate;
                }
            }
        }

        return best;
    }
}
