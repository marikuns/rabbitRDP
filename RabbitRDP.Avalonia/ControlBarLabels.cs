namespace RabbitRDP.Avalonia;

/// <summary>Russian control-bar button labels for the Avalonia client.</summary>
internal static class ControlBarLabels
{
    public static string Label(string key) => key switch
    {
        ControlBarButtonCatalog.Connections => "Подключения",
        ControlBarButtonCatalog.Settings => "Настройки машины",
        ControlBarButtonCatalog.Fullscreen => "Развернуть/восстановить",
        ControlBarButtonCatalog.Minimize => "Свернуть",
        ControlBarButtonCatalog.AlwaysOnTop => "Поверх всех окон",
        ControlBarButtonCatalog.PanelAlwaysVisible => "Панель всегда видима",
        ControlBarButtonCatalog.Fit => "Вписывание",
        ControlBarButtonCatalog.SizeToWindow => "Размер по окну",
        ControlBarButtonCatalog.ConnectionInfo => "Информация о соединении",
        ControlBarButtonCatalog.Reconnect => "Переподключиться",
        ControlBarButtonCatalog.Disconnect => "Закрыть",
        _ => key,
    };
}
