using System.Runtime.Versioning;
using Android.Content.Res;
using Android.Graphics;
using Android.Graphics.Drawables;
using Android.Views;
using Android.Views.InputMethods;
using Android.Widget;
using Launcher.Core;
using LauncherApp.UI;

namespace LauncherApp;

public partial class MainActivity
{
    [SupportedOSPlatform("android33.0")]
    private void ShowGlassSettings()
    {
        bool enabled = state.LiquidGlassCards;
        bool drawerIcons = state.DrawerIconGlass;
        bool? favourites = state.PinnedIconGlass;
        GlassAppearance draft = state.GlassAppearance;
        LiquidGlass previewGlass = null!;
        Func<bool> validBackground = () => true;
        var options = Stack();
        Sheet(Localize(Resource.String.glass_title), (panel, _) =>
        {
            panel.AddView(options, Match());
            ToggleRow(options, Localize(Resource.String.glass_drawer_icons), drawerIcons, value => drawerIcons = value);
            ToggleRow(options, Localize(Resource.String.glass_favourites_icons), favourites != false, value => favourites = value);

            var advanced = Stack();
            var advancedToggle = Stack(true);
            advancedToggle.SetGravity(GravityFlags.CenterVertical);
            advancedToggle.SetPaddingRelative(Dp(12), Dp(8), Dp(12), Dp(8));
            advancedToggle.SetMinimumHeight(Dp(48));
            string advancedTitle = Localize(Resource.String.glass_advanced);
            advancedToggle.ContentDescription = advancedTitle;
            var advancedLabel = Text(advancedTitle, 14, true, palette.Muted);
            advancedLabel.ImportantForAccessibility = ImportantForAccessibility.No;
            advancedToggle.AddView(advancedLabel, new LinearLayout.LayoutParams(0, -2, 1));
            var advancedArrow = new GlyphView(this, "down", palette.Muted);
            advancedToggle.AddView(advancedArrow, new LinearLayout.LayoutParams(Dp(20), Dp(20)));
            TouchFeedback(advancedToggle);
            advancedToggle.Click += (_, _) => ShowAdvanced(advanced.Visibility != ViewStates.Visible);
            ShowAdvanced(false);

            var resetBackground = AddGlassBackground(options, draft, (colour, opacity) =>
            {
                draft = colour is null ? draft.ResetBackground() : draft with { BackgroundColour = colour, BackgroundOpacity = opacity };
                previewGlass.SetAppearance(draft);
            }, out validBackground);
            Gap(options, 8);
            options.AddView(advancedToggle, Match());
            options.AddView(advanced, Match());
            Gap(advanced, 8);

            var edge = AddSlider(Resource.String.glass_edge_depth, GlassAppearance.MaxStrength, draft.EdgeDepth,
                value => draft with { EdgeDepth = value });
            var blur = AddSlider(Resource.String.glass_interior_blur, GlassAppearance.MaxBlur, draft.InteriorBlur,
                value => draft with { InteriorBlur = value });
            var colour = AddSlider(Resource.String.glass_colour_distortion, GlassAppearance.MaxStrength, draft.ColourDistortion,
                value => draft with { ColourDistortion = value });
            var tint = AddSlider(Resource.String.glass_background_tint, GlassAppearance.MaxStrength, draft.BackgroundTint,
                value => draft with { BackgroundTint = value });

            advanced.AddView(GlassTextAction(Resource.String.glass_reset_defaults, () =>
            {
                var defaults = GlassAppearance.Default;
                resetBackground();
                edge.Progress = defaults.EdgeDepth;
                blur.Progress = defaults.InteriorBlur;
                colour.Progress = defaults.ColourDistortion;
                tint.Progress = defaults.BackgroundTint;
            }), Match());

            SeekBar AddSlider(int labelId, int max, int initial, Func<int, GlassAppearance> change)
                => AddPercentSlider(advanced, labelId, max, initial, value =>
                {
                    draft = change(value);
                    previewGlass.SetAppearance(draft);
                });

            void ShowAdvanced(bool open) => UpdateGlassDisclosure(advancedToggle, advancedArrow, advanced, open);
            UpdateOptions();
        }, (footer, dialog) => DialogActions(footer,
            (Localize(Resource.String.ui_cancel), dialog.Dismiss),
            (Localize(Resource.String.ui_save), () =>
            {
                if (enabled && !validBackground()) return;
                dialog.Dismiss();
                if (enabled == state.LiquidGlassCards && drawerIcons == state.DrawerIconGlass &&
                    favourites == state.PinnedIconGlass && draft == state.GlassAppearance) return;
                state.LiquidGlassCards = enabled;
                state.DrawerIconGlass = drawerIcons;
                state.PinnedIconGlass = favourites;
                state.GlassAppearance = draft;
                Save();
                Render();
            })), fixedHeader: (header, _) =>
        {
            var preview = CreateGlassPreview(out previewGlass);
            previewGlass.SetAppearance(draft);
            preview.Visibility = enabled ? ViewStates.Visible : ViewStates.Gone;
            ToggleRow(header, Localize(Resource.String.glass_enable), enabled, value =>
            {
                enabled = value;
                preview.Visibility = enabled ? ViewStates.Visible : ViewStates.Gone;
                if (!enabled && options.FindFocus() is { } focus)
                {
                    (GetSystemService(InputMethodService) as InputMethodManager)?.HideSoftInputFromWindow(focus.WindowToken, HideSoftInputFlags.None);
                    focus.ClearFocus();
                }
                UpdateOptions();
            });
            header.AddView(preview, Match(Dp(80)));
        });

        void UpdateOptions()
        {
            options.Alpha = enabled ? 1 : .55f;
            SetControlEnabled(options, enabled);
        }
    }

    private static void SetControlEnabled(View control, bool enabled)
    {
        control.Enabled = enabled;
        if (control is not ViewGroup group) return;
        for (int i = 0; i < group.ChildCount; i++)
            if (group.GetChildAt(i) is { } child) SetControlEnabled(child, enabled);
    }

    private SeekBar AddPercentSlider(LinearLayout panel, int labelId, int max, int initial, Action<int> change)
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
        if (OperatingSystem.IsAndroidVersionAtLeast(30)) slider.StateDescription = amount.Text;
        slider.ProgressChanged += (_, e) =>
        {
            amount.Text = Percent(e.Progress);
            if (OperatingSystem.IsAndroidVersionAtLeast(30)) slider.StateDescription = amount.Text;
            change(e.Progress);
        };
        slider.StopTrackingTouch += (_, _) => Haptic(slider, HapticCue.Selection);
        panel.AddView(slider, Match(Dp(48)));
        return slider;
        string Percent(int value) => (value / 100d).ToString("P0", UiCulture);
    }

    private TextView GlassTextAction(int labelId, Action action)
    {
        var button = Button(Localize(labelId), action);
        button.Background = null;
        return button;
    }

    [SupportedOSPlatform("android30.0")]
    private static void UpdateGlassDisclosure(View row, View arrow, View content, bool open)
    {
        content.Visibility = open ? ViewStates.Visible : ViewStates.Gone;
        arrow.Rotation = open ? 180 : 0;
        row.StateDescription = Localize(open ? Resource.String.glass_expanded : Resource.String.glass_collapsed);
    }

    [SupportedOSPlatform("android33.0")]
    private Action AddGlassBackground(LinearLayout panel, GlassAppearance initial, Action<string?, int> change, out Func<bool> validate)
    {
        string title = Localize(Resource.String.glass_background_colour);
        string automatic = Localize(Resource.String.glass_automatic);
        var row = Stack(true);
        row.SetGravity(GravityFlags.CenterVertical);
        row.SetPaddingRelative(Dp(12), Dp(8), Dp(12), Dp(8));
        row.SetMinimumHeight(Dp(52));
        row.Background = Background(Color.Transparent, 12, palette.Divider);
        TouchFeedback(row);
        var swatch = new View(this);
        var labels = Stack();
        labels.ImportantForAccessibility = ImportantForAccessibility.NoHideDescendants;
        labels.SetPaddingRelative(0, 0, Dp(8), 0);
        labels.AddView(Text(title, 14, true));
        var detail = Text("", 13, color: palette.Muted);
        labels.AddView(detail);
        row.AddView(labels, new LinearLayout.LayoutParams(0, -2, 1));
        row.AddView(swatch, new LinearLayout.LayoutParams(Dp(26), Dp(26)) { MarginEnd = Dp(8) });
        var arrow = new GlyphView(this, "down", palette.Muted);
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
        custom.SetPaddingRelative(Dp(12), Dp(8), Dp(12), 0);
        panel.AddView(custom, Match());
        var opacity = AddPercentSlider(custom, Resource.String.glass_opacity, 100, initial.BackgroundOpacity,
            value => change(selected, value));
        var hex = new EditText(this)
        {
            Hint = "#RRGGBB", TextSize = 16, Typeface = regular,
            ContentDescription = Localize(Resource.String.glass_hex_label),
            InputType = Android.Text.InputTypes.ClassText | Android.Text.InputTypes.TextFlagNoSuggestions,
            ImeOptions = ImeAction.Done, Background = Background(palette.Card, 12, palette.Divider),
            Visibility = ViewStates.Gone
        };
        hex.SetSingleLine();
        hex.SetSelectAllOnFocus(true);
        hex.SetPaddingRelative(Dp(14), Dp(10), Dp(14), Dp(10));
        hex.SetMinimumHeight(Dp(48));
        StyleEntry(hex);
        editor.AddView(hex, Match());
        bool stackedActions = FontScale >= 1.3f;
        var editActions = Stack(!stackedActions);
        var enterHexAction = Stack();
        var enterHex = GlassTextAction(Resource.String.glass_enter_hex, () =>
        {
            hex.Visibility = ViewStates.Visible;
            enterHexAction.Visibility = ViewStates.Gone;
            hex.RequestFocus();
            hex.Post(() => Keyboard()?.ShowSoftInput(hex, ShowFlags.Implicit));
        });
        enterHexAction.AddView(enterHex, Match());
        editActions.AddView(enterHexAction, ActionWidth());
        var resetAction = Stack();
        resetAction.AddView(GlassTextAction(Resource.String.glass_reset_background, Reset), Match());
        editActions.AddView(resetAction, ActionWidth());
        editor.AddView(editActions, Match());
        bool syncing = false;
        SetPicker(selected ?? palette.SourceAccent);
        SyncHex();
        Refresh();
        Expand(false);
        row.Click += (_, _) => Expand(editor.Visibility != ViewStates.Visible);
        hue.ProgressChanged += (_, e) => { if (!syncing) plane.PickHue(e.Progress); };
        plane.Picked += () =>
        {
            Color colour = plane.Colour;
            selected = $"#{colour.R:X2}{colour.G:X2}{colour.B:X2}";
            SyncHex();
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
                resetAction.Visibility = ViewStates.Visible;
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
            hex.RequestFocus();
            return false;
        };
        return Reset;

        void Expand(bool open)
        {
            if (!open && hex.Visibility == ViewStates.Visible)
            {
                if (hex.HasFocus) Keyboard()?.HideSoftInputFromWindow(hex.WindowToken, HideSoftInputFlags.None);
                SyncHex();
                hex.Visibility = ViewStates.Gone;
                enterHexAction.Visibility = ViewStates.Visible;
                Refresh();
            }
            UpdateGlassDisclosure(row, arrow, editor, open);
        }

        InputMethodManager? Keyboard() => (InputMethodManager?)GetSystemService(InputMethodService);
        LinearLayout.LayoutParams ActionWidth() => stackedActions ? Match() : new LinearLayout.LayoutParams(0, -2, 1);

        void SyncHex()
        {
            syncing = true;
            hex.Text = selected ?? "";
            syncing = false;
            hex.Error = null;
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
            resetAction.Visibility = selected is null && hex.Error is null ? ViewStates.Gone : ViewStates.Visible;
        }

        void Reset()
        {
            selected = null;
            opacity.Progress = GlassAppearance.DefaultBackgroundOpacity;
            Expand(false);
            SyncHex();
            SetPicker(palette.SourceAccent);
            Refresh();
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
            using var bands = new Android.Graphics.Path();
            for (int y = 28; y < height; y += 42)
            {
                bands.MoveTo(0, y + 40);
                bands.CubicTo(width * .33f, y - 52, width * .68f, y + 46, width, y - 28);
            }
            brush.SetStyle(Paint.Style.Stroke);
            brush.Color = new Color(248, 239, 222, 110);
            brush.StrokeWidth = 3;
            canvas.DrawPath(bands, brush);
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
