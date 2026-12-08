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
    private HomeClockFace? face;
    private HomeClockFace.Layout? faceLayout;
    internal bool? HasOcclusion { get; private set; }
    internal LauncherWallpaperDrawable? DetailWallpaper { get; set; }
    internal Func<Color?>? DetailSurface { get; set; }
    internal event Action? ForegroundChanged;

    private readonly record struct MaskKey(string Text, HomeClockFace.Layout? Layout, int Baseline,
        WallpaperDepthProjection Projection);

    internal void ShowFace(HomeClockFace face)
    {
        if (this.face is null) SetSingleLine(false);
        this.face = face;
        Text = face.AccessibleText;
        InvalidateFace();
    }

    internal void ShowClassic(string time)
    {
        face = null;
        SetSingleLine(true);
        Text = time;
        InvalidateFace();
    }

    private void InvalidateFace()
    {
        faceLayout = null;
        ClearMask();
        ReportOcclusion(null);
        ForegroundChanged?.Invoke();
        RequestLayout();
        Invalidate();
    }

    protected override void OnMeasure(int widthMeasureSpec, int heightMeasureSpec)
    {
        base.OnMeasure(widthMeasureSpec, heightMeasureSpec);
        if (face is null) return;
        faceLayout = face.Measure(Paint!, Limit(widthMeasureSpec), Limit(heightMeasureSpec));
        SetMeasuredDimension(ResolveSize((int)MathF.Ceiling(faceLayout.Width), widthMeasureSpec),
            ResolveSize((int)MathF.Ceiling(faceLayout.Height), heightMeasureSpec));

        static float Limit(int spec) => MeasureSpec.GetMode(spec) == MeasureSpecMode.Unspecified
            ? float.PositiveInfinity : MeasureSpec.GetSize(spec);
    }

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
            if (face is not null && faceLayout is null) return null;
            var key = new MaskKey(Text ?? "", faceLayout, faceLayout is null ? Baseline : 0, projection);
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
            DrawClock(canvas);
            return;
        }

        clockBounds.Set(ScrollX, ScrollY, ScrollX + Width, ScrollY + Height);
        int layer = canvas.SaveLayer(clockBounds, null);
        DrawClock(canvas, drawDetails: false);
        maskInk.SetXfermode(eraseInk);
        canvas.DrawBitmap(mask, null, clockBounds, maskInk);
        canvas.RestoreToCount(layer);
        if (faceLayout is not null) DrawClock(canvas, drawMain: false);
    }

    private void DrawClock(Canvas canvas, bool drawMain = true, bool drawDetails = true)
    {
        if (faceLayout is { } layout)
            HomeClockFace.Draw(canvas, Paint!, layout, (Width - layout.Width) / 2, (Height - layout.Height) / 2,
                new Color(CurrentTextColor), drawMain, drawDetails, SampleDetail);
        else
            base.OnDraw(canvas);
    }

    private Color? SampleDetail(float top, float height)
    {
        if ((DetailWallpaper ?? wallpaper ?? root.Background as LauncherWallpaperDrawable) is not { } photo)
            return DetailSurface?.Invoke();
        using var area = new Rect(0, (int)MathF.Floor(top), Width, (int)MathF.Ceiling(top + height));
        return geometry.SampleBehind(this, photo, area) ?? DetailSurface?.Invoke();
    }

    private Bitmap? BuildMask(WallpaperDepthMap map, MaskKey key)
    {
        var projection = key.Projection;
        var (width, height) = projection.MaskSize;
        float stepX = projection.ViewWidth / (float)width, stepY = projection.ViewHeight / (float)height;
        using var glyphPaint = new Paint(Paint!) { Color = Color.White, TextAlign = Android.Graphics.Paint.Align.Left };
        glyphPaint.ClearShadowLayer();
        if (key.Layout is { } layout)
        {
            var rows = new int[height];
            float left = (projection.ViewWidth - layout.Width) / 2;
            float top = (projection.ViewHeight - layout.Height) / 2;
            float end = top;
            int pixel = 0, groups = 0;
            Array.Fill(rows, -1);
            foreach (var row in layout.Rows)
            {
                if (row.Split is { } split)
                {
                    Fill(end + (row.Height - split.BandHeight) * layout.Scale / 2, true);
                    Fill(end + (row.Height + split.BandHeight) * layout.Scale / 2, false);
                }
                end += row.Height * layout.Scale;
                Fill(end, !row.Line.IsDetail);
            }
            return CreateMask(rows, groups, true, surface =>
                HomeClockFace.Draw(surface, glyphPaint, layout, left, top, drawDetails: false));

            void Fill(float boundary, bool main)
            {
                int group = main ? groups++ : -1;
                while (pixel < rows.Length && (pixel + .5f) * stepY < boundary)
                    rows[pixel++] = group;
            }
        }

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

        return CreateMask(digitAtColumn, 4, false, surface => surface.DrawText(key.Text, startX, key.Baseline, glyphPaint));

        Bitmap? CreateMask(int[] groups, int count, bool byRow, Action<Canvas> draw)
        {
            using var probe = Bitmap.CreateBitmap(width, height, Bitmap.Config.Argb8888!);
            using (var surface = new Canvas(probe))
            {
                surface.Scale(1 / stepX, 1 / stepY);
                draw(surface);
            }
            var ink = new int[width * height];
            probe.GetPixels(ink, 0, width, 0, 0, width, height);
            var sampled = projection.Sample(map, width, height);
            if (WallpaperOcclusion.FindCutoff(sampled, ink, groups, count, byRow) is not { } active) return null;
            var foregroundMask = WallpaperDepthProjection.CreateMask(sampled, width, height, active, 255);
            cutoff = foregroundMask is null ? null : active;
            return foregroundMask;
        }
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
