namespace RabbitRDP.Updates;

public static class UpdateAssetSelector
{
    public static string? ExpectedAssetName(UpdatePlatform platform, string version) => platform switch
    {
        UpdatePlatform.WindowsX64 => $"RabbitRDP-{version}-win-x64.zip",
        UpdatePlatform.LinuxX64TarGz => $"RabbitRDP-{version}-linux-x64.tar.gz",
        UpdatePlatform.LinuxX64AppImage => $"RabbitRDP-{version}-x86_64.AppImage",
        _ => null,
    };

    public static ReleaseAsset? Select(ReleaseInfo release, UpdatePlatform platform)
    {
        var expected = ExpectedAssetName(platform, release.VersionText);
        if (expected is null)
            return null;

        return release.Assets.FirstOrDefault(asset =>
            string.Equals(asset.Name, expected, StringComparison.OrdinalIgnoreCase) &&
            asset.DownloadUrl.Scheme == Uri.UriSchemeHttps);
    }
}
