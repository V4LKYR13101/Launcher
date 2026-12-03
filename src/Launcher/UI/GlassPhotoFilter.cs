using Android.Graphics;

namespace LauncherApp.UI;

internal static class GlassPhotoFilter
{
    // Keep enough wallpaper detail for the curved rim to displace. This copy is
    // shared by all glass panels and never resampled while they move.
    private const int MaxEdge = 1024;

    // Optional worker texture. If Android cannot allocate the copy, keep the
    // original photo available to Home; the caller owns any successful result.
    internal static Bitmap? TryCreate(Bitmap source)
    {
        try { return Create(source); }
        catch (Exception e) when (e is InvalidOperationException or Java.Lang.RuntimeException or
            Java.Lang.OutOfMemoryError or OutOfMemoryException)
        {
            Android.Util.Log.Warn("LauncherGlass", "Could not prepare the optional wallpaper texture.");
            return null;
        }
    }

    private static Bitmap Create(Bitmap source)
    {
        double scale = Math.Min(1d, (double)MaxEdge / Math.Max(source.Width, source.Height));
        int width = Math.Max(1, (int)Math.Round(source.Width * scale));
        int height = Math.Max(1, (int)Math.Round(source.Height * scale));
        var result = source.Width == width && source.Height == height
            ? source.Copy(Bitmap.Config.Argb8888!, false)
            : Bitmap.CreateScaledBitmap(source, width, height, true);
        if (result is null)
            throw new InvalidOperationException("Could not prepare glass source.");
        result.Density = Bitmap.DensityNone;
        return result;
    }
}
