using RabbitRDP.Licensing;
using Xunit;

namespace RabbitRDP.Licensing.Tests;

public sealed class LicenseManagerTests
{
    private readonly TestLicenseAuthority _authority = new();

    private LicenseManager CreateManager(string directory) =>
        LicenseManager.Create(new LicenseOptions
        {
            DataDirectory = directory,
            PublicKeys = _authority.PublicKeys,
        });

    [Fact]
    public void Starts_free_without_a_key()
    {
        var directory = TestFiles.NewDirectory();
        try
        {
            var manager = CreateManager(directory);
            manager.Initialize();

            Assert.Equal(LicenseMode.Free, manager.State.Mode);
            Assert.Empty(manager.CurrentKey);
        }
        finally
        {
            Directory.Delete(directory, recursive: true);
        }
    }

    [Fact]
    public void Applies_and_persists_a_pro_key()
    {
        var directory = TestFiles.NewDirectory();
        try
        {
            var key = _authority.Issue(LicenseConstants.EditionPro);
            var manager = CreateManager(directory);

            var result = manager.ApplyKey(key);
            manager.Initialize();

            Assert.True(result.Success);
            Assert.Equal(LicenseMode.Pro, manager.State.Mode);
            Assert.StartsWith("RBRDP-", manager.CurrentKey);
        }
        finally
        {
            Directory.Delete(directory, recursive: true);
        }
    }

    [Fact]
    public void Applies_a_vip_key()
    {
        var directory = TestFiles.NewDirectory();
        try
        {
            var manager = CreateManager(directory);
            var result = manager.ApplyKey(_authority.Issue(LicenseConstants.EditionVip));

            Assert.True(result.Success);
            Assert.Equal(LicenseMode.Vip, manager.State.Mode);
        }
        finally
        {
            Directory.Delete(directory, recursive: true);
        }
    }

    [Fact]
    public void Invalid_key_does_not_change_the_current_mode()
    {
        var directory = TestFiles.NewDirectory();
        try
        {
            var manager = CreateManager(directory);
            manager.ApplyKey(_authority.Issue(LicenseConstants.EditionPro));

            var result = manager.ApplyKey("RBRDP-not-a-real-key.signature");

            Assert.False(result.Success);
            Assert.Equal(LicenseMode.Pro, manager.State.Mode);
        }
        finally
        {
            Directory.Delete(directory, recursive: true);
        }
    }

    [Fact]
    public void Clear_returns_to_free()
    {
        var directory = TestFiles.NewDirectory();
        try
        {
            var manager = CreateManager(directory);
            manager.ApplyKey(_authority.Issue(LicenseConstants.EditionPro));

            manager.ClearKey();

            Assert.Equal(LicenseMode.Free, manager.State.Mode);
            Assert.Empty(manager.CurrentKey);
        }
        finally
        {
            Directory.Delete(directory, recursive: true);
        }
    }

    [Fact]
    public void Corrupted_saved_key_starts_free()
    {
        var directory = TestFiles.NewDirectory();
        try
        {
            var store = new LicenseStore(directory);
            store.Save(new StoredLicense { Key = "broken" });

            var manager = CreateManager(directory);
            manager.Initialize();

            Assert.Equal(LicenseMode.Free, manager.State.Mode);
            Assert.NotEmpty(manager.LastError);
        }
        finally
        {
            Directory.Delete(directory, recursive: true);
        }
    }

    [Fact]
    public void State_changed_fires_on_apply_and_clear()
    {
        var directory = TestFiles.NewDirectory();
        try
        {
            var manager = CreateManager(directory);
            var changes = 0;
            manager.StateChanged += () => changes++;

            manager.ApplyKey(_authority.Issue());
            manager.ClearKey();

            Assert.Equal(2, changes);
        }
        finally
        {
            Directory.Delete(directory, recursive: true);
        }
    }
}
