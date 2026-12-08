namespace RabbitRDP.Updates.Tests;

public sealed class UpdateAssetSelectorTests
{
    private static ReleaseInfo Release(params string[] assetNames)
    {
        var assets = assetNames
            .Select(name => new ReleaseAsset(
                name,
                new Uri($"https://github.com/marikuns/rabbitRDP/releases/download/v0.27.0/{name}"),
                100,
                null))
            .ToList();

        return new ReleaseInfo(
            SemanticVersion.Parse("0.27.0"),
            "0.27.0",
            "v0.27.0",
            new Uri("https://github.com/marikuns/rabbitRDP/releases/tag/v0.27.0"),
            assets);
    }

    [Fact]
    public void SelectsWindowsAsset()
    {
        var release = Release(
            "RabbitRDP-0.27.0-linux-x64.tar.gz",
            "RabbitRDP-0.27.0-win-x64.zip");

        var asset = UpdateAssetSelector.Select(release, UpdatePlatform.WindowsX64);

        Assert.NotNull(asset);
        Assert.Equal("RabbitRDP-0.27.0-win-x64.zip", asset!.Name);
    }

    [Fact]
    public void SelectsTarGzAsset()
    {
        var release = Release(
            "RabbitRDP-0.27.0-linux-x64.tar.gz",
            "RabbitRDP-0.27.0-x86_64.AppImage");

        var asset = UpdateAssetSelector.Select(release, UpdatePlatform.LinuxX64TarGz);

        Assert.NotNull(asset);
        Assert.Equal("RabbitRDP-0.27.0-linux-x64.tar.gz", asset!.Name);
    }

    [Fact]
    public void SelectsAppImageForAppImagePlatform()
    {
        var release = Release(
            "RabbitRDP-0.27.0-linux-x64.tar.gz",
            "RabbitRDP-0.27.0-x86_64.AppImage");

        var asset = UpdateAssetSelector.Select(release, UpdatePlatform.LinuxX64AppImage);

        Assert.NotNull(asset);
        Assert.Equal("RabbitRDP-0.27.0-x86_64.AppImage", asset!.Name);
    }

    [Fact]
    public void ReturnsNullWhenAssetIsMissing()
    {
        var release = Release("RabbitRDP-0.27.0-linux-x64.tar.gz");
        Assert.Null(UpdateAssetSelector.Select(release, UpdatePlatform.WindowsX64));
    }

    [Fact]
    public void ReturnsNullForUnsupportedPlatform()
    {
        var release = Release("RabbitRDP-0.27.0-win-x64.zip");
        Assert.Null(UpdateAssetSelector.Select(release, UpdatePlatform.Unsupported));
    }

    [Fact]
    public void IgnoresInsecureDownloadUrl()
    {
        var release = new ReleaseInfo(
            SemanticVersion.Parse("0.27.0"),
            "0.27.0",
            "v0.27.0",
            new Uri("https://github.com/marikuns/rabbitRDP/releases/tag/v0.27.0"),
            new[]
            {
                new ReleaseAsset(
                    "RabbitRDP-0.27.0-win-x64.zip",
                    new Uri("http://example.test/update.zip"),
                    100,
                    null),
            });

        Assert.Null(UpdateAssetSelector.Select(release, UpdatePlatform.WindowsX64));
    }
}
