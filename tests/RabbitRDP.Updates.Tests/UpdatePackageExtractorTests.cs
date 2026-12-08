using System.Formats.Tar;
using System.IO.Compression;
using System.Text;

namespace RabbitRDP.Updates.Tests;

public sealed class UpdatePackageExtractorTests
{
    [Fact]
    public void ExtractsWindowsZipAtRoot()
    {
        var directory = TestWorkspace.CreateTempDirectory();
        try
        {
            var archive = Path.Combine(directory, "update.zip");
            CreateZip(archive, ("RabbitRDP.exe", "exe"), ("config.example.json", "{}"));

            var staging = Path.Combine(directory, "staging");
            UpdatePackageExtractor.Extract(
                archive, staging, UpdatePlatform.WindowsX64, 1024 * 1024);

            var root = UpdatePackageExtractor.FindPayloadRoot(staging, UpdatePlatform.WindowsX64);
            Assert.Equal(Path.GetFullPath(staging), Path.GetFullPath(root));
            Assert.True(File.Exists(Path.Combine(root, "RabbitRDP.exe")));
        }
        finally
        {
            TestWorkspace.Delete(directory);
        }
    }

    [Fact]
    public void ExtractsLinuxTarGzWithTopLevelFolder()
    {
        var directory = TestWorkspace.CreateTempDirectory();
        try
        {
            var archive = Path.Combine(directory, "update.tar.gz");
            CreateTarGz(archive,
                ("RabbitRDP-0.27.0-linux-x64/RabbitRDP", "exe"),
                ("RabbitRDP-0.27.0-linux-x64/rabbitrdp", "launcher"));

            var staging = Path.Combine(directory, "staging");
            UpdatePackageExtractor.Extract(
                archive, staging, UpdatePlatform.LinuxX64TarGz, 1024 * 1024);

            var root = UpdatePackageExtractor.FindPayloadRoot(staging, UpdatePlatform.LinuxX64TarGz);
            Assert.Equal(
                Path.Combine(staging, "RabbitRDP-0.27.0-linux-x64"),
                root);
            Assert.True(File.Exists(Path.Combine(root, "RabbitRDP")));
        }
        finally
        {
            TestWorkspace.Delete(directory);
        }
    }

    [Fact]
    public void RejectsZipTraversal()
    {
        var directory = TestWorkspace.CreateTempDirectory();
        try
        {
            var archive = Path.Combine(directory, "update.zip");
            CreateZip(archive, ("../evil.txt", "bad"));

            var staging = Path.Combine(directory, "staging");
            Assert.Throws<InvalidDataException>(() =>
                UpdatePackageExtractor.Extract(
                    archive, staging, UpdatePlatform.WindowsX64, 1024 * 1024));
            Assert.False(File.Exists(Path.Combine(directory, "evil.txt")));
        }
        finally
        {
            TestWorkspace.Delete(directory);
        }
    }

    [Fact]
    public void RejectsTarLinks()
    {
        var directory = TestWorkspace.CreateTempDirectory();
        try
        {
            var archive = Path.Combine(directory, "update.tar.gz");
            CreateTarGzWithLink(archive, "RabbitRDP-0.27.0-linux-x64/link");

            var staging = Path.Combine(directory, "staging");
            Assert.Throws<InvalidDataException>(() =>
                UpdatePackageExtractor.Extract(
                    archive, staging, UpdatePlatform.LinuxX64TarGz, 1024 * 1024));
        }
        finally
        {
            TestWorkspace.Delete(directory);
        }
    }

    private static void CreateZip(string path, params (string Name, string Content)[] entries)
    {
        using var archive = ZipFile.Open(path, ZipArchiveMode.Create);
        foreach (var (name, content) in entries)
        {
            var entry = archive.CreateEntry(name);
            using var stream = entry.Open();
            using var writer = new StreamWriter(stream, Encoding.UTF8);
            writer.Write(content);
        }
    }

    private static void CreateTarGz(string path, params (string Name, string Content)[] entries)
    {
        using var file = File.Create(path);
        using var gzip = new GZipStream(file, CompressionMode.Compress);
        using var writer = new TarWriter(gzip, TarEntryFormat.Pax, leaveOpen: true);
        foreach (var (name, content) in entries)
        {
            var data = Encoding.UTF8.GetBytes(content);
            var entry = new PaxTarEntry(TarEntryType.RegularFile, name)
            {
                DataStream = new MemoryStream(data),
            };
            writer.WriteEntry(entry);
        }
    }

    private static void CreateTarGzWithLink(string path, string name)
    {
        using var file = File.Create(path);
        using var gzip = new GZipStream(file, CompressionMode.Compress);
        using var writer = new TarWriter(gzip, TarEntryFormat.Pax, leaveOpen: true);
        writer.WriteEntry(new PaxTarEntry(TarEntryType.SymbolicLink, name)
        {
            LinkName = "/etc/passwd",
        });
    }
}
