using System.Globalization;
using System.Text.RegularExpressions;
using RabbitRDP.Licensing;

namespace RabbitRDP.LicenseServer.Tribute;

/// <summary>
/// Resolves the edition for a Tribute event: explicit product map first, then the
/// product/donation name, then the amount for rouble donations.
/// </summary>
public static class TributeEditionResolver
{
    private static readonly Regex VipName = new(@"(^|[^\p{L}\d])(vip|вип)($|[^\p{L}\d])",
        RegexOptions.IgnoreCase | RegexOptions.CultureInvariant);

    private static readonly Regex ProName = new(@"(^|[^\p{L}\d])(pro|про)($|[^\p{L}\d])",
        RegexOptions.IgnoreCase | RegexOptions.CultureInvariant);

    public static string? Resolve(TributeOptions tribute, int proPriceRub, int vipPriceRub,
        long? productId, string? name, long? amountMinor, string? currency,
        bool useAmountThreshold)
    {
        if (productId is not null &&
            tribute.Products.TryGetValue(productId.Value.ToString(CultureInfo.InvariantCulture),
                out var mapped))
        {
            var edition = Normalize(mapped);
            if (edition is not null)
                return edition;
        }

        if (!string.IsNullOrWhiteSpace(name))
        {
            if (VipName.IsMatch(name))
                return LicenseConstants.EditionVip;
            if (ProName.IsMatch(name))
                return LicenseConstants.EditionPro;
        }

        if (useAmountThreshold &&
            string.Equals(currency, "rub", StringComparison.OrdinalIgnoreCase) &&
            amountMinor is > 0)
        {
            var rub = amountMinor.Value / 100m;
            if (rub >= vipPriceRub)
                return LicenseConstants.EditionVip;
            if (rub >= proPriceRub)
                return LicenseConstants.EditionPro;
        }

        return null;
    }

    /// <summary>Amounts arrive in minor units; only roubles are comparable to the configured prices.</summary>
    public static long AmountRub(long? amountMinor, string? currency) =>
        string.Equals(currency, "rub", StringComparison.OrdinalIgnoreCase) && amountMinor is > 0
            ? amountMinor.Value / 100
            : 0;

    private static string? Normalize(string? edition) => edition?.Trim().ToLowerInvariant() switch
    {
        LicenseConstants.EditionPro => LicenseConstants.EditionPro,
        LicenseConstants.EditionVip => LicenseConstants.EditionVip,
        _ => null,
    };
}
