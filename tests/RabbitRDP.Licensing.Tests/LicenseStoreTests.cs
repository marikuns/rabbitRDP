using RabbitRDP.Licensing;
using Xunit;

namespace RabbitRDP.Licensing.Tests;

public sealed class LicenseStoreTests
{
    [Fact]
    public void Round_trips_the_key()
    {
        var directory = TestFiles.NewDirectory();
        try
        {
            var store = new LicenseStore(directory);
            store.Save(new StoredLicense { Key = "RBRDP-payload.signature" });

            var loaded = store.Load();

            Assert.NotNull(loaded);
            Assert.Equal("RBRDP-payload.signature", loaded!.Key);
        }
        finally
        {
            Directory.Delete(directory, recursive: true);
        }
    }

    [Fact]
    public void Clear_removes_the_file()
    {
        var directory = TestFiles.NewDirectory();
        try
        {
            var store = new LicenseStore(directory);
            store.Save(new StoredLicense { Key = "key" });
            store.Clear();

            Assert.Null(store.Load());
            Assert.False(File.Exists(store.FilePath));
        }
        finally
        {
            Directory.Delete(directory, recursive: true);
        }
    }

    [Fact]
    public void Corrupted_file_is_treated_as_missing()
    {
        var directory = TestFiles.NewDirectory();
        try
        {
            var store = new LicenseStore(directory);
            Directory.CreateDirectory(directory);
            File.WriteAllBytes(store.FilePath, new byte[] { 1, 2, 3, 4 });

            Assert.Null(store.Load());
        }
        finally
        {
            Directory.Delete(directory, recursive: true);
        }
    }

    [Fact]
    public void File_is_not_plain_text()
    {
        var directory = TestFiles.NewDirectory();
        try
        {
            var store = new LicenseStore(directory);
            store.Save(new StoredLicense { Key = "SECRET-PAYLOAD.SIGNATURE" });

            var bytes = File.ReadAllBytes(store.FilePath);
            var text = System.Text.Encoding.UTF8.GetString(bytes);

            Assert.DoesNotContain("SECRET", text);
        }
        finally
        {
            Directory.Delete(directory, recursive: true);
        }
    }
}
