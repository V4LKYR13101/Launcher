using Android.Content;
using Android.Graphics;
using Android.Graphics.Drawables;
using Android.Provider;
using Android.Views;
using Android.Widget;
using LauncherApp.Services;
using LauncherApp.UI;

namespace LauncherApp;

public partial class MainActivity
{
    private void AddHomeControlShortcuts()
    {
        if (state.HomeControlEdgeSwipes)
        {
            if (!capturingStudioHome) AddHomeControlSwipeAreas();
            return;
        }
        AddHomeControl(Resource.String.ui_volume, "speaker-high", GravityFlags.Right, ShowEdgeVolume);
        AddHomeControl(Resource.String.ui_screen_brightness, "sun", GravityFlags.Left, ShowEdgeBrightness);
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
        Gap(content, 16);
        bool local = UsesLauncherBrightness;
        var brightness = AddBrightnessBar(content, HomeBrightnessLabel(local));
        brightness.Progress = ReadHomeBrightness();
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
            SetHomeBrightness(e.Progress, local);
            SetWindowLevel(dialog.Window, launcherBrightness);
            follow.Visibility = launcherBrightness.HasValue ? ViewStates.Visible : ViewStates.Gone;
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

    private bool UsesLauncherBrightness => !Settings.System.CanWrite(this) ||
        Settings.System.GetInt(ContentResolver, Settings.System.ScreenBrightnessMode, 0) == 1;

    private string HomeBrightnessLabel(bool local) =>
        Localize(local ? Resource.String.home_launcher_brightness : Resource.String.ui_screen_brightness);

    private int ReadHomeBrightness() => Math.Clamp(launcherBrightness ??
        Settings.System.GetInt(ContentResolver, Settings.System.ScreenBrightness, 128), 1, 255);

    private void SetHomeBrightness(int progress, bool local)
    {
        int level = Math.Clamp(progress, 1, 255);
        if (!local && WriteDeviceLevel(level, false)) return;
        launcherBrightness = level;
        SetWindowLevel(Window, level);
    }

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

    private static Color WithBrightnessAlpha(Color color, byte alpha) => new(color.R, color.G, color.B, alpha);

    private SeekBar AddBrightnessBar(LinearLayout parent, string label)
    {
        const int corner = 17;
        const int max = 255;
        var track = new FrameLayout(this)
        {
            Background = Background(WithBrightnessAlpha(palette.Panel, state.LiquidGlassCards ? (byte)142 : (byte)255), corner),
            ClipToOutline = true
        };
        var fill = new BrightnessFillOutline(Dp(corner));
        var emptyValue = AddInk(palette.Text, out var empty);
        var tint = AccentGlowDrawable.Blend(palette.Accent, palette.Text, .46f);
        var shade = AccentGlowDrawable.Blend(tint, palette.Sheet, .12f);
        var inkOnFill = Launcher.Core.ColorContrast.UseDarkText($"#{shade.R:X2}{shade.G:X2}{shade.B:X2}") ? Color.Black : Color.White;
        var fullValue = AddInk(inkOnFill, out var full);
        byte fillAlpha = state.LiquidGlassCards ? (byte)165 : (byte)255;
        full.Background = new GradientDrawable(GradientDrawable.Orientation.TlBr,
            [WithBrightnessAlpha(tint, fillAlpha).ToArgb(), WithBrightnessAlpha(shade, fillAlpha).ToArgb()]);
        full.OutlineProvider = fill;
        full.ClipToOutline = true;
        track.AddView(empty);
        track.AddView(full);
        var slider = new SeekBar(this)
        {
            Max = max, ContentDescription = label,
            Background = null, ProgressDrawable = null
        };
        slider.SetThumb(null);
        slider.SetPadding(0, 0, 0, 0);
        slider.Foreground = new RippleDrawable(Android.Content.Res.ColorStateList.ValueOf(WithBrightnessAlpha(palette.Text, 36)),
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
            row.AddView(VolumeIcon("sun", ink), new LinearLayout.LayoutParams(Dp(19), Dp(19)) { MarginStart = Dp(8) });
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

    private sealed class BrightnessFillOutline(float radius) : ViewOutlineProvider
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
}
