using RabbitRDP;

namespace RabbitRDP.Core.Tests;

public sealed class AppPathsTests
{
    [Fact]
    public void ConfigPathUsesPerUserApplicationData()
    {
        var root = Environment.GetFolderPath(Environment.SpecialFolder.ApplicationData);
        var path = AppPaths.ConfigPath;

        if (!string.IsNullOrWhiteSpace(root) && Path.IsPathRooted(root))
        {
            Assert.Equal(
                Path.Combine(root, "rabbitRDP", "config.json"),
                path);
        }
        else
        {
            Assert.Equal(AppPaths.LegacyConfigPath, path);
        }
    }

    [Fact]
    public void MigratesLegacyConfigWhenTargetIsMissing()
    {
        var root = TempDirectory();
        try
        {
            var legacy = Path.Combine(root, "app", "config.json");
            var target = Path.Combine(root, "config", "rabbitRDP", "config.json");
            var example = Path.Combine(root, "app", "config.example.json");
            Directory.CreateDirectory(Path.GetDirectoryName(legacy)!);
            File.WriteAllText(legacy, "{\"lastConnection\":\"office\"}");

            var resolved = AppPaths.ResolveConfigPath(target, legacy, example);

            Assert.Equal(target, resolved);
            Assert.Equal("{\"lastConnection\":\"office\"}", File.ReadAllText(target));
            Assert.False(File.Exists(legacy));
        }
        finally
        {
            Delete(root);
        }
    }

    [Fact]
    public void ExistingTargetWinsAndLegacyIsNotOverwritten()
    {
        var root = TempDirectory();
        try
        {
            var legacy = Path.Combine(root, "app", "config.json");
            var target = Path.Combine(root, "config", "rabbitRDP", "config.json");
            Directory.CreateDirectory(Path.GetDirectoryName(legacy)!);
            Directory.CreateDirectory(Path.GetDirectoryName(target)!);
            File.WriteAllText(legacy, "legacy");
            File.WriteAllText(target, "target");

            var resolved = AppPaths.ResolveConfigPath(
                target, legacy, Path.Combine(root, "app", "config.example.json"));

            Assert.Equal(target, resolved);
            Assert.Equal("target", File.ReadAllText(target));
            Assert.Equal("legacy", File.ReadAllText(legacy));
        }
        finally
        {
            Delete(root);
        }
    }

    [Fact]
    public void CopiesExampleWhenNoConfigExists()
    {
        var root = TempDirectory();
        try
        {
            var legacy = Path.Combine(root, "app", "config.json");
            var target = Path.Combine(root, "config", "rabbitRDP", "config.json");
            var example = Path.Combine(root, "app", "config.example.json");
            Directory.CreateDirectory(Path.GetDirectoryName(example)!);
            File.WriteAllText(example, "{\"connections\":[]}");

            var resolved = AppPaths.ResolveConfigPath(target, legacy, example);

            Assert.Equal(target, resolved);
            Assert.Equal("{\"connections\":[]}", File.ReadAllText(target));
            Assert.False(File.Exists(legacy));
        }
        finally
        {
            Delete(root);
        }
    }

    private static string TempDirectory()
    {
        var path = Path.Combine(Path.GetTempPath(), "rabbitrdp-config-tests", Guid.NewGuid().ToString("N"));
        Directory.CreateDirectory(path);
        return path;
    }

    private static void Delete(string path)
    {
        try
        {
            if (Directory.Exists(path))
                Directory.Delete(path, recursive: true);
        }
        catch
        {
            // Best effort cleanup.
        }
    }
}
