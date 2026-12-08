using System.Text.Json;
using RabbitRDP;

namespace RabbitRDP.Core.Tests;

public sealed class VaultTests
{
    [Fact]
    public void EncryptsAndDecrypts()
    {
        var (vault, key) = VaultService.Create("correct horse battery");

        var unlocked = VaultService.Unlock(vault, "correct horse battery");
        Assert.NotNull(unlocked);

        var blob = VaultService.Encrypt(key, "secret");
        Assert.Equal("secret", VaultService.Decrypt(key, blob));
    }

    [Fact]
    public void RejectsWrongPassword()
    {
        var (vault, _) = VaultService.Create("correct horse battery");
        Assert.Null(VaultService.Unlock(vault, "wrong password"));
    }

    [Fact]
    public void RejectsTamperedBlob()
    {
        var (_, key) = VaultService.Create("correct horse battery");
        var blob = VaultService.Encrypt(key, "secret");
        var tampered = blob[..4] + (blob[4] == 'A' ? "B" : "A") + blob[5..];

        Assert.Null(VaultService.Decrypt(key, tampered));
    }

    [Fact]
    public void SavingDirtyProfileKeepsStoredPasswordWhenRuntimePasswordIsEmpty()
    {
        var (vault, key) = VaultService.Create("correct horse battery");
        var blob = VaultService.Encrypt(key, "secret");
        VaultSession.Unlock(key);
        try
        {
            var root = new AppConfig { Vault = vault };
            root.Connections.Add(new ConnectionProfile
            {
                Name = "test",
                Host = "rdp.example",
                Username = "user",
                SavePassword = true,
                PasswordEncrypted = blob,
                Password = "",
                PasswordDirty = true,
            });

            var path = Path.Combine(Path.GetTempPath(), $"rabbitrdp-{Guid.NewGuid():N}.json");
            try
            {
                ConfigLoader.Save(path, root);

                using var document = JsonDocument.Parse(File.ReadAllText(path));
                var saved = document.RootElement.GetProperty("connections")[0]
                    .GetProperty("passwordEncrypted").GetString();

                Assert.Equal(blob, saved);
            }
            finally
            {
                File.Delete(path);
            }
        }
        finally
        {
            VaultSession.Lock();
        }
    }

    [Fact]
    public void SavingDirtyProfileEncryptsNewPassword()
    {
        var (vault, key) = VaultService.Create("correct horse battery");
        VaultSession.Unlock(key);
        try
        {
            var root = new AppConfig { Vault = vault };
            root.Connections.Add(new ConnectionProfile
            {
                Name = "test",
                Host = "rdp.example",
                Username = "user",
                SavePassword = true,
                Password = "next-secret",
                PasswordDirty = true,
            });

            var path = Path.Combine(Path.GetTempPath(), $"rabbitrdp-{Guid.NewGuid():N}.json");
            try
            {
                ConfigLoader.Save(path, root);

                using var document = JsonDocument.Parse(File.ReadAllText(path));
                var saved = document.RootElement.GetProperty("connections")[0]
                    .GetProperty("passwordEncrypted").GetString();

                Assert.False(string.IsNullOrEmpty(saved));
                Assert.Equal("next-secret", VaultService.Decrypt(key, saved!));
            }
            finally
            {
                File.Delete(path);
            }
        }
        finally
        {
            VaultSession.Lock();
        }
    }
}
