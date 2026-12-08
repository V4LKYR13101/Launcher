using System.Globalization;
using Android.Animation;
using Android.Content.Res;
using Android.Graphics;
using Android.Graphics.Drawables;
using Android.Views;
using Android.Views.Animations;
using Android.Views.InputMethods;
using Android.Widget;
using Launcher.Core;

namespace LauncherApp.UI;

internal sealed class LauncherKeyboard : FrameLayout
{
    private static readonly string[] Letters = ["qwertyuiop", "asdfghjkl", "zxcvbnm"];
    private static readonly string[] Symbols = ["1234567890", "@#$%&-_+=", "!?/:;'\""];
    private static readonly string[] MoreSymbols = ["~`|\\^*°€£¥", "()[]{}<>…", "©®÷×•¢§"];

    private readonly EditText input;
    private readonly Palette palette;
    private readonly LauncherState state;
    private readonly Typeface typeface;
    private readonly Func<View, Color> backdrop;
    private readonly string actionLabel;
    private readonly Action action;
    private readonly LinearLayout keyPanel;
    private readonly List<Button> keys = [];
    private readonly List<(Button Key, int Row, int Column)> characterKeys = [];
    private Color ink;
    private Button shift = null!, mode = null!;
    private Button? submit;
    private string? actionTarget;
    private bool caps, symbols, moreSymbols, useSystemKeyboard;
    private bool nativeWasVisible;
    private ValueAnimator? heightAnimation;
    internal bool IsOpen { get; private set; }
    internal bool UsesSystemKeyboard => useSystemKeyboard;
    internal bool SystemKeyboardRequested { get; private set; }
    private int KeyHeight => Dp(Resources!.Configuration!.ScreenHeightDp < 440 ? 38 : 48);
    private int PanelHeight => KeyHeight * (Letters.Length + 1) + 2 * Dp(4);

    internal LauncherKeyboard(EditText input, LauncherState state, Palette palette, Typeface typeface,
        Func<View, Color> backdrop, string actionLabel, Action action, bool preferSystemKeyboard = false)
        : base(input.Context!)
    {
        this.input = input;
        this.state = state;
        this.palette = palette;
        this.typeface = typeface;
        this.backdrop = backdrop;
        this.actionLabel = actionLabel;
        this.action = action;
        LayoutDirection = LayoutDirection.Ltr;
        Visibility = ViewStates.Gone;
        keyPanel = new LinearLayout(Context) { Orientation = Android.Widget.Orientation.Vertical };
        if (!state.TransparentKeyboardBackground)
            keyPanel.SetBackgroundColor(palette.Panel);
        keyPanel.SetPadding(Dp(6), Dp(4), Dp(6), Dp(4));
        AddView(keyPanel, new FrameLayout.LayoutParams(-1, PanelHeight, GravityFlags.Top));
        useSystemKeyboard = preferSystemKeyboard || !state.LauncherKeyboardEnabled;
        // Only Show requests an IME. Android can otherwise restore it when the
        // launcher gets focus again after unlocking or closing another window.
        input.ShowSoftInputOnFocus = false;
        input.Click += (_, _) => Show();
        input.Touch += (_, e) =>
        {
            e.Handled = false;
            if (e.Event?.ActionMasked != MotionEventActions.Up || IsOpen || SystemKeyboardRequested)
                return;
            // The field can consume the first tap to take focus without raising Click.
            input.Post(() =>
            {
                if (input.IsAttachedToWindow && input.HasFocus && input.HasWindowFocus)
                    Show();
            });
        };
    }

    internal void Show(bool animate = true, bool focusInput = true)
    {
        if (focusInput) input.RequestFocus();
        if (useSystemKeyboard)
        {
            if (!focusInput) return;
            SystemKeyboardRequested = true;
            input.Post(ShowRequestedSystemKeyboard);
            return;
        }

        IsOpen = true;
        ReconcileBuiltIn(SystemKeyboardVisible(input), animate);
    }

    internal bool Hide(bool animate = true)
    {
        if (!IsOpen) return false;
        IsOpen = false;
        AnimateHeight(0, animate);
        return true;
    }

    private InputMethodManager? InputMethods =>
        Context!.GetSystemService(Android.Content.Context.InputMethodService) as InputMethodManager;

    internal static bool SystemKeyboardVisible(View view) =>
        AndroidX.Core.View.ViewCompat.GetRootWindowInsets(view)?.IsVisible(AndroidX.Core.View.WindowInsetsCompat.Type.Ime()) == true;

    private void ShowRequestedSystemKeyboard()
    {
        if (useSystemKeyboard && SystemKeyboardRequested && input.IsAttachedToWindow && input.HasFocus && input.HasWindowFocus)
            InputMethods?.ShowSoftInput(input, ShowFlags.Implicit);
    }

    internal void HideSystemKeyboard()
    {
        SystemKeyboardRequested = false;
        SuppressSystemKeyboard();
    }

    private void SuppressSystemKeyboard()
    {
        if (input.WindowToken is { } token && input.HasWindowFocus)
            InputMethods?.HideSoftInputFromWindow(token, HideSoftInputFlags.None);
    }

    internal void ObserveSystemKeyboard(View window, WindowInsets insets)
    {
        bool visible = AndroidX.Core.View.WindowInsetsCompat.ToWindowInsetsCompat(insets, window)?
            .IsVisible(AndroidX.Core.View.WindowInsetsCompat.Type.Ime()) == true;
        if (useSystemKeyboard)
        {
            if (nativeWasVisible && !visible && input.HasWindowFocus)
                SystemKeyboardRequested = false;
            nativeWasVisible = visible;
            return;
        }
        ReconcileBuiltIn(visible, animate: false);
    }

    public override void OnWindowFocusChanged(bool hasWindowFocus)
    {
        base.OnWindowFocusChanged(hasWindowFocus);
        if (!hasWindowFocus)
        {
            if (IsOpen) SuspendBuiltIn();
            return;
        }
        input.Post(() =>
        {
            if (!input.IsAttachedToWindow || !input.HasWindowFocus) return;
            if (useSystemKeyboard)
                ShowRequestedSystemKeyboard();
            else if (IsOpen)
            {
                if (input.HasFocus) SuppressSystemKeyboard();
                ReconcileBuiltIn(SystemKeyboardVisible(input), animate: false);
            }
        });
    }

    private void ReconcileBuiltIn(bool imeVisible, bool animate)
    {
        if (!IsOpen || useSystemKeyboard) return;
        if (!input.IsAttachedToWindow || !input.HasWindowFocus || imeVisible)
        {
            SuspendBuiltIn();
            if (imeVisible && input.HasFocus) SuppressSystemKeyboard();
            return;
        }
        if (Visibility == ViewStates.Visible) return;
        RefreshInk();
        if (keys.Count == 0) BuildKeys();
        AnimateHeight(PanelHeight, animate);
    }

    private void SuspendBuiltIn()
    {
        StopHeightAnimation();
        FinishHeight(0);
    }

    private void AnimateHeight(int target, bool animate)
    {
        StopHeightAnimation();
        int start = Visibility == ViewStates.Visible ? Math.Max(0, LayoutParameters?.Height ?? Height) : 0;
        if (start == target || !animate || (OperatingSystem.IsAndroidVersionAtLeast(26) && !ValueAnimator.AreAnimatorsEnabled()))
        {
            FinishHeight(target);
            return;
        }

        SetHeight(start);
        Visibility = ViewStates.Visible;
        var animation = heightAnimation = ValueAnimator.OfInt(start, target)!;
        animation.SetDuration(target > 0 ? 230 : 185);
        animation.SetInterpolator(new PathInterpolator(.2f, 0, 0, 1));
        animation.Update += (_, e) => SetHeight(((Java.Lang.Integer)e.Animation!.AnimatedValue!).IntValue());
        animation.AnimationEnd += (_, _) =>
        {
            heightAnimation = null;
            FinishHeight(target);
            animation.Dispose();
        };
        animation.Start();
    }

    private void FinishHeight(int height)
    {
        SetHeight(height);
        Visibility = height > 0 ? ViewStates.Visible : ViewStates.Gone;
    }

    private void SetHeight(int height)
    {
        if (LayoutParameters is not { } parameters || parameters.Height == height) return;
        parameters.Height = height;
        LayoutParameters = parameters;
    }

    private void StopHeightAnimation()
    {
        if (heightAnimation is not { } animation) return;
        heightAnimation = null;
        animation.RemoveAllUpdateListeners();
        animation.RemoveAllListeners();
        animation.Cancel();
        animation.Dispose();
    }

    protected override void OnDetachedFromWindow()
    {
        StopHeightAnimation();
        base.OnDetachedFromWindow();
    }

    private int Dp(float value) => (int)(value * Resources!.DisplayMetrics!.Density + .5f);

    protected override void OnSizeChanged(int width, int height, int previousWidth, int previousHeight)
    {
        base.OnSizeChanged(width, height, previousWidth, previousHeight);
        if (width > 0 && height == PanelHeight)
            RefreshInk();
    }

    internal void RefreshInk()
    {
        var color = state.KeyboardTextColour switch
        {
            "Black" => Color.Black,
            "White" => Color.White,
            _ => AutomaticInk(state.TransparentKeyboardBackground ? backdrop(this) : palette.Panel)
        };
        if (color == ink) return;
        ink = color;
        foreach (var key in keys)
            StyleInk(key);
    }

    private static Color AutomaticInk(Color surface) =>
        ColorContrast.UseDarkText($"#{surface.R:X2}{surface.G:X2}{surface.B:X2}") ? Color.Black : Color.White;

    private void StyleInk(Button key)
    {
        key.SetTextColor(ink);
        key.SetShadowLayer(Dp(2), 0, Dp(1), ink == Color.Black ? Color.White : Color.Black);
    }

    private void BuildKeys()
    {
        for (int index = 0; index < Letters.Length; index++)
        {
            int rowIndex = index;
            var row = new LinearLayout(Context);
            row.SetGravity(GravityFlags.Center);
            keyPanel.AddView(row, new LinearLayout.LayoutParams(-1, -2));
            if (index == 1)
                row.SetPadding(Dp(15), 0, Dp(15), 0);
            if (index == 2)
                shift = AddKey(row, "⇧", Localize(Resource.String.keyboard_shift), ToggleShift, 1.4f);
            for (int column = 0; column < Letters[index].Length; column++)
            {
                int columnIndex = column;
                var key = AddKey(row, "", null, () => TypeCharacter(rowIndex, columnIndex));
                characterKeys.Add((key, rowIndex, columnIndex));
            }
            if (index == 2)
                AddKey(row, "⌫", Localize(Resource.String.keyboard_backspace), Backspace, 1.4f);
        }

        var controls = new LinearLayout(Context);
        controls.SetGravity(GravityFlags.Center);
        keyPanel.AddView(controls, new LinearLayout.LayoutParams(-1, -2));
        mode = AddKey(controls, "123", Localize(Resource.String.keyboard_symbols), () =>
        {
            symbols = !symbols;
            moreSymbols = false;
            caps = false;
            UpdateKeys();
        }, 1.3f);
        AddKey(controls, "⌨", Localize(Resource.String.keyboard_use_system), () =>
        {
            useSystemKeyboard = true;
            Hide(animate: false);
            Show();
        });
        AddKey(controls, ",", null, () => ReplaceSelection(","));
        string space = Localize(Resource.String.keyboard_space);
        AddKey(controls, space, space, () => ReplaceSelection(" "), 3.8f);
        AddKey(controls, ".", null, () => ReplaceSelection("."));
        submit = AddKey(controls, "↵", actionLabel, action, 1.4f);
        UpdateActionKey();
        UpdateKeys();
    }

    internal void SetActionTarget(string? label)
    {
        if (actionTarget == label) return;
        actionTarget = label;
        using var imeLabel = label is null ? null : new Java.Lang.String(label);
        input.SetImeActionLabel(imeLabel, ImeAction.Search);
        UpdateActionKey();
    }

    private void UpdateActionKey()
    {
        if (submit is not { LayoutParameters: LinearLayout.LayoutParams size } key) return;
        key.Text = actionTarget ?? "↵";
        key.ContentDescription = actionTarget ?? actionLabel;
        key.TextSize = actionTarget is null ? 16 : 11;
        key.SetSingleLine(actionTarget is null);
        key.SetMaxLines(actionTarget is null ? 1 : 2);
        key.Ellipsize = Android.Text.TextUtils.TruncateAt.End;
        size.Weight = actionTarget is null ? 1.4f : 2.5f;
        key.LayoutParameters = size;
    }

    private Button AddKey(LinearLayout row, string label, string? description, Action onClick, float weight = 1)
    {
        var mask = new GradientDrawable();
        mask.SetColor(Color.White);
        mask.SetCornerRadius(Dp(8));
        var ripple = new Color(ink.R, ink.G, ink.B, (byte)45);
        var key = new Button(Context)
        {
            Text = label,
            ContentDescription = description,
            TextSize = 16,
            Typeface = typeface,
            Background = new RippleDrawable(ColorStateList.ValueOf(ripple)!, null, mask),
            StateListAnimator = null,
            Gravity = GravityFlags.Center
        };
        key.SetAllCaps(false);
        key.SetSingleLine(true);
        key.SetMinimumWidth(0);
        key.SetMinimumHeight(0);
        key.SetPadding(0, 0, 0, 0);
        StyleInk(key);
        keys.Add(key);
        key.Click += (_, _) => onClick();
        row.AddView(key, new LinearLayout.LayoutParams(0, KeyHeight, weight));
        return key;
    }

    private char Character(int row, int column)
    {
        if (symbols) return (moreSymbols ? MoreSymbols : Symbols)[row][column];
        char letter = Letters[row][column];
        return caps ? char.ToUpperInvariant(letter) : letter;
    }

    private void UpdateKeys()
    {
        foreach (var (key, row, column) in characterKeys)
            key.Text = Character(row, column).ToString();
        shift.Text = symbols ? (moreSymbols ? "123" : "#+=") : caps ? "⬆" : "⇧";
        shift.ContentDescription = Localize(symbols ? Resource.String.keyboard_symbols : Resource.String.keyboard_shift);
        shift.Selected = !symbols && caps;
        mode.Text = symbols ? "ABC" : "123";
        mode.ContentDescription = Localize(symbols ? Resource.String.keyboard_letters : Resource.String.keyboard_symbols);
    }

    private void ToggleShift()
    {
        if (symbols) moreSymbols = !moreSymbols;
        else caps = !caps;
        UpdateKeys();
    }

    private void TypeCharacter(int row, int column)
    {
        ReplaceSelection(Character(row, column).ToString());
        if (!symbols && caps)
        {
            caps = false;
            UpdateKeys();
        }
    }

    private void Backspace() => ReplaceSelection("", backspace: true);

    private void ReplaceSelection(string value, bool backspace = false)
    {
        if (input.EditableText is not { } editable) return;
        string text = input.Text ?? "";
        int anchor = input.SelectionStart < 0 ? text.Length : input.SelectionStart;
        int caret = input.SelectionEnd < 0 ? anchor : input.SelectionEnd;
        int start = Math.Min(anchor, caret);
        int end = Math.Max(anchor, caret);
        if (backspace && start == end)
        {
            if (start == 0) return;
            start = StringInfo.ParseCombiningCharacters(text[..start])[^1];
        }

        using var replacement = new Java.Lang.String(value);
        editable.Replace(start, end, replacement);
        int inserted = editable.Length() - (text.Length - (end - start));
        input.SetSelection(Math.Clamp(start + inserted, 0, editable.Length()));
    }
}
