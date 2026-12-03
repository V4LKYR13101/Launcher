using Android.Content;
using Android.Graphics;
using Android.Media;
using System.Runtime.Versioning;
using Path = System.IO.Path;
using Stream = System.IO.Stream;
using Uri = Android.Net.Uri;

namespace LauncherApp.Services;

internal static class LauncherBackgroundPhoto
{
    private const int MaxEdge = 4096;
    private const long MaxPixels = 4_000_000;

    // Call these methods on a worker. The caller owns every bitmap returned.
    internal static (string Key, Bitmap Bitmap) Import(Context context, Uri uri, string? persistedPhotoKey)
    {
        if (uri.Scheme != ContentResolver.SchemeContent)
            throw new InvalidDataException("The picker did not return a content URI.");
        var resolver = context.ContentResolver!;
        Bitmap bitmap;
        try
        {
            bitmap = Decode(resolver, uri);
        }
        catch (Exception e) when (e is Java.IO.IOException or Java.Lang.RuntimeException)
        {
            throw new IOException("The selected photo could not be opened.", e);
        }

        try
        {
            if (!Fits(bitmap.Width, bitmap.Height)) throw new InvalidDataException("Unexpected decoded size.");
            bitmap.Density = Bitmap.DensityNone;
            if (OperatingSystem.IsAndroidVersionAtLeast(34)) bitmap.Gainmap = null;
            var format = bitmap.HasAlpha ? Bitmap.CompressFormat.Png : Bitmap.CompressFormat.Jpeg;
            string key = PersistFile(context, persistedPhotoKey, output =>
            {
                if (!bitmap.Compress(format!, 95, output)) throw new IOException("The photo could not be encoded.");
            });
            return (key, bitmap);
        }
        catch { bitmap.Dispose(); throw; }
    }

    private static string PersistFile(Context context, string? persistedPhotoKey, Action<Stream> write)
    {
        string key = Guid.NewGuid().ToString("N");
        string path = PhotoPath(context, key)!;
        string temporary = path + ".tmp";
        bool created = false;
        try
        {
            var directory = Directory.CreateDirectory(Path.GetDirectoryName(path)!);
            PruneAbandonedImports(directory, persistedPhotoKey);
            using (var output = new FileStream(temporary, FileMode.CreateNew, FileAccess.Write, FileShare.None))
            {
                created = true;
                write(output);
                output.Flush(flushToDisk: true);
            }
            File.Move(temporary, path);
            return key;
        }
        finally { if (created && File.Exists(temporary)) File.Delete(temporary); }
    }

    internal static byte[] ReadSetupPhoto(Context context, string key)
    {
        string path = PhotoPath(context, key) ?? throw new InvalidDataException("Missing Launcher wallpaper.");
        using var input = File.OpenRead(path);
        if (input.Length is <= 0 or > Launcher.Core.LauncherThemePackage.MaxWallpaperBytes)
            throw new InvalidDataException("Invalid Launcher wallpaper size.");
        byte[] bytes = new byte[input.Length];
        input.ReadExactly(bytes);
        return bytes;
    }

    internal static (int Width, int Height) ValidateSetupPhoto(byte[] wallpaper)
    {
        using var options = new BitmapFactory.Options { InJustDecodeBounds = true };
        BitmapFactory.DecodeByteArray(wallpaper, 0, wallpaper.Length, options)?.Dispose();
        if (!Fits(options.OutWidth, options.OutHeight) || options.OutMimeType is not ("image/png" or "image/jpeg"))
            throw new InvalidDataException("Invalid Launcher wallpaper image.");
        return (options.OutWidth, options.OutHeight);
    }

    internal static Bitmap? DecodeSetupThumbnail(byte[] wallpaper, int edge)
    {
        var (width, height) = ValidateSetupPhoto(wallpaper);
        int sample = 1;
        while (Math.Max(width, height) / sample >= 2 * edge) sample *= 2;
        using var options = new BitmapFactory.Options { InScaled = false, InSampleSize = sample };
        return BitmapFactory.DecodeByteArray(wallpaper, 0, wallpaper.Length, options);
    }

    internal static (string Key, Bitmap Bitmap) ImportSetupPhoto(Context context, byte[] wallpaper, string? savedPhotoKey)
    {
        ValidateSetupPhoto(wallpaper);
        using var options = new BitmapFactory.Options { InScaled = false };
        var bitmap = BitmapFactory.DecodeByteArray(wallpaper, 0, wallpaper.Length, options)
            ?? throw new InvalidDataException("Could not decode the wallpaper.");
        try
        {
            bitmap.Density = Bitmap.DensityNone;
            if (OperatingSystem.IsAndroidVersionAtLeast(34)) bitmap.Gainmap = null;
            return (PersistFile(context, savedPhotoKey, output => output.Write(wallpaper)), bitmap);
        }
        catch { bitmap.Dispose(); throw; }
    }

    internal static Bitmap? Read(Context context, string? key, int sampleToEdge = MaxEdge)
    {
        string? path = PhotoPath(context, key);
        if (path is null || !File.Exists(path)) return null;
        using var bounds = new BitmapFactory.Options { InJustDecodeBounds = true };
        BitmapFactory.DecodeFile(path, bounds)?.Dispose();
        if (!Fits(bounds.OutWidth, bounds.OutHeight)) return null;
        int sample = 1;
        while (Math.Max(bounds.OutWidth, bounds.OutHeight) / sample >= 2 * sampleToEdge)
            sample *= 2;
        using var options = new BitmapFactory.Options { InScaled = false, InPreferredConfig = Bitmap.Config.Argb8888, InSampleSize = sample };
        var bitmap = BitmapFactory.DecodeFile(path, options);
        if (bitmap is not null) bitmap.Density = Bitmap.DensityNone;
        return bitmap;
    }

    // Publish the new key to LauncherState before removing the previous key.
    // Concurrent imports never write to another import's file or enumerate unrelated photos.
    internal static void Remove(Context context, string? key)
    {
        if (PhotoPath(context, key) is { } path && File.Exists(path)) File.Delete(path);
    }

    private static void PruneAbandonedImports(DirectoryInfo directory, string? persistedPhotoKey)
    {
        // A killed process can leave a pending preview or incomplete write. Give
        // simultaneous imports and previews a full day of grace; preserve the saved choice.
        var before = DateTime.UtcNow.AddDays(-1);
        try
        {
            foreach (var file in directory.EnumerateFiles("*.image*"))
            {
                string name = file.Name;
                int dot = name.IndexOf('.');
                if (dot != 32 || name[dot..] is not (".image" or ".image.tmp")) continue;
                string key = name[..dot];
                if (Guid.TryParseExact(key, "N", out var id) && key == id.ToString("N") &&
                    !string.Equals(key, persistedPhotoKey, StringComparison.OrdinalIgnoreCase) &&
                    file.LastWriteTimeUtc < before)
                    file.Delete();
            }
        }
        catch (IOException) { /* A simultaneous import may already have cleaned the file. */ }
        catch (UnauthorizedAccessException) { /* Obsolete files need not block the user's new selection. */ }
    }

    private static string? PhotoPath(Context context, string? key) =>
        Guid.TryParseExact(key, "N", out var guid)
            ? Path.Combine(context.NoBackupFilesDir!.AbsolutePath, "gallery-backgrounds", guid.ToString("N") + ".image")
            : null;

    private static bool Fits(int width, int height) =>
        width > 0 && height > 0 && Math.Max(width, height) <= MaxEdge && (long)width * height <= MaxPixels;

    internal static Bitmap Decode(ContentResolver resolver, Uri uri) =>
        OperatingSystem.IsAndroidVersionAtLeast(28) ? DecodeModern(resolver, uri) : DecodeLegacy(resolver, uri);

    private static double ScaleFor(int width, int height) => Math.Min(1d,
        Math.Min((double)MaxEdge / Math.Max(width, height), Math.Sqrt((double)MaxPixels / ((long)width * height))));

    [SupportedOSPlatform("android28.0")]
    private static Bitmap DecodeModern(ContentResolver resolver, Uri uri)
    {
        using var source = ImageDecoder.CreateSource(resolver, uri);
        using var header = new PhotoHeader();
        return ImageDecoder.DecodeBitmap(source!, header)!;
    }

    [SupportedOSPlatform("android28.0")]
    private sealed class PhotoHeader : Java.Lang.Object, ImageDecoder.IOnHeaderDecodedListener
    {
        public void OnHeaderDecoded(ImageDecoder decoder, ImageDecoder.ImageInfo info, ImageDecoder.Source source)
        {
            // ImageDecoder applies EXIF rotations and mirroring. Use CPU pixels for the backdrop shader.
            using var size = info.Size!;
            double scale = ScaleFor(size.Width, size.Height);
            decoder.SetTargetSize(Math.Max(1, (int)(size.Width * scale)),
                Math.Max(1, (int)(size.Height * scale)));
            decoder.Allocator = ImageDecoderAllocator.Software;
            decoder.SetTargetColorSpace(ColorSpace.Get(ColorSpace.Named.Srgb!)!);
        }
    }

    private static Bitmap DecodeLegacy(ContentResolver resolver, Uri uri)
    {
        Stream Open() => resolver.OpenInputStream(uri) ?? throw new IOException("Missing image stream.");
        using var bounds = new BitmapFactory.Options { InJustDecodeBounds = true };
        using (var probe = Open()) BitmapFactory.DecodeStream(probe, null, bounds)?.Dispose();
        int width = bounds.OutWidth, height = bounds.OutHeight;
        if (width <= 0 || height <= 0) throw new InvalidDataException("Unsupported photo.");
        int sample = 1;
        while ((long)width * height / sample / sample > MaxPixels ||
            (long)Math.Max(width, height) / sample > MaxEdge)
            sample *= 2;
        using var options = new BitmapFactory.Options { InSampleSize = sample, InPreferredConfig = Bitmap.Config.Argb8888 };
        using var input = Open();
        var decoded = BitmapFactory.DecodeStream(input, null, options) ?? throw new InvalidDataException("Unsupported photo.");
        try
        {
            int orientation = 1;
            try
            {
                using var metadata = Open();
                using var exif = new ExifInterface(metadata);
                orientation = exif.GetAttributeInt(ExifInterface.TagOrientation, 1);
            }
            catch (Java.IO.IOException) { /* Some image formats have no EXIF. */ }

            float ratio = (float)ScaleFor(decoded.Width, decoded.Height);
            if (ratio == 1f && orientation is not (>= 2 and <= 8)) return decoded;
            using var transform = new Matrix();
            transform.SetScale(orientation is 2 or 4 or 5 or 7 ? -ratio : ratio, ratio);
            transform.PostRotate(orientation switch { 3 or 4 => 180, 5 or 8 => 270, 6 or 7 => 90, _ => 0 });
            var photo = Bitmap.CreateBitmap(decoded, 0, 0, decoded.Width, decoded.Height, transform, true)!;
            if (!ReferenceEquals(photo, decoded)) decoded.Dispose();
            return photo;
        }
        catch { decoded.Dispose(); throw; }
    }
}
