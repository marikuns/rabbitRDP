using System.Security.Cryptography;
using System.Text;
using System.Text.Json;

namespace RabbitRDP.Licensing;

/// <summary>Persists the signed key under LocalAppData using DPAPI (CurrentUser).</summary>
public sealed class LicenseStore
{
    private static readonly byte[] Entropy = Encoding.UTF8.GetBytes("RabbitRDP.License.v2.Store");
    private readonly string _filePath;

    public LicenseStore(string? directory = null)
    {
        var baseDir = directory ??
                      Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData),
                          "RabbitRDP");
        _filePath = Path.Combine(baseDir, "license.bin");
    }

    public string FilePath => _filePath;

    public StoredLicense? Load()
    {
        try
        {
            if (!File.Exists(_filePath))
                return null;

            var encrypted = File.ReadAllBytes(_filePath);
            return Decrypt(encrypted);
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
            var encrypted = ProtectedData.Protect(json, Entropy, DataProtectionScope.CurrentUser);
            WriteFile(encrypted);
        }
        finally
        {
            CryptographicOperations.ZeroMemory(json);
        }
    }

    public void Clear()
    {
        try
        {
            if (File.Exists(_filePath))
                File.Delete(_filePath);
        }
        catch
        {
            // Best effort.
        }
    }

    private void WriteFile(byte[] encrypted)
    {
        var directory = Path.GetDirectoryName(_filePath)!;
        Directory.CreateDirectory(directory);
        var temp = _filePath + ".tmp";
        File.WriteAllBytes(temp, encrypted);
        File.Move(temp, _filePath, overwrite: true);
    }

    private static StoredLicense? Decrypt(byte[] encrypted)
    {
        byte[]? plain = null;
        try
        {
            if (!OperatingSystem.IsWindows())
                return null;
            plain = ProtectedData.Unprotect(encrypted, Entropy, DataProtectionScope.CurrentUser);
            return JsonSerializer.Deserialize<StoredLicense>(plain, LicenseJson.Options);
        }
        catch
        {
            return null;
        }
        finally
        {
            if (plain is not null)
                CryptographicOperations.ZeroMemory(plain);
        }
    }
}
