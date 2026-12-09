using Android.Content;
using Android.Graphics;
using Android.Graphics.Drawables;
using Android.Text;
using Android.Views;
using Android.Views.InputMethods;
using Android.Widget;
using Launcher.Core;

namespace LauncherApp.UI;

internal sealed class NotificationReplyCard : ScrollView
{
    private const int Radius = 28;
    private readonly EditText input;
    private readonly LauncherKeyboard keyboard;

    internal NotificationReplyCard(Context context, LauncherState state, Palette palette, Color backdrop,
        Typeface regular, Typeface bold, string app, string title, string message,
        Func<string, Action, bool, TextView> button, Func<string, bool> send, Action close) : base(context)
    {
        int D(float value) => (int)(value * Resources!.DisplayMetrics!.Density + .5f);
        var content = new LinearLayout(context) { Orientation = Orientation.Vertical };
        content.SetPadding(D(20), D(20), D(20), D(18));
        VerticalScrollBarEnabled = false;
        ClipToOutline = true;
        Clickable = true;
        var surface = new GradientDrawable();
        surface.SetColor(palette.Sheet);
        surface.SetCornerRadius(D(Radius));
        surface.SetStroke(D(1), palette.Divider);
        Background = surface;
        AddView(content);

        TextView Label(string text, int size, Typeface font, Color color)
        {
            var label = new TextView(context) { Text = text, TextSize = size, Typeface = font };
            label.SetTextColor(color);
            label.SetIncludeFontPadding(false);
            return label;
        }
        content.AddView(Label(app, 13, bold, palette.Accent));
        var heading = Label(title, 21, bold, palette.Text);
        heading.ContentDescription = Localize(Resource.String.ui_reply_to) + title;
        heading.SetMaxLines(2);
        heading.Ellipsize = TextUtils.TruncateAt.End;
        if (OperatingSystem.IsAndroidVersionAtLeast(28)) heading.AccessibilityHeading = true;
        content.AddView(heading, new LinearLayout.LayoutParams(-1, -2) { TopMargin = D(5) });
        if (!string.IsNullOrWhiteSpace(message))
        {
            var preview = Label(message, 14, regular, palette.Text);
            preview.SetMaxLines(3);
            preview.Ellipsize = TextUtils.TruncateAt.End;
            content.AddView(preview, new LinearLayout.LayoutParams(-1, -2) { TopMargin = D(6) });
        }
        input = new EditText(context)
        {
            Hint = Localize(Resource.String.ui_your_reply),
            ContentDescription = Localize(Resource.String.ui_message),
            TextSize = 16,
            Typeface = regular,
            Gravity = GravityFlags.Top | GravityFlags.Start,
            InputType = InputTypes.ClassText | InputTypes.TextFlagMultiLine | InputTypes.TextFlagCapSentences,
            ImeOptions = ImeAction.Send | (ImeAction)ImeFlags.NoExtractUi
        };
        input.SetMinLines(2);
        input.SetMaxLines(5);
        input.SetFilters([new InputFilterLengthFilter(4000)]);
        input.SetTextColor(palette.Text);
        input.SetHintTextColor(palette.Muted);
        var field = new GradientDrawable();
        var fill = palette.Card;
        if (state.LiquidGlassCards) fill.A = 160;
        field.SetColor(fill);
        field.SetCornerRadius(D(14));
        field.SetStroke(D(1), palette.Accent);
        input.Background = field;
        input.SetPadding(D(12), D(10), D(12), D(10));
        var replyField = new ReplyProgressField(input, palette.Text, D(14));
        content.AddView(replyField, new LinearLayout.LayoutParams(-1, -2) { TopMargin = D(14) });

        bool sent = false;
        void Submit()
        {
            string value = input.Text?.Trim() ?? "";
            if (sent || value.Length == 0) return;
            if (send(value))
            {
                sent = true;
                input.Text = "";
                replyField.ShowSubmission(close);
            }
            else
                input.Error = Localize(Resource.String.ui_this_reply_action_is_no_longer_available_open_the);
        }
        bool stacked = Resources!.Configuration!.FontScale >= 1.4f;
        var actions = new LinearLayout(context) { Orientation = stacked ? Orientation.Vertical : Orientation.Horizontal };
        var cancel = button(Localize(Resource.String.ui_cancel), close, false);
        var submit = button(Localize(Resource.String.ui_send_reply), Submit, true);
        submit.Enabled = false;
        input.TextChanged += (_, _) => submit.Enabled = !sent && !string.IsNullOrWhiteSpace(input.Text);
        input.EditorAction += (_, e) =>
        {
            if (e.ActionId != ImeAction.Send) return;
            e.Handled = true;
            Submit();
        };
        actions.AddView(cancel, stacked ? new LinearLayout.LayoutParams(-1, -2) { BottomMargin = D(6) } :
            new LinearLayout.LayoutParams(0, -2, 1) { MarginEnd = D(8) });
        actions.AddView(submit, stacked ? new LinearLayout.LayoutParams(-1, -2) : new LinearLayout.LayoutParams(0, -2, 1));
        content.AddView(actions, new LinearLayout.LayoutParams(-1, -2) { TopMargin = D(14) });
        keyboard = new LauncherKeyboard(input, state, palette, regular, _ => backdrop, Localize(Resource.String.ui_send_reply), Submit);
    }

    internal FrameLayout CreateOverlay(int width, Action dismiss, int bottomPadding = 0)
    {
        var context = Context!;
        int margin = (int)(8 * Resources!.DisplayMetrics!.Density + .5f);
        var overlay = new FrameLayout(context) { Clickable = true };
        overlay.Click += (_, _) => dismiss();
        overlay.SetPadding(0, 0, 0, bottomPadding);
        var column = new LinearLayout(context) { Orientation = Orientation.Vertical };
        var space = new FrameLayout(context);
        space.AddView(this, new FrameLayout.LayoutParams(width, -2, GravityFlags.Center) { TopMargin = margin, BottomMargin = margin });
        column.AddView(space, new LinearLayout.LayoutParams(-1, 0, 1));
        column.AddView(keyboard, new LinearLayout.LayoutParams(-1, -2));
        overlay.AddView(column, new FrameLayout.LayoutParams(-1, -1));
        return overlay;
    }

    protected override void OnAttachedToWindow()
    {
        base.OnAttachedToWindow();
        keyboard.Show();
    }

    internal void HideKeyboard() => ((InputMethodManager?)Context!.GetSystemService(Android.Content.Context.InputMethodService))?
        .HideSoftInputFromWindow(input.WindowToken, 0);

    internal static float BackdropDimming(bool blurred) => blurred ? .18f : .42f;

    internal static bool SetBackdropBlur(View backdrop, bool enabled)
    {
        if (!OperatingSystem.IsAndroidVersionAtLeast(31) || !backdrop.IsHardwareAccelerated)
            return false;

        float radius = 10 * backdrop.Resources!.DisplayMetrics!.Density;
        using var blur = enabled ? RenderEffect.CreateBlurEffect(radius, radius, Shader.TileMode.Clamp!) : null;
        backdrop.SetRenderEffect(blur);
        return enabled;
    }
}
