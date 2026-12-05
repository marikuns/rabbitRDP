using System.Windows;
using System.Windows.Controls;
using System.Windows.Media;

namespace RabbitRDP;

/// <summary>Compact dark color picker with a preset palette and a hex field.</summary>
internal partial class ColorPickerWindow : Window
{
    private static readonly string[] Palette =
    [
        "#FF3B30", "#FF9500", "#FFCC00", "#46E36B", "#00C2FF", "#0A84FF", "#BF5AF2", "#FF2D55",
        "#F2F2F7", "#AEAEB2", "#636366", "#30D158", "#FFD60A", "#64D2FF", "#5E5CE6", "#FF9F0A",
    ];

    private Color _color;
    private bool _syncing;

    public Color? Result { get; private set; }

    private ColorPickerWindow(Color initial)
    {
        InitializeComponent();
        _color = initial;
        BuildPalette();
        SetColor(initial);
        HexBox.TextChanged += (_, _) =>
        {
            if (_syncing)
                return;
            if (TryParse(HexBox.Text, out var parsed))
                SetColor(parsed);
        };
        Loaded += (_, _) => HexBox.Focus();
    }

    public static Color? Pick(Window owner, Color current)
    {
        var window = new ColorPickerWindow(current) { Owner = owner };
        return window.ShowDialog() == true ? window.Result : null;
    }

    private void BuildPalette()
    {
        foreach (var hex in Palette)
        {
            var color = Parse(hex);
            var button = new Button
            {
                Width = 34,
                Height = 30,
                Margin = new Thickness(0, 0, 6, 6),
                Background = new SolidColorBrush(color),
                BorderBrush = new SolidColorBrush(Color.FromRgb(0x3A, 0x3A, 0x45)),
                BorderThickness = new Thickness(1),
                Cursor = System.Windows.Input.Cursors.Hand,
                Tag = color,
                Style = (Style)FindResource("SwatchButton"),
                ToolTip = hex,
            };
            button.Click += (s, _) =>
            {
                if (((Button)s).Tag is Color c)
                    SetColor(c);
            };
            PaletteGrid.Children.Add(button);
        }
    }

    private void SetColor(Color color)
    {
        _color = color;
        Preview.Background = new SolidColorBrush(color);
        _syncing = true;
        HexBox.Text = $"#{color.R:X2}{color.G:X2}{color.B:X2}";
        _syncing = false;
    }

    private static bool TryParse(string text, out Color color)
    {
        try
        {
            if (ColorConverter.ConvertFromString(text.Trim()) is Color parsed)
            {
                color = parsed;
                return true;
            }
        }
        catch
        {
            // fall through
        }
        color = Colors.White;
        return false;
    }

    private static Color Parse(string text) => TryParse(text, out var c) ? c : Colors.White;

    private void Ok_Click(object sender, RoutedEventArgs e)
    {
        Result = _color;
        DialogResult = true;
    }

    private void Cancel_Click(object sender, RoutedEventArgs e) => DialogResult = false;
}
