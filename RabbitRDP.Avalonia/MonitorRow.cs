namespace RabbitRDP.Avalonia;

/// <summary>Editable row of the monitor table (X/Y/W/H/primary).</summary>
internal sealed class MonitorRow
{
    public int X { get; set; }
    public int Y { get; set; }
    public int Width { get; set; } = 1920;
    public int Height { get; set; } = 1080;
    public bool Primary { get; set; }

    public MonitorRow() { }

    public MonitorRow(MonitorLayout layout)
    {
        X = layout.X;
        Y = layout.Y;
        Width = layout.Width;
        Height = layout.Height;
        Primary = layout.Primary;
    }

    public MonitorLayout ToLayout() => new(X, Y, Width, Height, Primary);
}
