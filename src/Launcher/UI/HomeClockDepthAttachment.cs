using Android.Content;
using Android.Graphics;
using Android.Views;
using Android.Widget;
using Launcher.Core;
using LauncherApp.Services;

namespace LauncherApp.UI;

internal readonly record struct HomeClockForeground(WallpaperDepthMap Map,
    LauncherWallpaperDrawable Wallpaper, WallpaperOcclusion.DepthCutoff Cutoff);

internal sealed class WallpaperDepthGeometry(View root)
{
    private readonly int[] viewLocation = new int[2], rootLocation = new int[2];
    private readonly RectF image = new();

    internal Color? SampleBehind(View view, LauncherWallpaperDrawable wallpaper, Rect area)
    {
        view.GetLocationInWindow(viewLocation);
        root.GetLocationInWindow(rootLocation);
        area.Offset(viewLocation[0] - rootLocation[0], viewLocation[1] - rootLocation[1]);
        return wallpaper.SampleBehind(area, root.Width, root.Height);
    }

    internal WallpaperDepthProjection? Project(View view, LauncherWallpaperDrawable wallpaper)
    {
        if (view.Width <= 0 || view.Height <= 0 || wallpaper.Bounds.IsEmpty) return null;
        wallpaper.GetImageBounds(image);
        view.GetLocationInWindow(viewLocation);
        root.GetLocationInWindow(rootLocation);
        return new(image.Left + (rootLocation[0] - viewLocation[0]), image.Top + (rootLocation[1] - viewLocation[1]),
            image.Width(), image.Height(), view.Width, view.Height);
    }
}

internal readonly record struct WallpaperDepthProjection(float ImageLeft, float ImageTop, float ImageWidth,
    float ImageHeight, int ViewWidth, int ViewHeight)
{
    internal (int Width, int Height) MaskSize
    {
        get
        {
            int width = Math.Min(256, ViewWidth);
            return (width, Math.Max(1, (int)Math.Round(ViewHeight * width / (double)ViewWidth)));
        }
    }

    internal ushort[] Sample(WallpaperDepthMap map, int width, int height)
    {
        var sampled = new ushort[width * height];
        float stepX = ViewWidth / (float)width, stepY = ViewHeight / (float)height;
        for (int y = 0; y < height; y++)
        {
            float v = ((y + .5f) * stepY - ImageTop) / ImageHeight;
            for (int x = 0; x < width; x++)
            {
                float u = ((x + .5f) * stepX - ImageLeft) / ImageWidth;
                sampled[y * width + x] = map.Sample(u, v);
            }
        }
        return sampled;
    }

    internal static Bitmap? CreateMask(ushort[] sampled, int width, int height,
        WallpaperOcclusion.DepthCutoff cutoff, int maxOpacity)
    {
        var colors = new int[sampled.Length];
        bool any = false;
        for (int i = 0; i < colors.Length; i++)
        {
            int opacity = cutoff.Opacity(sampled[i]) * maxOpacity / 255;
            colors[i] = opacity << 24;
            any |= opacity > 0;
        }
        return any ? Bitmap.CreateBitmap(colors, width, height, Bitmap.Config.Argb8888!) : null;
    }
}

internal sealed class HomeClockDepthAttachment(Context context, View root, HomeClockDepthText clock) : FrameLayout(context)
{
    private readonly WallpaperDepthGeometry geometry = new(root);
    private readonly RectF area = new();
    private readonly Paint erase = new(PaintFlags.FilterBitmap);
    private readonly PorterDuffXfermode eraseMode = new(PorterDuff.Mode.DstOut!);
    private (HomeClockForeground Foreground, WallpaperDepthProjection Projection)? maskKey;
    private Bitmap? mask;

    protected override void OnAttachedToWindow()
    {
        base.OnAttachedToWindow();
        clock.ForegroundChanged += Invalidate;
    }

    protected override void OnDetachedFromWindow()
    {
        clock.ForegroundChanged -= Invalidate;
        ClearMask();
        base.OnDetachedFromWindow();
    }

    protected override void DispatchDraw(Canvas canvas)
    {
        if (ChildCount > 0 && clock.IsShown && clock.GetForeground() is { } foreground &&
            geometry.Project(this, foreground.Wallpaper) is { } projection)
        {
            var key = (foreground, projection);
            if (maskKey != key)
            {
                ClearMask();
                maskKey = key;
                var (width, height) = projection.MaskSize;
                try
                {
                    // Keep smaller labels and icons readable even when a foreground object covers them entirely.
                    mask = WallpaperDepthProjection.CreateMask(projection.Sample(foreground.Map, width, height),
                        width, height, foreground.Cutoff, 48);
                }
                catch (Exception error) when (error is Java.Lang.RuntimeException or Java.Lang.OutOfMemoryError or OutOfMemoryException)
                {
                    Android.Util.Log.Warn("WallpaperDepth", error.Message);
                }
            }
        }
        else if (maskKey is not null)
            ClearMask();

        if (mask is null)
        {
            base.DispatchDraw(canvas);
            return;
        }

        area.Set(ScrollX, ScrollY, ScrollX + Width, ScrollY + Height);
        int layer = canvas.SaveLayer(area, null);
        base.DispatchDraw(canvas);
        erase.SetXfermode(eraseMode);
        canvas.DrawBitmap(mask, null, area, erase);
        canvas.RestoreToCount(layer);
    }

    private void ClearMask()
    {
        maskKey = null;
        mask?.Dispose();
        mask = null;
    }
}
