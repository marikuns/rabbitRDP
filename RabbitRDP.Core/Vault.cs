using System.Security.Cryptography;
using System.Text;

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
public static class VaultSession
{
    private static byte[]? _key;

    public static bool IsUnlocked => _key is not null;

    public static byte[] Key =>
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
public static class VaultService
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
