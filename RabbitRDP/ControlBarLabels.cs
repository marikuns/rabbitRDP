using RabbitRDP.Localization;
namespace RabbitRDP;

/// <summary>Russian control-bar button labels for the Avalonia client.</summary>
internal static class ControlBarLabels
{
    public static string Label(string key) => key switch
    {
        ControlBarButtonCatalog.Connections => Loc.T("Подключения"),
        ControlBarButtonCatalog.Settings => Loc.T("Настройки машины"),
        ControlBarButtonCatalog.Fullscreen => Loc.T("Развернуть/восстановить"),
        ControlBarButtonCatalog.Minimize => Loc.T("Свернуть"),
        ControlBarButtonCatalog.AlwaysOnTop => Loc.T("Поверх всех окон"),
        ControlBarButtonCatalog.PanelAlwaysVisible => Loc.T("Панель всегда видима"),
        ControlBarButtonCatalog.Fit => Loc.T("Вписывание"),
        ControlBarButtonCatalog.SizeToWindow => Loc.T("Размер по окну"),
        ControlBarButtonCatalog.ConnectionInfo => Loc.T("Информация о соединении"),
        ControlBarButtonCatalog.Reconnect => Loc.T("Переподключиться"),
        ControlBarButtonCatalog.Disconnect => Loc.T("Закрыть"),
        _ => key,
    };
}
