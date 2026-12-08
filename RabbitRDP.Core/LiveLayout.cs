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

        // FreeRDP 3.x rejects multi-monitor layouts whose edges do not touch
        // (monitor_has_gaps): every monitor needs at least one aligned
        // neighbour and the group must be connected.
        if (!IsContiguous(monitors))
        {
            error = "gap";
            return false;
        }

        error = "";
        return true;
    }

    /// <summary>
    /// True when no two monitors overlap and every monitor touches another one,
    /// forming a single connected group. Mirrors the FreeRDP monitor check.
    /// </summary>
    public static bool IsContiguous(IReadOnlyList<MonitorLayout> monitors)
    {
        var count = monitors.Count;
        if (count <= 1)
            return true;

        for (var i = 0; i < count; i++)
        {
            for (var j = i + 1; j < count; j++)
            {
                if (Overlaps(monitors[i], monitors[j]))
                    return false;
            }
        }

        var neighbours = new List<int>[count];
        for (var i = 0; i < count; i++)
            neighbours[i] = new List<int>();

        for (var i = 0; i < count; i++)
        {
            for (var j = i + 1; j < count; j++)
            {
                if (!Touches(monitors[i], monitors[j]))
                    continue;
                neighbours[i].Add(j);
                neighbours[j].Add(i);
            }
        }

        for (var i = 0; i < count; i++)
        {
            if (neighbours[i].Count == 0)
                return false;
        }

        // depth-first search: all monitors must belong to the same group
        var visited = new bool[count];
        var stack = new Stack<int>();
        stack.Push(0);
        visited[0] = true;
        var seen = 1;
        while (stack.Count > 0)
        {
            var node = stack.Pop();
            foreach (var next in neighbours[node])
            {
                if (visited[next])
                    continue;
                visited[next] = true;
                seen++;
                stack.Push(next);
            }
        }

        return seen == count;
    }

    /// <summary>
    /// Re-packs a layout with gaps or overlaps into a gap-free grid: monitors
    /// are grouped into rows by vertical overlap, each row is packed left to
    /// right, then the rows are stacked. Used as a fallback when a custom
    /// layout cannot be sent to the server as-is.
    /// </summary>
    public static List<MonitorLayout> Compact(IReadOnlyList<MonitorLayout> monitors)
    {
        var result = monitors
            .Select(m => new MonitorLayout(m.X, m.Y, m.Width, m.Height, m.Primary))
            .ToList();
        if (result.Count <= 1)
            return result;

        var rows = new List<List<MonitorLayout>>();
        foreach (var monitor in result.OrderBy(m => m.Y).ThenBy(m => m.X))
        {
            List<MonitorLayout>? row = null;
            foreach (var candidate in rows)
            {
                var top = candidate.Min(m => m.Y);
                var bottom = candidate.Max(m => m.Y + m.Height);
                if (monitor.Y < bottom && monitor.Y + monitor.Height > top)
                {
                    row = candidate;
                    break;
                }
            }

            if (row is null)
            {
                row = new List<MonitorLayout>();
                rows.Add(row);
            }

            row.Add(monitor);
        }

        var y = 0;
        foreach (var row in rows.OrderBy(r => r.Min(m => m.Y)))
        {
            var x = 0;
            var rowHeight = 0;
            foreach (var monitor in row.OrderBy(m => m.X))
            {
                monitor.X = x;
                monitor.Y = y;
                x += monitor.Width;
                rowHeight = Math.Max(rowHeight, monitor.Height);
            }

            y += rowHeight;
        }

        // keep the monitor order from the input list, only coordinates changed
        return result;
    }

    private static bool Overlaps(MonitorLayout a, MonitorLayout b)
    {
        var left = Math.Max(a.X, b.X);
        var top = Math.Max(a.Y, b.Y);
        var right = Math.Min(a.X + a.Width, b.X + b.Width);
        var bottom = Math.Min(a.Y + a.Height, b.Y + b.Height);
        return left < right && top < bottom;
    }

    private static bool Touches(MonitorLayout a, MonitorLayout b)
    {
        var left = Math.Max(a.X, b.X);
        var top = Math.Max(a.Y, b.Y);
        var right = Math.Min(a.X + a.Width, b.X + b.Width);
        var bottom = Math.Min(a.Y + a.Height, b.Y + b.Height);
        return left == right || top == bottom;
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
