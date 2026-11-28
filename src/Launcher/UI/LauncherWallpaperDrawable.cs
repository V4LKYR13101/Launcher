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

    public override void Draw(Canvas canvas)
    {
        if (Bounds.IsEmpty) return;
        Crop(destination, bitmap, Bounds.Width(), Bounds.Height(), Bounds.Left, Bounds.Top, zoom, positionX, positionY);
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
