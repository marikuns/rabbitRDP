using System;
using Avalonia.Media;

namespace RabbitRDP.Avalonia;

/// <summary>Minimal session surface the debug preview needs.</summary>
public interface IDebugPreviewSource
{
    int DesktopWidth { get; }
    int DesktopHeight { get; }
    long Version { get; }
    DateTime LastFrameUtc { get; }
    long FrameCount { get; }
    bool IsConnected { get; }

    /// <summary>Returns the current desktop bitmap, or null before the first frame.</summary>
    IImage? UpdatePreviewBitmap();

    /// <summary>Writes the whole desktop framebuffer to a PNG file.</summary>
    bool SaveDesktopPng(string path);
}
