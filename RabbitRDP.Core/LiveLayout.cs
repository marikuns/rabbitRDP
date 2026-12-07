using System;
using System.Collections.Generic;

namespace RabbitRDP;

/// <summary>Outcome of an attempt to change the remote display topology live.</summary>
public enum LiveLayoutResult
{
    /// <summary>The layout was sent and (optimistically) applied.</summary>
    Applied,
    /// <summary>The requested layout already matches the current one.</summary>
    Unchanged,
    /// <summary>The session or server does not support display control.</summary>
    Unsupported,
    /// <summary>The server did not apply the layout or the request timed out.</summary>
    Rejected,
    /// <summary>Another layout request is still in flight.</summary>
    Busy,
}

/// <summary>
/// Rules shared by both clients for live monitor topology changes: comparison,
/// bounds and the flattened native representation. The actual transport lives
/// in the native shim (<c>srdp_set_monitors</c>).
/// </summary>
public static class LiveLayout
{
    public const int MinSide = 200;
    public const int MaxSide = 8192;
    public const int MaxDesktop = 8192;
    public const int MaxMonitors = 16;

    /// <summary>True when both lists describe the same monitors in the same order.</summary>
    public static bool SameLayout(IReadOnlyList<MonitorLayout>? a, IReadOnlyList<MonitorLayout>? b)
    {
        if (a is null || b is null)
            return a is null && b is null;
        if (a.Count != b.Count)
            return false;

        for (var i = 0; i < a.Count; i++)
        {
            var x = a[i];
            var y = b[i];
            if (x.X != y.X || x.Y != y.Y || x.Width != y.Width || x.Height != y.Height ||
                x.Primary != y.Primary)
                return false;
        }
        return true;
    }

    /// <summary>Bounding box of the virtual desktop (max X+width, max Y+height).</summary>
    public static (int Width, int Height) Bounds(IReadOnlyList<MonitorLayout> monitors)
    {
        var width = 0;
        var height = 0;
        foreach (var m in monitors)
        {
            width = Math.Max(width, m.X + m.Width);
            height = Math.Max(height, m.Y + m.Height);
        }
        return (width, height);
    }

    /// <summary>
    /// Validates a normalized layout against the limits of [MS-RDPEDISP] and the
    /// engine. Returns false and a localized error key suffix when unusable.
    /// </summary>
    public static bool IsValid(IReadOnlyList<MonitorLayout>? monitors, out string error)
    {
        if (monitors is null || monitors.Count == 0)
        {
            error = "empty";
            return false;
        }
        if (monitors.Count > MaxMonitors)
        {
            error = "tooMany";
            return false;
        }

        var primaries = 0;
        foreach (var m in monitors)
        {
            if (m.Width < MinSide || m.Height < MinSide ||
                m.Width > MaxSide || m.Height > MaxSide)
            {
                error = "size";
                return false;
            }
            if (m.X < 0 || m.Y < 0)
            {
                error = "offset";
                return false;
            }
            if (m.Primary)
                primaries++;
        }

        if (primaries == 0)
        {
            error = "primary";
            return false;
        }

        var (width, height) = Bounds(monitors);
        if (width > MaxDesktop || height > MaxDesktop)
        {
            error = "desktop";
            return false;
        }

        error = "";
        return true;
    }

    /// <summary>Flattens the layout to the native x, y, w, h, primary, origScreen format.</summary>
    public static int[] ToNative(IReadOnlyList<MonitorLayout> monitors)
    {
        var data = new int[monitors.Count * 6];
        for (var i = 0; i < monitors.Count; i++)
        {
            var m = monitors[i];
            data[i * 6 + 0] = m.X;
            data[i * 6 + 1] = m.Y;
            data[i * 6 + 2] = m.Width;
            data[i * 6 + 3] = m.Height;
            data[i * 6 + 4] = m.Primary ? 1 : 0;
            data[i * 6 + 5] = i;
        }
        return data;
    }
}
