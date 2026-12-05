using System.Text.Json;
using System.Text.Json.Serialization;

namespace RabbitRDP.Licensing;

/// <summary>Claims of a signed Pro/VIP key. Serialized as camelCase JSON.</summary>
public sealed class LicensePayload
{
    public int V { get; set; } = LicenseConstants.FormatVersion;
    public string Kid { get; set; } = "";
    public string Lid { get; set; } = "";
    public string Product { get; set; } = LicenseConstants.Product;
    public string Edition { get; set; } = LicenseConstants.EditionPro;
    public long Iat { get; set; }
    public List<string> Features { get; set; } = new();
    public string Jti { get; set; } = "";

    public bool IsPro => string.Equals(Edition, LicenseConstants.EditionPro, StringComparison.OrdinalIgnoreCase);
    public bool IsVip => string.Equals(Edition, LicenseConstants.EditionVip, StringComparison.OrdinalIgnoreCase);
}

/// <summary>Local state persisted next to the license (DPAPI-protected).</summary>
public sealed class StoredLicense
{
    /// <summary>The complete signed key: RBRDP-payload.signature.</summary>
    public string Key { get; set; } = "";
}

public static class LicenseConstants
{
    /// <summary>Wire contract with the license server: issued keys carry this product id.</summary>
    public const string Product = "rabbitrdp";
    public const string KeyPrefix = "RBRDP-";
    public const int FormatVersion = 1;

    public const string EditionPro = "pro";
    public const string EditionVip = "vip";

    public const string FeatureBadge = "badge";
    public const string FeatureTheme = "theme";
    public const string FeatureFrame = "frame";
    public const string FeatureEarlyAccess = "early-access";
    public const string FeaturePrioritySupport = "priority-support";

    public static bool IsKnownEdition(string? edition) =>
        string.Equals(edition, EditionPro, StringComparison.OrdinalIgnoreCase) ||
        string.Equals(edition, EditionVip, StringComparison.OrdinalIgnoreCase);
}

public static class LicenseJson
{
    public static readonly JsonSerializerOptions Options = new()
    {
        PropertyNamingPolicy = JsonNamingPolicy.CamelCase,
        PropertyNameCaseInsensitive = true,
        DefaultIgnoreCondition = JsonIgnoreCondition.WhenWritingNull,
        WriteIndented = false,
    };
}
