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
        Func<bool> validBackground = () => true;
        Sheet(Localize(Resource.String.glass_title), (panel, _) =>
        {
            var resetBackground = AddGlassBackground(panel, draft, (colour, opacity) =>
            {
                draft = colour is null ? draft.ResetBackground() : draft with { BackgroundColour = colour, BackgroundOpacity = opacity };
                previewGlass.SetAppearance(draft);
            }, out validBackground);
            Gap(panel, 8);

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
                resetBackground();
                edge.Progress = defaults.EdgeDepth;
                blur.Progress = defaults.InteriorBlur;
                colour.Progress = defaults.ColourDistortion;
                tint.Progress = defaults.BackgroundTint;
            }), Match());

            SeekBar AddSlider(int labelId, int max, int initial, Func<int, GlassAppearance> change)
                => GlassSlider(panel, labelId, max, initial, value =>
                {
                    draft = change(value);
                    previewGlass.SetAppearance(draft);
                });
        }, (footer, dialog) => DialogActions(footer,
            (Localize(Resource.String.ui_cancel), dialog.Dismiss),
            (Localize(Resource.String.ui_save), () =>
            {
                if (!validBackground()) return;
                dialog.Dismiss();
                if (draft == state.GlassAppearance) return;
                state.GlassAppearance = draft;
                Save();
                Render();
            })), fixedHeader: (header, _) =>
            header.AddView(CreateGlassPreview(out previewGlass), Match(Dp(80))));
    }

    private SeekBar GlassSlider(LinearLayout panel, int labelId, int max, int initial, Action<int> change)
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
            change(e.Progress);
        };
        slider.StopTrackingTouch += (_, _) => Haptic(slider, HapticCue.Selection);
        panel.AddView(slider, Match(Dp(48)));
        return slider;
        string Percent(int value) => (value / 100d).ToString("P0", UiCulture);
    }

    [SupportedOSPlatform("android33.0")]
    private Action AddGlassBackground(LinearLayout panel, GlassAppearance initial, Action<string?, int> change, out Func<bool> validate)
    {
        string title = Localize(Resource.String.glass_background_colour);
        string automatic = Localize(Resource.String.glass_automatic);
        var row = Stack(true);
        row.SetGravity(GravityFlags.CenterVertical);
        row.SetPadding(Dp(12), Dp(8), Dp(12), Dp(8));
        row.SetMinimumHeight(Dp(52));
        row.Background = Background(Color.Transparent, 12, palette.Divider);
        TouchFeedback(row);
        var swatch = new View(this);
        row.AddView(swatch, new LinearLayout.LayoutParams(Dp(26), Dp(26)));
        var labels = Stack();
        labels.ImportantForAccessibility = ImportantForAccessibility.NoHideDescendants;
        labels.SetPadding(Dp(12), 0, Dp(8), 0);
        labels.AddView(Text(title, 14, true));
        var detail = Text("", 13, color: palette.Muted);
        labels.AddView(detail);
        row.AddView(labels, new LinearLayout.LayoutParams(0, -2, 1));
        var arrow = new GlyphView(this, "chevron", palette.Muted);
        row.AddView(arrow, new LinearLayout.LayoutParams(Dp(20), Dp(20)));
        panel.AddView(row, Match());

        var editor = Stack();
        panel.AddView(editor, Match());
        Gap(editor, 8);
        var plane = new ColourPlane(this);
        editor.AddView(plane, Match(Dp(104)));
        var hue = new SeekBar(this) { Max = 359, ContentDescription = Localize(Resource.String.glass_hue) };
        var rainbow = new GradientDrawable(GradientDrawable.Orientation.LeftRight,
            [Color.Red.ToArgb(), Color.Yellow.ToArgb(), Color.Green.ToArgb(), Color.Cyan.ToArgb(),
             Color.Blue.ToArgb(), Color.Magenta.ToArgb(), Color.Red.ToArgb()]);
        rainbow.SetCornerRadius(Dp(6));
        hue.ProgressDrawable = rainbow;
        hue.ProgressTintList = null;
        hue.ThumbTintList = ColorStateList.ValueOf(Color.White);
        editor.AddView(hue, Match(Dp(48)));

        string? selected = initial.BackgroundColour;
        var custom = Stack();
        editor.AddView(custom, Match());
        var opacity = GlassSlider(custom, Resource.String.glass_opacity, 100, initial.BackgroundOpacity,
            value => change(selected, value));
        var hexGroup = Stack();
        var hex = FormField(hexGroup, Localize(Resource.String.glass_hex_label), "", "#RRGGBB");
        hex.ContentDescription = Localize(Resource.String.glass_hex_label);
        hex.InputType = Android.Text.InputTypes.ClassText | Android.Text.InputTypes.TextFlagNoSuggestions;
        var hexButtonRow = Stack();
        hexButtonRow.AddView(Button(Localize(Resource.String.glass_enter_hex), () =>
        {
            hexGroup.Visibility = ViewStates.Visible;
            hexButtonRow.Visibility = ViewStates.Gone;
            hex.RequestFocus();
            var ime = (Android.Views.InputMethods.InputMethodManager?)GetSystemService(InputMethodService);
            ime?.ShowSoftInput(hex, Android.Views.InputMethods.ShowFlags.Implicit);
        }), Match());
        editor.AddView(hexButtonRow, Match());
        editor.AddView(hexGroup, Match());
        hexGroup.Visibility = ViewStates.Gone;
        var resetRow = Stack();
        resetRow.AddView(Button(Localize(Resource.String.glass_reset_background), Reset), Match());
        editor.AddView(resetRow, Match());
        bool syncing = false;
        SetPicker(selected ?? palette.SourceAccent);
        hex.Text = selected ?? "";
        Refresh();
        Expand(false);
        row.Click += (_, _) => Expand(editor.Visibility != ViewStates.Visible);
        hue.ProgressChanged += (_, e) => { if (!syncing) plane.PickHue(e.Progress); };
        plane.Picked += () =>
        {
            Color colour = plane.Colour;
            selected = $"#{colour.R:X2}{colour.G:X2}{colour.B:X2}";
            syncing = true;
            hex.Text = selected;
            syncing = false;
            hex.Error = null;
            Refresh();
            change(selected, opacity.Progress);
        };
        hex.TextChanged += (_, _) =>
        {
            if (syncing) return;
            string value = (hex.Text ?? "").Trim();
            if (!GlassAppearance.IsRgbHex(value))
            {
                hex.Error = Localize(Resource.String.glass_hex_error);
                resetRow.Visibility = ViewStates.Visible;
                return;
            }
            hex.Error = null;
            selected = value.ToUpperInvariant();
            SetPicker(selected);
            Refresh();
            change(selected, opacity.Progress);
        };
        validate = () =>
        {
            if (hex.Error is null) return true;
            Expand(true);
            hexGroup.Visibility = ViewStates.Visible;
            hex.RequestFocus();
            return false;
        };
        return Reset;

        void Expand(bool open)
        {
            editor.Visibility = open ? ViewStates.Visible : ViewStates.Gone;
            arrow.Rotation = open ? 270 : 90;
            row.StateDescription = Localize(open ? Resource.String.glass_expanded : Resource.String.glass_collapsed);
        }

        void SetPicker(string value)
        {
            var hsv = new float[3];
            Color.ColorToHSV(Color.ParseColor(value), hsv);
            float angle = hsv[1] == 0 ? plane.Hue : hsv[0];
            syncing = true;
            hue.Progress = Math.Min(359, (int)Math.Round(angle));
            plane.SetColour(angle, hsv[1], hsv[2]);
            syncing = false;
        }

        void Refresh()
        {
            detail.Text = selected ?? automatic;
            row.ContentDescription = title + ", " + detail.Text;
            swatch.Background = Background(selected is null ? palette.Base : Color.ParseColor(selected), 16, palette.Muted);
            custom.Visibility = selected is null ? ViewStates.Gone : ViewStates.Visible;
            resetRow.Visibility = selected is null && hex.Error is null ? ViewStates.Gone : ViewStates.Visible;
        }

        void Reset()
        {
            selected = null;
            opacity.Progress = GlassAppearance.DefaultBackgroundOpacity;
            syncing = true;
            hex.Text = "";
            syncing = false;
            hex.Error = null;
            hexGroup.Visibility = ViewStates.Gone;
            hexButtonRow.Visibility = ViewStates.Visible;
            SetPicker(palette.SourceAccent);
            Refresh();
            Expand(false);
            change(null, GlassAppearance.DefaultBackgroundOpacity);
        }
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
