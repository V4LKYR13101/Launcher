using Android.Graphics;
using Android.Graphics.Drawables;

namespace LauncherApp.UI;

// The window backdrop and the glass sampler use the same centre crop, including
// the space behind system bars. The bitmap belongs to the activity.
internal sealed class LauncherWallpaperDrawable(Bitmap bitmap, float zoom = 1, float positionX = .5f, float positionY = .5f) : Drawable
{
    private readonly Paint ink = new(PaintFlags.FilterBitmap | PaintFlags.Dither);
    private readonly RectF destination = new();
    private Color shade;
    private const int SampleSize = 48;
    private int[]? samples;
    private bool sampled;

    internal Color? SampleBehind(Rect area, int width, int height)
    {
        if (width <= 0 || height <= 0) return null;
        if (!sampled)
        {
            sampled = true;
            Bitmap? scaled = null;
            try
            {
                scaled = Bitmap.CreateScaledBitmap(bitmap, SampleSize, SampleSize, true);
                using var readable = scaled?.Copy(Bitmap.Config.Argb8888!, false);
                if (readable is not null)
                {
                    var pixels = new int[SampleSize * SampleSize];
                    readable.GetPixels(pixels, 0, SampleSize, 0, 0, SampleSize, SampleSize);
                    samples = pixels;
                }
            }
            catch (Exception e) when (e is Java.Lang.RuntimeException or Java.Lang.OutOfMemoryError or OutOfMemoryException) { }
            finally { if (scaled is not null && !ReferenceEquals(scaled, bitmap)) scaled.Dispose(); }
        }
        if (samples is null) return null;
        Crop(destination, bitmap, width, height, zoom: zoom, positionX: positionX, positionY: positionY);
        int red = 0, green = 0, blue = 0, count = 0;
        for (int row = 0; row < 3; row++)
        for (int column = 0; column < 7; column++)
        {
            float x = area.Left + area.Width() * (column + .5f) / 7;
            float y = area.Top + area.Height() * (row + .5f) / 3;
            int sx = Math.Clamp((int)((x - destination.Left) * SampleSize / destination.Width()), 0, SampleSize - 1);
            int sy = Math.Clamp((int)((y - destination.Top) * SampleSize / destination.Height()), 0, SampleSize - 1);
            var pixel = new Color(samples[sy * SampleSize + sx]);
            if (pixel.A < 128) continue;
            red += pixel.R; green += pixel.G; blue += pixel.B;
            count++;
        }
        return count == 0 ? null : AccentGlowDrawable.Blend(Color.Rgb(red / count, green / count, blue / count), shade, shade.A / 255f);
    }

    internal static void Crop(RectF rect, Bitmap image, int width, int height, int x = 0, int y = 0,
        float zoom = 1, float positionX = .5f, float positionY = .5f)
    {
        float scale = Math.Max(width / (float)image.Width, height / (float)image.Height) * Math.Clamp(zoom, 1, 5);
        float w = scale * image.Width, h = scale * image.Height;
        float left = (width - w) * Math.Clamp(positionX, 0, 1) + x;
        float top = (height - h) * Math.Clamp(positionY, 0, 1) + y;
        rect.Set(left, top, left + w, top + h);
    }

    internal void SetShade(Color value)
    {
        if (shade == value) return;
        shade = value;
        InvalidateSelf();
    }

    internal void GetImageBounds(RectF area) =>
        Crop(area, bitmap, Bounds.Width(), Bounds.Height(), Bounds.Left, Bounds.Top, zoom, positionX, positionY);

    public override void Draw(Canvas canvas)
    {
        if (Bounds.IsEmpty) return;
        GetImageBounds(destination);
        int save = canvas.Save();
        canvas.ClipRect(Bounds);
        canvas.DrawBitmap(bitmap, null, destination, ink);
        if (shade.A != 0) canvas.DrawColor(shade);
        canvas.RestoreToCount(save);
    }

    public override void SetAlpha(int alpha) => ink.Alpha = alpha;
    public override void SetColorFilter(ColorFilter? filter) => ink.SetColorFilter(filter);
    public override int Opacity => (int)Format.Translucent;
}
