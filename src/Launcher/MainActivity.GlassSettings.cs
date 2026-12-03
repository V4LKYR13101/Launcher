using System.Runtime.Versioning;
using Android.Content.Res;
using Android.Graphics;
using Android.Graphics.Drawables;
using Android.Views;
using Android.Widget;
using Launcher.Core;
using LauncherApp.UI;

namespace LauncherApp;

public partial class MainActivity
{
    [SupportedOSPlatform("android33.0")]
    private void ShowGlassSettings()
    {
        GlassAppearance draft = state.GlassAppearance;
        LiquidGlass previewGlass = null!;
        Sheet(Localize(Resource.String.glass_title), (panel, _) =>
        {
            var preview = CreateGlassPreview(out previewGlass);
            panel.AddView(preview, Match(Dp(116)));
            Gap(panel, 12);

            var edge = AddSlider(Resource.String.glass_edge_depth, GlassAppearance.MaxStrength, draft.EdgeDepth,
                value => draft with { EdgeDepth = value });
            var blur = AddSlider(Resource.String.glass_interior_blur, GlassAppearance.MaxBlur, draft.InteriorBlur,
                value => draft with { InteriorBlur = value });
            var colour = AddSlider(Resource.String.glass_colour_distortion, GlassAppearance.MaxStrength, draft.ColourDistortion,
                value => draft with { ColourDistortion = value });
            var tint = AddSlider(Resource.String.glass_background_tint, GlassAppearance.MaxStrength, draft.BackgroundTint,
                value => draft with { BackgroundTint = value });

            panel.AddView(Button(Localize(Resource.String.glass_reset_defaults), () =>
            {
                var defaults = GlassAppearance.Default;
                edge.Progress = defaults.EdgeDepth;
                blur.Progress = defaults.InteriorBlur;
                colour.Progress = defaults.ColourDistortion;
                tint.Progress = defaults.BackgroundTint;
            }), Match());

            SeekBar AddSlider(int labelId, int max, int initial, Func<int, GlassAppearance> change)
            {
                string label = Localize(labelId);
                var heading = Stack(true);
                var name = Text(label, 14, true);
                heading.AddView(name, new LinearLayout.LayoutParams(0, -2, 1));
                var amount = Text(Percent(initial), 13, color: palette.Muted);
                amount.ImportantForAccessibility = ImportantForAccessibility.No;
                heading.AddView(amount, new LinearLayout.LayoutParams(-2, -2));
                panel.AddView(heading, Match());
                var slider = new SeekBar(this)
                {
                    Max = max, Progress = initial, ContentDescription = label, HapticFeedbackEnabled = false,
                    ProgressTintList = ColorStateList.ValueOf(palette.Action),
                    ThumbTintList = ColorStateList.ValueOf(palette.Action)
                };
                slider.ProgressChanged += (_, e) =>
                {
                    amount.Text = Percent(e.Progress);
                    draft = change(e.Progress);
                    previewGlass.SetAppearance(draft);
                };
                slider.StopTrackingTouch += (_, _) => Haptic(slider, HapticCue.Selection);
                panel.AddView(slider, Match(Dp(48)));
                return slider;
            }

            string Percent(int value) => (value / 100d).ToString("P0", UiCulture);
        }, (footer, dialog) => DialogActions(footer,
            (Localize(Resource.String.ui_cancel), dialog.Dismiss),
            (Localize(Resource.String.ui_save), () =>
            {
                dialog.Dismiss();
                if (draft == state.GlassAppearance) return;
                state.GlassAppearance = draft;
                Save();
                Render();
            })));
    }

    [SupportedOSPlatform("android33.0")]
    private FrameLayout CreateGlassPreview(out LiquidGlass glass)
    {
        const int width = 448, height = 144;
        var backdrop = Bitmap.CreateBitmap(width, height, Bitmap.Config.Argb8888!)!;
        using (var canvas = new Canvas(backdrop))
        using (var brush = new Paint(PaintFlags.AntiAlias))
        using (var sky = new LinearGradient(0, height, width, 0,
            [Color.Rgb(22, 39, 64).ToArgb(), Color.Rgb(48, 110, 128).ToArgb(), Color.Rgb(114, 92, 152).ToArgb(), Color.Rgb(228, 163, 125).ToArgb()],
            [0f, .38f, .66f, 1f], Shader.TileMode.Clamp!))
        {
            brush.SetShader(sky);
            canvas.DrawRect(0, 0, width, height, brush);
            brush.SetShader(null);
            for (int x = -height; x < width + height; x += 23)
            {
                brush.Color = new Color(248, 239, 222, 148);
                brush.StrokeWidth = 2;
                canvas.DrawLine(x, 0, x + height * .85f, height, brush);
                brush.Color = new Color(13, 27, 50, 92);
                brush.StrokeWidth = 5;
                canvas.DrawLine(x + 5, 0, x + 5 + height * .85f, height, brush);
            }
        }
        var preview = new FrameLayout(this) { ImportantForAccessibility = ImportantForAccessibility.NoHideDescendants };
        glass = new LiquidGlass(preview, palette);
        glass.SetWallpaper(backdrop, 0, true, preview);
        var surface = Background(palette.Base, 18);
        preview.Background = new LayerDrawable([surface, new LauncherWallpaperDrawable(backdrop), glass]);
        preview.OutlineProvider = ViewOutlineProvider.Background;
        preview.ClipToOutline = true;
        var lens = new View(this);
        preview.AddView(lens, new FrameLayout.LayoutParams(-1, -1) { LeftMargin = Dp(34), RightMargin = Dp(34), TopMargin = Dp(20), BottomMargin = Dp(20) });
        glass.AddPanel(lens, 22);
        return preview;
    }
}
