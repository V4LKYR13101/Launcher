using Android.Graphics;

namespace LauncherApp.UI;

internal static class GlassPhotoFilter
{
    // Only the glass samples this texture. Filtering at this resolution spreads
    // fine wallpaper detail into a soft colour field when drawn at phone size.
    private const int MaxEdge = 180;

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
        var result = ScaleToMutableArgb(source, width, height);
        try
        {
            result.Density = Bitmap.DensityNone;
            Blur(result);
            return result;
        }
        catch
        {
            result.Dispose();
            throw;
        }
    }

    private static Bitmap ScaleToMutableArgb(Bitmap source, int width, int height)
    {
        var format = Bitmap.Config.Argb8888!;
        if (source.Width == width && source.Height == height)
            return source.Copy(format, true) ?? throw new InvalidOperationException("Could not copy glass source.");

        var scaled = Bitmap.CreateScaledBitmap(source, width, height, true)
            ?? throw new InvalidOperationException("Could not scale glass source.");
        if (scaled.IsMutable && format.Equals(scaled.GetConfig()))
            return scaled;
        using (scaled)
            return scaled.Copy(format, true) ?? throw new InvalidOperationException("Could not convert glass source.");
    }

    private static void Blur(Bitmap image)
    {
        int width = image.Width, height = image.Height;
        // Read ahead by two rows so the output can overwrite the same bitmap. Transfer
        // scanlines in small batches instead of allocating a second full-size image.
        int batch = Math.Min(16, height);
        var input = new int[width * batch];
        var output = new int[width * batch];
        var padded = new Pixel[width + 4];
        var rows = new Pixel[5][];
        for (int i = 0; i < rows.Length; i++)
            rows[i] = new Pixel[width];

        int next = 0;
        for (int y = 0; y < height; y++)
        {
            while (next < height && next <= y + 2)
            {
                int offset = next % batch * width;
                if (offset == 0)
                    image.GetPixels(input, 0, width, 0, next, width, Math.Min(batch, height - next));
                for (int x = 0; x < width; x++)
                    padded[x + 2] = Pixel.FromArgb(input[offset + x]);
                padded[0] = padded[1] = padded[2];
                padded[width + 2] = padded[width + 3] = padded[width + 1];
                var row = rows[next % rows.Length];
                for (int x = 0; x < width; x++)
                    row[x] = Pixel.Filter(padded[x], padded[x + 1], padded[x + 2], padded[x + 3], padded[x + 4]);
                next++;
            }

            var a = rows[Math.Max(0, y - 2) % 5];
            var b = rows[Math.Max(0, y - 1) % 5];
            var c = rows[y % 5];
            var d = rows[Math.Min(height - 1, y + 1) % 5];
            var e = rows[Math.Min(height - 1, y + 2) % 5];
            int outputRow = y % batch;
            for (int x = 0; x < width; x++)
                output[outputRow * width + x] = Pixel.Filter(a[x], b[x], c[x], d[x], e[x]).ToArgb();
            if (outputRow == batch - 1 || y == height - 1)
                image.SetPixels(output, 0, width, 0, y - outputRow, width, outputRow + 1);
        }
    }

    // Android GetPixels/SetPixels expose straight ARGB. Accumulate alpha-weighted RGB
    // until both passes finish so transparent samples contribute no hidden colour.
    private readonly record struct Pixel(int A, int R, int G, int B)
    {
        internal static Pixel FromArgb(int argb)
        {
            int a = argb >>> 24;
            return new Pixel(a, a * ((argb >>> 16) & 255), a * ((argb >>> 8) & 255), a * (argb & 255));
        }

        private static int Binomial(int a, int b, int c, int d, int e) => a + 4 * (b + d) + 6 * c + e;

        internal static Pixel Filter(in Pixel a, in Pixel b, in Pixel c, in Pixel d, in Pixel e) =>
            new(Binomial(a.A, b.A, c.A, d.A, e.A), Binomial(a.R, b.R, c.R, d.R, e.R),
                Binomial(a.G, b.G, c.G, d.G, e.G), Binomial(a.B, b.B, c.B, d.B, e.B));

        internal int ToArgb()
        {
            int alpha = (A + 128) >> 8; // Two 16-weight passes.
            if (alpha == 0) return 0;
            int half = A / 2;
            return alpha << 24 | ((R + half) / A) << 16 | ((G + half) / A) << 8 | ((B + half) / A);
        }
    }
}
