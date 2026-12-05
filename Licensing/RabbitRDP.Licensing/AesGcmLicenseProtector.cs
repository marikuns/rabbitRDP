using System.Security.Cryptography;

namespace RabbitRDP.Licensing;

/// <summary>
/// Cross-platform AES-256-GCM protector. The key lives in a separate 0600 file
/// next to the license, so the store works on Windows and Linux and is not tied
/// to a machine (the product never binds keys to hardware).
/// </summary>
public sealed class AesGcmLicenseProtector : ILicenseProtector
{
    private static readonly byte[] Magic = "RBRDP2"u8.ToArray();
    private const int KeySize = 32;
    private const int NonceSize = 12;
    private const int TagSize = 16;
    private const int HeaderSize = 6 /* magic */ + NonceSize + TagSize;

    private readonly string _keyPath;

    public AesGcmLicenseProtector(string keyPath)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(keyPath);
        _keyPath = keyPath;
    }

    public byte[] Protect(byte[] plaintext)
    {
        ArgumentNullException.ThrowIfNull(plaintext);

        var key = GetOrCreateKey();
        try
        {
            var nonce = RandomNumberGenerator.GetBytes(NonceSize);
            var cipher = new byte[plaintext.Length];
            var tag = new byte[TagSize];

            using (var aes = new AesGcm(key, TagSize))
                aes.Encrypt(nonce, plaintext, cipher, tag);

            var blob = new byte[Magic.Length + NonceSize + TagSize + cipher.Length];
            var offset = 0;
            Buffer.BlockCopy(Magic, 0, blob, offset, Magic.Length);
            offset += Magic.Length;
            Buffer.BlockCopy(nonce, 0, blob, offset, NonceSize);
            offset += NonceSize;
            Buffer.BlockCopy(tag, 0, blob, offset, TagSize);
            offset += TagSize;
            Buffer.BlockCopy(cipher, 0, blob, offset, cipher.Length);
            return blob;
        }
        finally
        {
            CryptographicOperations.ZeroMemory(key);
        }
    }

    public byte[]? Unprotect(byte[] protectedData)
    {
        try
        {
            if (protectedData is null || protectedData.Length < HeaderSize)
                return null;
            if (!protectedData.AsSpan(0, Magic.Length).SequenceEqual(Magic))
                return null;

            var key = ReadKey();
            if (key is null)
                return null;

            try
            {
                var nonce = protectedData.AsSpan(Magic.Length, NonceSize);
                var tag = protectedData.AsSpan(Magic.Length + NonceSize, TagSize);
                var cipher = protectedData.AsSpan(Magic.Length + NonceSize + TagSize);
                var plain = new byte[cipher.Length];

                using (var aes = new AesGcm(key, TagSize))
                    aes.Decrypt(nonce, cipher, tag, plain);

                return plain;
            }
            finally
            {
                CryptographicOperations.ZeroMemory(key);
            }
        }
        catch
        {
            return null;
        }
    }

    private byte[] GetOrCreateKey()
    {
        var existing = ReadKey();
        if (existing is not null)
            return existing;

        var directory = Path.GetDirectoryName(_keyPath);
        if (!string.IsNullOrEmpty(directory))
            Directory.CreateDirectory(directory);

        var key = RandomNumberGenerator.GetBytes(KeySize);
        try
        {
            using var stream = new FileStream(_keyPath, FileMode.CreateNew, FileAccess.Write, FileShare.None);
            stream.Write(key, 0, key.Length);
        }
        catch (IOException)
        {
            // Another process created the key first; use that one.
        }

        RestrictPermissions(_keyPath);

        var stored = ReadKey();
        if (stored is not null)
        {
            CryptographicOperations.ZeroMemory(key);
            return stored;
        }

        return key;
    }

    private byte[]? ReadKey()
    {
        try
        {
            if (!File.Exists(_keyPath))
                return null;

            var key = File.ReadAllBytes(_keyPath);
            return key.Length == KeySize ? key : null;
        }
        catch
        {
            return null;
        }
    }

    private static void RestrictPermissions(string path)
    {
        if (OperatingSystem.IsWindows())
            return; // %LOCALAPPDATA% is already per-user

        try
        {
            File.SetUnixFileMode(path, UnixFileMode.UserRead | UnixFileMode.UserWrite);
        }
        catch
        {
            // Best effort: the directory permissions still apply.
        }
    }
}
