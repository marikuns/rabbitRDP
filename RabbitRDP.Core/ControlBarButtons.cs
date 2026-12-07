using System;
using System.Collections.Generic;
using System.Linq;

namespace RabbitRDP;

/// <summary>One control-bar button in the global ordered configuration.</summary>
public sealed class ControlBarButtonState
{
    public string Id { get; set; } = "";
    public bool Visible { get; set; } = true;

    public ControlBarButtonState() { }

    public ControlBarButtonState(string id, bool visible = true)
    {
        Id = id;
        Visible = visible;
    }
}

/// <summary>Stable definition of a control-bar button.</summary>
public sealed record ControlBarButtonDefinition(
    string Id,
    string LabelKey,
    bool AlwaysVisible = false);

/// <summary>
/// Catalog and normalization for the global control-bar button order/visibility.
/// </summary>
public static class ControlBarButtonCatalog
{
    public const string Connections = "connections";
    public const string Settings = "settings";
    public const string Fullscreen = "fullscreen";
    public const string Minimize = "minimize";
    public const string AlwaysOnTop = "alwaysOnTop";
    public const string PanelAlwaysVisible = "panelAlwaysVisible";
    public const string Fit = "fit";
    public const string SizeToWindow = "sizeToWindow";
    public const string ConnectionInfo = "connectionInfo";
    public const string Reconnect = "reconnect";
    public const string Disconnect = "disconnect";

    /// <summary>Default order and labels; matches the panel layout before this setting.</summary>
    public static IReadOnlyList<ControlBarButtonDefinition> All { get; } =
    [
        new(Connections, "controlbar.button.connections"),
        new(Settings, "controlbar.button.settings"),
        new(Fullscreen, "controlbar.button.fullscreen"),
        new(Minimize, "controlbar.button.minimize", AlwaysVisible: true),
        new(AlwaysOnTop, "controlbar.button.alwaysOnTop"),
        new(PanelAlwaysVisible, "controlbar.button.panelAlwaysVisible"),
        new(Fit, "controlbar.button.fit"),
        new(SizeToWindow, "controlbar.button.sizeToWindow"),
        new(ConnectionInfo, "controlbar.button.connectionInfo"),
        new(Reconnect, "controlbar.button.reconnect"),
        new(Disconnect, "controlbar.button.disconnect", AlwaysVisible: true),
    ];

    private static readonly Dictionary<string, ControlBarButtonDefinition> ById =
        All.ToDictionary(b => b.Id, StringComparer.OrdinalIgnoreCase);

    public static ControlBarButtonDefinition? Find(string? id) =>
        id is not null && ById.TryGetValue(id.Trim(), out var definition) ? definition : null;

    public static List<ControlBarButtonState> CreateDefault() =>
        All.Select(b => new ControlBarButtonState(b.Id, true)).ToList();

    /// <summary>
    /// Keeps only known ids, removes duplicates, preserves the saved order, appends
    /// missing known buttons in catalog order and forces mandatory buttons visible.
    /// An absent/empty setting yields the default (all visible).
    /// </summary>
    public static List<ControlBarButtonState> Normalize(
        IEnumerable<ControlBarButtonState>? saved)
    {
        var result = new List<ControlBarButtonState>();
        var seen = new HashSet<string>(StringComparer.OrdinalIgnoreCase);

        if (saved is not null)
        {
            foreach (var item in saved)
            {
                if (item is null || string.IsNullOrWhiteSpace(item.Id))
                    continue;
                var definition = Find(item.Id);
                if (definition is null || !seen.Add(definition.Id))
                    continue;
                result.Add(new ControlBarButtonState(
                    definition.Id,
                    definition.AlwaysVisible || item.Visible));
            }
        }

        foreach (var definition in All)
        {
            if (seen.Add(definition.Id))
                result.Add(new ControlBarButtonState(definition.Id, true));
        }

        foreach (var state in result)
        {
            var definition = Find(state.Id);
            if (definition?.AlwaysVisible == true)
                state.Visible = true;
        }

        return result;
    }
}
