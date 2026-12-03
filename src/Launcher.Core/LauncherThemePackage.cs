using System.Buffers.Binary;
using System.IO.Compression;
using System.Text.Json;
using System.Text.Json.Serialization;

namespace Launcher.Core;

public sealed record LauncherThemePackage(LauncherTheme Theme, byte[]? Wallpaper)
{
    public const string FileName = "Launcher setup.launcher";
    public const string MimeType = "application/vnd.kevlog.launcher.setup";
    public const int MaxWallpaperBytes = 16 * 1024 * 1024;
    private const int MaxManifestBytes = 512 * 1024;
    private const int MaxArchiveBytes = MaxWallpaperBytes + MaxManifestBytes + 4096;
    private const string ManifestName = "setup.json";
    private const string WallpaperName = "wallpaper.image";
    internal sealed record Manifest(int Version, LauncherTheme? Theme);

    public void Write(Stream output)
    {
        var normalized = Theme.Normalized();
        CheckWallpaper(normalized, Wallpaper);
        byte[] manifest = JsonSerializer.SerializeToUtf8Bytes(new Manifest(1, normalized), ThemePackageJsonContext.Default.Manifest);
        if (manifest.Length > MaxManifestBytes) throw new InvalidDataException("The setup contains too many settings.");

        using var zip = new ZipArchive(output, ZipArchiveMode.Create, leaveOpen: true);
        WriteEntry(ManifestName, manifest, CompressionLevel.Fastest);
        if (Wallpaper is not null)
            WriteEntry(WallpaperName, Wallpaper, CompressionLevel.NoCompression);

        void WriteEntry(string name, byte[] data, CompressionLevel compression)
        {
            using var entry = zip.CreateEntry(name, compression).Open();
            entry.Write(data);
        }
    }

    public static LauncherThemePackage Read(Stream input)
    {
        using var archive = new MemoryStream();
        CopyBounded(input, archive, MaxArchiveBytes);
        CheckDirectory(archive);
        using var zip = new ZipArchive(archive, ZipArchiveMode.Read);
        ZipArchiveEntry? manifestEntry = null, wallpaperEntry = null;
        foreach (var entry in zip.Entries)
        {
            switch (entry.FullName)
            {
                case ManifestName when manifestEntry is null: manifestEntry = entry; break;
                case WallpaperName when wallpaperEntry is null: wallpaperEntry = entry; break;
                default: throw new InvalidDataException("Unexpected entry in Launcher setup.");
            }
        }

        if (manifestEntry is null) throw new InvalidDataException("The setup manifest is missing.");
        var manifest = JsonSerializer.Deserialize(ReadEntry(manifestEntry, MaxManifestBytes), ThemePackageJsonContext.Default.Manifest);
        if (manifest is not { Version: 1, Theme: { } settings })
            throw new InvalidDataException("Unsupported Launcher setup.");
        var theme = settings.Normalized();
        byte[]? wallpaper = wallpaperEntry is null ? null : ReadEntry(wallpaperEntry, MaxWallpaperBytes);
        CheckWallpaper(theme, wallpaper);
        return new(theme, wallpaper);
    }

    private static void CheckWallpaper(LauncherTheme theme, byte[]? wallpaper)
    {
        if (wallpaper is { Length: 0 or > MaxWallpaperBytes } ||
            (theme.BackgroundSource == "Photo") != (wallpaper is not null))
            throw new InvalidDataException("Invalid or missing setup wallpaper.");
    }

    private static void CheckDirectory(MemoryStream archive)
    {
        // Bound the actual central directory before ZipArchive allocates entry objects.
        // Launcher writes a single-disk ZIP with no comment or ZIP64 directory.
        Span<byte> end = stackalloc byte[22];
        if (archive.Length < end.Length) throw new InvalidDataException("Not a Launcher setup.");
        archive.Position = archive.Length - end.Length;
        archive.ReadExactly(end);
        uint directoryLength = BinaryPrimitives.ReadUInt32LittleEndian(end[12..]);
        uint directoryStart = BinaryPrimitives.ReadUInt32LittleEndian(end[16..]);
        ushort entries = BinaryPrimitives.ReadUInt16LittleEndian(end[10..]);
        if (BinaryPrimitives.ReadUInt32LittleEndian(end) != 0x06054b50 ||
            BinaryPrimitives.ReadUInt32LittleEndian(end[4..]) != 0 ||
            BinaryPrimitives.ReadUInt16LittleEndian(end[8..]) != entries ||
            BinaryPrimitives.ReadUInt16LittleEndian(end[20..]) != 0 ||
            entries is < 1 or > 2 || directoryLength is < 46 or > 4096 ||
            (long)directoryStart + directoryLength != archive.Length - end.Length)
            throw new InvalidDataException("Invalid Launcher setup archive.");
        archive.Position = 0;
    }

    private static byte[] ReadEntry(ZipArchiveEntry entry, int limit)
    {
        if (entry.Length > limit) throw new InvalidDataException("The setup entry is too large.");
        using var input = entry.Open();
        using var data = new MemoryStream();
        CopyBounded(input, data, limit);
        if (data.Length != entry.Length) throw new InvalidDataException("The setup entry is incomplete.");
        return data.ToArray();
    }

    private static void CopyBounded(Stream input, Stream output, int limit)
    {
        Span<byte> buffer = stackalloc byte[8192];
        int count;
        while ((count = input.Read(buffer)) != 0)
        {
            if (output.Length + count > limit) throw new InvalidDataException("The Launcher setup is too large.");
            output.Write(buffer[..count]);
        }
    }
}

[JsonSerializable(typeof(LauncherThemePackage.Manifest))]
internal partial class ThemePackageJsonContext : JsonSerializerContext;
