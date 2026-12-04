using Android.Content;
using Android.Graphics;
using Android.Graphics.Drawables;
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
                (!state.Apps.TryGetValue(app.Id, out var rule) || !rule.BiometricLocked)).ToArray()).Take(5).ToArray();

    private sealed record StudioHomeSample(int Width, int Height, float Density, float FontScale, string Time,
        string Date, string Temperature, string Condition, string WeatherIcon, int Battery);

    private View CreateStudioPreview(Func<LauncherThemePackage> load, AppEntry[] sample, int height, bool square = false)
    {
        var context = ApplicationContext!;
        var metrics = Resources!.DisplayMetrics!;
        var now = DateTime.Now;
        var weather = state.Weather;
        bool hasReading = weather.Temperature.HasValue;
        var home = new StudioHomeSample(Math.Max(1, root.Width > 0 ? root.Width : metrics.WidthPixels),
            Math.Max(1, root.Height > 0 ? root.Height : metrics.HeightPixels), metrics.Density, FontScale,
            now.ToString("HH:mm", UiCulture), HomeStatusDateText(now),
            hasReading ? Degrees(weather.Temperature) + (weather.Fahrenheit ? "F" : "C") : "",
            string.IsNullOrEmpty(weather.City) ? "" : hasReading ? WeatherLabel(weather.Code) : Localize(Resource.String.interface_weather_unavailable),
            WeatherCondition.Glyph(weather.Code) switch
            {
                "sun" => "sun",
                "rain" => "cloud-rain",
                "storm" => "cloud-lightning",
                _ => "cloud"
            }, BatteryPercent());
        float aspect = square ? 1f : home.Width / (float)home.Height;
        var preview = new StudioThumbnail(this, studioThumbnailWorker, aspect, (width, pixels) =>
            RenderStudioThumbnail(context, load(), sample, home, width, pixels, square))
        {
            LayoutParameters = Match(square ? -1 : Dp(height)),
            ImportantForAccessibility = ImportantForAccessibility.No
        };
        return preview;
    }

    private sealed class StudioThumbnail(Context context, SemaphoreSlim thumbnailWorker, float aspect, Func<int, int, Bitmap> render) : ImageView(context)
    {
        private CancellationTokenSource? request;
        private Bitmap? image;
        private bool attempted;
        private readonly Rect visible = new();
        private ViewTreeObserver? observer;

        protected override void OnDraw(Canvas canvas)
        {
            base.OnDraw(canvas);
            if (attempted || Width <= 0 || Height <= 0 || !GetLocalVisibleRect(visible)) return;
            attempted = true;
            SetScaleType(aspect == 1 ? ScaleType.FitXy : ScaleType.FitCenter);
            int height = Math.Min(Height, aspect == 1 ? 288 : 560);
            int width = Math.Max(1, (int)Math.Round(height * aspect));
            Load(width, height);
        }

        private async void Load(int width, int height)
        {
            var pending = request = new CancellationTokenSource();
            var token = pending.Token;
            try
            {
                await thumbnailWorker.WaitAsync(token);
                try
                {
                    var result = await Task.Run(() => render(width, height), token);
                    Show(result, token);
                }
                finally { thumbnailWorker.Release(); }
            }
            catch (Exception ex) when (IsThemeFileError(ex) || ex is OperationCanceledException) { }
            finally
            {
                if (ReferenceEquals(request, pending)) request = null;
                pending.Dispose();
            }
        }

        private void Show(Bitmap result, CancellationToken token)
        {
            if (token.IsCancellationRequested || !IsAttachedToWindow)
            {
                result.Dispose();
                return;
            }
            var previous = image;
            image = result;
            SetImageBitmap(result);
            previous?.Dispose();
        }

        protected override void OnAttachedToWindow()
        {
            base.OnAttachedToWindow();
            observer = ViewTreeObserver;
            if (observer is not null) observer.ScrollChanged += OnScrollChanged;
        }

        protected override void OnDetachedFromWindow()
        {
            if (observer?.IsAlive == true) observer.ScrollChanged -= OnScrollChanged;
            observer = null;
            ReleasePreview();
            base.OnDetachedFromWindow();
        }

        private void OnScrollChanged(object? sender, EventArgs args)
        {
            if (attempted && !GetLocalVisibleRect(visible)) ReleasePreview();
        }

        private void ReleasePreview()
        {
            request?.Cancel();
            request = null;
            attempted = false;
            SetImageDrawable(null);
            image?.Dispose();
            image = null;
        }
    }

    private static Bitmap RenderStudioThumbnail(Context context, LauncherThemePackage setup, AppEntry[] sample,
        StudioHomeSample home, int width, int height, bool square)
    {
        var theme = setup.Theme;
        if (setup.Preview is { } preview && ReadStudioCapture(preview, width, height, square, theme.HomeClockPosition?.Y ?? .5f) is { } capture)
            return capture;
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
            using var paper = photo is not null
                ? new LauncherWallpaperDrawable(photo, theme.BackgroundZoom, theme.BackgroundPositionX, theme.BackgroundPositionY) : null;
            canvas.DrawColor(backdrop);
            if (paper is not null)
            {
                paper.SetBounds(0, 0, width, height);
                paper.Draw(canvas);
            }
            if (theme.HomeAccentGlow)
            {
                using var glow = new AccentGlowDrawable(Color.ParseColor(shade.SourceAccent), (byte)(shade.Light ? 23 : 40));
                glow.SetBounds(0, 0, width, height);
                glow.Draw(canvas);
            }

            float dp = home.Density * (square ? Math.Min(width / (float)home.Width, height / (float)home.Height) : width / (float)home.Width);
            int contentHeight = square ? height - (int)Math.Round(height * .15f) : height;
            using var region = new Rect(0, contentHeight / 3, width, contentHeight * 2 / 3);
            Color clockBackdrop = paper?.SampleBehind(region, width, height) ?? backdrop;
            using var paint = new Paint(PaintFlags.AntiAlias | PaintFlags.FilterBitmap);
            DrawStudioHomeStatus(context, canvas, paint, theme, home, shade, clockBackdrop, width, contentHeight, dp);
            DrawStudioDock(context, canvas, paint, theme, sample, shade, paper, backdrop, width, contentHeight, dp);
            DrawStudioGlyph(context, canvas, "sliders-horizontal", shade.Accent, (int)(20 * dp), (int)(18 * dp), (int)(20 * dp));
            DrawStudioGlyph(context, canvas, "speaker-high", shade.Accent, width - (int)(40 * dp), (int)(18 * dp), (int)(20 * dp));
            return bitmap;
        }
        catch { bitmap.Dispose(); throw; }
    }

    private static void DrawStudioHomeStatus(Context context, Canvas canvas, Paint paint, LauncherTheme theme,
        StudioHomeSample home, Palette shade, Color backdrop, int width, int height, float dp)
    {
        using var face = CreateHomeClockTypeface(theme.HomeClockFont, theme.HomeClockWeight);
        paint.SetTypeface(face);
        paint.TextSize = HomeClockTextSize(home.FontScale, theme.HomeClockSize) * home.FontScale * dp;
        paint.TextScaleX = HomeClockTextStretch(home.FontScale);
        float ascent = paint.Ascent();
        int clockHeight = Math.Max(1, (int)MathF.Ceiling(paint.Descent() - ascent));
        int clockWidth = Math.Max(1, (int)MathF.Ceiling(paint.MeasureText(home.Time)));
        if (clockWidth > width - 2 * dp && width > 2 * dp)
        {
            paint.TextScaleX *= (width - 2 * dp) / clockWidth;
            clockWidth = (int)(width - 2 * dp);
        }
        bool showWeather = theme.ShowHomeWeather && home.Condition.Length > 0;
        int weatherHeight = showWeather ? (int)(dp * (home.Temperature.Length > 0 ? 66 : 42)) : 0;
        float left = theme.HomeClockAlignment switch
        {
            "Left" => 16 * dp,
            "Right" => width - clockWidth - 16 * dp,
            _ => (width - clockWidth) / 2f
        };
        float top = (height - clockHeight) / 2f;
        if (theme.HomeClockPosition is { } position)
        {
            var bounds = HomeClockBounds(width, height, clockWidth, clockHeight, dp, clockWidth, weatherHeight);
            left = bounds.Left + bounds.Width * position.X;
            top = bounds.Top + bounds.Height * position.Y;
        }
        left = Math.Clamp(left, 0, Math.Max(0, width - clockWidth));
        float center = left + clockWidth / 2f;
        var clockInk = AccentGlowDrawable.Blend(shade.Text, shade.Accent, shade.Light ? .17f : .3f);
        paint.Color = Palette.ReadableOn(clockInk, backdrop);
        if (theme.HomeClockVisible)
            canvas.DrawText(home.Time, left, top - ascent, paint);
        float bottom = theme.HomeClockVisible ? top + clockHeight : top + clockHeight / 2f;

        paint.SetTypeface(Typeface.Default);
        paint.TextScaleX = 1;
        paint.TextAlign = Paint.Align.Center;
        paint.Color = Palette.ReadableOn(shade.Muted, backdrop);
        paint.TextSize = 11 * home.FontScale * dp;
        if (theme.HomeClockVisible)
        {
            float dateWidth = paint.MeasureText(home.Date);
            if (dateWidth > 0) paint.TextSize *= clockWidth / dateWidth;
            canvas.DrawText(home.Date, center, bottom - paint.Ascent() - 4 * dp, paint);
        }

        if (showWeather)
        {
            int icon = Math.Max(1, (int)(27 * dp));
            int y = (int)(top - weatherHeight + 4 * dp);
            DrawStudioGlyph(context, canvas, home.WeatherIcon, shade.Accent, (int)(center - icon / 2f), y, icon);
            if (home.Temperature.Length > 0)
            {
                paint.TextSize = 21 * home.FontScale * dp;
                paint.Color = Palette.ReadableOn(shade.Text, backdrop);
                canvas.DrawText(home.Temperature, center, top - 16 * dp, paint);
            }
            paint.TextSize = 11 * home.FontScale * dp;
            paint.Color = Palette.ReadableOn(shade.Muted, backdrop);
            canvas.DrawText(home.Condition, center, top - 5 * dp, paint);
        }

        if (theme.ShowHomeBattery)
        {
            int icon = Math.Max(1, (int)(17 * dp));
            var batteryInk = Palette.ReadableOn(shade.Muted, backdrop);
            float y = (bottom + height - 48 * dp) / 2;
            DrawStudioGlyph(context, canvas, "battery-high", batteryInk, width / 2 - (int)(20 * dp), (int)(y - 9 * dp), icon);
            paint.TextSize = 10 * dp;
            paint.Color = batteryInk;
            canvas.DrawText(home.Battery + "%", width / 2f + 8 * dp, y + 4 * dp, paint);
        }
        paint.TextAlign = Paint.Align.Left;
    }

    private static Bitmap? ReadStudioCapture(byte[] capture, int width, int height, bool square, float positionY)
    {
        using var options = new BitmapFactory.Options { InJustDecodeBounds = true, InScaled = false };
        BitmapFactory.DecodeByteArray(capture, 0, capture.Length, options)?.Dispose();
        if (options.OutWidth is <= 0 or > 720 || options.OutHeight is <= 0 or > 720 ||
            options.OutMimeType != "image/jpeg") return null;

        options.InJustDecodeBounds = false;
        var screenshot = BitmapFactory.DecodeByteArray(capture, 0, capture.Length, options);
        if (screenshot is null || !square) return screenshot;
        using (screenshot)
        {
            var thumbnail = Bitmap.CreateBitmap(width, height, Bitmap.Config.Argb8888!);
            if (thumbnail is null) return null;
            using var canvas = new Canvas(thumbnail);
            using var destination = new RectF();
            using var ink = new Paint(PaintFlags.FilterBitmap);
            // Cover the square without stretching the Home screenshot.
            LauncherWallpaperDrawable.Crop(destination, screenshot, width, height, positionY: positionY);
            canvas.DrawBitmap(screenshot, null, destination, ink);
            return thumbnail;
        }
    }

    private static void DrawStudioDock(Context context, Canvas canvas, Paint paint, LauncherTheme theme, AppEntry[] sample,
        Palette shade, LauncherWallpaperDrawable? paper, Color backdrop, int width, int height, float dp)
    {
        string[] glyphs = ["phone", "chat-circle", "camera"];
        float tile = 36 * dp, size = 20 * dp;
        float step = Math.Clamp((width / dp - 32) / 5, 40, 54) * dp;
        float x = (width - ((sample.Length - 1) * step + tile)) / 2, y = height - 90 * dp;
        var custom = theme.GlassAppearance;
        for (int i = 0; i < sample.Length; i++, x += step)
        {
            using var bounds = new Rect((int)x, (int)y, (int)(x + tile), (int)(y + tile));
            Color behind = paper?.SampleBehind(bounds, width, height) ?? backdrop;
            Color surface = custom.BackgroundColour is { } hex
                ? AccentGlowDrawable.Blend(behind, Color.ParseColor(hex), custom.BackgroundOpacity / 100f)
                : AccentGlowDrawable.Blend(behind, shade.Card, .30f);
            if (theme.LiquidGlassCards && theme.PinnedIconGlass)
            {
                float radius = 12 * dp;
                paint.Color = surface;
                canvas.DrawRoundRect(x, y, x + tile, y + tile, radius, radius, paint);
                paint.Color = Color.Argb(Math.Min(176, 24 + custom.EdgeDepth / 2), 255, 255, 255);
                paint.SetStyle(Paint.Style.Stroke);
                paint.StrokeWidth = dp;
                canvas.DrawRoundRect(x, y, x + tile, y + tile, radius, radius, paint);
                paint.SetStyle(Paint.Style.Fill);
            }
            int left = (int)(x + (tile - size) / 2), top = (int)(y + (tile - size) / 2);
            Color ink = theme.AccentAppLabelsAndIcons && theme.IconStyle == "Monochrome"
                ? Palette.ReadableOn(shade.Accent, surface) : AccentGlowDrawable.Blend(shade.Muted, shade.Accent, .42f);
            if (!DrawStudioAppIcon(context, canvas, theme, sample[i], ink, left, top, (int)size))
                DrawStudioGlyph(context, canvas, glyphs[i % glyphs.Length], ink, left, top, (int)size);
        }
        DrawStudioGlyph(context, canvas, "caret-up", shade.Muted, width / 2 - (int)(8 * dp), height - (int)(34 * dp), (int)(16 * dp));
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
            Drawable iconSurface = drawable;
            if (theme.IconStyle == "Monochrome" && OperatingSystem.IsAndroidVersionAtLeast(33) &&
                drawable is AdaptiveIconDrawable adaptive && adaptive.Monochrome is { } monochrome &&
                IconQuality.UsableMonochrome(monochrome))
            {
                iconSurface = monochrome.Mutate()!;
                iconSurface.SetTint(ink);
            }
            else if (drawable is not FontIconDrawable && theme.IconStyle != "Original")
                drawable.SetColorFilter(AppIconTone(ink, theme.AccentAppLabelsAndIcons && theme.IconStyle == "Monochrome"));
            iconSurface.SetBounds(x, y, x + size, y + size);
            iconSurface.Draw(canvas);
            return true;
        }
        catch (Exception ex) when (IsThemeFileError(ex) || ex is Android.Content.PM.PackageManager.NameNotFoundException)
        {
            return false;
        }
    }
}
