using System.Buffers.Binary;
using System.IO.Compression;
using System.Text.Json;
using System.Text.Json.Serialization;

namespace Launcher.Core;

public sealed record LauncherThemePackage(LauncherTheme Theme, byte[]? Wallpaper, byte[]? Preview = null)
{
    public const string FileName = "Launcher setup.launcher";
    public const string MimeType = "application/vnd.kevlog.launcher.setup";
    public const int MaxWallpaperBytes = 16 * 1024 * 1024;
    public const int MaxPreviewBytes = 512 * 1024;
    private const int MaxManifestBytes = 512 * 1024;
    private const int MaxArchiveBytes = MaxWallpaperBytes + MaxManifestBytes + MaxPreviewBytes + 4096;
    private const string ManifestName = "setup.json";
    private const string WallpaperName = "wallpaper.image";
    private const string PreviewName = "preview.jpg";
    internal sealed record Manifest(int Version, LauncherTheme? Theme);

    public void Write(Stream output)
    {
        var normalized = Theme.Normalized();
        CheckWallpaper(normalized, Wallpaper);
        if (Preview is { Length: 0 or > MaxPreviewBytes }) throw new InvalidDataException("Invalid setup preview.");
        byte[] manifest = JsonSerializer.SerializeToUtf8Bytes(new Manifest(1, normalized), ThemePackageJsonContext.Default.Manifest);
        if (manifest.Length > MaxManifestBytes) throw new InvalidDataException("The setup contains too many settings.");

        using var zip = new ZipArchive(output, ZipArchiveMode.Create, leaveOpen: true);
        WriteEntry(ManifestName, manifest, CompressionLevel.Fastest);
        if (Wallpaper is not null)
            WriteEntry(WallpaperName, Wallpaper, CompressionLevel.NoCompression);
        if (Preview is not null)
            WriteEntry(PreviewName, Preview, CompressionLevel.NoCompression);

        void WriteEntry(string name, byte[] data, CompressionLevel compression)
        {
            using var entry = zip.CreateEntry(name, compression).Open();
            entry.Write(data);
        }
    }

    public static LauncherThemePackage Read(Stream input)
    {
        if (input.CanSeek && input.Position == 0)
            return ReadArchive(input);

        using var archive = new MemoryStream();
        CopyBounded(input, archive, MaxArchiveBytes);
        return ReadArchive(archive);
    }

    private static LauncherThemePackage ReadArchive(Stream archive)
    {
        if (archive.Length > MaxArchiveBytes) throw new InvalidDataException("The Launcher setup is too large.");
        CheckDirectory(archive);
        using var zip = new ZipArchive(archive, ZipArchiveMode.Read, leaveOpen: true);
        ZipArchiveEntry? manifestEntry = null, wallpaperEntry = null, previewEntry = null;
        foreach (var entry in zip.Entries)
        {
            switch (entry.FullName)
            {
                case ManifestName when manifestEntry is null: manifestEntry = entry; break;
                case WallpaperName when wallpaperEntry is null: wallpaperEntry = entry; break;
                case PreviewName when previewEntry is null: previewEntry = entry; break;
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
        byte[]? preview = previewEntry is { Length: > 0 } ? ReadEntry(previewEntry, MaxPreviewBytes) : null;
        return new(theme, wallpaper, preview);
    }

    private static void CheckWallpaper(LauncherTheme theme, byte[]? wallpaper)
    {
        if (wallpaper is { Length: 0 or > MaxWallpaperBytes } ||
            (theme.BackgroundSource == "Photo") != (wallpaper is not null))
            throw new InvalidDataException("Invalid or missing setup wallpaper.");
    }

    private static void CheckDirectory(Stream archive)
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
            entries is < 1 or > 3 || directoryLength is < 46 or > 4096 ||
            (long)directoryStart + directoryLength != archive.Length - end.Length)
            throw new InvalidDataException("Invalid Launcher setup archive.");
        archive.Position = 0;
    }

    private static byte[] ReadEntry(ZipArchiveEntry entry, int limit)
    {
        if (entry.Length is < 0 || entry.Length > limit) throw new InvalidDataException("The setup entry is too large.");
        using var input = entry.Open();
        var data = new byte[(int)entry.Length];
        try { input.ReadExactly(data); }
        catch (EndOfStreamException ex) { throw new InvalidDataException("The setup entry is incomplete.", ex); }
        if (input.ReadByte() != -1) throw new InvalidDataException("The setup entry exceeds its stated size.");
        return data;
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
