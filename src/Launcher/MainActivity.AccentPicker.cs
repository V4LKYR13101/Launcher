using Android.Animation;
using Android.Graphics;
using Android.Views;
using Android.Views.Animations;
using Android.Widget;
using Launcher.Core;
using LauncherApp.UI;

namespace LauncherApp;

public partial class MainActivity
{
    private static readonly (int Label, string Hex)[] AccentPresets =
    [
        (Resource.String.interface_accent_warm_white, "#F4F4E8"),
        (Resource.String.interface_accent_mint, "#9FE7C1"),
        (Resource.String.interface_accent_yellow, "#E4FF00"),
        (Resource.String.interface_accent_sky, "#9BCBFF"),
        (Resource.String.interface_accent_lilac, "#CEB8FF"),
        (Resource.String.interface_accent_peach, "#FFBB98"),
        (Resource.String.interface_accent_forge, "#FF553B")
    ];

    private AccentGlowDrawable? homeAccentGlow;
    private string AccentChoiceLabel => state.UseArtworkPalette ? Localize(Resource.String.interface_artwork_palette) : state.Accent;

    private void ShowAccentChoice()
    {
        var choices = AccentPresets.Select(preset => (Name: Localize(preset.Label), preset.Hex)).ToList();
        int selected = choices.FindIndex(choice => string.Equals(choice.Hex, state.Accent, StringComparison.OrdinalIgnoreCase));
        if (selected < 0)
        {
            selected = choices.Count;
            choices.Add((Localize(Resource.String.interface_accent_custom, state.Accent.ToUpperInvariant()), state.Accent));
        }

        var glow = new AccentGlowDrawable(Color.ParseColor(palette.SourceAccent), (byte)(palette.Light ? 46 : 86));
        Sheet(Localize(Resource.String.ui_accent), (panel, dialog) =>
        {
            var manual = Stack();
            manual.Visibility = state.UseArtworkPalette ? ViewStates.Gone : ViewStates.Visible;
            ToggleRow(panel, Localize(Resource.String.interface_artwork_palette), state.UseArtworkPalette, enabled =>
            {
                state.UseArtworkPalette = enabled;
                manual.Visibility = enabled ? ViewStates.Gone : ViewStates.Visible;
                Save();
                Render();
                glow.Accent = Color.ParseColor(palette.SourceAccent);
            });
            panel.AddView(Text(Localize(Resource.String.interface_artwork_palette_detail), 12, color: palette.Muted), Match());
            panel.AddView(manual, Match());
            AddColourStrip(manual, dialog, choices, selected, hex =>
            {
                Color from = glow.Accent, target = Color.ParseColor(hex);
                Color previous = homeAccentGlow?.Accent ?? from;
                ApplyAccent(hex);
                return progress =>
                {
                    glow.Accent = AccentGlowDrawable.Blend(from, target, progress);
                    if (homeAccentGlow is { } homeGlow)
                        homeGlow.Accent = AccentGlowDrawable.Blend(previous, target, progress);
                };
            });
            Gap(manual, 8);
            manual.AddView(Button(Localize(Resource.String.ui_custom_hex_color), () =>
            {
                dialog.Dismiss();
                Prompt(Resource.String.ui_accent_rrggbb, state.Accent, value => ApplyAccent(value.Trim()));
            }), Match());
            ToggleRow(panel, Localize(Resource.String.interface_accent_app_ink), state.AccentAppLabelsAndIcons, enabled =>
            {
                state.AccentAppLabelsAndIcons = enabled;
                Save();
                Render();
            });

            dialog.DismissEvent += (_, _) =>
            {
                if (homeAccentGlow is { } homeGlow)
                    homeGlow.Accent = Color.ParseColor(palette.SourceAccent);
            };
        }, backgroundGlow: glow, floating: true);
    }


    private Action<string> AddColourStrip(LinearLayout panel, Android.App.Dialog dialog,
        List<(string Name, string Hex)> choices, int selected, Func<string, Action<float>?> onPicked)
    {
        int slotWidth = Dp(68);
        var preview = Stack();
        var viewport = new HorizontalScrollView(this)
        {
            HorizontalScrollBarEnabled = false,
            OverScrollMode = OverScrollMode.Never
        };
        var strip = Stack(true);
        viewport.AddView(strip, new FrameLayout.LayoutParams(-2, -1));
        preview.AddView(viewport, Match(Dp(112)));

        var name = Text(choices[selected].Name, 16, true);
        name.Gravity = GravityFlags.Center;
        name.SetPadding(Dp(8), Dp(4), Dp(8), Dp(12));
        name.AccessibilityLiveRegion = AccessibilityLiveRegion.Polite;
        preview.AddView(name, Match());
        panel.AddView(preview, Match());

        var swatches = new List<(View Target, View Pill, View Check)>();
        float position = selected;
        bool recenter = true;
        viewport.LayoutChange += (_, _) =>
        {
            int inset = Math.Max(0, (viewport.Width - slotWidth) / 2);
            if (strip.PaddingLeft == inset)
                return;
            recenter = true;
            strip.SetPadding(inset, 0, inset, 0);
        };
        strip.LayoutChange += (_, _) =>
        {
            if (!recenter)
                return;
            recenter = false;
            viewport.ScrollTo(selected * slotWidth, 0);
        };

        ValueAnimator? motion = null;
        void PaintSwatches(float center)
        {
            position = center;
            for (int i = 0; i < swatches.Count; i++)
            {
                var (_, pill, check) = swatches[i];
                float distance = Math.Min(2, Math.Abs(i - center));
                pill.ScaleX = 1 - .22f * distance;
                pill.ScaleY = 1 - .21f * distance;
                check.Alpha = Math.Max(0, 1 - distance);
            }
        }

        void Select(int index, bool tapped)
        {
            motion?.Cancel();
            motion = null;
            selected = index;
            for (int i = 0; i < swatches.Count; i++)
                swatches[i].Target.Selected = i == index;
            var choice = choices[index];
            name.Text = choice.Name;
            float start = position;
            int scrollFrom = viewport.ScrollX, scrollTo = index * slotWidth;
            var transition = tapped ? onPicked(choice.Hex) : null;
            void Paint(float progress)
            {
                PaintSwatches(start + (index - start) * progress);
                viewport.ScrollTo((int)Math.Round(scrollFrom + (scrollTo - scrollFrom) * progress), 0);
                transition?.Invoke(progress);
            }

            if (!LayerMotionEnabled)
            {
                Paint(1);
                return;
            }
            Paint(0);
            motion = ValueAnimator.OfFloat(0, 1)!;
            motion.SetDuration(250);
            motion.SetInterpolator(new DecelerateInterpolator(1.5f));
            motion.Update += (_, e) => Paint(((Java.Lang.Float)e.Animation!.AnimatedValue!).FloatValue());
            motion.Start();
        }

        void AddSwatch(int index)
        {
            var (label, hex) = choices[index];
            var target = new FrameLayout(this) { ContentDescription = label, Focusable = true, Selected = index == selected };
            target.SetAccessibilityDelegate(new ButtonSemantics());
            var pill = new FrameLayout(this)
            {
                Background = Background(Color.ParseColor(hex), 32),
                ImportantForAccessibility = ImportantForAccessibility.NoHideDescendants
            };
            var ink = ColorContrast.UseDarkText(hex) ? Color.Black : Color.White;
            var check = new GlyphView(this, "check", ink);
            pill.AddView(check, new FrameLayout.LayoutParams(Dp(23), Dp(23), GravityFlags.Center));
            target.AddView(pill, new FrameLayout.LayoutParams(Dp(56), Dp(92), GravityFlags.Center));
            BindTapHaptics(target, HapticCue.Selection);
            target.Click += (_, _) => Select(index, true);
            strip.AddView(target, new LinearLayout.LayoutParams(slotWidth, -1));
            swatches.Add((target, pill, check));
        }
        for (int i = 0; i < choices.Count; i++) AddSwatch(i);
        PaintSwatches(selected);

        dialog.DismissEvent += (_, _) => motion?.Cancel();
        int custom = -1;
        return hex =>
        {
            int index = choices.FindIndex(item => item.Hex.Equals(hex, StringComparison.OrdinalIgnoreCase));
            if (index == selected) return;
            if (index < 0)
            {
                var choice = (Name: Localize(Resource.String.interface_accent_custom, hex), Hex: hex);
                if (custom < 0)
                {
                    custom = choices.Count;
                    choices.Add(choice);
                    AddSwatch(custom);
                }
                else
                {
                    choices[custom] = choice;
                    swatches[custom].Target.ContentDescription = choice.Name;
                    swatches[custom].Pill.Background = Background(Color.ParseColor(hex), 32);
                    var pill = (FrameLayout)swatches[custom].Pill;
                    pill.RemoveAllViews();
                    var check = new GlyphView(this, "check", ColorContrast.UseDarkText(hex) ? Color.Black : Color.White);
                    pill.AddView(check, new FrameLayout.LayoutParams(Dp(23), Dp(23), GravityFlags.Center));
                    swatches[custom] = (swatches[custom].Target, pill, check);
                }
                index = custom;
            }
            Select(index, false);
        };
    }

    private void ApplyAccent(string hex)
    {
        if (string.Equals(hex, state.Accent, StringComparison.OrdinalIgnoreCase))
            return;
        string currentPage = page;
        int scrollY = scroll.ScrollY;
        state.Accent = hex;
        Save();
        Render();
        if (!IsHomePage && scrollY > 0)
        {
            var target = scroll;
            target.Post(() =>
            {
                if (ReferenceEquals(scroll, target) && page == currentPage)
                    target.ScrollTo(0, scrollY);
            });
        }
    }
}
