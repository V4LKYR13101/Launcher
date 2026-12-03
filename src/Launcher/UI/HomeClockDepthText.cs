using Android.Content;
using Android.Graphics;
using Android.Views;
using Android.Widget;
using Launcher.Core;
using LauncherApp.Services;

namespace LauncherApp.UI;

internal sealed class HomeClockDepthText(Context context, View root, Action occlusionChanged) : TextView(context)
{
    private readonly WallpaperDepthGeometry geometry = new(root);
    private readonly RectF clockBounds = new();
    private readonly Paint maskInk = new(PaintFlags.FilterBitmap);
    private readonly PorterDuffXfermode eraseInk = new(PorterDuff.Mode.DstOut!);
    private WallpaperDepthMap? depth;
    private LauncherWallpaperDrawable? wallpaper;
    private Bitmap? mask;
    private MaskKey? maskKey;
    private WallpaperOcclusion.DepthCutoff? cutoff;
    internal bool? HasOcclusion { get; private set; }
    internal event Action? ForegroundChanged;

    private readonly record struct MaskKey(string Text, int Colour, WallpaperDepthProjection Projection);

    internal void SetDepth(WallpaperDepthMap? map, LauncherWallpaperDrawable? backdrop)
    {
        if (ReferenceEquals(depth, map) && ReferenceEquals(wallpaper, backdrop)) return;
        (depth, wallpaper) = (map, backdrop);
        ClearMask();
        ReportOcclusion(null);
        ForegroundChanged?.Invoke();
        Invalidate();
    }

    internal HomeClockForeground? GetForeground()
    {
        if (depth is not null && wallpaper is not null && geometry.Project(this, wallpaper) is { } projection)
        {
            var key = new MaskKey(Text ?? "", CurrentTextColor, projection);
            if (key != maskKey)
            {
                var previous = cutoff;
                ClearMask();
                maskKey = key;
                try { mask = BuildMask(depth, key); }
                catch (Exception e) when (e is Java.Lang.RuntimeException or Java.Lang.OutOfMemoryError or OutOfMemoryException)
                {
                    Android.Util.Log.Warn("WallpaperDepth", e.Message);
                }
                ReportOcclusion(mask is not null);
                if (previous != cutoff) ForegroundChanged?.Invoke();
            }
            if (cutoff is { } active) return new(depth, wallpaper, active);
        }
        else if (maskKey is not null)
        {
            ClearMask();
            ReportOcclusion(null);
            ForegroundChanged?.Invoke();
        }
        return null;
    }

    protected override void OnDraw(Canvas canvas)
    {
        GetForeground();
        if (mask is null)
        {
            base.OnDraw(canvas);
            return;
        }

        // Android draws a single-line TextView in its scrolled coordinates.
        clockBounds.Set(ScrollX, ScrollY, ScrollX + Width, ScrollY + Height);
        int layer = canvas.SaveLayer(clockBounds, null);
        base.OnDraw(canvas);
        maskInk.SetXfermode(eraseInk);
        canvas.DrawBitmap(mask, null, clockBounds, maskInk);
        canvas.RestoreToCount(layer);
    }

    private Bitmap? BuildMask(WallpaperDepthMap map, MaskKey key)
    {
        var projection = key.Projection;
        var (width, height) = projection.MaskSize;
        float stepX = projection.ViewWidth / (float)width, stepY = projection.ViewHeight / (float)height;
        using var glyphPaint = new Paint(Paint!) { Color = Color.White, TextAlign = Android.Graphics.Paint.Align.Left };
        glyphPaint.ClearShadowLayer();
        float startX = (projection.ViewWidth + CompoundPaddingLeft - CompoundPaddingRight - glyphPaint.MeasureText(key.Text)) * .5f;
        int[] digitAtColumn = new int[width];
        Array.Fill(digitAtColumn, -1);
        int digit = 0;
        for (int i = 0; i < key.Text.Length; i++)
        {
            if (!char.IsDigit(key.Text[i])) continue;
            if (digit == 4) return null;
            float left = startX + glyphPaint.MeasureText(key.Text, 0, i);
            float right = startX + glyphPaint.MeasureText(key.Text, 0, i + 1);
            for (int x = 0; x < width; x++)
            {
                float position = (x + .5f) * stepX;
                if (position >= left && position < right) digitAtColumn[x] = digit;
            }
            digit++;
        }
        if (digit != 4) return null;

        using var probe = Bitmap.CreateBitmap(width, height, Bitmap.Config.Argb8888!);
        using (var surface = new Canvas(probe))
        {
            surface.Scale(1 / stepX, 1 / stepY);
            surface.DrawText(key.Text, startX, Baseline, glyphPaint);
        }
        var ink = new int[width * height];
        probe.GetPixels(ink, 0, width, 0, 0, width, height);

        var sampled = projection.Sample(map, width, height);
        if (WallpaperOcclusion.FindCutoff(sampled, ink, digitAtColumn) is not { } active) return null;
        var foregroundMask = WallpaperDepthProjection.CreateMask(sampled, width, height, active, 255);
        cutoff = foregroundMask is null ? null : active;
        return foregroundMask;
    }

    protected override void OnDetachedFromWindow()
    {
        ClearMask();
        HasOcclusion = null;
        base.OnDetachedFromWindow();
    }

    private void ReportOcclusion(bool? value)
    {
        if (HasOcclusion == value) return;
        HasOcclusion = value;
        Post(occlusionChanged);
    }

    private void ClearMask()
    {
        maskKey = null;
        cutoff = null;
        mask?.Dispose();
        mask = null;
    }
}
