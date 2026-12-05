namespace RabbitRDP.Licensing;

/// <summary>Presentation-only perks for Pro/VIP. They never gate functionality.</summary>
public sealed record LicenseCosmetics(string Badge, string Accent, bool HasFrame)
{
    public bool HasBadge => !string.IsNullOrWhiteSpace(Badge);
}

public static class LicenseCosmeticsProvider
{
    public const string ProAccent = "#E0A458";
    public const string VipAccent = "#B98CFF";

    public static LicenseCosmetics For(LicenseState state) => state.Mode switch
    {
        LicenseMode.Pro => new LicenseCosmetics("PRO", ProAccent, true),
        LicenseMode.Vip => new LicenseCosmetics("VIP", VipAccent, true),
        _ => new LicenseCosmetics("", "", false),
    };
}
