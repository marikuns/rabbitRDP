using System.Collections.ObjectModel;
using System.Collections.Specialized;
using System.ComponentModel;
using System.Runtime.CompilerServices;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Media;
using System.Windows.Shapes;

namespace RabbitRDP;

/// <summary>Editable row of the monitor table (X/Y/W/H/primary).</summary>
internal sealed class MonitorRow : INotifyPropertyChanged
{
    private int _x, _y, _width = 1920, _height = 1080;
    private bool _primary;

    public MonitorRow() { }

    public MonitorRow(MonitorLayout m)
    {
        _x = m.X; _y = m.Y; _width = m.Width; _height = m.Height; _primary = m.Primary;
    }

    public int X { get => _x; set => Set(ref _x, value); }
    public int Y { get => _y; set => Set(ref _y, value); }
    public int Width { get => _width; set => Set(ref _width, value); }
    public int Height { get => _height; set => Set(ref _height, value); }
    public bool Primary { get => _primary; set => Set(ref _primary, value); }

    public event PropertyChangedEventHandler? PropertyChanged;

    private void Set<T>(ref T field, T value, [CallerMemberName] string? name = null)
    {
        if (EqualityComparer<T>.Default.Equals(field, value))
            return;
        field = value;
        PropertyChanged?.Invoke(this, new PropertyChangedEventArgs(name));
    }
}

/// <summary>
/// Interactive monitor-layout canvas: drag monitors with the mouse, resize from
/// the bottom-right grip, and edges magnetically snap to other monitors.
/// Coordinates stay in real desktop pixels; the canvas only scales them.
/// </summary>
internal sealed class MonitorLayoutEditor : UserControl
{
    private const int MinSide = 200;
    private const int MaxSide = 8192;
    private const double SnapScreenPx = 11;
    private const double CanvasPadding = 22;

    private readonly Canvas _canvas = new() { ClipToBounds = true };
    private readonly TextBlock _empty = new()
    {
        Text = Loc.T("settings.monitors.empty"),
        Foreground = new SolidColorBrush(Color.FromRgb(0x6E, 0x6E, 0x7A)),
        FontSize = 12,
        HorizontalAlignment = HorizontalAlignment.Center,
        VerticalAlignment = VerticalAlignment.Center,
        IsHitTestVisible = false,
    };

    private readonly Dictionary<MonitorRow, Border> _visuals = new();
    private readonly Dictionary<MonitorRow, TextBlock> _captions = new();
    private readonly Dictionary<MonitorRow, Ellipse> _primaryDots = new();

    private ObservableCollection<MonitorRow>? _items;
    private double _scale = 1;
    private double _offsetX, _offsetY;
    private bool _frozen;
    private bool _languageSubscribed;

    private MonitorRow? _dragRow;
    private bool _resizing;
    private Point _dragStart;
    private int _dragX, _dragY, _dragW, _dragH;

    public MonitorLayoutEditor()
    {
        var frame = new Border
        {
            CornerRadius = new CornerRadius(10),
            Background = new SolidColorBrush(Color.FromRgb(0x17, 0x17, 0x1C)),
            BorderBrush = new SolidColorBrush(Color.FromRgb(0x2C, 0x2C, 0x35)),
            BorderThickness = new Thickness(1),
            Child = new Grid
            {
                Children = { _canvas, _empty },
            },
        };

        Content = frame;
        _canvas.Background = DotGridBrush();
        _canvas.SizeChanged += (_, _) => Refresh();
        _canvas.MouseLeftButtonDown += (s, e) =>
        {
            if (ReferenceEquals(e.OriginalSource, _canvas))
                Select(null);
        };

        Loaded += (_, _) =>
        {
            if (_languageSubscribed)
                return;
            _languageSubscribed = true;
            Loc.LanguageChanged += OnLanguageChanged;
        };
        Unloaded += (_, _) =>
        {
            if (!_languageSubscribed)
                return;
            _languageSubscribed = false;
            Loc.LanguageChanged -= OnLanguageChanged;
        };
    }

    private void OnLanguageChanged()
    {
        _empty.Text = Loc.T("settings.monitors.empty");
        foreach (var visual in _visuals.Values)
            _canvas.Children.Remove(visual);
        _visuals.Clear();
        _captions.Clear();
        _primaryDots.Clear();
        Refresh();
    }

    public MonitorRow? Selected { get; private set; }

    public event Action? SelectionChanged;
    public event Action? LayoutChanged;

    public void Attach(ObservableCollection<MonitorRow> items)
    {
        if (_items is not null)
        {
            _items.CollectionChanged -= OnCollectionChanged;
            foreach (var item in _items)
                item.PropertyChanged -= OnItemChanged;
        }

        _items = items;
        _items.CollectionChanged += OnCollectionChanged;
        foreach (var item in _items)
            item.PropertyChanged += OnItemChanged;
        Refresh();
    }

    private static DrawingBrush DotGridBrush()
    {
        var dot = new GeometryDrawing(
            new SolidColorBrush(Color.FromRgb(0x27, 0x27, 0x30)), null,
            new EllipseGeometry(new Point(1, 1), 1, 1));
        return new DrawingBrush(dot)
        {
            TileMode = TileMode.Tile,
            Viewport = new Rect(0, 0, 15, 15),
            ViewportUnits = BrushMappingMode.Absolute,
        };
    }

    private void OnCollectionChanged(object? sender, NotifyCollectionChangedEventArgs e)
    {
        if (e.OldItems is not null)
        {
            foreach (MonitorRow row in e.OldItems)
            {
                row.PropertyChanged -= OnItemChanged;
                if (_visuals.Remove(row, out var visual))
                    _canvas.Children.Remove(visual);
                _captions.Remove(row);
                _primaryDots.Remove(row);
                if (ReferenceEquals(Selected, row))
                    Select(null);
            }
        }
        if (e.NewItems is not null)
        {
            foreach (MonitorRow row in e.NewItems)
                row.PropertyChanged += OnItemChanged;
        }
        Refresh();
    }

    private void OnItemChanged(object? sender, PropertyChangedEventArgs e)
    {
        if (sender is not MonitorRow row)
            return;
        if (_frozen)
        {
            UpdateVisual(row);
            return;
        }
        Refresh();
    }

    // ------------------------------------------------------------------
    // mapping + rendering

    private bool ComputeMapping()
    {
        if (_items is null || _items.Count == 0)
            return false;

        var minX = _items.Min(m => m.X);
        var minY = _items.Min(m => m.Y);
        var maxX = _items.Max(m => m.X + Math.Max(1, m.Width));
        var maxY = _items.Max(m => m.Y + Math.Max(1, m.Height));
        var w = Math.Max(1, maxX - minX);
        var h = Math.Max(1, maxY - minY);

        var availW = Math.Max(40, _canvas.ActualWidth - CanvasPadding * 2);
        var availH = Math.Max(40, _canvas.ActualHeight - CanvasPadding * 2);
        _scale = Math.Min(availW / w, availH / h);
        if (double.IsNaN(_scale) || double.IsInfinity(_scale) || _scale <= 0)
            _scale = 0.1;
        _scale = Math.Min(_scale, 1.0);

        _offsetX = (_canvas.ActualWidth - w * _scale) / 2 - minX * _scale;
        _offsetY = (_canvas.ActualHeight - h * _scale) / 2 - minY * _scale;
        return true;
    }

    public void Refresh()
    {
        if (_items is null || _items.Count == 0)
        {
            foreach (var v in _visuals.Values)
                _canvas.Children.Remove(v);
            _visuals.Clear();
            _captions.Clear();
            _primaryDots.Clear();
            _empty.Visibility = Visibility.Visible;
            return;
        }

        _empty.Visibility = Visibility.Collapsed;
        if (!_frozen && !ComputeMapping())
            return;

        var alive = new HashSet<MonitorRow>(_items);
        foreach (var stale in _visuals.Keys.Where(k => !alive.Contains(k)).ToList())
        {
            _canvas.Children.Remove(_visuals[stale]);
            _visuals.Remove(stale);
            _captions.Remove(stale);
            _primaryDots.Remove(stale);
        }

        foreach (var row in _items)
        {
            if (!_visuals.ContainsKey(row))
                CreateVisual(row);
            UpdateVisual(row);
        }
    }

    private void CreateVisual(MonitorRow row)
    {
        var caption = new TextBlock
        {
            FontFamily = new FontFamily("Consolas"),
            FontSize = 11,
            Foreground = new SolidColorBrush(Color.FromRgb(0xC9, 0xC9, 0xD2)),
            HorizontalAlignment = HorizontalAlignment.Left,
            VerticalAlignment = VerticalAlignment.Top,
            Margin = new Thickness(9, 7, 9, 0),
            TextTrimming = TextTrimming.CharacterEllipsis,
            IsHitTestVisible = false,
        };

        var dot = new Ellipse
        {
            Width = 6,
            Height = 6,
            Fill = new SolidColorBrush(Color.FromRgb(0x46, 0xE3, 0x6B)),
            HorizontalAlignment = HorizontalAlignment.Right,
            VerticalAlignment = VerticalAlignment.Top,
            Margin = new Thickness(0, 9, 9, 0),
            IsHitTestVisible = false,
            Visibility = Visibility.Collapsed,
        };

        var gripText = new TextBlock
        {
            Text = "◢",
            FontSize = 9,
            Foreground = new SolidColorBrush(Color.FromRgb(0x8A, 0x8A, 0x96)),
            HorizontalAlignment = HorizontalAlignment.Center,
            VerticalAlignment = VerticalAlignment.Center,
        };
        var grip = new Border
        {
            Width = 17,
            Height = 17,
            CornerRadius = new CornerRadius(4),
            Background = new SolidColorBrush(Color.FromRgb(0x32, 0x32, 0x3C)),
            HorizontalAlignment = HorizontalAlignment.Right,
            VerticalAlignment = VerticalAlignment.Bottom,
            Margin = new Thickness(0, 0, 4, 4),
            Cursor = Cursors.SizeNWSE,
            Child = gripText,
            ToolTip = Loc.T("settings.monitors.resizeTooltip"),
        };
        grip.MouseLeftButtonDown += (s, e) =>
        {
            e.Handled = true;
            StartDrag(row, resizing: true, e, (UIElement)s);
        };

        var border = new Border
        {
            CornerRadius = new CornerRadius(9),
            Background = new SolidColorBrush(Color.FromRgb(0x25, 0x25, 0x2C)),
            BorderBrush = new SolidColorBrush(Color.FromRgb(0x3A, 0x3A, 0x45)),
            BorderThickness = new Thickness(1),
            Cursor = Cursors.SizeAll,
            Tag = row,
            Child = new Grid { Children = { caption, dot, grip } },
            ToolTip = Loc.T("settings.monitors.moveTooltip"),
        };

        border.MouseLeftButtonDown += (s, e) =>
        {
            if (e.ClickCount == 2)
            {
                row.Primary = !row.Primary;
                Select(row);
                LayoutChanged?.Invoke();
                e.Handled = true;
                return;
            }
            if (e.ChangedButton == MouseButton.Left)
            {
                e.Handled = true; // don't let the canvas clear the selection
                StartDrag(row, resizing: false, e, (UIElement)s);
            }
        };
        border.MouseEnter += (_, _) =>
        {
            if (!ReferenceEquals(Selected, row))
                border.BorderBrush = new SolidColorBrush(Color.FromRgb(0x4B, 0x4B, 0x57));
        };
        border.MouseLeave += (_, _) => UpdateVisual(row);

        _captions[row] = caption;
        _primaryDots[row] = dot;
        _visuals[row] = border;
        _canvas.Children.Add(border);
    }

    private void UpdateVisual(MonitorRow row)
    {
        if (!_visuals.TryGetValue(row, out var border))
            return;

        var w = Math.Max(10, row.Width * _scale);
        var h = Math.Max(10, row.Height * _scale);
        border.Width = w;
        border.Height = h;
        Canvas.SetLeft(border, _offsetX + row.X * _scale);
        Canvas.SetTop(border, _offsetY + row.Y * _scale);

        var selected = ReferenceEquals(Selected, row);
        border.BorderBrush = new SolidColorBrush(selected
            ? Color.FromRgb(0x46, 0xE3, 0x6B)
            : Color.FromRgb(0x3A, 0x3A, 0x45));
        border.BorderThickness = new Thickness(selected ? 2 : 1);
        border.Background = new SolidColorBrush(selected
            ? Color.FromRgb(0x28, 0x33, 0x2C)
            : Color.FromRgb(0x25, 0x25, 0x2C));

        if (_captions.TryGetValue(row, out var caption))
        {
            var index = _items?.IndexOf(row) ?? -1;
            caption.Text = $"{(index < 0 ? 1 : index + 1)} · {row.Width}×{row.Height}";
        }
        if (_primaryDots.TryGetValue(row, out var dot))
            dot.Visibility = row.Primary ? Visibility.Visible : Visibility.Collapsed;
    }

    // ------------------------------------------------------------------
    // selection

    public void Select(MonitorRow? row)
    {
        if (ReferenceEquals(Selected, row))
        {
            SelectionChanged?.Invoke();
            return;
        }        var previous = Selected;
        Selected = row;
        if (previous is not null)
            UpdateVisual(previous);
        if (row is not null)
            UpdateVisual(row);
        SelectionChanged?.Invoke();
    }

    // ------------------------------------------------------------------
    // drag / resize

    private void StartDrag(MonitorRow row, bool resizing, MouseButtonEventArgs e, UIElement capture)
    {
        Select(row);
        _dragRow = row;
        _resizing = resizing;
        _dragStart = e.GetPosition(_canvas);
        _dragX = row.X;
        _dragY = row.Y;
        _dragW = row.Width;
        _dragH = row.Height;
        _frozen = true;

        capture.CaptureMouse();
        capture.MouseMove += DragMoveHandler;
        capture.MouseLeftButtonUp += DragEndHandler;

        void DragMoveHandler(object s, MouseEventArgs args)
        {
            if (_dragRow is not { } r)
                return;
            var pos = args.GetPosition(_canvas);
            var dx = (pos.X - _dragStart.X) / _scale;
            var dy = (pos.Y - _dragStart.Y) / _scale;
            var threshold = (int)Math.Max(2, SnapScreenPx / _scale);

            if (_resizing)
            {
                var newW = (int)Math.Round(_dragW + dx);
                var newH = (int)Math.Round(_dragH + dy);
                newW = Math.Clamp(newW, MinSide, MaxSide);
                newH = Math.Clamp(newH, MinSide, MaxSide);
                var snappedRight = SnapAxis(_dragX + newW, r, horizontal: true, threshold, isStart: false);
                var snappedBottom = SnapAxis(_dragY + newH, r, horizontal: false, threshold, isStart: false);
                r.Width = Math.Clamp(snappedRight - _dragX, MinSide, MaxSide);
                r.Height = Math.Clamp(snappedBottom - _dragY, MinSide, MaxSide);
            }
            else
            {
                var newX = (int)Math.Round(_dragX + dx);
                var newY = (int)Math.Round(_dragY + dy);
                newX = SnapAxis(newX, r, horizontal: true, threshold, isStart: true);
                newY = SnapAxis(newY, r, horizontal: false, threshold, isStart: true);
                r.X = newX;
                r.Y = newY;
            }
            UpdateVisual(r);
        }

        void DragEndHandler(object s, MouseButtonEventArgs args)
        {
            capture.ReleaseMouseCapture();
            capture.MouseMove -= DragMoveHandler;
            capture.MouseLeftButtonUp -= DragEndHandler;
            _dragRow = null;
            _resizing = false;
            _frozen = false;
            NormalizeCoordinates();
            LayoutChanged?.Invoke();
        }
    }

    /// <summary>
    /// Shifts the whole group so min(x)=min(y)=0. Called after a drag and from
    /// the numeric fields. The canvas mapping already accounts for min(x/y), so
    /// the monitors do not move on screen, only their stored coordinates change.
    /// </summary>
    public void NormalizeCoordinates()
    {
        if (_items is null || _items.Count == 0)
        {
            Refresh();
            return;
        }

        var minX = _items.Min(m => m.X);
        var minY = _items.Min(m => m.Y);
        if (minX == 0 && minY == 0)
        {
            Refresh();
            return;
        }

        _frozen = true;
        foreach (var item in _items)
        {
            item.X -= minX;
            item.Y -= minY;
        }
        _frozen = false;
        Refresh();
    }

    /// <summary>
    /// Magnetically snaps an edge (left/top for moves, right/bottom for resizes)
    /// to the edges of the other monitors. Returns the corrected position.
    /// </summary>
    private int SnapAxis(int value, MonitorRow self, bool horizontal, int threshold, bool isStart)
    {
        if (_items is null)
            return value;

        var size = horizontal ? self.Width : self.Height;
        var edge = isStart ? value : value; // right/bottom edge is passed as value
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
                var dist = Math.Abs(edge - candidate);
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
