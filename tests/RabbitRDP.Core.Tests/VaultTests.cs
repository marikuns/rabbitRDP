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
}
