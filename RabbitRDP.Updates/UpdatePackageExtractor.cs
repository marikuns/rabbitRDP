using System.Formats.Tar;
using System.IO.Compression;

namespace RabbitRDP.Updates;

/// <summary>
/// Extracts update payloads with path-traversal and archive-bomb protection.
/// </summary>
public static class UpdatePackageExtractor
{
    public static void Extract(
        string archivePath,
        string destinationDirectory,
        UpdatePlatform platform,
        long maxExtractedBytes)
    {
        Directory.CreateDirectory(destinationDirectory);
        switch (platform)
        {
            case UpdatePlatform.WindowsX64:
                ExtractZip(archivePath, destinationDirectory, maxExtractedBytes);
                break;
            case UpdatePlatform.LinuxX64TarGz:
                ExtractTarGz(archivePath, destinationDirectory, maxExtractedBytes);
                break;
            default:
                throw new InvalidOperationException($"Platform {platform} does not use an archive.");
        }
    }

    public static string FindPayloadRoot(string stagingDirectory, UpdatePlatform platform)
    {
        var executable = platform == UpdatePlatform.WindowsX64 ? "RabbitRDP.exe" : "RabbitRDP";
        if (File.Exists(Path.Combine(stagingDirectory, executable)))
            return stagingDirectory;

        var directories = Directory.GetDirectories(stagingDirectory);
        if (directories.Length == 1 && File.Exists(Path.Combine(directories[0], executable)))
            return directories[0];

        throw new InvalidDataException(
            $"The update package does not contain {executable} at its root.");
    }

    private static void ExtractZip(string archivePath, string destinationDirectory, long maxExtractedBytes)
    {
        using var archive = ZipFile.OpenRead(archivePath);
        long total = 0;
        foreach (var entry in archive.Entries)
        {
            var name = entry.FullName;
            if (string.IsNullOrWhiteSpace(name))
                continue;

            var destination = SafeDestination(destinationDirectory, name);
            if (name.EndsWith('/') || name.EndsWith('\\'))
            {
                Directory.CreateDirectory(destination);
                continue;
            }

            total += entry.Length;
            if (total > maxExtractedBytes)
                throw new InvalidDataException("The update package is too large after extraction.");

            var parent = Path.GetDirectoryName(destination);
            if (!string.IsNullOrEmpty(parent))
                Directory.CreateDirectory(parent);
            entry.ExtractToFile(destination, overwrite: true);
        }
    }

    private static void ExtractTarGz(string archivePath, string destinationDirectory, long maxExtractedBytes)
    {
        using var file = File.OpenRead(archivePath);
        using var gzip = new GZipStream(file, CompressionMode.Decompress);
        using var reader = new TarReader(gzip);
        long total = 0;

        TarEntry? entry;
        while ((entry = reader.GetNextEntry()) is not null)
        {
            if (string.IsNullOrWhiteSpace(entry.Name))
                continue;

            if (entry.EntryType is TarEntryType.SymbolicLink or TarEntryType.HardLink)
                throw new InvalidDataException($"The update package contains a link: {entry.Name}");

            var destination = SafeDestination(destinationDirectory, entry.Name);
            if (entry.EntryType == TarEntryType.Directory)
            {
                Directory.CreateDirectory(destination);
                continue;
            }

            if (entry.EntryType is not (TarEntryType.RegularFile or TarEntryType.V7RegularFile
                or TarEntryType.ContiguousFile))
            {
                continue;
            }

            total += entry.Length;
            if (total > maxExtractedBytes)
                throw new InvalidDataException("The update package is too large after extraction.");

            var parent = Path.GetDirectoryName(destination);
            if (!string.IsNullOrEmpty(parent))
                Directory.CreateDirectory(parent);

            var data = entry.DataStream ?? throw new InvalidDataException(
                $"The update package entry has no data: {entry.Name}");
            using var output = File.Create(destination);
            data.CopyTo(output);
        }
    }

    private static string SafeDestination(string root, string entryName)
    {
        var normalized = entryName.Replace('\\', '/');
        if (normalized.StartsWith('/') ||
            normalized.Contains('\0') ||
            normalized.Contains(':'))
        {
            throw new InvalidDataException($"Unsafe update path: {entryName}");
        }

        var segments = normalized.Split('/');
        if (segments.Any(segment => segment == ".."))
            throw new InvalidDataException($"Unsafe update path: {entryName}");

        var comparison = OperatingSystem.IsWindows()
            ? StringComparison.OrdinalIgnoreCase
            : StringComparison.Ordinal;
        var rootFull = Path.GetFullPath(root)
            .TrimEnd(Path.DirectorySeparatorChar, Path.AltDirectorySeparatorChar);
        var destination = Path.GetFullPath(Path.Combine(rootFull, normalized));
        if (!destination.StartsWith(rootFull + Path.DirectorySeparatorChar, comparison) &&
            !string.Equals(destination, rootFull, comparison))
        {
            throw new InvalidDataException($"Unsafe update path: {entryName}");
        }

        return destination;
    }
}
