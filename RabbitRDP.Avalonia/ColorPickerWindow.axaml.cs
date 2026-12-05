using System;
using System.Linq;
using System.Threading.Tasks;
using Avalonia;
using Avalonia.Controls;
using Avalonia.Input;
using Avalonia.Interactivity;
using Avalonia.Media;
using Avalonia.Styling;
using RabbitRDP.Avalonia.Controls;

namespace RabbitRDP.Avalonia;

/// <summary>Compact dark color picker with a preset palette and a hex field.</summary>
public sealed partial class ColorPickerWindow : Window
{
    private static readonly string[] Palette =
    [
        "#FF3B30", "#FF9500", "#FFCC00", "#46E36B", "#00C2FF", "#0A84FF", "#BF5AF2", "#FF2D55",
        "#F2F2F7", "#AEAEB2", "#636366", "#30D158", "#FFD60A", "#64D2FF", "#5E5CE6", "#FF9F0A",
    ];

    private RgbColor _color;
    private bool _syncing;

    public RgbColor? Result { get; private set; }

    /// <summary>Parameterless constructor for the XAML runtime loader.</summary>
    public ColorPickerWindow() : this(RgbColor.FromArgb(0xFFFF3B30)) { }

    public ColorPickerWindow(RgbColor initial)
    {
        InitializeComponent();
        WindowFrameBehavior.Attach(this, Frame);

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

    public static async Task<RgbColor?> PickAsync(Window owner, RgbColor current)
    {
        var window = new ColorPickerWindow(current);
        var ok = await window.ShowDialog<bool>(owner);
        return ok ? window.Result : null;
    }

    private static ControlTheme GetTheme(string key)
    {
        if (Application.Current is { } app &&
            app.TryFindResource(key, out var value) && value is ControlTheme theme)
            return theme;
        throw new InvalidOperationException($"theme '{key}' not found");
    }

    private void BuildPalette()
    {
        foreach (var hex in Palette)
        {
            var color = RgbColor.Parse(hex, RgbColor.White);
            var button = new Button
            {
                Width = 34,
                Height = 30,
                Margin = new Thickness(0, 0, 6, 6),
                Background = new SolidColorBrush(Color.FromArgb(color.A, color.R, color.G, color.B)),
                BorderBrush = new SolidColorBrush(Color.Parse("#3A3A45")),
                BorderThickness = new Thickness(1),
                Cursor = new Cursor(StandardCursorType.Hand),
                Theme = GetTheme("SwatchButton"),
            };
            ToolTip.SetTip(button, hex);
            button.Click += (_, _) => SetColor(color);
            PaletteGrid.Children.Add(button);
        }
    }

    private void SetColor(RgbColor color)
    {
        _color = color;
        Preview.Background = new SolidColorBrush(Color.FromArgb(color.A, color.R, color.G, color.B));
        _syncing = true;
        HexBox.Text = $"#{color.R:X2}{color.G:X2}{color.B:X2}";
        _syncing = false;
    }

    private static bool TryParse(string? text, out RgbColor color)
    {
        color = default;
        if (string.IsNullOrWhiteSpace(text))
            return false;

        var trimmed = text.Trim();
        if (!trimmed.StartsWith('#'))
            return false;

        var hex = trimmed[1..];
        if (hex.Length is not (3 or 6 or 8) || !hex.All(Uri.IsHexDigit))
            return false;

        color = RgbColor.Parse(trimmed, RgbColor.White);
        return true;
    }

    private void Ok_Click(object? sender, RoutedEventArgs e)
    {
        Result = _color;
        Close(true);
    }

    private void Cancel_Click(object? sender, RoutedEventArgs e) => Close(false);
}
