using System.Security.Cryptography;
using System.Text.Json;

namespace RabbitRDP.Licensing;

/// <summary>
/// Persists the signed key in the per-user data directory using the
/// cross-platform AES-GCM protector. Blobs written by older Windows builds with
/// DPAPI are read once and rewritten in the new format.
/// </summary>
public sealed class LicenseStore
{
    private const string FileName = "license.bin";
    private const string KeyFileName = "license.key";

    private readonly string _filePath;
    private readonly string? _keyPath;
    private readonly ILicenseProtector _protector;

    public LicenseStore(string? directory = null, ILicenseProtector? protector = null)
    {
        var baseDir = directory ??
                      Path.Combine(
                          Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData),
                          "RabbitRDP");

        _filePath = Path.Combine(baseDir, FileName);

        if (protector is null)
        {
            _keyPath = Path.Combine(baseDir, KeyFileName);
            _protector = new AesGcmLicenseProtector(_keyPath);
        }
        else
        {
            _protector = protector;
        }
    }

    public string FilePath => _filePath;

    public StoredLicense? Load()
    {
        try
        {
            if (!File.Exists(_filePath))
                return null;

            var stored = File.ReadAllBytes(_filePath);
            var plain = _protector.Unprotect(stored);
            var migrated = plain is null;
            plain ??= DpapiLegacy.TryUnprotect(stored);
            if (plain is null)
                return null;

            try
            {
                var license = JsonSerializer.Deserialize<StoredLicense>(plain, LicenseJson.Options);
                if (license is not null && migrated)
                    Save(license);
                return license;
            }
            finally
            {
                CryptographicOperations.ZeroMemory(plain);
            }
        }
        catch
        {
            return null;
        }
    }

    public void Save(StoredLicense state)
    {
        ArgumentNullException.ThrowIfNull(state);

        var json = JsonSerializer.SerializeToUtf8Bytes(state, LicenseJson.Options);
        try
        {
            WriteFile(_protector.Protect(json));
        }
        finally
        {
            CryptographicOperations.ZeroMemory(json);
        }
    }

    public void Clear()
    {
        TryDelete(_filePath);
        if (_keyPath is not null)
            TryDelete(_keyPath);
    }

    private void WriteFile(byte[] encrypted)
    {
        var directory = Path.GetDirectoryName(_filePath)!;
        Directory.CreateDirectory(directory);

        var temp = _filePath + ".tmp";
        File.WriteAllBytes(temp, encrypted);
        File.Move(temp, _filePath, overwrite: true);
    }

    private static void TryDelete(string path)
    {
        try
        {
            if (File.Exists(path))
                File.Delete(path);
        }
        catch
        {
            // Best effort.
        }
    }
}
