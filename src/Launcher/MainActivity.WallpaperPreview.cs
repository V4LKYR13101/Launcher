using Android.App;
using Android.Graphics;
using Android.Graphics.Drawables;
using Android.Views;
using Android.Widget;
using LauncherApp.UI;

namespace LauncherApp;

public partial class MainActivity
{
    private void ShowWallpaperPreview(Bitmap image, float zoom, float positionX, float positionY,
        Action<float, float, float> apply, Action cancel)
    {
        var dialog = new Dialog(this, Android.Resource.Style.ThemeMaterialNoActionBar);
        var screen = new FrameLayout(this);
        screen.SetBackgroundColor(palette.Base);
        var crop = new WallpaperCropView(this, image, zoom, positionX, positionY);
        screen.AddView(crop, new FrameLayout.LayoutParams(-1, -1));

        // The photo uses the same full-window viewport as Home. Only the
        // floating controls take account of the camera and navigation insets.
        var controls = new FrameLayout(this);
        controls.SetOnApplyWindowInsetsListener(new InsetListener());
        screen.AddView(controls, new FrameLayout.LayoutParams(-1, -1));
        const int radius = 24;
        var neutral = palette.Card;
        var fallback = state.LiquidGlassCards ? new Color(neutral.R, neutral.G, neutral.B, (byte)92) : neutral;
        var plate = new FrameLayout(this) { Background = Background(fallback, radius), ClipToOutline = true };
        var bar = Stack();
        bar.SetPaddingRelative(Dp(8), Dp(2), Dp(8), Dp(8));
        bar.SetGravity(GravityFlags.Center);
        var tools = Stack(true);
        tools.SetGravity(GravityFlags.CenterVertical);
        var decrease = Button("−", () => crop.StepZoom(.8f));
        decrease.Background = null;
        decrease.SetPadding(0, 0, 0, 0);
        decrease.TextSize = 22;
        decrease.ContentDescription = Localize(Resource.String.wallpaper_preview_zoom_out);
        var increase = Button("+", () => crop.StepZoom(1.25f));
        increase.Background = null;
        increase.SetPadding(0, 0, 0, 0);
        increase.TextSize = 22;
        increase.ContentDescription = Localize(Resource.String.wallpaper_preview_zoom_in);
        var amount = Text("", 13, true);
        amount.Gravity = GravityFlags.Center;
        tools.AddView(decrease, new LinearLayout.LayoutParams(Dp(48), Dp(48)));
        tools.AddView(amount, new LinearLayout.LayoutParams(0, -2, 1));
        tools.AddView(increase, new LinearLayout.LayoutParams(Dp(48), Dp(48)));
        bar.AddView(tools, Match());
        var actions = Stack(true);
        actions.SetGravity(GravityFlags.CenterVertical);
        var close = IconButton("close", Localize(Resource.String.ui_cancel), dialog.Cancel);
        actions.AddView(close, new LinearLayout.LayoutParams(Dp(48), Dp(48)));
        var reset = Button(Localize(Resource.String.ui_reset), crop.ResetFraming);
        reset.Background = null;
        bool accepted = false;
        var confirm = Button(Localize(Resource.String.wallpaper_apply), () =>
        {
            if (accepted) return;
            accepted = true;
            dialog.Dismiss();
            apply(crop.Zoom, crop.PositionX, crop.PositionY);
        }, filled: true);
        var accent = palette.Accent;
        confirm.BackgroundTintList = null;
        confirm.Background = Background(new Color(accent.R, accent.G, accent.B, (byte)230), 24);
        actions.AddView(reset, new LinearLayout.LayoutParams(0, -2, 1) { MarginEnd = Dp(4) });
        actions.AddView(confirm, new LinearLayout.LayoutParams(0, -2, 1) { MarginStart = Dp(4) });
        bar.AddView(actions, Match());
        plate.AddView(bar, new FrameLayout.LayoutParams(-1, -2));
        int controlsWidth = Math.Min(Dp(350), Math.Max(Dp(1), root.Width - Dp(32)));
        var placement = new FrameLayout.LayoutParams(controlsWidth, -2, GravityFlags.Bottom | GravityFlags.CenterHorizontal)
            { BottomMargin = Dp(12) };
        controls.AddView(plate, placement);
        controls.LayoutChange += (_, e) =>
        {
            int available = e.Right - e.Left - controls.PaddingLeft - controls.PaddingRight - Dp(32);
            int width = Math.Min(Dp(350), Math.Max(1, available));
            if (placement.Width == width) return;
            placement.Width = width;
            plate.LayoutParameters = placement;
        };
        (int Percent, bool Decrease, bool Increase) previous = (-1, false, false);
        void UpdateControls()
        {
            var next = (Percent: (int)Math.Round(100 * crop.Zoom), Decrease: crop.Zoom > 1, Increase: crop.Zoom < 5);
            if (next == previous) return;
            if (next.Percent != previous.Percent)
                amount.Text = Localize(Resource.String.wallpaper_preview_zoom_value, next.Percent);
            decrease.Enabled = next.Decrease;
            increase.Enabled = next.Increase;
            previous = next;
        }
        UpdateControls();
        crop.FramingChanged += UpdateControls;
        ShowWallpaperEditorWindow(dialog, screen, controls);
        BindWallpaperEditorGlass(dialog, crop, plate, radius);
        dialog.DismissEvent += (_, _) =>
        {
            crop.FramingChanged -= UpdateControls;
            if (!accepted) cancel();
        };
    }

    private void BindWallpaperEditorGlass(Dialog dialog, View backdrop, View plate, int radius)
    {
        if (!OperatingSystem.IsAndroidVersionAtLeast(33) || !state.LiquidGlassCards) return;
        IDisposable? lens = null;
        LiquidGlass? optics = null;
        void Attach()
        {
            if (!OperatingSystem.IsAndroidVersionAtLeast(33) || !dialog.IsShowing || optics is not null ||
                !plate.IsAttachedToWindow || !backdrop.IsAttachedToWindow || !backdrop.IsHardwareAccelerated ||
                plate.Width <= 0 || plate.Height <= 0 || backdrop.Width <= 0 || backdrop.Height <= 0)
                return;
            // Sample a separate wallpaper view so the controls are never part of the refraction.
            optics = new LiquidGlass(backdrop, palette);
            lens = optics.AddFloatingPanel(plate, radius, null);
            plate.LayoutChange -= LaidOut;
        }
        void LaidOut(object? sender, View.LayoutChangeEventArgs e) => Attach();
        plate.LayoutChange += LaidOut;
        plate.Post(Attach);
        dialog.DismissEvent += (_, _) =>
        {
            plate.LayoutChange -= LaidOut;
            lens?.Dispose();
            optics?.Dispose();
        };
    }

    private void ShowWallpaperEditorWindow(Dialog dialog, View screen, View controls, bool showSystemWallpaper = false,
        bool hideStatusBar = false)
    {
        dialog.SetContentView(screen);
        dialog.SetCanceledOnTouchOutside(false);
        var window = dialog.Window!;
        window.SetBackgroundDrawable(new ColorDrawable(Color.Transparent));
        window.ClearFlags(WindowManagerFlags.DimBehind);
        if (showSystemWallpaper)
            window.AddFlags(WindowManagerFlags.ShowWallpaper);
        if (OperatingSystem.IsAndroidVersionAtLeast(30) && !OperatingSystem.IsAndroidVersionAtLeast(35))
            window.SetDecorFitsSystemWindows(false);
        if (OperatingSystem.IsAndroidVersionAtLeast(28) && Window?.Attributes is { } home && window.Attributes is { } attributes)
        {
            attributes.LayoutInDisplayCutoutMode = home.LayoutInDisplayCutoutMode;
            window.Attributes = attributes;
        }
#pragma warning disable CA1422 // The Android 7–14 window needs explicit transparent system bars.
        if (!OperatingSystem.IsAndroidVersionAtLeast(35))
        {
            window.SetStatusBarColor(Color.Transparent);
            window.SetNavigationBarColor(Color.Transparent);
            if (!OperatingSystem.IsAndroidVersionAtLeast(30) && Window is { } launcher)
                window.DecorView.SystemUiFlags = launcher.DecorView.SystemUiFlags;
        }
#pragma warning restore CA1422
        dialog.Show();
        window.DecorView.SetPadding(0, 0, 0, 0);
        window.SetLayout(-1, -1);
        if (OperatingSystem.IsAndroidVersionAtLeast(30) && window.InsetsController is { } bars)
        {
            bars.SetSystemBarsAppearance(palette.Light ? 24 : 0, 24);
            if (hideStatusBar) bars.Hide(WindowInsets.Type.StatusBars());
        }
        controls.RequestApplyInsets();
        TrackOpenSheet(dialog);
    }
}
