using Android.App;
using Android;
using Android.Content;
using Android.Content.PM;
using Android.Graphics;
using Android.Media;
using Android.OS;
using Android.Views;
using Android.Widget;
using LauncherApp.Services;
using LauncherApp.UI;

namespace LauncherApp;

public partial class MainActivity
{
    private View? homeBattery, homeDrawerMarker;
    private event Action? HomeBackdropChanged;
    private LauncherWallpaperDrawable? systemStatusWallpaper;

    private void TrackHomeText(TextView label, Color original)
    {
        void Update()
        {
            if (!IsWallpaperHome || !label.IsAttachedToWindow || label.Width <= 0 || label.Height <= 0) return;
            var image = HasMediaWallpaper ? homeArtworkWallpaper : HasLocalBackground ? launcherWallpaper : systemStatusWallpaper;
            Color? surface = null;
            if (image is not null)
            {
                using var area = new Rect(0, 0, label.Width, label.Height);
                root.OffsetDescendantRectToMyCoords(label, area);
                surface = image.SampleBehind(area, root.Width, root.Height);
            }
            surface ??= HasMediaWallpaper ? GlassAppSurface() : WallpaperColours()?.Dominant;
            var ink = surface is { } background ? Palette.ReadableOn(original, background) : original;
            if (label.CurrentTextColor != ink.ToArgb()) label.SetTextColor(ink);
        }
        label.ViewAttachedToWindow += (_, _) => { HomeBackdropChanged += Update; label.Post(Update); };
        label.ViewDetachedFromWindow += (_, _) => HomeBackdropChanged -= Update;
        label.LayoutChange += (_, _) => Update();
    }

    private int BatteryPercent()
    {
        using var battery = RegisterReceiver(null, new IntentFilter(Intent.ActionBatteryChanged));
        int level = battery?.GetIntExtra(BatteryManager.ExtraLevel, 0) ?? 0;
        int scale = battery?.GetIntExtra(BatteryManager.ExtraScale, 100) ?? 100;
        return scale > 0 ? level * 100 / scale : 0;
    }


    private string StatusClockText(DateTime now) => now.ToString(page is "Tiles" or "Quick panel" ? "HH:mm" : "HH:mm   ·   ddd, d MMM", UiCulture);
    private static string HomeStatusDateText(DateTime now) => now.ToString("dddd, dd MMMM", UiCulture);

    private Typeface? CreateHomeClockTypeface() => CreateHomeClockTypeface(state.HomeClockFont, state.HomeClockWeight);

    private static Typeface? CreateHomeClockTypeface(string font, int weight)
    {
        string? family = font switch
        {
            "Sans" => "sans-serif",
            "Serif" => "serif",
            "Mono" => "monospace",
            _ => null
        };
        if (OperatingSystem.IsAndroidVersionAtLeast(28))
            return Typeface.Create(family is null ? Typeface.Default : Typeface.Create(family, TypefaceStyle.Normal),
                weight, false);
        if (weight == 100 && family is null or "sans-serif")
            return Typeface.Create("sans-serif-thin", TypefaceStyle.Normal);
        return Typeface.Create(family, weight == 700 ? TypefaceStyle.Bold : TypefaceStyle.Normal);
    }

    private void AddMinimalStatus()
    {
        var status = Stack(true);
        launcherStatusRow = status;
        bool centered = page == "Tiles" && !searching;
        status.SetGravity(centered ? GravityFlags.Center : GravityFlags.CenterVertical);
        status.SetPadding(Dp(12), centered ? 0 : Dp(4), Dp(12), centered ? 0 : Dp(4));
        var clockInk = AccentGlowDrawable.Blend(palette.Text, palette.Accent, palette.Light ? .17f : .3f);
        statusTime = centered
            ? CreateHomeClock(root, clockInk, () => WallpaperDepthSettingsChanged?.Invoke())
            : Text(StatusClockText(DateTime.Now), 10, true, palette.Muted);
        if (!centered) statusTime.SetSingleLine(true);
        statusNotificationText = Text("", 10, true, palette.Accent);
        statusNotificationText.SetSingleLine(true);

        batteryIcon = new BatteryView(this, centered ? palette.Muted : palette.Accent, palette.Muted);
        batteryPercentText = Text(BatteryPercent() + "%", 10, true, centered ? palette.Muted : palette.Accent);
        var battery = Stack(true);
        battery.SetGravity(GravityFlags.Center);
        var iconParams = new LinearLayout.LayoutParams(Dp(centered ? 17 : 26), Dp(centered ? 12 : 15));
        iconParams.RightMargin = Dp(4);
        battery.AddView(batteryIcon, iconParams);
        battery.AddView(batteryPercentText);

        if (centered)
        {
            TrackHomeText(statusTime, clockInk);
            TrackHomeText(statusNotificationText, palette.Accent);
            TrackHomeText(batteryPercentText, palette.Muted);
            status.AddView(statusTime, new LinearLayout.LayoutParams(-2, -2));
        }
        else
        {
            status.AddView(statusTime, new LinearLayout.LayoutParams(0, -2, 1));
            var notificationParams = new LinearLayout.LayoutParams(-2, -2) { RightMargin = Dp(12) };
            status.AddView(statusNotificationText, notificationParams);
            status.AddView(battery, new LinearLayout.LayoutParams(-2, -2));
        }
        UpdateStatusNotifications();
        status.ContentDescription = Localize(centered ? Resource.String.home_clock_open_actions : Resource.String.ui_open_quick_panel);
        BindTapHaptics(status);
        status.Click += (_, _) => { if (centered) OpenHomeClock(); else Navigate("Quick panel"); };
        if (centered)
        {
            var clock = (HomeClockDepthText)statusTime;
            BindHoldHaptics(status);
            status.LongClick += (_, _) => ShowHomeClockEditor();
            var cluster = new HomeClockLayout(this);
            status.Id = View.GenerateViewId();
            var timePosition = new RelativeLayout.LayoutParams(-2, state.ShowHomeClock ? -2 : 1);
            timePosition.AddRule(LayoutRules.CenterVertical);
            AlignHomeClock(timePosition);
            if (!state.ShowHomeClock)
                status.Visibility = ViewStates.Invisible;
            cluster.AddView(status, timePosition);

            var details = Stack();
            details.SetGravity(GravityFlags.Center);
            statusDate = Text(HomeStatusDateText(DateTime.Now), 11, color: palette.Muted);
            statusDate.Alpha = state.HomeClockOpacity / 100f;
            if (state.ShowHomeClock && state.HomeClockStyle != "Classic")
                statusDate.Visibility = ViewStates.Gone;
            TrackHomeText(statusDate, palette.Muted);
            statusDate.SetSingleLine(true);
            statusDate.SetIncludeFontPadding(false);
            statusDate.Gravity = statusNotificationText.Gravity = GravityFlags.Center;
            MatchHomeDateWidth();
            details.AddView(statusDate, new LinearLayout.LayoutParams(-2, -2));
            details.AddView(statusNotificationText, new LinearLayout.LayoutParams(-2, -2));
            var detailSlot = new HomeClockDepthAttachment(this, root, clock);
            detailSlot.AddView(details, new FrameLayout.LayoutParams(-2, -2));
            var detailPosition = new RelativeLayout.LayoutParams(-2, -2) { TopMargin = -Dp(4) };
            detailPosition.AddRule(LayoutRules.Below, status.Id);
            AlignHomeClock(detailPosition);
            cluster.AddView(detailSlot, detailPosition);
            detailSlot.LayoutChange += (_, _) =>
            {
                PositionHomeBattery();
                PositionHomeDownloads();
            };

            var weatherSlot = new HomeClockDepthAttachment(this, root, clock);
            homeWeatherSlot = weatherSlot;
            var weatherPosition = new RelativeLayout.LayoutParams(-2, -2);
            weatherPosition.AddRule(LayoutRules.Above, status.Id);
            AlignHomeClock(weatherPosition);
            cluster.AddView(homeWeatherSlot, weatherPosition);
            homeWeatherSlot.LayoutChange += (_, _) => PositionHomeMediaTimeline();
            status.LayoutChange += (_, _) => PositionHomeMediaTimeline();
            if (state.HomeClockPosition is { } position)
                cluster.AfterLayout = () =>
                {
                    var bounds = ClockDragBounds(cluster.Width, cluster.Height, status.Width, status.Height,
                        companionWidth: Math.Max(weatherSlot.Width, detailSlot.Width), weatherHeight: weatherSlot.Height);
                    int dx = bounds.Left + (int)MathF.Round(bounds.Width * position.X) - status.Left;
                    int dy = bounds.Top + (int)MathF.Round(bounds.Height * position.Y) - status.Top;
                    foreach (var view in new View[] { status, detailSlot, weatherSlot })
                    {
                        if (dx != 0) view.OffsetLeftAndRight(dx);
                        if (dy != 0) view.OffsetTopAndBottom(dy);
                        if (dx != 0 || dy != 0) view.Invalidate();
                    }
                    statusTime?.Invalidate();
                    PositionHomeBattery();
                    PositionHomeDownloads();
                    PositionHomeMediaTimeline();
                };

            if (state.ShowHomeBattery)
            {
                var batteryPosition = new RelativeLayout.LayoutParams(-2, -2);
                batteryPosition.AddRule(LayoutRules.CenterHorizontal);
                homeBattery = battery;
                cluster.AddView(battery, batteryPosition);
                cluster.LayoutChange += (_, _) => PositionHomeBattery();
            }
            scene.AddView(cluster, new FrameLayout.LayoutParams(-1, -1));
            launcherStatusRow = cluster;
            UpdateHomeClockDepth();
        }
        else
            shell.AddView(status, Match(Dp(30)));
    }

    private void AlignHomeClock(RelativeLayout.LayoutParams position)
    {
        if (state.HomeClockPosition.HasValue)
        {
            position.AddRule(LayoutRules.CenterHorizontal);
            return;
        }
        position.AddRule(state.HomeClockAlignment switch
        {
            "Left" => LayoutRules.AlignParentLeft,
            "Right" => LayoutRules.AlignParentRight,
            _ => LayoutRules.CenterHorizontal
        });
        if (state.HomeClockAlignment != "Center")
            position.LeftMargin = position.RightMargin = Dp(16);
    }

    private HomeClockDepthText CreateHomeClock(View backdrop, Color ink, Action onDepthChanged)
    {
        var clock = new HomeClockDepthText(this, backdrop, onDepthChanged);
        clock.DetailSurface = () => WallpaperColours()?.Dominant ?? palette.Base;
        Text(DateTime.Now.ToString("HH:mm", UiCulture), HomeClockTextSize(FontScale, state.HomeClockSize),
            color: ink, view: clock);
        clock.SetSingleLine(state.HomeClockStyle == "Classic");
        clock.Gravity = GravityFlags.Center;
        clock.Typeface = CreateHomeClockTypeface();
        clock.TextScaleX = HomeClockTextStretch(FontScale);
        clock.Alpha = state.HomeClockOpacity / 100f;
        UpdateHomeClockFace(clock, DateTime.Now);
        return clock;
    }

    private static string HomeClockGreeting(DateTime now) => Localize(now.Hour switch
    {
        < 12 => Resource.String.home_clock_good_morning,
        < 18 => Resource.String.home_clock_good_afternoon,
        _ => Resource.String.home_clock_good_evening
    });

    private void UpdateHomeClockFace(HomeClockDepthText clock, DateTime now)
    {
        if (HomeClockFace.Create(state.HomeClockStyle, now, UiCulture, HomeClockGreeting(now),
                temperature: ClockTemperature()) is { } face &&
            clock.Text != face.AccessibleText)
            clock.ShowFace(face);
    }

    private string ClockTemperature(double? sample = null) => (state.Weather.Temperature ?? sample) is { } reading
        ? Degrees(reading) + (state.Weather.Fahrenheit ? "F" : "C") : "—";

    private static float HomeClockTextSize(float fontScale, int size) => (fontScale >= 1.4f ? 40 : 64) * (size / 100f);
    private static float HomeClockTextStretch(float fontScale) => fontScale >= 1.4f ? 1.07f : 1.16f;

    private sealed class HomeClockLayout(Context context) : RelativeLayout(context)
    {
        internal Action? AfterLayout { get; set; }

        protected override void OnLayout(bool changed, int left, int top, int right, int bottom)
        {
            base.OnLayout(changed, left, top, right, bottom);
            AfterLayout?.Invoke();
        }
    }

    private void OpenHomeClock()
    {
        var intent = new Intent(Android.Provider.AlarmClock.ActionShowAlarms);
        var pm = PackageManager!;
        var activities = (pm.QueryIntentActivities(intent, PackageInfoFlags.MatchDefaultOnly) ?? [])
            .Where(item => item.ActivityInfo?.Exported == true).ToArray();
        var preferred = intent.ResolveActivity(pm);
        var resolved = activities.FirstOrDefault(item => item.ActivityInfo!.PackageName == preferred?.PackageName &&
            item.ActivityInfo.Name == preferred?.ClassName);
        if (resolved is not null)
        {
            Open(resolved);
            return;
        }
        var targets = activities.DistinctBy(item => item.ActivityInfo!.PackageName).ToArray();
        if (targets.Length == 0)
        {
            Toast(Localize(Resource.String.home_clock_unavailable));
            return;
        }
        if (targets.Length == 1)
            Open(targets[0]);
        else
            Choose(Resource.String.home_clock_choose, targets.Select(item => item.LoadLabel(pm) ?? item.ActivityInfo!.PackageName!).ToArray(), index => Open(targets[index]));

        void Open(ResolveInfo target)
        {
            var app = target.ActivityInfo!;
            WithAppUnlock(app.PackageName!, () =>
            {
                // Samsung protects its SHOW_ALARMS activity with SET_ALARM.
                // Opening the installed clock needs only its normal front door.
                if (string.IsNullOrEmpty(app.Permission) || CheckSelfPermission(app.Permission) == Permission.Granted)
                {
                    try
                    {
                        StartActivity(new Intent(intent).SetClassName(app.PackageName!, app.Name!));
                        return;
                    }
                    catch (Exception e) when (e is ActivityNotFoundException or Java.Lang.SecurityException) { }
                }
                if (pm.GetLaunchIntentForPackage(app.PackageName!) is { } launch)
                    OpenIntent(launch);
                else
                    Toast(Localize(Resource.String.home_clock_unavailable));
            });
        }
    }

    private void PositionHomeBattery()
    {
        var anchor = statusNotificationText is { Visibility: ViewStates.Visible, Height: > 0 } badge ? badge : statusDate;
        if (homeBattery is not { Height: > 0 } battery || (homeMediaTransport ?? homeDrawerMarker) is not { Height: > 0 } marker
            || anchor is not { Height: > 0 } || !marker.IsAttachedToWindow)
            return;

        using var anchorBounds = new Rect(0, 0, anchor.Width, anchor.Height);
        using var markerBounds = new Rect(0, 0, marker.Width, marker.Height);
        scene.OffsetDescendantRectToMyCoords(anchor, anchorBounds);
        scene.OffsetDescendantRectToMyCoords(marker, markerBounds);
        float middle = homeMediaTransport is null ? (anchorBounds.ExactCenterY() + markerBounds.ExactCenterY()) / 2
            : (anchorBounds.Bottom + markerBounds.Top) / 2f;
        battery.TranslationY = middle - battery.Top - battery.Height / 2f;
    }

    private void MatchHomeDateWidth()
    {
        if (!IsWallpaperHome || statusDate is not { } date || statusTime is not { } clock)
            return;
        MatchDateToClock(clock, date);
    }

    private static void MatchDateToClock(TextView clock, TextView date)
    {
        if (date.Visibility == ViewStates.Gone) return;
        float dateWidth = date.Paint!.MeasureText(date.Text ?? "");
        float timeWidth = clock.Paint!.MeasureText(clock.Text ?? "");
        if (dateWidth > 0 && timeWidth > 0 && Math.Abs(timeWidth - dateWidth) > .5f)
            date.SetTextSize(Android.Util.ComplexUnitType.Px, date.TextSize * timeWidth / dateWidth);
    }


    private void UpdateStatusNotifications()
    {
        if (statusNotificationText is { } badge) PopulateHomeNotificationBadge(badge);
    }

    private void PopulateHomeNotificationBadge(TextView badge)
    {
        // Notification access must be enabled.
        if (capturingStudioHome || !ConversationService.Enabled(this))
        {
            badge.Visibility = ViewStates.Gone;
            return;
        }

        int count = ConversationService.QuickPanelCount(state);

        if (count == 0)
        {
            badge.Visibility = ViewStates.Gone;
            return;
        }

        // Compact indicator: ● 1, ● 2, ... ● 9+
        string label = count > 9
            ? "9+"
            : count.ToString();

        badge.Text = $"● {label}";

        badge.ContentDescription =
            Localize(Resource.String.ui_value_active_notifications, count);

        badge.Visibility = ViewStates.Visible;
    }



    private LinearLayout? quickPanelControls;
    private View? quickPanelCaret;
    private bool quickPanelControlsExpanded;
    private bool swipeOnQuickPanelCaret;
    private bool quickPanelCaretDragged;

    private LinearLayout QuickControlGrid(Android.App.Dialog? dialog = null, bool compact = false, bool connectivityOnly = false)
    {
        var grid = Stack();
        LiquidGlass? tileGlass = null;
        if (dialog is not null && OperatingSystem.IsAndroidVersionAtLeast(33) && state.LiquidGlassCards)
        {
            tileGlass = new LiquidGlass(grid, palette);
            if (!ApplyMediaGlassWallpaper(tileGlass))
                tileGlass.SetWallpaper(filteredWallpaper ?? launcherWallpaperBitmap, 0, true, root, state.BackgroundZoom,
                    state.BackgroundPositionX, state.BackgroundPositionY, state.BackgroundSource == "Colour" ? Color.ParseColor(state.BackgroundColour) : null, launcherWallpaperBitmap);
            grid.Background = tileGlass;
        }
        void Pair((string Label, string Glyph, string Detail, bool Active, Action Action) a, (string Label, string Glyph, string Detail, bool Active, Action Action) b)
        {
            var row = Stack(true);
            foreach (var item in new[] { a, b })
            {
                var tile = Stack(true);
                tile.SetGravity(GravityFlags.CenterVertical);
                tile.SetMinimumHeight(Dp(compact ? 48 : 76));
                tile.SetPadding(Dp(12), Dp(compact ? 6 : 10), Dp(10), Dp(compact ? 6 : 10));
                bool glass = dialog is null && ApplyGlassCard(tile, 14);
                if (OperatingSystem.IsAndroidVersionAtLeast(33) && tileGlass is not null)
                {
                    tileGlass.AddPanel(tile, 14);
                    glass = true;
                }
                if (!glass)
                    tile.Background = Background(item.Active ? palette.Accent : palette.Card, 14);
                var foreground = item.Active && !glass ? palette.OnAccent : palette.Text;
                var detailInk = item.Active ? glass ? palette.Accent : palette.OnAccent : palette.Muted;
                tile.Selected = item.Active;
                tile.AddView(new GlyphView(this, item.Glyph, item.Active ? detailInk : foreground), new LinearLayout.LayoutParams(Dp(28), Dp(28)));
                var labels = Stack();
                labels.SetPadding(Dp(12), 0, 0, 0);
                var name = Text(item.Label, 14, true, foreground);
                name.SetMaxLines(compact ? 2 : 1);
                name.Ellipsize = Android.Text.TextUtils.TruncateAt.End;
                labels.AddView(name, Match());
                if (!compact)
                {
                    var detail = Text(item.Detail, 11, color: detailInk);
                    detail.SetMaxLines(FontScale > 1.3f ? 1 : 2);
                    detail.Ellipsize = Android.Text.TextUtils.TruncateAt.End;
                    detail.SetPadding(0, Dp(4), 0, 0);
                    labels.AddView(detail, Match());
                }
                tile.AddView(labels, new LinearLayout.LayoutParams(0, -2, 1));
                TouchFeedback(tile, 14);
                tile.ContentDescription = item.Label + ", " + item.Detail;
                tile.Click += (_, _) => { dialog?.Dismiss(); item.Action(); };
                var lp = new LinearLayout.LayoutParams(0, -1, 1);
                lp.SetMargins(Dp(4), Dp(4), Dp(4), Dp(4));
                row.AddView(tile, lp);
            }
            grid.AddView(row, Match());
        }
        var wifi = connections.Wifi();
        var bluetooth = connections.Bluetooth();
        Pair((Localize(Resource.String.ui_wi_fi), "wifi", wifi.Detail, wifi.Active, () => OpenIntent(new Intent(OperatingSystem.IsAndroidVersionAtLeast(29) ? "android.settings.panel.action.WIFI" : Android.Provider.Settings.ActionWifiSettings))),
            (Localize(Resource.String.ui_bluetooth), "bluetooth", bluetooth.Detail, bluetooth.Active, () => { if (dialog is null && !connections.CanReadBluetooth) RequestConnectionDetails(); else OpenIntent(new Intent(Android.Provider.Settings.ActionBluetoothSettings)); }
        ));
        if (connectivityOnly)
            return grid;

        var sound = ((AudioManager?)GetSystemService(AudioService))?.RingerMode ?? RingerMode.Normal;
        string soundLabel = sound switch
        {
            RingerMode.Silent => Localize(Resource.String.ui_ringer_silent),
            RingerMode.Vibrate => Localize(Resource.String.ui_ringer_vibrate),
            _ => Localize(Resource.String.ui_ringer_normal)
        };
        Pair((Localize(Resource.String.ui_sound), "sound", soundLabel, sound == RingerMode.Normal, () => OpenIntent(new Intent(OperatingSystem.IsAndroidVersionAtLeast(29) ? "android.settings.panel.action.VOLUME" : Android.Provider.Settings.ActionSoundSettings))),
            (Localize(Resource.String.ui_focus), "focus", state.Focus ? Localize(Resource.String.ui_on_outlined_tiles) : Localize(Resource.String.ui_off), state.Focus, () => { state.Focus = !state.Focus; state.FocusEndsAt = 0; Save(); RenderBody(); }
        ));
        Pair((Localize(Resource.String.ui_grayscale), "photo", GrayscaleService.Global(this) ? Localize(Resource.String.ui_whole_display) : Localize(Resource.String.ui_off), GrayscaleService.Global(this), () => { if (!GrayscaleService.Ready(this)) { Navigate("Grayscale setup"); return; } GrayscaleService.SetGlobal(this, !GrayscaleService.Global(this)); RenderBody(); }
        ),
            (Localize(Resource.String.ui_dark_theme), "photo", state.Theme == "Dark" ? Localize(Resource.String.ui_on) : Localize(Resource.String.ui_off), state.Theme == "Dark", () => { ManualTheme(state.Theme == "Dark" ? "Light" : "Dark"); }
        ));
        return grid;
    }

    private void AddQuickPanelHeader()
    {
        var now = DateTime.Now;
        var header = Stack();
        header.SetPaddingRelative(SurfaceInset, Dp(4), SurfaceInset, Dp(6));

        var clockRow = Stack(true);
        clockRow.SetGravity(GravityFlags.CenterVertical);
        statusTime = Text(StatusClockText(now), 30, true);
        statusTime.SetSingleLine(true);
        clockRow.AddView(statusTime, new LinearLayout.LayoutParams(0, -2, 1));
        if (((KeyguardManager?)GetSystemService(KeyguardService))?.IsDeviceLocked != true)
            clockRow.AddView(HeaderAction("settings", Localize(Resource.String.ui_settings), () => Navigate("Settings")));
        header.AddView(clockRow, Match());

        var details = Stack(true);
        details.SetGravity(GravityFlags.CenterVertical);
        statusDate = Text(HomeStatusDateText(now), 13, color: palette.Muted);
        statusDate.SetMaxLines(2);
        statusDate.Ellipsize = Android.Text.TextUtils.TruncateAt.End;
        details.AddView(statusDate, new LinearLayout.LayoutParams(0, -2, 1) { MarginEnd = Dp(12) });
        batteryIcon = new BatteryView(this, palette.Accent, palette.Text)
        {
            ImportantForAccessibility = ImportantForAccessibility.Yes
        };
        details.AddView(batteryIcon, new LinearLayout.LayoutParams(Dp(28), Dp(16)));
        batteryPercentText = Text("", 13, true);
        batteryPercentText.SetSingleLine(true);
        batteryPercentText.ImportantForAccessibility = ImportantForAccessibility.No;
        details.AddView(batteryPercentText, new LinearLayout.LayoutParams(-2, -2) { MarginStart = Dp(8) });
        header.AddView(details, Match());
        shell.AddView(header, Match());
    }

    private void AddFixedQuickPanelControls()
    {
        var controls = quickPanelControls = Stack();
        controls.SetPadding(SurfaceInset, Dp(2), SurfaceInset, Dp(6));
        shell.AddView(controls, Match());
    }

    private void RenderQuickPanel()
    {
        if (quickPanelControls is { } controls)
        {
            controls.RemoveAllViews();
            bool compact = Resources!.Configuration!.ScreenHeightDp < 580 || FontScale >= 1.4f;
            controls.AddView(QuickControlGrid(compact: compact, connectivityOnly: !quickPanelControlsExpanded), Match());
            var toggle = quickPanelCaret = IconButton(quickPanelControlsExpanded ? "up" : "down",
                Localize(quickPanelControlsExpanded ? Resource.String.quick_collapse_controls : Resource.String.quick_expand_controls),
                ToggleQuickPanelControls, palette.Muted);
            controls.AddView(toggle, new LinearLayout.LayoutParams(Dp(48), Dp(48)) { Gravity = GravityFlags.CenterHorizontal });
        }
        if (quickPanelControlsExpanded && (!connections.CanReadBluetooth || !connections.CanReadWifiName))
        {
            body.AddView(Button(Localize(Resource.String.ui_show_connected_names), RequestConnectionDetails), Match());
            Gap(body, 8);
        }
        var heading = Stack(true);
        heading.Tag = QuickPanelNotificationsHeading;
        heading.SetGravity(GravityFlags.CenterVertical);
        heading.AddView(Text(Localize(Resource.String.ui_notifications), 20, true), new LinearLayout.LayoutParams(0, -2, 1));
        heading.AddView(IconButton("filter", Localize(Resource.String.quick_notification_filters), PickQuickPanelSources),
            new LinearLayout.LayoutParams(Dp(48), Dp(48)));
        body.AddView(heading, Match());
        if (!ConversationService.Enabled(this))
        {
            Paragraph(Localize(Resource.String.ui_connect_notification_access_to_show_your_current_notifications_here));
            body.AddView(Button(Localize(Resource.String.ui_enable_notification_access), OpenNotificationAccessSettings), Match());
            return;
        }
        if (((KeyguardManager?)GetSystemService(KeyguardService))?.IsDeviceLocked == true)
        {
            Paragraph(Localize(Resource.String.ui_unlock_your_phone_to_see_notifications));
            return;
        }
        var notifications = ConversationService.NotificationSnapshot(state);
        if (notifications.Count == 0)
            Paragraph(Localize(Resource.String.ui_no_current_notifications));
        AddNotificationGroups(body, notifications);
    }

    private void ToggleQuickPanelControls()
    {
        quickPanelControlsExpanded = !quickPanelControlsExpanded;
        RenderBody();
    }

    private bool HandleQuickPanelCaretSwipe(MotionEvent ev, float dx, float dy)
    {
        if (!quickPanelCaretDragged && (ev.ActionMasked == MotionEventActions.PointerDown ||
            (ev.ActionMasked is MotionEventActions.Move or MotionEventActions.Up &&
             Math.Max(Math.Abs(dx), Math.Abs(dy)) > pageTouchSlop)))
        {
            CancelPageSwipeTouches(ev);
            quickPanelCaretDragged = true;
        }

        bool dragged = quickPanelCaretDragged;
        if (ev.ActionMasked is MotionEventActions.Up or MotionEventActions.Cancel or MotionEventActions.PointerDown)
        {
            swipePending = swipeOnQuickPanelCaret = quickPanelCaretDragged = false;
            if (dragged && ev.ActionMasked == MotionEventActions.Up && Math.Abs(dy) >= Dp(24) &&
                Math.Abs(dy) > Math.Abs(dx) * 1.3f && (dy > 0) != quickPanelControlsExpanded)
            {
                Haptic(root, HapticCue.Commit);
                ToggleQuickPanelControls();
            }
        }
        return dragged;
    }

    private const string QuickPanelNotificationsHeading = "quick-panel-notifications-heading";

    private bool QuickPanelShouldScroll(MotionEvent down)
    {
        if (!TouchWithin(scroll, down) || !scroll.CanScrollVertically(1))
            return false;

        scroll.GetLocationOnScreen(gestureWindowOrigin);
        int bottom = gestureWindowOrigin[1] + scroll.Height - scroll.PaddingBottom;
        int dismissStripTop = bottom - Dp(48);
        if (down.RawY >= dismissStripTop)
            return false;

        if (body.FindViewWithTag(QuickPanelNotificationsHeading) is not View heading)
            return true;
        heading.GetLocationOnScreen(gestureWindowOrigin);
        int notificationsTop = gestureWindowOrigin[1];
        // A short feed can begin a drag anywhere within its viewport.
        return dismissStripTop - notificationsTop < Dp(48) || down.RawY >= notificationsTop;
    }

    private void RequestConnectionDetails() => Confirm(Localize(Resource.String.ui_connection_details), Localize(Resource.String.ui_allow_nearby_device_access_to_display_connected_bluetooth_devices), Localize(Resource.String.ui_continue), () =>
    {
        var permissions = new List<string>();
        if (OperatingSystem.IsAndroidVersionAtLeast(31) && !connections.CanReadBluetooth)
            permissions.Add(Manifest.Permission.BluetoothConnect);
        if (!connections.CanReadWifiName)
        {
            permissions.Add(Manifest.Permission.AccessCoarseLocation);
            permissions.Add(Manifest.Permission.AccessFineLocation);
        }
        if (permissions.Count > 0)
            RequestPermissions(permissions.ToArray(), 901);
    });

    public override void OnRequestPermissionsResult(int requestCode, string[] permissions, Permission[] grantResults)
    {
        base.OnRequestPermissionsResult(requestCode, permissions, grantResults);
        if (requestCode == SetupRuntimeRequest && page == PermissionSetupPage)
            RenderBody();
        if (requestCode == FileSearchStoragePermission)
            UpdateFileSearchAccess();
        if (requestCode == DownloadRequest.PermissionRequest)
            ContinueSearchDownload();
        if (requestCode == 901)
        {
            connections.Start();
            if (page == "Quick panel")
                RenderBody();
        }
        if (requestCode == 916)
        {
            RefreshAgenda(true);
            if (page == "Root")
                RenderBody();
        }
    }
}
