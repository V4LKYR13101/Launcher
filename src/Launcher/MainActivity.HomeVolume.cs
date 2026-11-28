using Android.App;
using Android.Content;
using Android.Graphics;
using Android.Graphics.Drawables;
using Android.Media;
using Android.Media.Session;
using Android.OS;
using Android.Provider;
using Android.Views;
using Android.Widget;
using LauncherApp.Services;
using LauncherApp.UI;
using Stream = Android.Media.Stream;

namespace LauncherApp;

public partial class MainActivity
{
    private const string SoundAssistantPackage = "com.samsung.android.soundassistant";
    private Dialog? homeVolumeSheet;

    private void AddHomeVolumeShortcut()
    {
        AddHomeControl(Resource.String.ui_volume, "speaker-high", GravityFlags.Right, ShowHomeVolume);
        AddHomeControl(Resource.String.home_display_connections, "sliders-horizontal", GravityFlags.Left, ShowHomeConnections);
    }

    private void AddHomeControl(int label, string glyph, GravityFlags side, Action open)
    {
        var button = new FrameLayout(this)
        {
            ContentDescription = Localize(label),
            Focusable = true
        };
        var plate = AddFavoritePlate(button, persistent: true);
        var speaker = VolumeIcon(glyph, FavoriteIconInk);
        plate.AddView(speaker, new FrameLayout.LayoutParams(Dp(22), Dp(22), GravityFlags.Center));
        button.Click += (_, _) => open();
        scene.AddView(button, new FrameLayout.LayoutParams(Dp(48), Dp(48),
            GravityFlags.Top | side) { TopMargin = Dp(8), RightMargin = Dp(8), LeftMargin = Dp(8) });
    }

    private void ShowHomeConnections()
    {
        var dialog = new TouchGlowDialog(this, Resource.Style.VolumeGlassDialog);
        var card = new ScrollView(this) { Background = Background(palette.Sheet, 28), ClipToOutline = true };
        var content = Stack();
        content.SetPadding(Dp(20), Dp(20), Dp(20), Dp(16));
        card.AddView(content);
        content.AddView(Text(Localize(Resource.String.home_display_connections), 22, true));
        var system = ContentResolver;
        bool allowed = Android.Provider.Settings.System.CanWrite(this);
        bool adaptive = Android.Provider.Settings.System.GetInt(system, Android.Provider.Settings.System.ScreenBrightnessMode, 0) == 1;
        Gap(content, 16);
        bool local = !allowed || adaptive;
        var brightness = AddLevelBar(content, Localize(local ? Resource.String.home_launcher_brightness : Resource.String.ui_screen_brightness), "sun", 255, false);
        int systemValue = Android.Provider.Settings.System.GetInt(system, Android.Provider.Settings.System.ScreenBrightness, 128);
        brightness.Progress = local ? launcherBrightness ?? systemValue : systemValue;
        var brightnessActions = Stack(true);
        brightnessActions.SetGravity(GravityFlags.End);
        var follow = Button(Localize(Resource.String.home_brightness_follow), () =>
        {
            launcherBrightness = null;
            SetWindowLevel(Window, null);
            SetWindowLevel(dialog.Window, null);
            dialog.Dismiss();
        });
        follow.Visibility = launcherBrightness.HasValue ? ViewStates.Visible : ViewStates.Gone;
        brightnessActions.AddView(follow);
        brightness.ProgressChanged += (_, e) =>
        {
            if (!e.FromUser) return;
            int level = Math.Clamp(e.Progress, 1, 255);
            if (!local && WriteDeviceLevel(level, false)) return;
            launcherBrightness = level;
            SetWindowLevel(Window, level);
            SetWindowLevel(dialog.Window, level);
            follow.Visibility = ViewStates.Visible;
        };
        if (local)
            content.AddView(Button(Localize(Resource.String.home_manual_device_brightness), () =>
            {
                int level = Math.Max(1, brightness.Progress);
                dialog.Dismiss();
                if (Android.Provider.Settings.System.CanWrite(this)) WriteDeviceLevel(level, true);
                else
                {
                    pendingDeviceBrightness = level;
                    OpenIntent(new Intent(Android.Provider.Settings.ActionManageWriteSettings, Android.Net.Uri.Parse("package:" + PackageName)));
                }
            }), Match());
        brightnessActions.AddView(IconButton("sun", Localize(Resource.String.ui_display_settings), () =>
        {
            dialog.Dismiss();
            OpenIntent(new Intent(Android.Provider.Settings.ActionDisplaySettings));
        }));
        content.AddView(brightnessActions, Match());
        content.AddView(QuickControlGrid(dialog), Match());
        Gap(content, 8);
        content.AddView(Button(Localize(Resource.String.ui_done), dialog.Dismiss, true), Match());
        ShowFloatingGlassDialog(dialog, card, 28);

    }

    private int? launcherBrightness, pendingDeviceBrightness;

    private static void SetWindowLevel(Window? window, int? level)
    {
        if (window?.Attributes is not { } attributes) return;
        attributes.ScreenBrightness = level.HasValue ? Math.Clamp(level.Value, 1, 255) / 255f : -1f;
        window.Attributes = attributes;
    }

    private bool WriteDeviceLevel(int level, bool manual)
    {
        try
        {
            if (manual && !Android.Provider.Settings.System.PutInt(ContentResolver, Android.Provider.Settings.System.ScreenBrightnessMode, 0)) return false;
            if (!Android.Provider.Settings.System.PutInt(ContentResolver, Android.Provider.Settings.System.ScreenBrightness, level)) return false;
            if (launcherBrightness.HasValue)
            {
                launcherBrightness = null;
                SetWindowLevel(Window, null);
            }
            return true;
        }
        catch (Java.Lang.SecurityException) { return false; }
    }

    private ImageView VolumeIcon(string glyph, Color ink)
    {
        var icon = BuiltinIcons.Get(this, "builtin:phosphor-light", glyph);
        icon?.SetInk(ink);
        var view = new ImageView(this) { ImportantForAccessibility = ImportantForAccessibility.No };
        view.SetImageDrawable(icon);
        return view;
    }

    private void ShowHomeVolume()
    {
        if (!IsWallpaperHome || homeVolumeSheet?.IsShowing == true ||
            GetSystemService(AudioService) is not AudioManager audio)
            return;

        var dialog = new TouchGlowDialog(this, Resource.Style.VolumeGlassDialog);
        const int radius = 28;
        var neutral = palette.Light ? new Color(242, 242, 242) : new Color(32, 32, 32);
        var card = new ScrollView(this)
        {
            VerticalScrollBarEnabled = false, OverScrollMode = OverScrollMode.IfContentScrolls,
            Clickable = true, ClipToOutline = true,
            Background = Background(state.LiquidGlassCards ? WithVolumeAlpha(neutral, 160) : neutral, radius, palette.Divider)
        };
        var content = Stack();
        content.SetPadding(Dp(20), Dp(22), Dp(20), Dp(18));
        card.AddView(content);

        var header = Stack(true);
        header.SetGravity(GravityFlags.CenterVertical);
        var output = Stack();
        output.AddView(Text(Localize(Resource.String.ui_home_volume_output), 12, color: palette.Text), Match());
        Gap(output, 4);
        var router = GetSystemService(MediaRouterService) as MediaRouter;
        var route = Text("", 25, true);
        route.SetMaxLines(2);
        route.Ellipsize = Android.Text.TextUtils.TruncateAt.End;
        if (OperatingSystem.IsAndroidVersionAtLeast(28))
            route.AccessibilityHeading = true;
        output.AddView(route, Match());
        header.AddView(output, new LinearLayout.LayoutParams(0, -2, 1));
        var badge = new FrameLayout(this) { Background = Background(WithVolumeAlpha(palette.Accent, 30), 24, WithVolumeAlpha(palette.Accent, 72)) };
        header.AddView(badge, new LinearLayout.LayoutParams(Dp(46), Dp(46)) { MarginStart = Dp(12) });
        content.AddView(header, Match());
        SectionCaption(content, Localize(Resource.String.ui_home_volume_channels));

        var rows = new List<Action>();
        bool restrictionShown = false;
        bool fixedVolume = audio.IsVolumeFixed;
        if (fixedVolume)
            Paragraph(Localize(Resource.String.ui_home_volume_fixed), content);
        AddRow(Stream.Music, Resource.String.ui_home_volume_media, "music-note");
        AddRow(Stream.VoiceCall, Resource.String.ui_home_volume_call, "phone");
        AddRow(Stream.Ring, Resource.String.ui_home_volume_ring, "bell-ringing");
        AddRow(Stream.Notification, Resource.String.ui_notifications, "bell");
        AddRow(Stream.Alarm, Resource.String.ui_home_volume_alarm, "alarm");

        var activeApps = Stack();
        content.AddView(activeApps, Match());
        if (string.Equals(Build.Manufacturer, "samsung", StringComparison.OrdinalIgnoreCase) &&
            PackageManager?.GetLaunchIntentForPackage(SoundAssistantPackage) is { } assistant)
        {
            content.AddView(Button(Localize(Resource.String.ui_home_volume_per_app),
                () => OpenVolumeDestination(dialog, assistant)), Match());
        }

        var captions = new Intent("com.android.settings.action.live_caption");
        if (PackageManager is { } packages && captions.ResolveActivity(packages) is not null)
        {
            var captionButton = Stack(true);
            captionButton.SetGravity(GravityFlags.Center);
            captionButton.AddView(VolumeIcon("subtitles", palette.Text), new LinearLayout.LayoutParams(Dp(20), Dp(20)));
            captionButton.AddView(Text(Localize(Resource.String.ui_home_volume_captions), 12, true),
                new LinearLayout.LayoutParams(-2, -2) { MarginStart = Dp(7) });
            TouchFeedback(captionButton, 20);
            captionButton.Click += (_, _) => OpenVolumeDestination(dialog, captions);
            content.AddView(captionButton, new LinearLayout.LayoutParams(-2, Dp(48)) { Gravity = GravityFlags.CenterHorizontal });
        }

        Gap(content, 10);
        content.AddView(new View(this) { Background = new ColorDrawable(palette.Divider) }, Match(Dp(1)));
        Gap(content, 14);
        var actions = Stack(true);
        var settings = Button(Localize(Resource.String.ui_settings),
            () => OpenVolumeDestination(dialog, new Intent(Settings.ActionSoundSettings)));
        settings.ContentDescription = Localize(Resource.String.ui_home_volume_system);
        settings.Background = Background(Color.Transparent, 24, palette.Divider);
        var done = Button(Localize(Resource.String.ui_done), dialog.Dismiss, filled: true);
        done.Background = Background(palette.Accent, 24);
        settings.SetMinimumWidth(Dp(94));
        done.SetMinimumWidth(Dp(94));
        actions.AddView(settings);
        actions.AddView(new Space(this), new LinearLayout.LayoutParams(0, 1, 1));
        actions.AddView(done);
        content.AddView(actions, Match());

        string? routeGlyph = null;
        string[] activePackages = [];
        void ReadBack()
        {
            var selected = router?.GetSelectedRoute(MediaRouteType.LiveAudio);
            string name = selected?.Name ?? Localize(Resource.String.ui_home_volume_phone);
            if (route.Text != name) route.Text = name;
            string glyph = selected?.DeviceType switch
            {
                MediaRouterDeviceType.Bluetooth => "bluetooth-connected",
                MediaRouterDeviceType.Tv => "monitor",
                _ => "speaker-high"
            };
            if (glyph != routeGlyph)
            {
                routeGlyph = glyph;
                badge.RemoveAllViews();
                badge.AddView(VolumeIcon(glyph, palette.Accent), new FrameLayout.LayoutParams(Dp(25), Dp(25), GravityFlags.Center));
            }
            var playing = media.Candidates.Where(c => c.PlaybackState?.State is PlaybackStateCode.Playing or PlaybackStateCode.Buffering)
                .Select(c => c.PackageName!).Distinct().ToArray();
            if (!activePackages.SequenceEqual(playing))
            {
                activePackages = playing;
                activeApps.RemoveAllViews();
                if (playing.Length > 0)
                    SectionCaption(activeApps, Localize(Resource.String.ui_home_volume_apps));
                foreach (var package in playing)
                {
                    var app = Stack(true);
                    app.SetGravity(GravityFlags.CenterVertical);
                    app.AddView(VolumeIcon("waveform", palette.Accent), new LinearLayout.LayoutParams(Dp(20), Dp(20)));
                    app.AddView(Text(PackageLabel(package), 14, true), new LinearLayout.LayoutParams(-2, -2) { MarginStart = Dp(10) });
                    activeApps.AddView(app, Match(Dp(44)));
                }
            }
            foreach (var read in rows) read();
        }

        ReadBack();
        homeVolumeSheet = dialog;
        ShowFloatingGlassDialog(dialog, card, radius);
        var refreshHandler = new Handler(Looper.MainLooper!);
        void Refresh()
        {
            if (!resumed || !IsWallpaperHome) dialog.Dismiss();
            if (!dialog.IsShowing) return;
            ReadBack();
            refreshHandler.PostDelayed(Refresh, 350);
        }
        dialog.DismissEvent += (_, _) =>
        {
            refreshHandler.RemoveCallbacksAndMessages(null);
            refreshHandler.Dispose();
            if (ReferenceEquals(homeVolumeSheet, dialog)) homeVolumeSheet = null;
        };
        refreshHandler.PostDelayed(Refresh, 350);

        void AddRow(Stream stream, int title, string glyph)
        {
            int min = OperatingSystem.IsAndroidVersionAtLeast(28) ? audio.GetStreamMinVolume(stream) : 0;
            int max = audio.GetStreamMaxVolume(stream);
            if (max <= min) return;
            var slider = AddLevelBar(content, Localize(title), glyph, max, fixedVolume);
            rows.Add(() => slider.Progress = Math.Clamp(audio.GetStreamVolume(stream), min, max));
            slider.ProgressChanged += (_, e) =>
            {
                if (!e.FromUser || !dialog.IsShowing || !resumed || !IsWallpaperHome) return;
                try
                {
                    audio.SetStreamVolume(stream, Math.Max(min, e.Progress), VolumeNotificationFlags.RemoveSoundAndVibrate);
                }
                catch (Java.Lang.SecurityException)
                {
                    if (!restrictionShown) Toast(Localize(Resource.String.ui_home_volume_restricted));
                    restrictionShown = true;
                }
                // Android can clamp a change or move a linked stream at the same time.
                foreach (var read in rows) read();
            };
        }
    }

    private static Color WithVolumeAlpha(Color color, byte alpha) => new(color.R, color.G, color.B, alpha);


    private SeekBar AddLevelBar(LinearLayout parent, string label, string glyph, int max, bool readOnly)
    {
        const int corner = 17;
        var track = new FrameLayout(this)
        {
            Background = Background(WithVolumeAlpha(palette.Panel, state.LiquidGlassCards ? (byte)142 : (byte)255), corner),
            ClipToOutline = true, Alpha = readOnly ? .7f : 1f
        };
        var fill = new VolumeFillOutline(Dp(corner));
        var emptyValue = AddInk(palette.Text, out var empty);
        var tint = AccentGlowDrawable.Blend(palette.Accent, palette.Text, .46f);
        var shade = AccentGlowDrawable.Blend(tint, palette.Sheet, .12f);
        var inkOnFill = Launcher.Core.ColorContrast.UseDarkText($"#{shade.R:X2}{shade.G:X2}{shade.B:X2}") ? Color.Black : Color.White;
        var fullValue = AddInk(inkOnFill, out var full);
        byte fillAlpha = state.LiquidGlassCards ? (byte)165 : (byte)255;
        full.Background = new GradientDrawable(GradientDrawable.Orientation.TlBr,
            [WithVolumeAlpha(tint, fillAlpha).ToArgb(), WithVolumeAlpha(shade, fillAlpha).ToArgb()]);
        full.OutlineProvider = fill;
        full.ClipToOutline = true;
        track.AddView(empty);
        track.AddView(full);
        var slider = new SeekBar(this)
        {
            Max = max, Enabled = !readOnly, ContentDescription = label,
            Background = null, ProgressDrawable = null
        };
        slider.SetThumb(null);
        slider.SetPadding(0, 0, 0, 0);
        slider.Foreground = new RippleDrawable(Android.Content.Res.ColorStateList.ValueOf(WithVolumeAlpha(palette.Text, 36)),
            null, Background(Color.White, corner));
        track.AddView(slider, new FrameLayout.LayoutParams(-1, -1));
        var layout = Match(Math.Max(Dp(51), Dp(22 * FontScale + 22)));
        layout.BottomMargin = Dp(7);
        parent.AddView(track, layout);
        Update();
        slider.ProgressChanged += (_, _) => Update();
        return slider;

        TextView AddInk(Color ink, out LinearLayout row)
        {
            row = Stack(true);
            row.ImportantForAccessibility = ImportantForAccessibility.NoHideDescendants;
            row.SetGravity(GravityFlags.CenterVertical);
            row.SetPaddingRelative(Dp(15), 0, Dp(13), 0);
            var name = Text(label, 15, true, ink);
            name.SetSingleLine(true);
            name.Ellipsize = Android.Text.TextUtils.TruncateAt.End;
            row.AddView(name, new LinearLayout.LayoutParams(0, -2, 1));
            var value = Text("", 13, true, ink);
            row.AddView(value);
            row.AddView(VolumeIcon(glyph, ink), new LinearLayout.LayoutParams(Dp(19), Dp(19)) { MarginStart = Dp(8) });
            return value;
        }

        void Update()
        {
            fill.Fraction = slider.Progress / (float)max;
            full.InvalidateOutline();
            string percent = fill.Fraction.ToString("P0", UiCulture);
            emptyValue.Text = fullValue.Text = percent;
            if (OperatingSystem.IsAndroidVersionAtLeast(30)) slider.StateDescription = percent;
        }
    }

    private sealed class VolumeFillOutline(float radius) : ViewOutlineProvider
    {
        public float Fraction { get; set; }

        public override void GetOutline(View? view, Outline? outline)
        {
            if (view is null || outline is null) return;
            int width = (int)Math.Round(view.Width * Fraction);
            int left = view.LayoutDirection == LayoutDirection.Rtl ? view.Width - width : 0;
            outline.SetRoundRect(left, 0, left + width, view.Height, radius);
        }
    }

    private void OpenVolumeDestination(Dialog dialog, Intent intent)
    {
        dialog.Dismiss();
        try { StartActivity(intent); }
        catch (ActivityNotFoundException)
        {
            OpenIntent(new Intent(Settings.ActionSoundSettings));
        }
        catch (Java.Lang.SecurityException)
        {
            OpenIntent(new Intent(Settings.ActionSoundSettings));
        }
    }
}
