using Android.Graphics;

namespace LauncherApp.UI;

// Dominant describes the backdrop for contrast. Accent is the shared foreground swatch.
internal readonly record struct ArtworkPalette(Color Dominant, Color Accent)
{
    public static ArtworkPalette? FromBitmap(Bitmap artwork)
    {
        Bitmap? scaled = null;
        try
        {
            scaled = Bitmap.CreateScaledBitmap(artwork, 32, 32, true);
            using var readable = scaled?.Copy(Bitmap.Config.Argb8888!, false);
            if (readable is null) return null;
            int[] pixels = new int[32 * 32];
            readable.GetPixels(pixels, 0, 32, 0, 0, 32, 32);
            var bins = new (int Count, int R, int G, int B)[512];
            foreach (int pixel in pixels)
            {
                if ((pixel >>> 24) < 128) continue;
                int r = (pixel >> 16) & 255, g = (pixel >> 8) & 255, b = pixel & 255;
                ref var bin = ref bins[((r >> 5) << 6) | ((g >> 5) << 3) | (b >> 5)];
                bin.Count++;
                bin.R += r;
                bin.G += g;
                bin.B += b;
            }
            var best = bins.MaxBy(bin => bin.Count);
            if (best.Count == 0) return null;
            return Select(Mean(best), bins.Where(bin => bin.Count >= 2).Select(bin => (Mean(bin), bin.Count)));
        }
        finally
        {
            if (scaled is not null && !ReferenceEquals(scaled, artwork)) scaled.Dispose();
        }
    }

    private static Color Mean((int Count, int R, int G, int B) bin) =>
        Color.Rgb(bin.R / bin.Count, bin.G / bin.Count, bin.B / bin.Count);

    public static ArtworkPalette FromSwatches(Color primary, Color? secondary = null, Color? tertiary = null)
    {
        if (secondary is null && tertiary is null) return new(primary, AccentTone(primary));
        // Android exposes system-wallpaper swatches in prominence order, without pixel counts.
        var samples = new List<(Color, int)> { (primary, 100) };
        if (secondary is { } second) samples.Add((second, 65));
        if (tertiary is { } third) samples.Add((third, 40));
        return Select(primary, samples);
    }

    private static ArtworkPalette Select(Color dominant, IEnumerable<(Color Colour, int Count)> samples)
    {
        var hues = new (double Weight, double R, double G, double B)[24];
        var hsv = new float[3];
        foreach (var (colour, count) in samples)
        {
            Color.ColorToHSV(colour, hsv);
            if (hsv[1] < .18f || hsv[2] < .16f) continue;
            double score = count * hsv[1] * hsv[2];
            ref var hue = ref hues[(int)((hsv[0] + 7.5f) / 15) % hues.Length];
            hue.Weight += score;
            hue.R += colour.R * score;
            hue.G += colour.G * score;
            hue.B += colour.B * score;
        }
        var best = hues.MaxBy(hue => hue.Weight);
        var seed = best.Weight >= 4
            ? Color.Rgb((int)(best.R / best.Weight), (int)(best.G / best.Weight), (int)(best.B / best.Weight)) : dominant;
        return new(dominant, AccentTone(seed));
    }

    private static Color AccentTone(Color seed)
    {
        var hsv = new float[3];
        Color.ColorToHSV(seed, hsv);
        if (Math.Min(seed.R, Math.Min(seed.G, seed.B)) >= 202)
            return Color.HSVToColor([hsv[1] < .05f ? 214 : (hsv[0] + 180) % 360, .54f, .51f]);
        float saturation = hsv[1] < .10f ? 0 : Math.Min(1f, hsv[1] * 1.16f);
        float hue = hsv[0] - 6 * Math.Max(0, 1 - Math.Abs(hsv[0] - 45) / 45);
        return Color.HSVToColor([(hue + 360) % 360, saturation, saturation == 0 ? Math.Clamp(hsv[2], .55f, .92f) : .90f]);
    }
}
