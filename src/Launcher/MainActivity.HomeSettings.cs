using Android.Graphics;
using Android.Graphics.Drawables;
using Android.Views;
using Android.Widget;
using Launcher.Core;
using LauncherApp.UI;

namespace LauncherApp;

public partial class MainActivity
{
    private const string HomeSettingsPage = "Home screen";
    private FrameLayout? homePreview;
    private long previewMinute;

    private void AddHomeSettingsLink(LinearLayout parent) =>
        SettingRow(parent, PageLabel(HomeSettingsPage), Localize(Resource.String.ui_home_settings_summary),
            () => Navigate(HomeSettingsPage), "clock", Localize(Resource.String.ui_home_settings_keywords));

    private void AddHomePreviewLayout()
    {
        var config = Resources!.Configuration!;
        bool landscape = config.ScreenWidthDp > config.ScreenHeightDp;
        var content = Stack(landscape);
        shell.AddView(content, new LinearLayout.LayoutParams(-1, 0, 1));
        // Home and the preview share either the selected launcher bitmap or the Android wallpaper window.
        homePreview = new FrameLayout(this);
        int height = Math.Clamp(config.ScreenHeightDp / 3, 155, 238);
        content.AddView(homePreview, landscape
            ? new LinearLayout.LayoutParams(0, -1, .85f) : Match(Dp(height)));
        content.AddView(scroll, landscape ? new LinearLayout.LayoutParams(0, -1, 1)
            : new LinearLayout.LayoutParams(-1, 0, 1));
        var preview = homePreview;
        if (OperatingSystem.IsAndroidVersionAtLeast(33))
            (liquidGlass ?? dockGlass)?.SetPreview(preview);
        byte opacity = (byte)(ShowPageBackground ? 255 * state.WallpaperDim / 100 : 255);
        var outside = new Color(palette.Base.R, palette.Base.G, palette.Base.B, opacity);
        Drawable paper = launcherWallpaperBitmap is { } photo
            ? new LauncherWallpaperDrawable(photo, state.BackgroundZoom, state.BackgroundPositionX, state.BackgroundPositionY)
            : new ColorDrawable(state.BackgroundSource == "Colour" ? Color.ParseColor(state.BackgroundColour) : Color.Transparent);
        var surround = new LayerDrawable([paper, .. Enumerable.Range(0, 4)
            .Select(_ => (Drawable)new ColorDrawable(outside))]);
        preview.LayoutChange += (_, _) =>
        {
            if (preview != homePreview || preview.Width == 0) return;
            using var bounds = new Rect(0, 0, preview.Width, preview.Height);
            root.OffsetDescendantRectToMyCoords(preview, bounds);
            int bottom = root.Height - bounds.Bottom;
            surround.SetLayerInset(1, 0, 0, 0, root.Height - bounds.Top);
            surround.SetLayerInset(2, 0, bounds.Bottom, 0, 0);
            surround.SetLayerInset(3, 0, bounds.Top, root.Width - bounds.Left, bottom);
            surround.SetLayerInset(4, bounds.Right, bounds.Top, 0, bottom);
            root.Background = surround;
            appliedBackdropColor = null;
            root.Invalidate();
        };
    }

    private void RenderHomeSettings()
    {
        RefreshHomePreview();
        var details = AddSettingsCard(Localize(Resource.String.ui_home_settings_details));
        SettingRow(details, Localize(Resource.String.ui_home_settings_clock), "", ShowHomeClockSettings, "clock");
        ToggleRow(details, Localize(Resource.String.ui_minimal_status_bar), state.MinimalStatusBar, value =>
        {
            state.MinimalStatusBar = value;
            Save();
            RenderBody();
        });
        if (OperatingSystem.IsAndroidVersionAtLeast(33))
            ToggleRow(details, Localize(Resource.String.ui_home_pinned_glass), state.ShowPinnedIconGlass, value =>
            {
                state.PinnedIconGlass = value;
                Save();
                Render();
            });
        AddGlassSetting(details);
        ToggleRow(details, Localize(Resource.String.ui_home_accent_glow), state.HomeAccentGlow, value =>
        {
            state.HomeAccentGlow = value;
            Save();
            RefreshHomePreview();
        });
        ToggleRow(details, Localize(Resource.String.ui_show_battery_on_home), state.ShowHomeBattery, value =>
        {
            state.ShowHomeBattery = value;
            Save();
            RefreshHomePreview();
        });
        ToggleRow(details, Localize(Resource.String.ui_weather_strip_on_home), state.Weather.Enabled, value =>
        {
            state.Weather.Enabled = value;
            Save();
            RefreshHomePreview();
            if (value) RefreshWeather();
        });
        SettingRow(details, Localize(Resource.String.ui_weather), string.IsNullOrEmpty(state.Weather.City)
            ? Localize(Resource.String.ui_choose_city_and_units) : state.Weather.City, () => Navigate("Weather"), "cloud");
        var navigation = AddSettingsCard(Localize(Resource.String.ui_home_settings_navigation));
        AddHomeControlShortcutSetting(navigation);
        SettingRow(navigation, Localize(Resource.String.ui_quick_access), Localize(Resource.String.ui_choose_up_to_five_apps_for_the_home_dock),
            ShowQuickAccess, "pin");
        ToggleRow(navigation, Localize(Resource.String.ui_show_page_tabs), state.ShowHomeNavigation, value =>
        {
            state.ShowHomeNavigation = value;
            Save();
            RefreshHomePreview();
        });
        SettingRow(navigation, Localize(Resource.String.ui_page_tab_buttons), state.HomeNavigationPages.Count == 0
            ? Localize(Resource.String.ui_none_shown) : string.Join(" · ", state.HomeNavigationPages.Select(PageLabel)),
            ShowPageTabChoices, "grid");
        AddHomeSwipeSetting(navigation, action => action());
    }

    private void RefreshHomePreview()
    {
        if (homePreview is not { } preview) return;
        var now = DateTime.Now;
        previewMinute = now.Ticks / TimeSpan.TicksPerMinute;
        preview.RemoveAllViews();
        preview.Background = state.HomeAccentGlow ? new AccentGlowDrawable(Color.ParseColor(palette.SourceAccent),
            (byte)(palette.Light ? 23 : 40)) : null;
        var caption = Text(Localize(Resource.String.ui_home_settings_preview), 11, true);
        caption.SetPadding(Dp(10), Dp(4), Dp(10), Dp(4));
        if (!ApplyGlassCard(caption, 12, recycled: true))
            caption.Background = Background(palette.Card, 12, palette.Divider);
        preview.AddView(caption, new FrameLayout.LayoutParams(-2, -2, GravityFlags.Top | GravityFlags.Start)
            { MarginStart = Dp(12), TopMargin = Dp(8) });

        // Scale the scene as a unit, so large system text still fits in the miniature.
        TextView MiniText(string value, float size, Color ink)
        {
            var text = Text(value, size, color: ink);
            text.SetTextSize(Android.Util.ComplexUnitType.Dip, size);
            text.SetSingleLine(true);
            text.SetIncludeFontPadding(false);
            text.Gravity = GravityFlags.Center;
            return text;
        }
        var center = Stack();
        center.SetGravity(GravityFlags.Center);
        if (state.Weather.Enabled)
        {
            var weather = Stack(true);
            weather.SetGravity(GravityFlags.Center);
            bool reading = state.Weather.Temperature.HasValue;
            weather.AddView(new GlyphView(this, reading ? WeatherCondition.Glyph(state.Weather.Code) : "cloud", palette.Accent),
                new LinearLayout.LayoutParams(Dp(15), Dp(15)) { MarginEnd = Dp(4) });
            string summary = reading ? Degrees(state.Weather.Temperature) + (state.Weather.Fahrenheit ? "F" : "C")
                : Localize(Resource.String.ui_home_settings_weather_sample);
            weather.AddView(MiniText(summary, 10, palette.Text));
            center.AddView(weather);
        }
        if (state.MinimalStatusBar || state.ShowHomeClock)
        {
            var clock = MiniText(now.ToString("HH:mm", UiCulture), 30 * (state.HomeClockSize / 100f),
                AccentGlowDrawable.Blend(palette.Text, palette.Accent, palette.Light ? .17f : .3f));
            clock.Typeface = CreateHomeClockTypeface();
            clock.TextScaleX = FontScale >= 1.4f ? 1.07f : 1.16f;
            if (state.ShowHomeClock)
                center.AddView(clock, AlignedPreviewClock());
            var date = MiniText(HomeStatusDateText(now), 9, palette.Muted);
            float dateWidth = date.Paint!.MeasureText(date.Text ?? "");
            if (dateWidth > 0)
                date.SetTextSize(Android.Util.ComplexUnitType.Px, date.TextSize * clock.Paint!.MeasureText(clock.Text ?? "") / dateWidth);
            center.AddView(date, AlignedPreviewClock());
            if (state.ShowHomeBattery)
            {
                var battery = Stack(true);
                battery.SetGravity(GravityFlags.Center);
                int percent = BatteryPercent();
                var icon = new BatteryView(this, palette.Muted, palette.Muted);
                icon.SetState(percent, false);
                battery.AddView(icon, new LinearLayout.LayoutParams(Dp(12), Dp(9)) { MarginEnd = Dp(3) });
                battery.AddView(MiniText(percent + "%", 9, palette.Muted));
                center.AddView(battery, new LinearLayout.LayoutParams(-2, -2) { TopMargin = Dp(5) });
            }
        }
        if (state.HomeClockPosition is { } position)
        {
            preview.AddView(center, new FrameLayout.LayoutParams(-2, -2, GravityFlags.Top | GravityFlags.Left));
            center.LayoutChange += (_, _) =>
            {
                var bounds = ClockDragBounds(preview.Width, preview.Height, center.Width, center.Height, .35f);
                center.TranslationX = bounds.Left + bounds.Width * position.X - center.Left;
                center.TranslationY = bounds.Top + bounds.Height * position.Y - center.Top;
            };
        }
        else
            preview.AddView(center, new FrameLayout.LayoutParams(-1, -2, GravityFlags.Center));
        LinearLayout.LayoutParams AlignedPreviewClock() => new(-2, -2)
        {
            Gravity = state.HomeClockAlignment switch { "Left" => GravityFlags.Left, "Right" => GravityFlags.Right, _ => GravityFlags.CenterHorizontal },
            LeftMargin = Dp(10), RightMargin = Dp(10)
        };
        var bottom = Stack();
        bottom.SetGravity(GravityFlags.Center);
        var dock = Stack(true);
        dock.SetGravity(GravityFlags.Center);
        var visible = AppOrganization.Visible(state, apps).Where(a => !a.PrivateProfile).ToArray();
        var dockInk = FavoriteIconInk;
        foreach (var app in QuickAccessEntries(visible))
        {
            var icon = AppIcon(app, dockInk);
            if (state.IconStyle == "Monochrome" && !state.AccentAppLabelsAndIcons && icon is ImageView image)
                image.ImageTintList = Android.Content.Res.ColorStateList.ValueOf(dockInk);
            var tile = new FrameLayout(this);
            if (OperatingSystem.IsAndroidVersionAtLeast(33))
                dockGlass?.AddRecycledPanel(tile, 6);
            tile.AddView(icon, new FrameLayout.LayoutParams(Dp(13), Dp(13), GravityFlags.Center));
            dock.AddView(tile, new LinearLayout.LayoutParams(Dp(22), Dp(22))
                { MarginStart = Dp(2), MarginEnd = Dp(2) });
        }
        bottom.AddView(dock);
        bottom.AddView(new GlyphView(this, "up", palette.Muted), new LinearLayout.LayoutParams(Dp(13), Dp(13)));
        if (state.ShowHomeNavigation && state.HomeNavigationPages.Count > 0)
        {
            var tabs = Stack(true);
            tabs.SetGravity(GravityFlags.Center);
            if (!ApplyGlassCard(tabs, 8, recycled: true))
                tabs.Background = Background(palette.Card, 8);
            foreach (var (target, icon) in new[] { ("Root", "calendar"), ("Tiles", "grid"), ("Conversations", "message") })
                if (state.HomeNavigationPages.Contains(target))
                    tabs.AddView(new GlyphView(this, icon, target == "Tiles" ? palette.Accent : palette.Muted),
                        new LinearLayout.LayoutParams(Dp(12), Dp(12)) { MarginStart = Dp(8), MarginEnd = Dp(8) });
            bottom.AddView(tabs, new LinearLayout.LayoutParams(-2, -2));
        }
        preview.AddView(bottom, new FrameLayout.LayoutParams(-1, -2, GravityFlags.Bottom) { BottomMargin = Dp(6) });
    }
}
