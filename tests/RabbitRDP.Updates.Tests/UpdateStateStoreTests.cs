namespace RabbitRDP.Updates.Tests;

public sealed class UpdateStateStoreTests
{
    [Fact]
    public void SavesAndLoadsState()
    {
        var directory = TestWorkspace.CreateTempDirectory();
        try
        {
            var store = new UpdateStateStore(directory);
            store.Save(new UpdateState
            {
                ETag = "\"etag\"",
                LastCheckUtc = DateTimeOffset.Parse("2026-12-09T10:00:00Z"),
                ReadyVersion = "0.27.0",
                ReadySourcePath = Path.Combine(store.StagingDirectory, "0.27.0"),
                ReadyIsFile = false,
                ReadySha256 = "abc",
                ReadyPlatform = "WindowsX64",
                ReadyAssetName = "RabbitRDP-0.27.0-win-x64.zip",
            });

            var loaded = new UpdateStateStore(directory).Load();

            Assert.Equal("\"etag\"", loaded.ETag);
            Assert.Equal("0.27.0", loaded.ReadyVersion);
            Assert.Equal("WindowsX64", loaded.ReadyPlatform);
            Assert.False(loaded.ReadyIsFile);
        }
        finally
        {
            TestWorkspace.Delete(directory);
        }
    }

    [Fact]
    public void CorruptedStateFallsBackToEmpty()
    {
        var directory = TestWorkspace.CreateTempDirectory();
        try
        {
            var store = new UpdateStateStore(directory);
            Directory.CreateDirectory(store.UpdateDirectory);
            File.WriteAllText(store.StatePath, "{ not json");

            var loaded = store.Load();

            Assert.Null(loaded.ETag);
            Assert.Null(loaded.ReadyVersion);
        }
        finally
        {
            TestWorkspace.Delete(directory);
        }
    }

    [Fact]
    public void CleanupRemovesOldStagingAndInterruptedDownloads()
    {
        var directory = TestWorkspace.CreateTempDirectory();
        try
        {
            var store = new UpdateStateStore(directory);
            Directory.CreateDirectory(Path.Combine(store.StagingDirectory, "old"));
            Directory.CreateDirectory(Path.Combine(store.StagingDirectory, "keep"));
            Directory.CreateDirectory(store.DownloadDirectory);
            File.WriteAllText(Path.Combine(store.DownloadDirectory, "a.zip.part"), "partial");

            store.Cleanup(Path.Combine(store.StagingDirectory, "keep"));

            Assert.False(Directory.Exists(Path.Combine(store.StagingDirectory, "old")));
            Assert.True(Directory.Exists(Path.Combine(store.StagingDirectory, "keep")));
            Assert.False(File.Exists(Path.Combine(store.DownloadDirectory, "a.zip.part")));
        }
        finally
        {
            TestWorkspace.Delete(directory);
        }
    }

    [Fact]
    public void DetectsPathsOutsideUpdateDirectory()
    {
        var directory = TestWorkspace.CreateTempDirectory();
        try
        {
            var store = new UpdateStateStore(directory);
            Assert.True(store.IsUnderUpdateDirectory(
                Path.Combine(store.StagingDirectory, "0.27.0")));
            Assert.False(store.IsUnderUpdateDirectory(
                Path.Combine(directory, "..", "outside")));
        }
        finally
        {
            TestWorkspace.Delete(directory);
        }
    }
}
