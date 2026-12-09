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
    private enum StudioSurface { Home, AllApps, Today }

    private AppEntry[] StudioPreviewApps() =>
        AppOrganization.QuickAccessEntries(state, AppOrganization.Visible(state, apps)
            .Where(app => app.ProfileSerial < 0 && app.ShortcutId.Length == 0 &&
                (!state.Apps.TryGetValue(app.Id, out var rule) || !rule.BiometricLocked)).ToArray());

    private sealed record StudioHomeSample(int Width, int Height, float DockWidthDp, float Density, float FontScale, DateTime Now, string Time,
        string Date, string Temperature, string Condition, string WeatherIcon, int Battery,
        string AllApps, string Today, string Weather, string Agenda, string EmptyAgenda, bool TransparentDrawer,
        bool AlphabetIndex, string? DrawerLayout);

    private void AddStudioLookPreview(LinearLayout panel, Lazy<LauncherThemePackage> look)
    {
        var dock = StudioPreviewApps();
        var drawer = AppOrganization.Visible(state, apps)
            .Where(app => app.ProfileSerial < 0 && app.ShortcutId.Length == 0 &&
                (!state.Apps.TryGetValue(app.Id, out var rule) || !rule.BiometricLocked))
            .OrderBy(app => AppOrganization.DisplayName(state, app), StringComparer.CurrentCultureIgnoreCase)
            .Take(45).Select(app => app with { Label = AppOrganization.DisplayName(state, app) }).ToArray();
        var row = Stack(true);
        row.BaselineAligned = false;
        int height = Math.Clamp((Resources!.Configuration!.ScreenWidthDp - 56) * 2 / 3, 150, 270);
        (StudioSurface Surface, int Label, AppEntry[] Apps)[] previews =
        [
            (StudioSurface.Home, Resource.String.studio_preview_home, dock),
            (StudioSurface.AllApps, Resource.String.ui_all_apps, drawer),
            (StudioSurface.Today, Resource.String.ui_today, [])
        ];
        foreach (var (surface, label, sample) in previews)
        {
            var column = Stack();
            var preview = CreateStudioPreview(() => look.Value, sample, height, surface: surface);
            preview.Background = Background(palette.Card, 9);
            preview.ClipToOutline = true;
            column.AddView(preview, Match(Dp(height)));
            var caption = Text(Localize(label), 12, true);
            caption.Gravity = GravityFlags.Center;
            caption.SetPadding(0, Dp(8), 0, Dp(4));
            column.AddView(caption, Match());
            row.AddView(column, new LinearLayout.LayoutParams(0, -2, 1)
            {
                MarginEnd = surface == StudioSurface.Today ? 0 : Dp(6)
            });
        }
        panel.AddView(row, Match());
    }

    private View CreateStudioPreview(Func<LauncherThemePackage> load, AppEntry[] sample, int height, bool square = false,
        StudioSurface surface = StudioSurface.Home)
    {
        var context = ApplicationContext!;
        var metrics = Resources!.DisplayMetrics!;
        var now = DateTime.Now;
        var weather = state.Weather;
        bool hasReading = weather.Temperature.HasValue;
        int screenWidth = Math.Max(1, root.Width > 0 ? root.Width : metrics.WidthPixels);
        var home = new StudioHomeSample(screenWidth, Math.Max(1, root.Height > 0 ? root.Height : metrics.HeightPixels),
            (screenWidth - root.PaddingLeft - root.PaddingRight) / metrics.Density, metrics.Density, FontScale,
            now, now.ToString("HH:mm", UiCulture), HomeStatusDateText(now),
            hasReading ? Degrees(weather.Temperature) + (weather.Fahrenheit ? "F" : "C") : "",
            string.IsNullOrEmpty(weather.City) ? "" : hasReading ? WeatherLabel(weather.Code) : Localize(Resource.String.interface_weather_unavailable),
            WeatherCondition.Glyph(weather.Code) switch
            {
                "sun" => "sun",
                "rain" => "cloud-rain",
                "storm" => "cloud-lightning",
                _ => "cloud"
            }, BatteryPercent(), Localize(Resource.String.ui_all_apps), Localize(Resource.String.ui_today),
            Localize(Resource.String.ui_weather), Localize(Resource.String.ui_agenda),
            Localize(Resource.String.studio_preview_agenda_empty), state.TransparentDrawerBackground,
            state.ShowDrawerAlphabetIndex, state.DrawerLayout);
        float aspect = square ? 1f : home.Width / (float)home.Height;
        var preview = new StudioThumbnail(this, studioThumbnailWorker, aspect, (width, pixels) =>
            RenderStudioThumbnail(context, load(), sample, home, width, pixels, square, surface))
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
        StudioHomeSample home, int width, int height, bool square, StudioSurface surface)
    {
        var theme = setup.Theme;
        if (surface == StudioSurface.Home && setup.Preview is { } preview &&
            ReadStudioCapture(preview, width, height, square, theme.HomeClockPosition?.Y ?? .5f) is { } capture)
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
            if (surface == StudioSurface.Home && theme.HomeAccentGlow)
            {
                using var glow = new AccentGlowDrawable(Color.ParseColor(shade.SourceAccent), (byte)(shade.Light ? 23 : 40));
                glow.SetBounds(0, 0, width, height);
                glow.Draw(canvas);
            }

            float dp = home.Density * (square ? Math.Min(width / (float)home.Width, height / (float)home.Height) : width / (float)home.Width);
            using var paint = new Paint(PaintFlags.AntiAlias | PaintFlags.FilterBitmap);
            if (surface != StudioSurface.Home)
            {
                bool transparent = theme.TransparentDrawerBackground ?? home.TransparentDrawer;
                bool showBackground = theme.UseWallpaper || theme.BackgroundSource != "System" ||
                    (surface == StudioSurface.AllApps && transparent);
                float dimming = showBackground ? theme.WallpaperDim / 100f : 1;
                canvas.DrawColor(Color.Argb((int)(255 * dimming), shade.Base.R, shade.Base.G, shade.Base.B));
                using var header = new Rect(0, 0, width, Math.Min(height, (int)(72 * dp)));
                var headerSurface = AccentGlowDrawable.Blend(paper?.SampleBehind(header, width, height) ?? backdrop, shade.Base, dimming);
                var title = surface == StudioSurface.Today ? home.Today : home.AllApps;
                StudioText(canvas, paint, title, 20 * dp, 52 * dp, 24 * dp, width - 100 * dp,
                    Palette.ReadableOn(shade.Text, headerSurface), strong: true);
                DrawStudioGlyph(context, canvas, surface == StudioSurface.Today ? "pencil" : "magnifying-glass",
                    Palette.ReadableOn(shade.Muted, headerSurface), width - (int)(43 * dp), (int)(32 * dp), (int)(20 * dp));
                if (surface == StudioSurface.Today)
                    DrawStudioToday(canvas, paint, theme, home, shade, paper, backdrop, dimming, width, height, dp);
                else
                    DrawStudioDrawer(context, canvas, paint, theme, home, shade, paper, backdrop, dimming,
                        transparent, sample, width, height, dp);
                return bitmap;
            }
            int contentHeight = square ? height - (int)Math.Round(height * .15f) : height;
            using var region = new Rect(0, contentHeight / 3, width, contentHeight * 2 / 3);
            Color clockBackdrop = paper?.SampleBehind(region, width, height) ?? backdrop;
            DrawStudioHomeStatus(context, canvas, paint, theme, home, shade, clockBackdrop, width, contentHeight, dp);
            DrawStudioDock(context, canvas, paint, theme, sample, shade, paper, backdrop, width, contentHeight, dp, home.DockWidthDp);
            DrawStudioGlyph(context, canvas, "sliders-horizontal", shade.Accent, (int)(20 * dp), (int)(18 * dp), (int)(20 * dp));
            DrawStudioGlyph(context, canvas, "speaker-high", shade.Accent, width - (int)(40 * dp), (int)(18 * dp), (int)(20 * dp));
            return bitmap;
        }
        catch { bitmap.Dispose(); throw; }
    }

    private static void DrawStudioDrawer(Context context, Canvas canvas, Paint paint, LauncherTheme theme,
        StudioHomeSample home, Palette shade, LauncherWallpaperDrawable? paper, Color backdrop, float dimming,
        bool transparent, AppEntry[] apps, int width, int height, float dp)
    {
        int columns = Math.Min(theme.Columns, home.FontScale >= 1.8f ? 2 : home.FontScale >= 1.3f ? 3 : theme.Columns);
        bool list = columns == 1;
        bool showIndex = (theme.ShowDrawerAlphabetIndex ?? home.AlphabetIndex) &&
            (theme.DrawerLayout ?? home.DrawerLayout) != "Category";
        float cellWidth = (width - (showIndex ? 48 : 32) * dp) / columns;
        float cellHeight = (list ? Math.Max(48, theme.TileHeight / 2f) : theme.TileHeight) * dp;
        float icon = Math.Min(cellWidth - 14 * dp, (list ? 29 : 46) * theme.TileIconScale / 100f * dp);
        for (int i = 0; i < apps.Length; i++)
        {
            float x = 16 * dp + i % columns * cellWidth, y = 74 * dp + i / columns * (cellHeight + 8 * dp);
            if (y + cellHeight > height - 21 * dp) break;
            Color surface = StudioCard(canvas, paint, theme, shade, paper, backdrop, dimming, width, height,
                x + 3 * dp, y, cellWidth - 6 * dp, cellHeight, theme.CornerRadius * dp,
                draw: !transparent, glass: theme.LiquidGlassCards && theme.DrawerIconGlass);
            Color ink = Palette.ReadableOn(theme.AccentAppLabelsAndIcons ? shade.Accent : shade.Text, surface);
            float iconX = x + (list ? 15 * dp : (cellWidth - icon) / 2);
            float iconY = y + (cellHeight - icon - (!list && theme.ShowLabels ? 17 * dp : 0)) / 2;
            if (!DrawStudioAppIcon(context, canvas, theme, apps[i], ink, (int)iconX, (int)iconY, Math.Max(1, (int)icon)))
                DrawStudioGlyph(context, canvas, "grid-four", ink, (int)iconX, (int)iconY, Math.Max(1, (int)icon));
            if (theme.ShowLabels)
                StudioText(canvas, paint, apps[i].Label, x + (list ? 28 * dp + icon : cellWidth / 2),
                    y + (list ? cellHeight / 2 + 4 * dp : cellHeight - 10 * dp), 13 * dp,
                    cellWidth - (list ? 42 * dp + icon : 12 * dp), ink, centered: !list);
        }
        if (showIndex)
        {
            var letters = apps.Where(app => app.Label.Length > 0)
                .Select(app => char.ToUpper(app.Label[0], UiCulture)).Distinct().Take(16).ToArray();
            for (int i = 0; i < letters.Length; i++)
                StudioText(canvas, paint, letters[i].ToString(), width - 16 * dp, (91 + 16 * i) * dp, 10 * dp, 16 * dp,
                    Palette.ReadableOn(shade.Muted, shade.Base), centered: true);
        }
    }

    private static void DrawStudioToday(Canvas canvas, Paint paint, LauncherTheme theme, StudioHomeSample home, Palette shade,
        LauncherWallpaperDrawable? paper, Color backdrop, float dimming, int width, int height, float dp)
    {
        (string Title, string Detail, float Height)[] cards =
        [
            (home.Weather, home.Temperature.Length > 0 ? home.Temperature + "  " + home.Condition : "", 132 * dp),
            (home.Agenda, home.EmptyAgenda, 72 * dp)
        ];
        float y = 75 * dp;
        foreach (var (title, detail, cardHeight) in cards)
        {
            Color surface = StudioCard(canvas, paint, theme, shade, paper, backdrop, dimming, width, height,
                16 * dp, y, width - 32 * dp, cardHeight, 16 * dp, glass: theme.LiquidGlassCards);
            var ink = Palette.ReadableOn(shade.Text, surface);
            StudioText(canvas, paint, title, 32 * dp, y + 28 * dp, 16 * dp, width - 64 * dp, ink, strong: true);
            StudioText(canvas, paint, detail, 32 * dp, y + (cardHeight > 100 * dp ? 71 : 50) * dp,
                (cardHeight > 100 * dp ? 23 : 13) * dp, width - 64 * dp, Palette.ReadableOn(shade.Muted, surface));
            y += cardHeight + 12 * dp;
        }
    }

    private static Color StudioCard(Canvas canvas, Paint paint, LauncherTheme theme, Palette shade,
        LauncherWallpaperDrawable? paper, Color backdrop, float dimming, int width, int height,
        float x, float y, float w, float h, float radius, bool draw = true, bool glass = false)
    {
        using var bounds = new Rect((int)x, (int)y, (int)(x + w), (int)(y + h));
        var behind = AccentGlowDrawable.Blend(paper?.SampleBehind(bounds, width, height) ?? backdrop, shade.Base, dimming);
        if (!draw) return behind;

        var custom = theme.GlassAppearance;
        var surface = glass ? custom.BackgroundColour is { } hex
            ? AccentGlowDrawable.Blend(behind, Color.ParseColor(hex), custom.BackgroundOpacity / 100f)
            : AccentGlowDrawable.Blend(behind, shade.Card, .30f) : shade.Card;
        paint.Color = surface;
        canvas.DrawRoundRect(x, y, x + w, y + h, radius, radius, paint);
        if (glass)
        {
            paint.Color = shade.Divider;
            paint.SetStyle(Paint.Style.Stroke);
            paint.StrokeWidth = .6f;
            canvas.DrawRoundRect(x, y, x + w, y + h, radius, radius, paint);
            paint.SetStyle(Paint.Style.Fill);
        }
        return surface;
    }

    private static void StudioText(Canvas canvas, Paint paint, string text, float x, float baseline,
        float size, float width, Color color, bool strong = false, bool centered = false)
    {
        if (text.Length == 0 || width <= 0) return;
        paint.Color = color;
        paint.TextSize = size;
        paint.SetTypeface(strong ? Typeface.DefaultBold : Typeface.Default);
        paint.TextAlign = centered ? Paint.Align.Center : Paint.Align.Left;
        if (paint.MeasureText(text) > width)
        {
            int length = paint.BreakText(text, true, Math.Max(0, width - paint.MeasureText("…")), null);
            text = text[..length] + "…";
        }
        canvas.DrawText(text, x, baseline, paint);
    }

    private static void DrawStudioHomeStatus(Context context, Canvas canvas, Paint paint, LauncherTheme theme,
        StudioHomeSample home, Palette shade, Color backdrop, int width, int height, float dp)
    {
        using var face = CreateHomeClockTypeface(theme.HomeClockFont, theme.HomeClockWeight);
        paint.SetTypeface(face);
        paint.TextSize = HomeClockTextSize(home.FontScale, theme.HomeClockSize) * home.FontScale * dp;
        paint.TextScaleX = HomeClockTextStretch(home.FontScale);
        float ascent = paint.Ascent();
        var styled = HomeClockFace.Create(theme.HomeClockStyle, home.Now, UiCulture, HomeClockGreeting(home.Now),
            temperature: string.IsNullOrEmpty(home.Temperature) ? "—" : home.Temperature)?
            .Measure(paint, Math.Max(1, width - 32 * dp), height);
        int clockHeight = Math.Max(1, (int)MathF.Ceiling(paint.Descent() - ascent));
        int clockWidth = Math.Max(1, (int)MathF.Ceiling(paint.MeasureText(home.Time)));
        if (styled is not null)
        {
            clockWidth = (int)MathF.Ceiling(styled.Width);
            clockHeight = (int)MathF.Ceiling(styled.Height);
        }
        else if (clockWidth > width - 2 * dp && width > 2 * dp)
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
        paint.Alpha = theme.HomeClockOpacity * 255 / 100;
        if (theme.HomeClockVisible)
        {
            if (styled is null) canvas.DrawText(home.Time, left, top - ascent, paint);
            else HomeClockFace.Draw(canvas, paint, styled, left, top);
        }
        float bottom = theme.HomeClockVisible ? top + clockHeight : top + clockHeight / 2f;

        paint.SetTypeface(Typeface.Default);
        paint.TextScaleX = 1;
        paint.TextAlign = Paint.Align.Center;
        paint.Color = Palette.ReadableOn(shade.Muted, backdrop);
        paint.TextSize = 11 * home.FontScale * dp;
        if (theme.HomeClockVisible && styled is null)
        {
            float dateWidth = paint.MeasureText(home.Date);
            if (dateWidth > 0) paint.TextSize *= clockWidth / dateWidth;
            paint.Alpha = theme.HomeClockOpacity * 255 / 100;
            canvas.DrawText(home.Date, center, bottom - paint.Ascent() - 4 * dp, paint);
            paint.Alpha = 255;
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
        Palette shade, LauncherWallpaperDrawable? paper, Color backdrop, int width, int height, float dp, float dockWidthDp)
    {
        string[] glyphs = ["phone", "chat-circle", "camera"];
        var layout = HomeDockLayout.ForIconScale(theme.FavoritesIconScale ?? theme.TileIconScale);
        float tile = layout.PlateSize * dp, size = layout.IconSize * dp, step = layout.CellWidth * dp;
        float viewport = Math.Clamp(dockWidthDp * dp, 0, width);
        int count = Math.Min(sample.Length, (int)Math.Ceiling(viewport / step));
        float x = (width - Math.Min(viewport, sample.Length * step) + step - tile) / 2;
        float y = height - (72 + layout.PlateSize / 2f) * dp;
        var custom = theme.GlassAppearance;
        canvas.Save();
        canvas.ClipRect((width - viewport) / 2, 0, (width + viewport) / 2, height);
        for (int i = 0; i < count; i++, x += step)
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
            if (!DrawStudioAppIcon(context, canvas, theme, sample[i], ink, left, top, (int)size, tintMonochromeFallback: true))
                DrawStudioGlyph(context, canvas, glyphs[i % glyphs.Length], ink, left, top, (int)size);
        }
        canvas.Restore();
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

    private static bool DrawStudioAppIcon(Context context, Canvas canvas, LauncherTheme theme, AppEntry app, Color ink, int x, int y, int size,
        bool tintMonochromeFallback = false)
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
                drawable.SetColorFilter(AppIconTone(ink, theme.IconStyle == "Monochrome" &&
                    (theme.AccentAppLabelsAndIcons || tintMonochromeFallback)));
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
