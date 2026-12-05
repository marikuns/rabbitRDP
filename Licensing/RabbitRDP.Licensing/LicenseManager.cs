using System.Security.Cryptography;

namespace RabbitRDP.Licensing;

public sealed class LicenseOptions
{
    public string? DataDirectory { get; set; }
    public IReadOnlyDictionary<string, ECDsa>? PublicKeys { get; set; }
}

public sealed record LicenseApplyResult(bool Success, string Message);

/// <summary>Owns the local Pro/VIP key: load, verify offline, apply and clear.</summary>
public sealed class LicenseManager
{
    private readonly LicenseStore _store;
    private readonly LicenseVerifier _verifier;

    private StoredLicense _stored = new();

    public LicenseManager(LicenseStore store, LicenseVerifier verifier)
    {
        _store = store;
        _verifier = verifier;
    }

    public LicenseState State { get; private set; } =
        LicenseState.Free("Ключ не инициализирован.");

    /// <summary>Raw signed key; empty when Free.</summary>
    public string CurrentKey => _stored.Key ?? "";

    public string LastError { get; private set; } = "";
    public event Action? StateChanged;

    public static LicenseManager Create(LicenseOptions? options = null)
    {
        options ??= new LicenseOptions();
        var verifier = new LicenseVerifier(options.PublicKeys);
        var store = new LicenseStore(options.DataDirectory);
        return new LicenseManager(store, verifier);
    }

    /// <summary>Loads and verifies the saved key. Never touches the network.</summary>
    public void Initialize()
    {
        _stored = _store.Load() ?? new StoredLicense();
        Evaluate(_stored.Key);
    }

    /// <summary>Verifies a pasted key and persists it when valid.</summary>
    public LicenseApplyResult ApplyKey(string? key)
    {
        var verification = _verifier.Verify(key);
        if (!verification.Valid || verification.Payload is null)
        {
            LastError = verification.Message;
            return new LicenseApplyResult(false, verification.Message);
        }

        var normalized = LicenseKey.Format(LicenseKey.Normalize(key));
        _stored = new StoredLicense { Key = normalized };
        SaveQuiet();
        LastError = "";
        SetState(LicenseEvaluator.Evaluate(verification.Payload));
        return new LicenseApplyResult(true, "Ключ применён.");
    }

    /// <summary>Removes the key and returns to Free.</summary>
    public void ClearKey()
    {
        _store.Clear();
        _stored = new StoredLicense();
        LastError = "";
        SetState(LicenseState.Free("Ключ удалён."));
    }

    private void Evaluate(string? key)
    {
        if (string.IsNullOrWhiteSpace(key))
        {
            SetState(LicenseState.Free("Ключ не задан."));
            return;
        }

        var verification = _verifier.Verify(key);
        if (!verification.Valid || verification.Payload is null)
        {
            LastError = verification.Message;
            SetState(LicenseState.Free(verification.Message));
            return;
        }

        LastError = "";
        SetState(LicenseEvaluator.Evaluate(verification.Payload));
    }

    private void SetState(LicenseState state)
    {
        State = state;
        StateChanged?.Invoke();
    }

    private void SaveQuiet()
    {
        try
        {
            _store.Save(_stored);
        }
        catch (Exception ex)
        {
            LastError = ex.Message;
        }
    }
}

public static class LicenseRuntime
{
    private static LicenseManager? _current;

    public static LicenseManager? Current => _current;

    public static LicenseState State =>
        _current?.State ?? LicenseState.Free("Ключ не инициализирован.");

    /// <summary>Raw signed key; empty in Free.</summary>
    public static string CurrentKey => _current?.CurrentKey ?? "";

    /// <summary>Raised whenever the license state changes (key applied or cleared).</summary>
    public static event Action? Changed;

    public static void Initialize(LicenseManager manager)
    {
        if (_current is not null)
            _current.StateChanged -= OnStateChanged;

        _current = manager;
        _current.StateChanged += OnStateChanged;
    }

    /// <summary>Test helper: detach the current manager.</summary>
    public static void Reset()
    {
        if (_current is not null)
            _current.StateChanged -= OnStateChanged;
        _current = null;
    }

    private static void OnStateChanged() => Changed?.Invoke();
}
