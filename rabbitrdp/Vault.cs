using System.Security.Cryptography;
using System.Text;
using System.Windows;

namespace RabbitRDP;

/// <summary>Vault metadata persisted in config.json (never the master password).</summary>
public sealed class VaultConfig
{
    public int Version { get; set; } = 1;
    public string Salt { get; set; } = "";
    public int Iterations { get; set; } = 600_000;
    public string Verifier { get; set; } = "";
}

/// <summary>Holds the derived AES key for the current session only.</summary>
internal static class VaultSession
{
    private static byte[]? _key;

    public static bool IsUnlocked => _key is not null;

    internal static byte[] Key =>
        _key ?? throw new InvalidOperationException("Vault is locked.");

    public static void Unlock(byte[] key)
    {
        Lock();
        _key = key;
    }

    public static void Lock()
    {
        if (_key is null)
            return;
        CryptographicOperations.ZeroMemory(_key);
        _key = null;
    }
}

/// <summary>PBKDF2 key derivation and AES-256-GCM encryption.</summary>
internal static class VaultService
{
    private const int SaltSize = 16;
    private const int KeySize = 32;
    private const int NonceSize = 12;
    private const int TagSize = 16;
    private const int DefaultIterations = 600_000;
    // Compatibility: changing this text would make existing vaults unreadable.
    private const string VerifierText = "SuperRDP vault v1";

    public static (VaultConfig Vault, byte[] Key) Create(string masterPassword)
    {
        var salt = RandomNumberGenerator.GetBytes(SaltSize);
        var key = Rfc2898DeriveBytes.Pbkdf2(
            masterPassword, salt, DefaultIterations, HashAlgorithmName.SHA256, KeySize);
        var vault = new VaultConfig
        {
            Version = 1,
            Salt = Convert.ToBase64String(salt),
            Iterations = DefaultIterations,
            Verifier = Encrypt(key, VerifierText),
        };
        return (vault, key);
    }

    public static byte[]? Unlock(VaultConfig vault, string masterPassword)
    {
        try
        {
            var salt = Convert.FromBase64String(vault.Salt);
            var iterations = Math.Clamp(vault.Iterations, 10_000, 10_000_000);
            var key = Rfc2898DeriveBytes.Pbkdf2(
                masterPassword, salt, iterations, HashAlgorithmName.SHA256, KeySize);
            if (Decrypt(key, vault.Verifier) != VerifierText)
            {
                CryptographicOperations.ZeroMemory(key);
                return null;
            }
            return key;
        }
        catch
        {
            return null;
        }
    }

    public static string Encrypt(byte[] key, string plaintext)
    {
        var nonce = RandomNumberGenerator.GetBytes(NonceSize);
        var plain = Encoding.UTF8.GetBytes(plaintext);
        var cipher = new byte[plain.Length];
        var tag = new byte[TagSize];

        using (var aes = new AesGcm(key, TagSize))
            aes.Encrypt(nonce, plain, cipher, tag);

        var blob = new byte[NonceSize + TagSize + cipher.Length];
        Buffer.BlockCopy(nonce, 0, blob, 0, NonceSize);
        Buffer.BlockCopy(tag, 0, blob, NonceSize, TagSize);
        Buffer.BlockCopy(cipher, 0, blob, NonceSize + TagSize, cipher.Length);
        return Convert.ToBase64String(blob);
    }

    public static string? Decrypt(byte[] key, string blobBase64)
    {
        try
        {
            var blob = Convert.FromBase64String(blobBase64);
            if (blob.Length < NonceSize + TagSize)
                return null;

            var nonce = blob.AsSpan(0, NonceSize).ToArray();
            var tag = blob.AsSpan(NonceSize, TagSize).ToArray();
            var cipher = blob.AsSpan(NonceSize + TagSize).ToArray();
            var plain = new byte[cipher.Length];

            using (var aes = new AesGcm(key, TagSize))
                aes.Decrypt(nonce, cipher, tag, plain);

            return Encoding.UTF8.GetString(plain);
        }
        catch
        {
            return null;
        }
    }
}

/// <summary>Unlock/create prompts and one-time migration into the vault.</summary>
internal static class VaultBootstrap
{
    public static void InitializeOnStartup(string configPath, AppConfig root)
    {
        var needsPrompt = root.Vault is not null &&
                          (root.Connections.Any(p => !string.IsNullOrEmpty(p.PasswordEncrypted) ||
                                                     !string.IsNullOrEmpty(p.LegacyPassword)) ||
                           HasInterimCredential(root));
        var hasLegacy = root.Connections.Any(p => !string.IsNullOrEmpty(p.LegacyPassword)) ||
                        HasInterimCredential(root);

        if (needsPrompt || (root.Vault is null && hasLegacy))
            EnsureUnlocked(configPath, root, null);
    }

    public static bool EnsureUnlocked(string configPath, AppConfig root, Window? owner)
    {
        if (VaultSession.IsUnlocked)
            return true;

        if (root.Vault is not null)
        {
            string? error = null;
            while (true)
            {
                var password = MasterPasswordWindow.AskUnlock(owner, error);
                if (password is null)
                    return false;

                var key = VaultService.Unlock(root.Vault, password);
                if (key is null)
                {
                    error = Loc.T("master.error.wrong");
                    continue;
                }

                VaultSession.Unlock(key);
                AfterUnlock(configPath, root);
                return true;
            }
        }

        var created = MasterPasswordWindow.AskCreate(owner);
        if (created is null)
            return false;

        var (vault, newKey) = VaultService.Create(created);
        root.Vault = vault;
        VaultSession.Unlock(newKey);
        AfterUnlock(configPath, root);
        return true;
    }

    private static bool HasInterimCredential(AppConfig root) =>
        root.Connections.Any(p => p.SavePassword &&
                                  string.IsNullOrEmpty(p.PasswordEncrypted) &&
                                  string.IsNullOrEmpty(p.LegacyPassword) &&
                                  LegacyCredentialStore.Read(p.Id) is not null);

    private static void AfterUnlock(string configPath, AppConfig root)
    {
        var key = VaultSession.Key;

        foreach (var profile in root.Connections)
        {
            if (!profile.SavePassword)
            {
                profile.PasswordEncrypted = "";
                profile.LegacyPassword = null;
                profile.PasswordDirty = false;
                LegacyCredentialStore.Delete(profile.Id);
                continue;
            }

            var plain = profile.Password;
            if (string.IsNullOrEmpty(plain))
                plain = profile.LegacyPassword;
            if (string.IsNullOrEmpty(plain) && string.IsNullOrEmpty(profile.PasswordEncrypted))
                plain = LegacyCredentialStore.Read(profile.Id);

            if (!string.IsNullOrEmpty(plain))
            {
                profile.Password = plain;
                profile.PasswordEncrypted = VaultService.Encrypt(key, plain);
                profile.LegacyPassword = null;
                profile.PasswordDirty = false;
            }
            else if (!string.IsNullOrEmpty(profile.PasswordEncrypted))
            {
                var decrypted = VaultService.Decrypt(key, profile.PasswordEncrypted);
                if (decrypted is null)
                    Log.WriteRaw("WARN", $"could not decrypt password for '{profile.Name}'");
                profile.Password = decrypted ?? "";
            }

            profile.LegacyPassword = null;

            // The interim Credential Manager build is superseded by the vault.
            LegacyCredentialStore.Delete(profile.Id);
        }

        try
        {
            ConfigLoader.Save(configPath, root);
        }
        catch (Exception ex)
        {
            Log.WriteRaw("WARN", $"config save after vault unlock failed: {ex.Message}");
        }
    }
}
