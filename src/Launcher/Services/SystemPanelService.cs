using Android.AccessibilityServices;
using Android.App;
using Android.Content;
using Android.Content.Res;
using Android.Graphics;
using Android.Graphics.Drawables;
using Android.Media;
using Android.Media.Session;
using Android.OS;
using Android.Provider;
using Android.Runtime;
using Android.Views;
using Android.Views.Accessibility;
using Android.Widget;
using Launcher.Core;
using LauncherApp.UI;
using Orientation = Android.Widget.Orientation;
using Uri = Android.Net.Uri;
namespace LauncherApp.Services;

// A separate, opt-in service. It never reads view hierarchies or intercepts global gestures.
#if LAUNCHER_PLAY
[Service(Name = "com.launcher.home.SystemPanelService", Label = "@string/gesture_lock_service", Permission = "android.permission.BIND_ACCESSIBILITY_SERVICE", Exported = true)]
[MetaData("android.accessibilityservice", Resource = "@xml/screen_lock_service")]
#else
[Service(Name = "com.launcher.home.SystemPanelService", Label = "@string/ui_launcher_system_panel", Permission = "android.permission.BIND_ACCESSIBILITY_SERVICE", Exported = true)]
[MetaData("android.accessibilityservice", Resource = "@xml/system_panel_service")]
#endif
[IntentFilter(["android.accessibilityservice.AccessibilityService"])]
public sealed class SystemPanelService : AccessibilityService
{
    private static SystemPanelService? current;
    private readonly Handler handler = new(Looper.MainLooper!);
    private LauncherState state = new();
    private Palette palette = null!;
    private IWindowManager windows = null!;
    private readonly HashSet<View> ownedWindows = [];
    private View? strip, handle;
    private LinearLayout? panel, feed, mediaHost, controlHost;
    private LiquidGlass? liquidGlass;
    private TextView? panelClock, panelDate;
    private FrameLayout? replyOverlay;
    private NotificationReplyCard? replyCard;
    private IDisposable? replyMaterial;
    private bool replying => replyOverlay is not null;
    private readonly HashSet<string> expanded = [];
    private readonly HashSet<string> expandedNotificationApps = [];
    private int notificationAppLimit = 20;
    private FrameLayout? shade;
    private TextView? clock, batteryLabel;
    private LinearLayout? indicators;
    private SeekBar? volumeSlider;
    private BatteryView? battery;
    private ConnectionMonitor? connections;
    private MediaMonitor? media;
    private Events? events;
    private bool listening, open, dead, refreshQueued, screenOn = true, suspended;
    private string foreground = "com.launcher.home";
    private int percent = 100;
    private bool charging;
    private Typeface regular = Typeface.Default!, bold = Typeface.DefaultBold!;
    private System.Action? progressTick;
    private SeekBar? progress;
    private TextView? progressLabel;
    private bool seeking;
    private Android.Window.IOnBackInvokedCallback? back;
    private Android.Window.IOnBackInvokedDispatcher? backDispatcher;
    private long lastPulse;
    public static bool IsEnabled(Context context) => (Settings.Secure.GetString(context.ContentResolver, Settings.Secure.EnabledAccessibilityServices) ?? "")
        .Split(':').Select(ComponentName.UnflattenFromString).Any(component =>
            component is not null && component.PackageName == context.PackageName && component.ClassName == "com.launcher.home.SystemPanelService");
    public static void Refresh()
    {
        var service = current;
        service?.handler.Post(() => { if (!service.dead) service.Apply(); });
    }
    public static bool Open()
    {
        var service = current;
        if (LauncherDistribution.IsPlay || service is null || !new StateStore(service).Load().SystemPanelEnabled)
            return false;
        service.handler.Post(service.Show);
        return true;
    }
    public static void Disconnect()
    {
        var service = current;
        service?.handler.Post(() => { service.Stop(); service.DisableSelf(); });
    }
    private int D(float n) => (int)(n * (Resources?.DisplayMetrics?.Density ?? 1) + .5f);
    private bool Locked => ((KeyguardManager?)GetSystemService(KeyguardService))?.IsDeviceLocked == true;
    private bool Allowed => state.SystemPanelEnabled && screenOn && !Locked && !suspended;
    protected override void OnServiceConnected()
    {
        base.OnServiceConnected();
        current = this;
        if (LauncherDistribution.IsPlay)
            return;
        windows = GetSystemService(WindowService)!.JavaCast<IWindowManager>()!;
        try
        {
            regular = Typeface.CreateFromAsset(Assets, "Outfit-Regular.ttf")!;
            bold = Typeface.CreateFromAsset(Assets, "Outfit-Bold.ttf")!;
        }
        catch (Java.Lang.RuntimeException) { }
        screenOn = ((PowerManager?)GetSystemService(PowerService))?.IsInteractive != false;
        Apply();
    }
    private void Apply()
    {
        if (LauncherDistribution.IsPlay)
            return;
        state = new StateStore(this).Load();
        Android.Util.Log.Debug("LauncherSystemPanel", $"apply enabled={state.SystemPanelEnabled} listening={listening} screen={screenOn}");
        // Imported layouts cannot introduce invalid window sizes, alpha or control lists.
        state.SystemPanelOpacity = Math.Clamp(state.SystemPanelOpacity, 90, 100);
        if (state.SystemPanelTheme is "Light" or "Dark")
            state.Theme = state.SystemPanelTheme;
        palette = new(state);
        if (!state.SystemPanelEnabled)
        {
            Stop();
            return;
        }
        if (!listening)
        {
            listening = true;
            events = new Events(this);
            var filter = new IntentFilter();
            foreach (var a in new[] { Intent.ActionBatteryChanged, Intent.ActionTimeTick, Intent.ActionTimeChanged, Intent.ActionTimezoneChanged, Intent.ActionScreenOff, Intent.ActionScreenOn, Intent.ActionUserPresent, "android.media.VOLUME_CHANGED_ACTION" })
                filter.AddAction(a);
            if (OperatingSystem.IsAndroidVersionAtLeast(33))
                RegisterReceiver(events, filter, ReceiverFlags.NotExported);
            else
                RegisterReceiver(events, filter);
            ConversationService.Changed += Changed;
            connections = new(this, Changed);
            if (state.SystemPanelStatus)
                connections.Start();
            media = new(this, Changed);
        }
        else
        {
            if (state.SystemPanelStatus || open)
                connections?.Start();
            else
                connections?.Stop();
            if (open)
                media?.Start();
            else
                media?.Stop();
        }
        bool reopen = open;
        ClosePanel(false);
        Remove(ref strip);
        Remove(ref handle);
        UpdateStrip();
        if (reopen && Allowed)
            Show();
    }
    public override void OnAccessibilityEvent(AccessibilityEvent? e)
    {
        if (!listening || e?.EventType != EventTypes.WindowStateChanged)
            return;

        string package = e.PackageName?.ToString() ?? "";
        string keyboard = (Settings.Secure.GetString(ContentResolver, Settings.Secure.DefaultInputMethod) ?? "").Split('/')[0];
        if (package.Length == 0 || package == keyboard)
            return;
        // Overlay windows also emit events under our own package. They are not
        // evidence that the user has returned to the Launcher activity.
        if (package == PackageName && (open || !(e.ClassName?.ToString() ?? "").Contains("MainActivity", StringComparison.Ordinal) && !(e.ClassName?.ToString() ?? "").Contains("Dialog", StringComparison.Ordinal)))
            return;
        foreground = package;
        suspended = package == "com.android.systemui" || package.Contains("permissioncontroller", StringComparison.Ordinal) || package.Contains("packageinstaller", StringComparison.Ordinal) || package.Contains("biometric", StringComparison.OrdinalIgnoreCase) || package == "com.android.settings";
        if (Locked || suspended)
        {
            Close();
            Remove(ref strip);
            Remove(ref handle);
            return;
        }
        if (!open)
            UpdateStrip();
    }
    private void Stop()
    {
        ClosePanel(false);
        Remove(ref strip);
        Remove(ref handle);
        foreach (var window in ownedWindows.ToArray())
        {
            View? target = window;
            Remove(ref target);
        }
        if (listening)
        {
            ConversationService.Changed -= Changed;
            if (events is not null)
                UnregisterReceiver(events);
            events = null;
            connections?.Stop();
            connections = null;
            media?.Stop();
            media = null;
            listening = false;
        }
        handler.RemoveCallbacksAndMessages(null);
        refreshQueued = false;
        clock = null;
        battery = null;
        batteryLabel = null;
        indicators = null;
    }
    public override void OnInterrupt()
    {
        ClosePanel(false);
        Remove(ref strip);
        Remove(ref handle);
    }
    public override bool OnUnbind(Intent? intent)
    {
        Stop();
        if (current == this)
            current = null;
        return base.OnUnbind(intent);
    }
    public override void OnDestroy()
    {
        dead = true;
        Stop();
        if (current == this)
            current = null;
        base.OnDestroy();
    }
    public override void OnConfigurationChanged(Configuration? newConfig)
    {
        base.OnConfigurationChanged(newConfig);
        if (listening)
            Apply();
    }
    private void Changed()
    {
        handler.Post(() =>
        {
            if (dead || !listening || refreshQueued)
                return;
            refreshQueued = true;
            handler.PostDelayed(() => { refreshQueued = false; if (!Allowed) return; if (open) { if (controlHost is not null) { controlHost.RemoveAllViews(); Controls(controlHost); } RenderNotifications(); RenderMedia(); } UpdateStatus(); }, 120);
        });
    }
    private WindowManagerLayoutParams WindowParams(int width, int height, bool touch, bool focus = false)
    {
        var flags = WindowManagerFlags.LayoutInScreen | WindowManagerFlags.NotTouchModal;
        if (!focus)
            flags |= WindowManagerFlags.NotFocusable;
        if (!touch)
            flags |= WindowManagerFlags.NotTouchable;
        var p = new WindowManagerLayoutParams(width, height, WindowManagerTypes.AccessibilityOverlay, flags, Format.Translucent) { Gravity = GravityFlags.Top | GravityFlags.Left, Title = Localize(Resource.String.ui_launcher_system_panel) };
        if (OperatingSystem.IsAndroidVersionAtLeast(28))
            p.LayoutInDisplayCutoutMode = LayoutInDisplayCutoutMode.ShortEdges;
        p.SoftInputMode = SoftInput.AdjustResize;
        return p;
    }
    private int NavigationBottom
    {
        get
        {
            int id = Resources!.GetIdentifier("navigation_bar_height", "dimen", "android");
            return id > 0 ? Resources.GetDimensionPixelSize(id) : D(24);
        }
    }
    private int NativeTop
    {
        get
        {
            int id = Resources!.GetIdentifier("status_bar_height", "dimen", "android");
            return id > 0 ? Resources.GetDimensionPixelSize(id) : D(28);
        }
    }
    private void Add(View view, WindowManagerLayoutParams p)
    {
        try
        {
            windows.AddView(view, p);
            ownedWindows.Add(view);
        }
        catch (Java.Lang.RuntimeException e) { Android.Util.Log.Warn("LauncherSystemPanel", e.Message ?? "Overlay unavailable"); }
    }
    private void Remove(ref View? view)
    {
        if (view is null)
            return;
        var target = view;
        view = null;
        // AddView registers a window before its first traversal attaches the view.
        // IsAttachedToWindow cannot be used to decide whether removal is needed.
        try
        {
            windows.RemoveViewImmediate(target);
        }
        catch (Java.Lang.RuntimeException) { }
        ownedWindows.Remove(target);
    }
    private void UpdateStrip()
    {
        if (!Allowed || open || foreground == PackageName)
        {
            Remove(ref strip);
            Remove(ref handle);
            return;
        }
        if (strip is null && state.SystemPanelStatus)
        {
            var row = Row();
            row.SetPadding(D(12), 0, D(12), 0);
            row.Background = Bg(palette.Base, 0);
            clock = Text("", 11, true);
            clock.SetSingleLine(true);
            clock.Ellipsize = Android.Text.TextUtils.TruncateAt.End;
            row.AddView(clock, new LinearLayout.LayoutParams(0, -1, 1));
            indicators = Row();
            row.AddView(indicators);
            battery = new(this, palette.Accent, palette.Muted);
            row.AddView(battery, new LinearLayout.LayoutParams(D(24), D(14)));
            batteryLabel = Text("", 11, true, palette.Accent);
            batteryLabel.SetPadding(D(5), 0, 0, 0);
            row.AddView(batteryLabel);
            // Top position leaves the native privacy-indicator region uncovered.
            var p = WindowParams(state.SystemPanelBelowStatus ? -1 : Math.Max(D(120), (Resources!.DisplayMetrics!.WidthPixels) - D(82)), D(28), false);
            p.Y = state.SystemPanelBelowStatus ? NativeTop : 0;
            strip = row;
            Add(row, p);
            UpdateStatus();
        }
        if (handle is null)
        {
            var area = new FrameLayout(this) { ContentDescription = Localize(Resource.String.ui_open_launcher_system_panel) };
            var line = new View(this) { Background = Bg(palette.Accent, 3) };
            area.AddView(line, new FrameLayout.LayoutParams(D(32), D(3), GravityFlags.Center));
            var p = WindowParams(D(68), D(24), true);
            p.Gravity = GravityFlags.Top | (state.SystemPanelSide == "Left" ? GravityFlags.Left : GravityFlags.Right);
            p.Y = NativeTop + D(state.SystemPanelOffset) + (state.SystemPanelStatus && state.SystemPanelBelowStatus ? D(28) : 0);
            area.Click += (_, _) => Show();
            area.SetOnTouchListener(new HandleTouch(this));
            handle = area;
            Add(area, p);
        }
    }
    private void UpdateStatus()
    {
        if (!screenOn)
            return;
        if (indicators is not null)
        {
            indicators.RemoveAllViews();
            foreach (var pair in new[] { ("wifi", connections?.Wifi().Active == true), ("bluetooth", connections?.Bluetooth().Active == true) })
            if (pair.Item2)
            {
                var glyph = new GlyphView(this, pair.Item1, palette.Muted) { ContentDescription = pair.Item1 + Localize(Resource.String.ui_on_3) };
                var lp = new LinearLayout.LayoutParams(D(16), D(16));
                lp.SetMargins(0, 0, D(5), 0);
                indicators.AddView(glyph, lp);
            }
        }
        if (panelClock is not null)
            panelClock.Text = DateTime.Now.ToString("HH:mm", UiCulture);
        if (panelDate is not null)
            panelDate.Text = DateTime.Now.ToString("dddd, d MMMM", UiCulture) + "  ·  " + percent + "%" + (charging ? Localize(Resource.String.ui_charging_2) : "");
        if (clock is not null)
            clock.Text = DateTime.Now.ToString("HH:mm  ·  ddd, d MMM", UiCulture);
        if (batteryLabel is not null)
            batteryLabel.Text = percent + "%";
        battery?.SetState(percent, charging);
    }
    private void Show()
    {
        if (!Allowed || open)
            return;
        open = true;
        connections?.Start();
        media?.Start();
        GrayscaleService.SetPanelVisible(true);
        Remove(ref strip);
        Remove(ref handle);
        shade = new FrameLayout(this) { FocusableInTouchMode = true, ContentDescription = Localize(Resource.String.ui_launcher_system_panel) };
        shade.SetBackgroundColor(new Color(0, 0, 0, 90));
        panel = new LinearLayout(this) { Orientation = Orientation.Vertical };
        panel.SetPadding(D(18), D(8), D(18), D(12) + NavigationBottom);
        var surface = palette.Base;
        surface.A = (byte)(255 * state.SystemPanelOpacity / 100);
        var panelBackground = Bg(surface, 0);
        if (OperatingSystem.IsAndroidVersionAtLeast(33) && state.LiquidGlassCards)
        {
            liquidGlass = new LiquidGlass(panel, palette, pageLighting: surface.A == 255);
            // Android owns the windows behind this overlay. Preserve the panel's
            // chosen opacity when composing the glass over them.
            liquidGlass.SetWallpaper(null, 0, surface.A < 255);
            panel.Background = new LayerDrawable([panelBackground, liquidGlass]);
        }
        else
            panel.Background = panelBackground;
        shade.AddView(panel, new FrameLayout.LayoutParams(-1, -1));
        var head = Row();
        var title = Text(DateTime.Now.ToString("HH:mm", UiCulture), 32, true);
        panelClock = title;
        head.AddView(title, new LinearLayout.LayoutParams(0, -2, 1));
        head.AddView(Action(Localize(Resource.String.ui_android), () => { Close(); PerformGlobalAction(GlobalAction.Notifications); }, false));
        head.AddView(Action(Localize(Resource.String.ui_close), Close, false));
        panel.AddView(head);
        var date = Text(DateTime.Now.ToString("dddd, d MMMM", UiCulture) + "  ·  " + percent + "%" + (charging ? Localize(Resource.String.ui_charging_2) : ""), 12, false, palette.Muted);
        panelDate = date;
        date.SetPadding(0, D(4), 0, D(10));
        panel.AddView(date);
        var grab = Text("⌃", 22, true, palette.Muted);
        grab.Gravity = GravityFlags.Center;
        grab.ContentDescription = Localize(Resource.String.ui_swipe_up_to_close_system_panel);
        grab.SetMinimumHeight(D(28));
        grab.Click += (_, _) => Close();
        grab.SetOnTouchListener(new CloseTouch(this));
        panel.AddView(grab);
        var scroll = new ScrollView(this) { FillViewport = false, VerticalScrollBarEnabled = false };
        var contents = Column();
        scroll.AddView(contents);
        panel.AddView(scroll, new LinearLayout.LayoutParams(-1, 0, 1));
        controlHost = Column();
        contents.AddView(controlHost);
        Controls(controlHost);
        Sliders(contents);
        mediaHost = Column();
        contents.AddView(mediaHost);
        var heading = Row();
        heading.SetPadding(0, D(14), 0, D(8));
        heading.AddView(Text(Localize(Resource.String.ui_notifications_upper), 11, true, palette.Muted), new LinearLayout.LayoutParams(0, -2, 1));
        heading.AddView(Action(Localize(Resource.String.quick_notification_filters), () => { Close(); Launch(new Intent(this, typeof(MainActivity)).PutExtra("quick_notification_filters", true)); }, false));
        heading.AddView(Action(Localize(Resource.String.ui_clear), () => { foreach (var n in ConversationService.NotificationSnapshot(state).Where(n => n.Dismissible)) ConversationService.Dismiss(n.Key); }, false));
        contents.AddView(heading);
        feed = Column();
        contents.AddView(feed);
        var footer = Row();
        footer.AddView(Action(Localize(Resource.String.ui_panel_settings), () => { Close(); Launch(new Intent(this, typeof(MainActivity)).PutExtra("open_system_panel_settings", true)); }, false), new LinearLayout.LayoutParams(0, -2, 1));
        footer.AddView(Action(Localize(Resource.String.ui_disable), () => { var s = new StateStore(this).Load(); s.SystemPanelEnabled = false; new StateStore(this).Save(s); StateStore.NotifyWorkspaceChanged(); Apply(); }, false));
        panel.AddView(footer);
        shade.KeyPress += (_, e) => { if (e.KeyCode == Keycode.Back) { if (e.Event?.Action == KeyEventActions.Up) BackFromPanel(); e.Handled = true; } };
        var window = WindowParams(-1, Math.Max(D(120), Resources!.DisplayMetrics!.HeightPixels - NativeTop), true, true);
        if (liquidGlass is not null)
            window.Flags |= WindowManagerFlags.HardwareAccelerated;
        window.Y = NativeTop;
        Add(shade, window);
        shade.RequestFocus();
        if (OperatingSystem.IsAndroidVersionAtLeast(33))
        {
            back = new Back(BackFromPanel);
            backDispatcher = shade.FindOnBackInvokedDispatcher();
            backDispatcher?.RegisterOnBackInvokedCallback(0, back);
        }
        if (state.SystemPanelAnimations)
        {
            panel.TranslationY = -D(40);
            panel.Alpha = 0;
            panel.Animate()!.TranslationY(0).Alpha(1).SetDuration(180).Start();
        }
        Pulse(shade);
        StartProgress();
        handler.PostDelayed(() => { if (open && Allowed) { RenderMedia(); RenderNotifications(); } }, 50);
    }
    private void Close() => ClosePanel(true);
    private void ClosePanel(bool restoreHandle)
    {
        CloseReply(refresh: false);
        if (progressTick is not null)
            handler.RemoveCallbacks(progressTick);
        progressTick = null;
        progress = null;
        progressLabel = null;
        volumeSlider = null;
        seeking = false;
        if (OperatingSystem.IsAndroidVersionAtLeast(33) && back is not null)
        {
            backDispatcher?.UnregisterOnBackInvokedCallback(back);
            back = null;
            backDispatcher = null;
        }
        if (shade is not null)
        {
            View? remove = shade;
            shade = null;
            Remove(ref remove);
        }
        panel = null;
        liquidGlass = null;
        feed = null;
        mediaHost = null;
        controlHost = null;
        panelClock = null;
        panelDate = null;
        notificationAppLimit = 20;
        expanded.Clear();
        expandedNotificationApps.Clear();
        open = false;
        media?.Stop();
        if (!state.SystemPanelStatus)
            connections?.Stop();
        GrayscaleService.SetPanelVisible(false);
        if (restoreHandle && !dead && listening)
            UpdateStrip();
    }
    private void Controls(LinearLayout parent)
    {
        var wifi = connections?.Wifi() ?? (false, Localize(Resource.String.ui_unavailable));
        var bt = connections?.Bluetooth() ?? (false, Localize(Resource.String.ui_unavailable));
        var names = new[] { "Wi-Fi", "Bluetooth", "Sound", "Display", "Battery", "Settings" };
        var order = (state.SystemPanelControls ?? []).Where(names.Contains).Distinct().Concat(names).Distinct().ToArray();
        LinearLayout? row = null;
        for (int i = 0; i < order.Length; i++)
        {
            if (i % 2 == 0)
            {
                row = Row();
                parent.AddView(row);
            }
            string name = order[i];
            string glyph = name switch
            {
                "Wi-Fi" => "wifi",
                "Bluetooth" => "bluetooth",
                "Sound" => "sound",
                "Display" => "sun",
                "Battery" => "battery",
                _ => "settings"
            };
            bool active = name == "Wi-Fi" ? wifi.Item1 : name == "Bluetooth" ? bt.Item1 : false;
            string detail = name == "Wi-Fi" ? wifi.Item2 : name == "Bluetooth" ? bt.Item2 : name == "Battery" ? percent + "%" + (charging ? Localize(Resource.String.ui_charging_2) : "") : Localize(Resource.String.interface_open_android_settings);
            var tile = Column();
            tile.SetPadding(D(12), D(10), D(10), D(10));
            tile.SetMinimumHeight(D(64));
            bool glass = UsePanelGlass(tile, 14);
            if (glass)
                tile.Foreground = Ripple(Color.Transparent, 14);
            else
                tile.Background = Ripple(active ? palette.Accent : palette.Card, 14);
            var line = Row();
            var ink = active && !glass ? palette.OnAccent : palette.Text;
            var detailInk = active ? glass ? palette.Accent : palette.OnAccent : palette.Muted;
            tile.Selected = active;
            line.AddView(new GlyphView(this, glyph, active ? detailInk : ink), new LinearLayout.LayoutParams(D(24), D(24)));
            var label = Text(Localize(name switch
            {
                "Wi-Fi" => Resource.String.ui_wi_fi,
                "Bluetooth" => Resource.String.ui_bluetooth,
                "Sound" => Resource.String.ui_sound,
                "Display" => Resource.String.interface_display,
                "Battery" => Resource.String.ui_battery_2,
                _ => Resource.String.ui_settings
            }), 14, true, ink);
            label.SetPadding(D(9), 0, 0, 0);
            line.AddView(label);
            tile.AddView(line);
            var sub = Text(detail, 11, false, detailInk);
            sub.SetMaxLines(2);
            sub.Ellipsize = Android.Text.TextUtils.TruncateAt.End;
            sub.SetPadding(0, D(5), 0, 0);
            tile.AddView(sub);
            tile.ContentDescription = label.Text + ", " + detail;
            tile.Click += (_, _) => { Pulse(tile); Close(); Launch(new Intent(name switch { "Wi-Fi" => Settings.ActionWifiSettings, "Bluetooth" => Settings.ActionBluetoothSettings, "Sound" => Settings.ActionSoundSettings, "Display" => Settings.ActionDisplaySettings, "Battery" => "android.settings.BATTERY_SAVER_SETTINGS", _ => Settings.ActionSettings })); };
            var lp = new LinearLayout.LayoutParams(0, -1, 1);
            lp.SetMargins(D(3), D(3), D(3), D(3));
            row!.AddView(tile, lp);
        }
    }
    private void Sliders(LinearLayout parent)
    {
        var audio = (AudioManager?)GetSystemService(AudioService);
        if (audio is not null)
        {
            parent.AddView(Text(Localize(Resource.String.ui_media_volume_upper), 10, true, palette.Muted));
            var volume = new SeekBar(this) { Max = audio.GetStreamMaxVolume(Android.Media.Stream.Music), Progress = audio.GetStreamVolume(Android.Media.Stream.Music), ContentDescription = Localize(Resource.String.ui_media_volume) };
            volumeSlider = volume;
            Tint(volume);
            parent.AddView(volume, new LinearLayout.LayoutParams(-1, D(44)));
            volume.StopTrackingTouch += (_, _) => Pulse(volume);
            volume.ProgressChanged += (_, e) => { if (e.FromUser) try { audio.SetStreamVolume(Android.Media.Stream.Music, e.Progress, VolumeNotificationFlags.RemoveSoundAndVibrate); } catch (Java.Lang.SecurityException) { } };
        }
        var brightness = Row();
        brightness.AddView(Text(Localize(Resource.String.ui_brightness_upper), 10, true, palette.Muted), new LinearLayout.LayoutParams(0, -2, 1));
        bool allowed = Settings.System.CanWrite(this);
        bool adaptive = Settings.System.GetInt(ContentResolver, Settings.System.ScreenBrightnessMode, 0) == 1;
        brightness.AddView(Action(allowed ? adaptive ? Localize(Resource.String.ui_adaptive_settings) : Localize(Resource.String.ui_display_settings) : Localize(Resource.String.ui_allow), () => { Close(); Launch(new Intent(allowed ? Settings.ActionDisplaySettings : Settings.ActionManageWriteSettings, allowed ? null : Uri.Parse("package:" + PackageName))); }, false));
        parent.AddView(brightness);
        var slider = new SeekBar(this) { Max = 255, Progress = Settings.System.GetInt(ContentResolver, Settings.System.ScreenBrightness, 128), Enabled = allowed && !adaptive, ContentDescription = Localize(Resource.String.ui_screen_brightness) };
        Tint(slider);
        parent.AddView(slider, new LinearLayout.LayoutParams(-1, D(44)));
        slider.StopTrackingTouch += (_, _) => { if (Settings.System.CanWrite(this)) try { Settings.System.PutInt(ContentResolver, Settings.System.ScreenBrightness, Math.Max(1, slider.Progress)); Pulse(slider); } catch (Java.Lang.SecurityException) { } };
    }
    private void RenderNotifications()
    {
        if (feed is null || !Allowed || replying)
            return;
        feed.RemoveAllViews();
        if (!ConversationService.Enabled(this))
        {
            feed.AddView(Text(Localize(Resource.String.ui_enable_notification_access_in_launcher_settings_to_show_notifications), 14, false, palette.Muted));
            return;
        }
        var notifications = ConversationService.NotificationSnapshot(state);
        if (notifications.Count == 0)
        {
            feed.AddView(Text(Localize(Resource.String.ui_all_caught_up), 16, true));
            return;
        }
        var groups = notifications.GroupBy(n => n.Package).ToArray();
        foreach (var group in groups.Take(notificationAppLimit))
        {
            var items = group.ToArray();
            var section = Column();
            bool glass = liquidGlass is not null;
            if (glass)
                section.SetPaddingRelative(D(11), D(4), D(11), D(6));
            string label = AppName(group.Key);
            var app = Row();
            app.SetMinimumHeight(D(48));
            app.SetPaddingRelative(D(4), D(6), D(4), D(6));
            var icon = new ImageView(this) { ImportantForAccessibility = ImportantForAccessibility.No };
            try
            {
                icon.SetImageDrawable(PackageManager!.GetApplicationIcon(group.Key));
                using var matrix = new ColorMatrix();
                matrix.SetSaturation(0);
                icon.SetColorFilter(new ColorMatrixColorFilter(matrix));
            }
            catch (Android.Content.PM.PackageManager.NameNotFoundException) { }
            app.AddView(icon, new LinearLayout.LayoutParams(D(24), D(24)));
            var appName = Text(label, 14, true, palette.Accent);
            appName.SetPaddingRelative(D(10), 0, D(8), 0);
            appName.SetMaxLines(2);
            appName.Ellipsize = Android.Text.TextUtils.TruncateAt.End;
            app.AddView(appName, new LinearLayout.LayoutParams(0, -2, 1));
            int count = items.Length;
            View? chevron = null;
            if (count > 1)
            {
                chevron = new GlyphView(this, "down", palette.Accent) { ImportantForAccessibility = ImportantForAccessibility.No };
                app.AddView(chevron, new LinearLayout.LayoutParams(D(18), D(18)) { MarginEnd = D(8) });
                var total = Text(count.ToString(), 12, true, palette.Accent);
                total.ImportantForAccessibility = ImportantForAccessibility.No;
                app.AddView(total, new LinearLayout.LayoutParams(-2, -2));
                app.Foreground = Ripple(Color.Transparent, 12);
                app.Focusable = true;
                app.Click += (_, _) => { if (!replying) Pulse(app); };
            }
            section.AddView(app);
            bool concealed = state.HideProtectedPreviews && PackageLocked(group.Key);
            var stack = NotificationGroup.AddRows(section, app, chevron, label, items, expandedNotificationApps,
                item => NotificationRow(item, concealed), palette.Muted, glass, () => state.SystemPanelAnimations, () => !replying);
            UsePanelGlass(section, 22, stack);
            feed.AddView(section, new LinearLayout.LayoutParams(-1, -2) { BottomMargin = D(12) });
        }
        if (groups.Length > notificationAppLimit)
            feed.AddView(Action(Localize(Resource.String.ui_show_more), () => { notificationAppLimit += 20; RenderNotifications(); }, false));
    }
    private View NotificationRow(Conversation item, bool concealed)
    {
        var card = new NotificationSwipeRow(this, item.Dismissible, () => ConversationService.Dismiss(item.Key),
            () => Notice(Localize(Resource.String.ui_this_notification_stays_until_its_app_clears_it)), (view, _) => Pulse(view));
        card.SetMinimumHeight(D(48));
        card.SetPaddingRelative(D(38), D(4), D(4), D(7));
        card.Foreground = Ripple(Color.Transparent, 12);
        var title = Row();
        var subject = Text(concealed ? Localize(Resource.String.ui_protected_notification) : item.Title, 15, true);
        subject.SetMaxLines(2);
        subject.Ellipsize = Android.Text.TextUtils.TruncateAt.End;
        title.AddView(subject, new LinearLayout.LayoutParams(0, -2, 1));
        var posted = DateTimeOffset.FromUnixTimeMilliseconds(item.Time).ToLocalTime();
        var time = Text(posted.ToString(posted.Date == DateTime.Today ? "HH:mm" : "d MMM", UiCulture), 11, false, palette.Muted);
        time.SetPaddingRelative(D(8), 0, 0, 0);
        time.ContentDescription = posted.ToString("f", UiCulture);
        title.AddView(time);
        card.AddView(title);
        var text = Text(concealed ? Localize(Resource.String.ui_unlock_in_launcher_to_open) : item.Text, 13, false, palette.Muted);
        text.SetMaxLines(expanded.Contains(item.Key) ? 30 : 3);
        text.Ellipsize = Android.Text.TextUtils.TruncateAt.End;
        text.SetPadding(0, D(3), 0, D(3));
        if (concealed || item.Text.Length > 0)
            card.AddView(text);
        card.Click += (_, _) => OpenNotification(item);
        var actions = Row();
        if (!concealed && (item.Text.Length > 140 || item.Text.Contains('\n')))
            actions.AddView(Action(Localize(Resource.String.ui_expand_text), () => { expanded.Add(item.Key); text.SetMaxLines(30); }, false));
        if (ConversationService.CanReply(item.Key))
            actions.AddView(Action(Localize(Resource.String.ui_reply), () => Reply(item), false));
        if (item.Dismissible)
            actions.AddView(Action(Localize(Resource.String.ui_dismiss), () => ConversationService.Dismiss(item.Key), false));
        if (actions.ChildCount > 0)
            card.AddView(actions);
        return card;
    }
    private bool PackageLocked(string package) => new StateStore(this).Load().Apps.Any(p => p.Key.StartsWith(package + "/", StringComparison.Ordinal) && p.Value.BiometricLocked);
    private void Reply(Conversation item)
    {
        if (Locked || replying || shade is null || panel is null) return;
        if (PackageLocked(item.Package))
        {
            Close();
            Launch(new Intent(this, typeof(MainActivity)).PutExtra("system_panel_reply", item.Key));
            return;
        }

        var overlay = new FrameLayout(this) { Clickable = true };
        overlay.SetBackgroundColor(new Color(0, 0, 0, state.LiquidGlassCards ? 15 : 42));
        overlay.Click += (_, _) => CloseReply();
        var card = new NotificationReplyCard(this, palette, state.LiquidGlassCards, regular, bold, AppName(item.Package), item.Title,
            Action, value =>
            {
                if (Locked || !ConversationService.Reply(this, item, value)) return false;
                Notice(Localize(Resource.String.ui_reply_passed_to_the_app));
                return true;
            }, () => CloseReply());
        var width = Math.Min(D(374), shade.Width - D(32));
        overlay.AddView(card, new FrameLayout.LayoutParams(width, -2, GravityFlags.Center)
        {
            TopMargin = D(8), BottomMargin = D(8)
        });
        replyOverlay = overlay;
        replyCard = card;
        panel.ImportantForAccessibility = ImportantForAccessibility.NoHideDescendants;
        panel.DescendantFocusability = DescendantFocusability.BlockDescendants;
        shade.AddView(overlay, new FrameLayout.LayoutParams(-1, -1));
        if (OperatingSystem.IsAndroidVersionAtLeast(33) && liquidGlass is { } glass)
        {
            replyMaterial = glass.AddFloatingPanel(card, NotificationReplyCard.Radius, null);
        }
    }

    private void CloseReply(bool refresh = true)
    {
        if (replyOverlay is not { } overlay) return;
        replyCard?.HideKeyboard();
        replyMaterial?.Dispose();
        replyMaterial = null;
        shade?.RemoveView(overlay);
        replyCard = null;
        replyOverlay = null;
        if (panel is not null)
        {
            panel.ImportantForAccessibility = ImportantForAccessibility.Auto;
            panel.DescendantFocusability = DescendantFocusability.BeforeDescendants;
        }
        if (refresh) RenderNotifications();
    }

    private void BackFromPanel()
    {
        if (replying) CloseReply();
        else Close();
    }
    private void OpenNotification(Conversation item)
    {
        if (Locked)
            return;
        if (PackageLocked(item.Package))
        {
            Close();
            Launch(new Intent(this, typeof(MainActivity)).PutExtra("system_panel_notification", item.Key));
            return;
        }
        bool opened = ConversationService.TryOpenActivity(this, item);
        Close();
        if (opened)
            return;
        var intent = PackageManager?.GetLaunchIntentForPackage(item.Package);
        if (intent is not null)
            Launch(intent);
        else
            Notice(Localize(Resource.String.ui_this_app_cannot_be_opened));
    }
    private sealed class Back(System.Action close) : Java.Lang.Object, Android.Window.IOnBackInvokedCallback
    {
        public void OnBackInvoked() => close();
    }
    private void RenderMedia()
    {
        if (mediaHost is null || seeking)
            return;
        mediaHost.RemoveAllViews();
        progress = null;
        progressLabel = null;
        var controller = media?.Controller;
        if (controller is null)
            return;
        var metadata = controller.Metadata;
        var frame = new FrameLayout(this) { ClipToOutline = true };
        bool glass = UsePanelGlass(frame, 18);
        frame.Background = Bg(glass ? Color.Transparent : palette.Card, 18);
        var mediaAccent = glass ? palette.Accent : Color.ParseColor(ColorContrast.ForDarkSurface(state.Accent));
        var ink = glass ? palette.Text : Color.White;
        var card = Column();
        card.SetPadding(D(14), D(12), D(14), D(10));
        var top = Row();
        var art = metadata?.GetBitmap(MediaMetadata.MetadataKeyArt) ?? metadata?.GetBitmap(MediaMetadata.MetadataKeyAlbumArt);
        if (art is not null)
        {
            var image = new ImageView(this) { Alpha = glass ? .20f : .6f };
            image.SetImageBitmap(art);
            image.SetScaleType(ImageView.ScaleType.CenterCrop);
            frame.AddView(image, new FrameLayout.LayoutParams(-1, -1));
        }
        if (!glass)
            frame.AddView(new View(this) { Background = new ColorDrawable(new Color(0, 0, 0, 165)) }, new FrameLayout.LayoutParams(-1, -1));
        frame.AddView(card, new FrameLayout.LayoutParams(-1, -2));
        var labels = Column();
        labels.SetPadding(D(10), 0, 0, 0);
        var track = Text(metadata?.GetString(MediaMetadata.MetadataKeyTitle) ?? AppName(controller.PackageName ?? ""), 16, true, ink);
        track.SetSingleLine(true);
        track.Ellipsize = Android.Text.TextUtils.TruncateAt.End;
        labels.AddView(track);
        var artist = Text(metadata?.GetString(MediaMetadata.MetadataKeyArtist) ?? AppName(controller.PackageName ?? ""), 12, false, mediaAccent);
        artist.SetSingleLine(true);
        artist.Ellipsize = Android.Text.TextUtils.TruncateAt.End;
        labels.AddView(artist);
        top.AddView(labels, new LinearLayout.LayoutParams(0, -2, 1));
        card.AddView(top);
        card.Click += (_, _) => { Close(); if (PackageLocked(controller.PackageName ?? "")) { Launch(new Intent(this, typeof(MainActivity)).PutExtra("system_panel_player", controller.PackageName)); return; } try { if (controller.SessionActivity is { } activity) { activity.Send(); return; } } catch (PendingIntent.CanceledException) { } var launch = PackageManager?.GetLaunchIntentForPackage(controller.PackageName ?? ""); if (launch is not null) Launch(launch); };
        progress = new SeekBar(this) { Max = 1000, ContentDescription = Localize(Resource.String.ui_playback_position) };
        Tint(progress);
        progress.ProgressTintList = ColorStateList.ValueOf(mediaAccent);
        progress.ThumbTintList = ColorStateList.ValueOf(mediaAccent);
        card.AddView(progress, new LinearLayout.LayoutParams(-1, D(48)));
        progress.StartTrackingTouch += (_, _) => seeking = true;
        progress.StopTrackingTouch += (_, _) => { long duration = controller.Metadata?.GetLong(MediaMetadata.MetadataKeyDuration) ?? 0; if (duration > 0 && ((controller.PlaybackState?.Actions ?? 0) & PlaybackState.ActionSeekTo) != 0) controller.GetTransportControls()?.SeekTo(duration * progress!.Progress / 1000); seeking = false; Pulse(progress!); };
        progressLabel = Text("", 10, false, glass ? palette.Muted : new Color(205, 205, 205));
        card.AddView(progressLabel);
        var actions = Row();
        actions.SetGravity(GravityFlags.Center);
        foreach (var entry in new[] { ("previous", Localize(Resource.String.ui_previous_track), 0), (media!.Playing ? "pause" : "play", media.Playing ? Localize(Resource.String.ui_pause_playback) : Localize(Resource.String.ui_resume_playback), 1), ("next", Localize(Resource.String.ui_next_track), 2) })
        {
            long required = entry.Item3 == 0 ? PlaybackState.ActionSkipToPrevious : entry.Item3 == 2 ? PlaybackState.ActionSkipToNext : media.Playing ? PlaybackState.ActionPause | PlaybackState.ActionPlayPause : PlaybackState.ActionPlay | PlaybackState.ActionPlayPause;
            bool available = ((controller.PlaybackState?.Actions ?? 0) & required) != 0;
            var control = new FrameLayout(this) { ContentDescription = entry.Item2 + (available ? "" : Localize(Resource.String.ui_unavailable_for_this_player)), Enabled = available, Alpha = available ? 1 : .32f, Background = Ripple(new Color(ink.R, ink.G, ink.B, (byte)24), 24) };
            control.AddView(new GlyphView(this, entry.Item1, ink), new FrameLayout.LayoutParams(D(23), D(23), GravityFlags.Center));
            control.Click += (_, _) => { Pulse(control); try { var transport = controller.GetTransportControls(); if (entry.Item3 == 0) transport?.SkipToPrevious(); else if (entry.Item3 == 2) transport?.SkipToNext(); else if (media.Playing) transport?.Pause(); else transport?.Play(); } catch (Java.Lang.SecurityException) { Notice(Localize(Resource.String.ui_playback_control_unavailable)); } };
            var lp = new LinearLayout.LayoutParams(D(48), D(48));
            lp.SetMargins(D(8), 0, D(8), 0);
            actions.AddView(control, lp);
        }
        card.AddView(actions);
        mediaHost.AddView(frame, new LinearLayout.LayoutParams(-1, -2));
        UpdateProgress();
    }
    private void StartProgress()
    {
        progressTick = () => { if (!open || !Allowed) return; UpdateProgress(); handler.PostDelayed(progressTick!, 1000); };
        handler.PostDelayed(progressTick, 1000);
    }
    private void UpdateProgress()
    {
        if (progress is null || seeking)
            return;
        var c = media?.Controller;
        long duration = c?.Metadata?.GetLong(MediaMetadata.MetadataKeyDuration) ?? 0;
        var playback = c?.PlaybackState;
        long position = playback?.Position ?? 0;
        if (media?.Playing == true && playback is not null)
            position += (long)((SystemClock.ElapsedRealtime() - playback.LastPositionUpdateTime) * playback.PlaybackSpeed);
        position = Math.Clamp(position, 0, Math.Max(0, duration));
        progress.Progress = duration > 0 ? (int)(position * 1000 / duration) : 0;
        progress.Enabled = duration > 0 && ((playback?.Actions ?? 0) & PlaybackState.ActionSeekTo) != 0;
        if (progressLabel is not null)
            progressLabel.Text = TimeSpan.FromMilliseconds(position).ToString(@"m\:ss") + " / " + TimeSpan.FromMilliseconds(duration).ToString(@"m\:ss");
    }
    private void Launch(Intent intent)
    {
        if (Locked)
            return;
        try
        {
            intent.AddFlags(ActivityFlags.NewTask);
            StartActivity(intent);
        }
        catch (ActivityNotFoundException) { Notice(Localize(Resource.String.ui_this_control_is_unavailable_on_this_device)); }
        catch (Java.Lang.SecurityException) { Notice(Localize(Resource.String.ui_android_has_restricted_this_control)); }
    }
    private string AppName(string package)
    {
        try
        {
            return PackageManager!.GetApplicationLabel(PackageManager.GetApplicationInfo(package, 0));
        }
        catch (Android.Content.PM.PackageManager.NameNotFoundException) { return package; }
    }
    private void Notice(string message) => Toast.MakeText(this, message, ToastLength.Short)?.Show();
    private void Pulse(View view)
    {
        if (state.HapticFeedback == "Off" || Settings.System.GetInt(ContentResolver, "haptic_feedback_enabled", 1) == 0 || SystemClock.UptimeMillis() - lastPulse < 80)
            return;
        lastPulse = SystemClock.UptimeMillis();
        (view.RootView ?? view).PerformHapticFeedback(state.HapticFeedback == "Crisp" ? FeedbackConstants.ContextClick : FeedbackConstants.ClockTick);
    }
    private LinearLayout Column() => new(this) { Orientation = Orientation.Vertical };
    private LinearLayout Row()
    {
        var row = new LinearLayout(this) { Orientation = Orientation.Horizontal };
        row.SetGravity(GravityFlags.CenterVertical);
        return row;
    }
    private TextView Text(string value, float size = 14, bool strong = false, Color? color = null)
    {
        var text = new TextView(this) { Text = value, TextSize = size, Typeface = strong ? bold : regular, Gravity = GravityFlags.CenterVertical };
        text.SetTextColor(color ?? palette.Text);
        if (state.LiquidGlassCards) Com.Kevlog.Launcher.Glass.GlassInk.Watch(text);
        return text;
    }
    private TextView Action(string label, System.Action click, bool filled = true)
    {
        var view = Text(label, 12, true, palette.Accent);
        view.Gravity = GravityFlags.Center;
        view.SetMinHeight(D(44));
        view.SetPadding(D(10), D(4), D(10), D(4));
        view.Background = Ripple(filled ? palette.Panel : Color.Transparent, 12);
        view.Click += (_, _) => { Pulse(view); click(); };
        return view;
    }
    private bool UsePanelGlass(View view, int radius, NotificationGroup.StackDepth? stack = null)
    {
        if (!OperatingSystem.IsAndroidVersionAtLeast(33) || liquidGlass is null) return false;
        liquidGlass.AddRecycledPanel(view, radius, stack: stack);
        return true;
    }

    private RippleDrawable Ripple(Color color, int radius) => new(ColorStateList.ValueOf(new Color(palette.Accent.R, palette.Accent.G, palette.Accent.B, (byte)45)), Bg(color, radius), Bg(Color.White, radius));
    private GradientDrawable Bg(Color color, int radius)
    {
        var bg = new GradientDrawable();
        bg.SetColor(color);
        bg.SetCornerRadius(D(radius));
        return bg;
    }
    private void Tint(SeekBar seek)
    {
        seek.HapticFeedbackEnabled = false;
        seek.ProgressTintList = ColorStateList.ValueOf(palette.Accent);
        seek.ThumbTintList = ColorStateList.ValueOf(palette.Accent);
    }
    private sealed class Events(SystemPanelService owner) : BroadcastReceiver
    {
        public override void OnReceive(Context? context, Intent? intent)
        {
            if (intent is null)
                return;
            if (intent.Action == Intent.ActionBatteryChanged)
            {
                int scale = intent.GetIntExtra(BatteryManager.ExtraScale, 100);
                owner.percent = scale > 0 ? Math.Clamp(intent.GetIntExtra(BatteryManager.ExtraLevel, 0) * 100 / scale, 0, 100) : 0;
                owner.charging = intent.GetIntExtra(BatteryManager.ExtraPlugged, 0) != 0;
                owner.UpdateStatus();
                if (owner.open)
                    owner.Changed();
            }
            else if (intent.Action == Intent.ActionScreenOff)
            {
                owner.screenOn = false;
                owner.Close();
                owner.Remove(ref owner.strip);
                owner.Remove(ref owner.handle);
                owner.media?.Stop();
                owner.connections?.Stop();
            }
            else if (intent.Action is Intent.ActionScreenOn or Intent.ActionUserPresent)
            {
                owner.screenOn = true;
                owner.suspended = false;
                if (owner.state.SystemPanelStatus || owner.open)
                    owner.connections?.Start();
                if (owner.open)
                    owner.media?.Start();
                owner.UpdateStrip();
            }
            else if (intent.Action == "android.media.VOLUME_CHANGED_ACTION")
            {
                if (owner.volumeSlider is not null && owner.GetSystemService(AudioService) is AudioManager audio)
                    owner.volumeSlider.Progress = audio.GetStreamVolume(Android.Media.Stream.Music);
            }
            else
                owner.UpdateStatus();
        }
    }
    private sealed class HandleTouch(SystemPanelService owner) : Java.Lang.Object, View.IOnTouchListener
    {
        private float x, y; private bool moving;
        public bool OnTouch(View? v, MotionEvent? e)
        {
            if (e is null)
                return false;
            switch (e.ActionMasked)
            {
                case MotionEventActions.Down:
                    x = e.RawX;
                    y = e.RawY;
                    moving = false;
                    return true;
                case MotionEventActions.Move:
                    if (e.RawY - y > owner.D(28) && e.RawY - y > Math.Abs(e.RawX - x) * 1.5)
                    {
                        moving = true;
                    }
                    return true;
                case MotionEventActions.Up:
                    if (moving && e.RawY - y > owner.D(28))
                        owner.Show();
                    else if (!moving && Math.Abs(e.RawY - y) < owner.D(10) && Math.Abs(e.RawX - x) < owner.D(10))
                        v?.PerformClick();
                    return true;
                case MotionEventActions.Cancel:
                    return true;
            }
            return true;
        }
    }
    private sealed class CloseTouch(SystemPanelService owner) : Java.Lang.Object, View.IOnTouchListener
    {
        private float y; public bool OnTouch(View? v, MotionEvent? e)
        {
            if (e is null)
                return false;
            switch (e.ActionMasked)
            {
                case MotionEventActions.Down:
                    y = e.RawY;
                    return true;
                case MotionEventActions.Move:
                    if (owner.panel is not null)
                        owner.panel.TranslationY = Math.Min(0, e.RawY - y);
                    return true;
                case MotionEventActions.Up:
                    if (y - e.RawY > owner.D(40))
                        owner.Close();
                    else if (Math.Abs(e.RawY - y) < owner.D(8))
                        v?.PerformClick();
                    else if (owner.panel is not null)
                        owner.panel.TranslationY = 0;
                    return true;
                case MotionEventActions.Cancel:
                    if (owner.panel is not null)
                        owner.panel.TranslationY = 0;
                    return true;
            }
            return true;
        }
    }

    public static bool TryLockScreen()
    {
        if (!OperatingSystem.IsAndroidVersionAtLeast(28))
            return false;

        var service = current;

        if (service is null || service.dead)
            return false;

        try
        {
            return service.PerformGlobalAction(
                GlobalAction.LockScreen);
        }
        catch (Java.Lang.RuntimeException ex)
        {
            Android.Util.Log.Warn(
                "LauncherScreenLock",
                ex.ToString());

            return false;
        }
    }
}
