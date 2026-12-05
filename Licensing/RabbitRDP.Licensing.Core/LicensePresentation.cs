namespace RabbitRDP.Licensing;

/// <summary>Pure presentation rules shared by the client UI and tests.</summary>
public static class LicensePresentation
{
    public static string EditionName(string? edition) => edition?.ToLowerInvariant() switch
    {
        LicenseConstants.EditionPro => "Pro",
        LicenseConstants.EditionVip => "VIP",
        null or "" or "free" => "Free",
        _ => edition!,
    };

    public static string StatusTitle(LicenseState state) => state.Mode switch
    {
        LicenseMode.Pro => "RabbitRDP Pro",
        LicenseMode.Vip => "RabbitRDP VIP",
        _ => "RabbitRDP Free",
    };

    public static string StatusSummary(LicenseState state) => state.Mode switch
    {
        LicenseMode.Pro => "Все функции доступны. Спасибо за поддержку проекта!",
        LicenseMode.Vip => "Все функции доступны, плюс ранние сборки и приоритетная поддержка.",
        _ => "Все функции доступны бесплатно: все мониторы, профили и чистое изображение.",
    };

    public static string KeyHint(LicenseState state) => state.Mode switch
    {
        LicenseMode.Pro => "Ключ Pro активен на этом компьютере.",
        LicenseMode.Vip => "Ключ VIP активен на этом компьютере.",
        _ => "Ключ не задан. Free работает без ограничений.",
    };

    /// <summary>Whole days since the key was issued; used only for display.</summary>
    public static int DaysSince(long issuedAtUtc, long nowUtc)
    {
        if (issuedAtUtc <= 0 || nowUtc <= issuedAtUtc)
            return 0;
        return (int)Math.Floor((nowUtc - issuedAtUtc) / 86_400d);
    }
}
