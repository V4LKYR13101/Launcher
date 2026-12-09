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
    private static readonly (string Style, int Label)[] homeClockStyles =
    [
        ("Classic", Resource.String.home_clock_classic), ("Stacked", Resource.String.home_clock_stacked),
        ("Greeting", Resource.String.home_clock_greeting), ("Weekday", Resource.String.home_clock_weekday),
        ("Calendar", Resource.String.home_clock_calendar), ("Flip", Resource.String.home_clock_flip),
        ("SplitWeekday", Resource.String.home_clock_split_weekday), ("Words", Resource.String.home_clock_words)
    ];

    private static string ClockStyleLabel(string style) =>
        Localize(homeClockStyles.FirstOrDefault(entry => entry.Style == style, homeClockStyles[0]).Label);

    private void AddHomeSettingsLink(LinearLayout parent) =>
        SettingRow(parent, PageLabel(HomeSettingsPage), Localize(Resource.String.ui_home_settings_summary),
            () => Navigate(HomeSettingsPage), "clock", Localize(Resource.String.ui_home_settings_keywords));

    private void ShowHomeClockStylePicker(string selected, Action<string> choose) =>
        Sheet(Localize(Resource.String.home_clock_style), (panel, dialog) =>
        {
            var now = DateTime.Now;
            var background = WallpaperColours()?.Dominant ?? palette.Base;
            for (int first = 0; first < homeClockStyles.Length; first += 2)
            {
                var row = Stack(true);
                panel.AddView(row, Match());
                for (int i = first; i < Math.Min(first + 2, homeClockStyles.Length); i++)
                {
                    var (style, labelId) = homeClockStyles[i];
                    string label = Localize(labelId);
                    bool active = style == selected;
                    var card = Stack();
                    card.SetPadding(Dp(5), Dp(5), Dp(5), Dp(5));
                    card.Background = Background(palette.Card, 14, active ? palette.Accent : palette.Divider);
                    card.ContentDescription = label + (active ? Localize(Resource.String.ui_selected) : "");
                    card.Selected = active;
                    card.Focusable = true;
                    card.ClipToOutline = true;
                    card.AddView(CreateClockSwatch(style, now, 26, background), Match(Dp(99)));
                    var caption = Text(label, 13, active, active ? palette.Accent : palette.Text);
                    caption.Gravity = GravityFlags.Center;
                    caption.SetPadding(Dp(2), Dp(6), Dp(2), Dp(2));
                    caption.ImportantForAccessibility = ImportantForAccessibility.No;
                    card.AddView(caption, Match());
                    TouchFeedback(card, 14);
                    card.Click += (_, _) => { dialog.Dismiss(); choose(style); };
                    row.AddView(card, new LinearLayout.LayoutParams(0, -2, 1)
                        { LeftMargin = Dp(4), RightMargin = Dp(4), BottomMargin = Dp(8) });
                }
            }
        }, floating: true);

    private FrameLayout CreateClockSwatch(string style, DateTime now, float size, Color background)
    {
        var preview = new FrameLayout(this)
        {
            Background = Background(background, 10),
            ImportantForAccessibility = ImportantForAccessibility.NoHideDescendants
        };
        var ink = Palette.ReadableOn(AccentGlowDrawable.Blend(palette.Text, palette.Accent, palette.Light ? .17f : .3f), background);
        var clock = new HomeClockDepthText(this, preview, static () => { });
        Text("", size, color: ink, view: clock);
        clock.Typeface = CreateHomeClockTypeface();
        clock.TextScaleX = 1.12f;
        clock.ShowFace(HomeClockFace.Create(style, now, UiCulture, HomeClockGreeting(now),
            previewClassic: true, temperature: ClockTemperature(-4))!);
        preview.AddView(clock, new FrameLayout.LayoutParams(-2, -2, GravityFlags.Center)
            { LeftMargin = Dp(8), RightMargin = Dp(8), TopMargin = Dp(6), BottomMargin = Dp(6) });
        return preview;
    }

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
        AddHomeDetailsSettings(AddSettingsCard(Localize(Resource.String.ui_home_settings_details)));
        AddHomeNavigationSettings(AddSettingsCard(Localize(Resource.String.ui_home_settings_navigation)));
    }

    private void AddHomeDetailsSettings(LinearLayout details)
    {
        SettingRow(details, Localize(Resource.String.ui_home_settings_clock), ClockStyleLabel(state.HomeClockStyle), ShowHomeClockEditor, "clock");
        SettingRow(details, Localize(Resource.String.home_clock_options), Localize(Resource.String.home_clock_options_summary), ShowHomeClockOptions, "settings");
        ToggleRow(details, Localize(Resource.String.ui_minimal_status_bar), state.MinimalStatusBar, value =>
        {
            state.MinimalStatusBar = value;
            Save();
            ApplySystemBars();
            root.RequestApplyInsets();
            RenderBody();
        });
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
    }

    private void AddHomeNavigationSettings(LinearLayout navigation)
    {
        AddEditLayoutSetting(navigation);
        AddStatusRowSetting(navigation, action => action());
        AddHomeControlShortcutSetting(navigation);
        SettingRow(navigation, Localize(Resource.String.ui_quick_access), Localize(Resource.String.ui_choose_apps_for_the_home_dock),
            ShowQuickAccess, "pin", Localize(Resource.String.ui_favorites_favourites_pinned_apps));
        SettingRow(navigation, Localize(Resource.String.ui_favorites_icon_size), FavoritesIconSizeLabel(state.FavoritesIconScale),
            ShowFavoritesIconSize, "photo");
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
            var background = WallpaperColours()?.Dominant ?? palette.Base;
            var clockInk = AccentGlowDrawable.Blend(palette.Text, palette.Accent, palette.Light ? .17f : .3f);
            var clock = CreateHomeClock(preview, Palette.ReadableOn(clockInk, background), static () => { });
            clock.SetTextSize(Android.Util.ComplexUnitType.Dip, 30 * (state.HomeClockSize / 100f));
            clock.SetIncludeFontPadding(false);
            if (state.ShowHomeClock)
                center.AddView(clock, AlignedPreviewClock());
            if (!state.ShowHomeClock || state.HomeClockStyle == "Classic")
            {
                var date = MiniText(HomeStatusDateText(now), 9, Palette.ReadableOn(palette.Muted, background));
                date.Alpha = state.HomeClockOpacity / 100f;
                MatchDateToClock(clock, date);
                center.AddView(date, AlignedPreviewClock());
            }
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
        var favorites = AppOrganization.QuickAccessEntries(state, visible);
        var dockInk = FavoriteIconInk;
        var layout = HomeDockLayout.ForIconScale(state.EffectiveFavoritesIconScale);
        int cellWidth = Dp(layout.CellWidth * .5f);
        dock.LayoutChange += (_, _) => dock.Post(PopulateDockPreview);
        if (favorites.Length > 0)
            bottom.AddView(dock, Match(Dp(30)));

        void PopulateDockPreview()
        {
            if (!dock.IsAttachedToWindow)
                return;
            int homeWidth = root.Width - root.PaddingLeft - root.PaddingRight;
            int count = Math.Min(favorites.Length, Math.Min(HomeDockLayout.Capacity(homeWidth, Dp(layout.CellWidth)),
                HomeDockLayout.Capacity(dock.Width, cellWidth)));
            if (dock.ChildCount > count)
                dock.RemoveViews(count, dock.ChildCount - count);
            for (int i = dock.ChildCount; i < count; i++)
            {
                var icon = FavoriteAppIcon(favorites[i], dockInk);
                var tile = new FrameLayout(this);
                if (OperatingSystem.IsAndroidVersionAtLeast(33))
                    dockGlass?.AddRecycledPanel(tile, 6);
                int iconSize = Dp(layout.IconSize * .65f);
                tile.AddView(icon, new FrameLayout.LayoutParams(iconSize, iconSize, GravityFlags.Center));
                dock.AddView(tile, new LinearLayout.LayoutParams(cellWidth, Dp(30)));
            }
        }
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
