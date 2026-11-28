using Android.Content;
using Android.Graphics;
using Android.Graphics.Drawables;
using Android.Text;
using Android.Views;
using Android.Views.InputMethods;
using Android.Widget;

namespace LauncherApp.UI;

internal sealed class NotificationReplyCard : ScrollView
{
    internal const int Radius = 28;
    private readonly EditText input;
    private bool keyboardRequested;

    internal NotificationReplyCard(Context context, Palette palette, bool glass, Typeface regular, Typeface bold, string app, string title,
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
        var heading = Label(Localize(Resource.String.ui_reply_to) + title, 21, bold, palette.Text);
        heading.SetMaxLines(2);
        heading.Ellipsize = TextUtils.TruncateAt.End;
        if (OperatingSystem.IsAndroidVersionAtLeast(28)) heading.AccessibilityHeading = true;
        content.AddView(heading, new LinearLayout.LayoutParams(-1, -2) { TopMargin = D(5), BottomMargin = D(14) });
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
        if (glass) fill.A = 160;
        field.SetColor(fill);
        field.SetCornerRadius(D(14));
        field.SetStroke(D(1), palette.Accent);
        input.Background = field;
        input.SetPadding(D(12), D(10), D(12), D(10));
        content.AddView(input, new LinearLayout.LayoutParams(-1, -2));

        bool sent = false;
        void Submit()
        {
            string value = input.Text?.Trim() ?? "";
            if (sent || value.Length == 0) return;
            if (send(value))
            {
                sent = true;
                close();
            }
            else
                input.Error = Localize(Resource.String.ui_this_reply_action_is_no_longer_available_open_the);
        }
        bool stacked = Resources!.Configuration!.FontScale >= 1.4f;
        var actions = new LinearLayout(context) { Orientation = stacked ? Orientation.Vertical : Orientation.Horizontal };
        var cancel = button(Localize(Resource.String.ui_cancel), close, false);
        var submit = button(Localize(Resource.String.ui_send_reply), Submit, true);
        submit.Enabled = false;
        input.TextChanged += (_, _) => submit.Enabled = !string.IsNullOrWhiteSpace(input.Text);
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
    }

    protected override void OnAttachedToWindow()
    {
        base.OnAttachedToWindow();
        input.RequestFocus();
        input.Post(ShowKeyboard);
    }

    public override void OnWindowFocusChanged(bool hasWindowFocus)
    {
        base.OnWindowFocusChanged(hasWindowFocus);
        if (hasWindowFocus) input.Post(ShowKeyboard);
    }

    private void ShowKeyboard()
    {
        if (keyboardRequested || !input.IsAttachedToWindow || !input.HasWindowFocus || !input.HasFocus) return;
        keyboardRequested = ((InputMethodManager?)Context!.GetSystemService(Android.Content.Context.InputMethodService))?
            .ShowSoftInput(input, ShowFlags.Implicit) == true;
    }

    internal void HideKeyboard() => ((InputMethodManager?)Context!.GetSystemService(Android.Content.Context.InputMethodService))?
        .HideSoftInputFromWindow(input.WindowToken, 0);
}
