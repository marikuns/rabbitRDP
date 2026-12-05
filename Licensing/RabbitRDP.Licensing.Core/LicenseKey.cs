using System.Text;

namespace RabbitRDP.Licensing;

/// <summary>
/// Pro/VIP key helper: RBRDP-&lt;base64url(payload)&gt;.&lt;base64url(signature)&gt;.
/// The key is self-contained: it is verified offline and is not activated.
/// </summary>
public static class LicenseKey
{
    /// <summary>Uppercases the prefix, removes whitespace and an optional product prefix.</summary>
    public static string Normalize(string? input)
    {
        if (string.IsNullOrWhiteSpace(input))
            return "";

        var sb = new StringBuilder(input.Length);
        foreach (var ch in input)
        {
            if (!char.IsWhiteSpace(ch))
                sb.Append(ch);
        }

        var text = sb.ToString();
        if (text.StartsWith(LicenseConstants.KeyPrefix, StringComparison.OrdinalIgnoreCase))
            text = text[LicenseConstants.KeyPrefix.Length..];
        return text;
    }

    /// <summary>Splits a normalized token into payload and signature parts.</summary>
    public static bool TrySplit(string? input, out string payloadPart, out string signaturePart)
    {
        payloadPart = "";
        signaturePart = "";

        var text = Normalize(input);
        var dot = text.IndexOf('.');
        if (dot <= 0 || dot == text.Length - 1 || text.IndexOf('.', dot + 1) >= 0)
            return false;

        payloadPart = text[..dot];
        signaturePart = text[(dot + 1)..];
        return true;
    }

    /// <summary>Adds the product prefix to a payload.signature token for display/storage.</summary>
    public static string Format(string token)
    {
        var text = Normalize(token);
        return text.Length == 0 ? "" : LicenseConstants.KeyPrefix + text;
    }
}
