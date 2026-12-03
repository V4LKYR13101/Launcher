using Android.Content;
using Android.Graphics;
using Android.Views;
using Android.Widget;
using Launcher.Core;
using LauncherApp.Services;
using LauncherApp.UI;

namespace LauncherApp;

public partial class MainActivity
{
    private readonly SemaphoreSlim studioThumbnailWorker = new(1);

    private AppEntry[] StudioPreviewApps() =>
        QuickAccessEntries(AppOrganization.Visible(state, apps)
            .Where(app => app.ProfileSerial < 0 && app.ShortcutId.Length == 0 &&
                (!state.Apps.TryGetValue(app.Id, out var rule) || !rule.BiometricLocked)).ToArray()).Take(4).ToArray();

    private View CreateStudioPreview(Func<LauncherThemePackage> load, AppEntry[] sample, int height)
    {
        var context = ApplicationContext!;
        var preview = new StudioThumbnail(this, studioThumbnailWorker, (width, pixels) =>
            RenderStudioThumbnail(context, load(), sample, width, pixels))
        {
            Background = Background(palette.Panel, 12),
            OutlineProvider = ViewOutlineProvider.Background,
            ClipToOutline = true,
            LayoutParameters = Match(Dp(height)),
            ImportantForAccessibility = ImportantForAccessibility.No
        };
        return preview;
    }

    private sealed class StudioThumbnail(Context context, SemaphoreSlim worker, Func<int, int, Bitmap> render) : ImageView(context)
    {
        private CancellationTokenSource? request;
        private Bitmap? image;
        private bool attempted;

        protected override void OnDraw(Canvas canvas)
        {
            base.OnDraw(canvas);
            if (attempted || Width <= 0 || Height <= 0) return;
            attempted = true;
            SetScaleType(ScaleType.CenterCrop);
            int width = Math.Min(Width, 256);
            int height = Math.Max(1, (int)Math.Round(Height * width / (float)Width));
            Load(width, height);
        }

        private async void Load(int width, int height)
        {
            var pending = request = new CancellationTokenSource();
            var token = pending.Token;
            try
            {
                await worker.WaitAsync(token);
                try
                {
                    var result = await Task.Run(() => render(width, height), token);
                    if (token.IsCancellationRequested || !IsAttachedToWindow)
                        result.Dispose();
                    else
                    {
                        image = result;
                        SetImageBitmap(result);
                    }
                }
                finally { worker.Release(); }
            }
            catch (Exception ex) when (IsThemeFileError(ex) || ex is OperationCanceledException) { }
            finally
            {
                if (ReferenceEquals(request, pending)) request = null;
                pending.Dispose();
            }
        }

        protected override void OnDetachedFromWindow()
        {
            request?.Cancel();
            request = null;
            attempted = false;
            SetImageDrawable(null);
            image?.Dispose();
            image = null;
            base.OnDetachedFromWindow();
        }
    }

    private static Bitmap RenderStudioThumbnail(Context context, LauncherThemePackage setup, AppEntry[] sample, int width, int height)
    {
        var theme = setup.Theme;
        using var photo = setup.Wallpaper is { } wallpaper
            ? LauncherBackgroundPhoto.DecodeSetupThumbnail(wallpaper, (int)(Math.Max(width, height) * theme.BackgroundZoom)) : null;
        var colour = Color.ParseColor(theme.BackgroundColour);
        var artwork = theme.UseArtworkPalette ? photo is not null ? SampleArtwork(photo) :
            theme.BackgroundSource == "Colour" ? ArtworkPalette.FromSwatches(colour) : null : null;
        var shade = new Palette(new LauncherState
        {
            Theme = theme.Theme, Accent = theme.Accent, UseArtworkPalette = theme.UseArtworkPalette
        }, artwork?.Accent is { } seed ? $"#{seed.R:X2}{seed.G:X2}{seed.B:X2}" : null);
        Color backdrop = theme.BackgroundSource == "Colour" ? colour : artwork?.Dominant ?? shade.Base;
        var bitmap = Bitmap.CreateBitmap(width, height, Bitmap.Config.Argb8888!)
            ?? throw new InvalidDataException("Could not create setup preview.");
        try
        {
            using var canvas = new Canvas(bitmap);
            using var paint = new Paint(PaintFlags.AntiAlias | PaintFlags.FilterBitmap);
            canvas.DrawColor(backdrop);
            if (photo is not null)
            {
                using var area = new RectF();
                LauncherWallpaperDrawable.Crop(area, photo, width, height, zoom: theme.BackgroundZoom,
                    positionX: theme.BackgroundPositionX, positionY: theme.BackgroundPositionY);
                canvas.DrawBitmap(photo, null, area, paint);
                canvas.DrawColor(Color.Argb(shade.Light ? 30 : 66, 0, 0, 0));
            }
            else if (theme.HomeAccentGlow)
            {
                using var gradient = new RadialGradient(width * .65f, height * .25f, Math.Max(width, height),
                    [AccentGlowDrawable.Blend(backdrop, shade.Accent, .25f).ToArgb(), backdrop.ToArgb()], [0f, 1f], Shader.TileMode.Clamp!);
                paint.SetShader(gradient);
                canvas.DrawRect(0, 0, width, height, paint);
                paint.SetShader(null);
            }

            float unit = Math.Min(width / 128f, height / 154f);
            Color ink = photo is not null ? Color.White : Palette.ReadableOn(shade.Text, backdrop);
            var action = photo is not null ? Color.ParseColor(shade.SourceAccent) : Palette.ReadableOn(shade.Accent, backdrop);
            var position = theme.HomeClockPosition;
            float clockY = height * (.27f + .35f * (position?.Y ?? .5f));
            if (theme.HomeClockVisible)
            {
                paint.Color = ink;
                paint.TextSize = 29 * unit * theme.HomeClockSize / 100f;
                using var face = CreateHomeClockTypeface(theme.HomeClockFont, theme.HomeClockWeight);
                paint.SetTypeface(face);
                const string time = "09:41";
                float textWidth = paint.MeasureText(time);
                float across = position?.X ?? (theme.HomeClockAlignment == "Left" ? 0 : theme.HomeClockAlignment == "Right" ? 1 : .5f);
                float x = 8 * unit + Math.Max(0, width - textWidth - 16 * unit) * across;
                if (photo is not null) paint.SetShadowLayer(2 * unit, 0, unit, Color.Black);
                canvas.DrawText(time, x, clockY, paint);
                paint.ClearShadowLayer();
            }

            int statusSize = Math.Max(12, (int)(14 * unit));
            if (theme.ShowHomeWeather) DrawStudioGlyph(context, canvas, "cloud-sun", ink, (int)(9 * unit), (int)(8 * unit), statusSize);
            if (theme.ShowHomeBattery) DrawStudioGlyph(context, canvas, "battery-high", ink, width - statusSize - (int)(9 * unit), (int)(8 * unit), statusSize);
            DrawStudioDock(context, canvas, paint, setup.Theme, sample, shade, backdrop, action, width, height, unit);
            return bitmap;
        }
        catch { bitmap.Dispose(); throw; }
    }

    private static void DrawStudioDock(Context context, Canvas canvas, Paint paint, LauncherTheme theme, AppEntry[] sample,
        Palette shade, Color backdrop, Color action, int width, int height, float unit)
    {
        string[] glyphs = ["phone", "chat-circle", "camera"];
        int count = sample.Length > 0 ? sample.Length : glyphs.Length;
        float tile = 23 * unit, size = Math.Clamp(13 * unit * theme.TileIconScale / 100f, 7 * unit, 20 * unit);
        float step = tile + 4 * unit;
        float x = (width - (count * step - 4 * unit)) / 2, y = height - tile - 11 * unit;
        var custom = theme.GlassAppearance;
        Color glass = custom.BackgroundColour is { } hex
            ? AccentGlowDrawable.Blend(backdrop, Color.ParseColor(hex), custom.BackgroundOpacity / 100f)
            : AccentGlowDrawable.Blend(backdrop, shade.Card, .30f);
        for (int i = 0; i < count; i++, x += step)
        {
            if (theme.PinnedIconGlass)
            {
                float radius = Math.Clamp(theme.CornerRadius * unit / 2, 2 * unit, tile / 2);
                paint.Color = glass;
                canvas.DrawRoundRect(x, y, x + tile, y + tile, radius, radius, paint);
                paint.Color = Color.Argb(Math.Min(120, 18 + custom.EdgeDepth / 2), 255, 255, 255);
                paint.SetStyle(Paint.Style.Stroke);
                paint.StrokeWidth = unit;
                canvas.DrawRoundRect(x, y, x + tile, y + tile, radius, radius, paint);
                paint.SetStyle(Paint.Style.Fill);
            }
            int left = (int)(x + (tile - size) / 2), top = (int)(y + (tile - size) / 2);
            Color ink = theme.AccentAppLabelsAndIcons || sample.Length == 0 ? action : Palette.ReadableOn(shade.Text, theme.PinnedIconGlass ? glass : backdrop);
            if (sample.Length == 0 || !DrawStudioAppIcon(context, canvas, theme, sample[i], ink, left, top, (int)size))
                DrawStudioGlyph(context, canvas, glyphs[i % glyphs.Length], ink, left, top, (int)size);
        }
    }

    private static void DrawStudioGlyph(Context context, Canvas canvas, string name, Color ink, int x, int y, int size)
    {
        using var glyph = BuiltinIcons.Get(context, "builtin:phosphor-light", name);
        if (glyph is null) return;
        glyph.SetInk(ink);
        glyph.SetBounds(x, y, x + size, y + size);
        glyph.Draw(canvas);
    }

    private static bool DrawStudioAppIcon(Context context, Canvas canvas, LauncherTheme theme, AppEntry app, Color ink, int x, int y, int size)
    {
        var icon = theme.AppIcons.FirstOrDefault(icon => icon.AppId == app.Id);
        var choice = new AppIconChoice(theme.IconPack, icon?.UseOriginalIcon ?? false, icon?.IconPack ?? "", icon?.IconResource ?? "");
        try
        {
            using var component = new ComponentName(app.PackageName, app.ActivityName);
            using var drawable = IconPacks.ForApp(context, choice, app) ?? context.PackageManager?.GetActivityIcon(component);
            if (drawable is null) return false;
            if (drawable is FontIconDrawable glyph) glyph.SetInk(ink);
            else if (theme.IconStyle == "Monochrome") drawable.SetTint(ink);
            else if (theme.IconStyle == "Grayscale")
            {
                using var matrix = new ColorMatrix();
                matrix.SetSaturation(0);
                using var filter = new ColorMatrixColorFilter(matrix);
                drawable.SetColorFilter(filter);
            }
            drawable.SetBounds(x, y, x + size, y + size);
            drawable.Draw(canvas);
            return true;
        }
        catch (Exception ex) when (IsThemeFileError(ex) || ex is Android.Content.PM.PackageManager.NameNotFoundException)
        {
            return false;
        }
    }
}
