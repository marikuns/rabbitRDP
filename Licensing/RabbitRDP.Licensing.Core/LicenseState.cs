namespace RabbitRDP.Licensing;

public enum LicenseMode
{
    Free,
    Pro,
    Vip,
}

public sealed class LicenseState
{
    public LicenseMode Mode { get; init; } = LicenseMode.Free;
    public LicensePayload? Payload { get; init; }
    public string Reason { get; init; } = "";

    public bool IsFree => Mode == LicenseMode.Free;
    public bool IsPro => Mode == LicenseMode.Pro;
    public bool IsVip => Mode == LicenseMode.Vip;
    public bool IsPaid => Mode is LicenseMode.Pro or LicenseMode.Vip;
    public string Edition => Payload?.Edition ?? "free";

    public static LicenseState Free(string reason = "") =>
        new() { Mode = LicenseMode.Free, Reason = reason };

    /// <summary>Safe for logs: mode, edition and a short lid only.</summary>
    public string ToLogLine()
    {
        var lid = Payload?.Lid is { Length: >= 8 } value ? value[..8] : "-";
        return $"license: mode={Mode} edition={Edition} lid={lid}";
    }
}

public static class LicenseEvaluator
{
    public static LicenseState Evaluate(LicensePayload? payload, string? reason = null)
    {
        if (payload is null)
            return LicenseState.Free(reason ?? "Ключ не задан.");

        if (payload.IsVip)
            return new LicenseState { Mode = LicenseMode.Vip, Payload = payload };

        if (payload.IsPro)
            return new LicenseState { Mode = LicenseMode.Pro, Payload = payload };

        return LicenseState.Free("Неизвестная редакция ключа.");
    }
}
