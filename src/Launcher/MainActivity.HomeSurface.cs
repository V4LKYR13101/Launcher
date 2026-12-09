using Android.Animation;
using Android.App;
using Android.Graphics;
using Android.Graphics.Drawables;
using Android.Views;
using Android.Views.Accessibility;
using Android.Widget;
using LauncherApp.Services;
using LauncherApp.UI;
namespace LauncherApp;

public partial class MainActivity
{
    private readonly HashSet<Dialog> activeSheets = [];
    private string settingsQuery = "";
    private EditText? settingsSearchInput;
    private bool FilteringSettings => page == "Settings" && settingsQuery.Trim().Length > 0;
    private bool SettingMatches(string text)
    {
        if (!FilteringSettings)
            return true;
        string searchable = (text + " " + settingsResultPath).Replace("*", "");
        var comparer = UiCulture.CompareInfo;
        const System.Globalization.CompareOptions comparison =
            System.Globalization.CompareOptions.IgnoreCase | System.Globalization.CompareOptions.IgnoreNonSpace;
        return settingsQuery.Split((char[]?)null, StringSplitOptions.RemoveEmptyEntries)
            .All(word => comparer.IndexOf(searchable, word, comparison) >= 0);
    }

    private static string SettingsAliases(string title)
    {
        if (title == Localize(Resource.String.ui_appearance))
            return Localize(Resource.String.settings_theme_keywords) + " " + Localize(Resource.String.settings_opacity_keywords);
        if (title == Localize(Resource.String.ui_apps_drawers))
            return Localize(Resource.String.settings_columns_keywords);
        if (title == Localize(Resource.String.ui_setup_feature_health))
            return Localize(Resource.String.ui_recovery_permissions_support_battery_sensor);
        if (title == Localize(Resource.String.ui_root))
            return Localize(Resource.String.ui_today_agenda_calendar_checklists_reminders_cards_widgets);
        return "";
    }
    private bool depthAllowed = true;
    private bool DepthAvailable => depthAllowed;
    private static string PageLabel(string value) => value switch
    {
        "Root" => Localize(Resource.String.ui_today),
        "Tiles" => Localize(Resource.String.ui_apps),
        "Conversations" => Localize(Resource.String.ui_notifications),
        "Root settings" => Localize(Resource.String.ui_today_cards),
        "Settings" => Localize(Resource.String.ui_settings),
        HomeSettingsPage => Localize(Resource.String.ui_home_settings_title),
        "Appearance" => Localize(Resource.String.ui_appearance),
        "Motion & depth" => Localize(Resource.String.ui_motion_depth),
        "Apps & drawers" => Localize(Resource.String.ui_apps_drawers),
        TodaySettingsPage => Localize(Resource.String.settings_today_title),
        DeviceSettingsPage => Localize(Resource.String.ui_device_data),
        KeyboardSettingsPage => Localize(Resource.String.keyboard_title),
        "Notifications & panels" => Localize(Resource.String.ui_notifications_panels),
        HomeNotificationSettingsPage => Localize(Resource.String.home_notification_popups),
        SearchSettingsPage => Localize(Resource.String.settings_search_title),
        "Image search" => Localize(Resource.String.ui_image_search),
        "Document search" => Localize(Resource.String.ui_document_search),
        "People" => Localize(Resource.String.ui_people),
        "Downloads" => Localize(Resource.String.ui_downloads),
        "Automatic theme" => Localize(Resource.String.ui_automatic_theme),
        "Updates" => Localize(Resource.String.ui_updates),
        "Grayscale setup" => Localize(Resource.String.ui_grayscale_setup),
        "Integrations" => Localize(Resource.String.ui_integrations),
        "Desktop companion" => Localize(Resource.String.ui_desktop_companion),
        "Drawers" => Localize(Resource.String.ui_drawers),
        "Hidden" => Localize(Resource.String.ui_hidden),
        "Permissions" => Localize(Resource.String.ui_permissions),
        "Weather" => Localize(Resource.String.ui_weather),
        "Wear OS" => Localize(Resource.String.ui_wear_os),
        "Quick panel" => Localize(Resource.String.ui_quick_panel),
        "Speech & audio" => Localize(Resource.String.ui_speech_audio),
        "App drawer" => Localize(Resource.String.ui_app_drawer),
        "All apps drawer" => Localize(Resource.String.ui_all_apps),
        _ => value
    };

    private Drawable Surface(Color color, int radius = 20, bool accent = false)
    {
        var top = accent ? new Color((byte)((color.R * 7 + palette.Accent.R) / 8), (byte)((color.G * 7 + palette.Accent.G) / 8), (byte)((color.B * 7 + palette.Accent.B) / 8)) : new Color((byte)Math.Min(255, color.R + 5), (byte)Math.Min(255, color.G + 5), (byte)Math.Min(255, color.B + 5));
        var shape = new GradientDrawable(GradientDrawable.Orientation.TlBr, [top.ToArgb(), color.ToArgb()]);
        shape.SetCornerRadius(Dp(radius));
        shape.SetStroke(Dp(1), accent ? new Color(palette.Accent.R, palette.Accent.G, palette.Accent.B, (byte)60) : palette.Divider);
        return shape;
    }
    private Color SelectedChipFill => liquidGlass is null ? palette.Accent
        : new Color(palette.Accent.R, palette.Accent.G, palette.Accent.B, (byte)216);

    private void AddHomeNavigation()
    {
        if (!state.ShowHomeNavigation || state.HomeNavigationPages.Count == 0 || searching)
            return;
        var surround = Stack();
        surround.SetPadding(Dp(16), Dp(6), Dp(16), Dp(6));
        var bar = Stack(true);
        bar.BaselineAligned = false;
        bool glass = ApplyGlassCard(bar, 24, persistent: true);
        if (!glass)
            bar.Background = Surface(palette.Card, 24);
        bar.SetPadding(Dp(4), Dp(4), Dp(4), Dp(4));
        foreach (var (target, glyph) in new[] { ("Root", "calendar"), ("Tiles", "grid"), ("Conversations", "message") })
        {
            if (!state.HomeNavigationPages.Contains(target))
                continue;
            bool selected = page == target;
            var ink = selected ? palette.OnAccent : palette.Muted;
            var item = Stack(true);
            item.SetGravity(GravityFlags.Center);
            item.SetPadding(Dp(5), Dp(8), Dp(5), Dp(8));
            item.ContentDescription = PageLabel(target) + (selected ? Localize(Resource.String.ui_selected) : "");
            item.Selected = selected;
            if (selected)
                item.Background = Background(SelectedChipFill, 20);
            if (FontScale < 1.4f)
                item.AddView(new GlyphView(this, glyph, ink), new LinearLayout.LayoutParams(Dp(17), Dp(17)));
            var label = Text(target == "Conversations" && FontScale >= 1.4f ? Localize(Resource.String.ui_alerts) : PageLabel(target), 11, true, ink);
            label.SetSingleLine(true);
            label.Gravity = GravityFlags.Center;
            label.SetPadding(Dp(5), 0, 0, 0);
            item.AddView(label);
            item.SetMinimumHeight(Dp(48));
            TouchFeedback(item, 20);
            item.Click += (_, _) => { if (page == target) scroll.SmoothScrollTo(0, 0); else Navigate(target); };
            bar.AddView(item, new LinearLayout.LayoutParams(0, -1, 1));
        }
        surround.AddView(bar, Match());
        shell.AddView(surround, Match());
    }
    private void AddSettingsSearch()
    {
        int inset = Math.Max(16, (Resources!.Configuration!.ScreenWidthDp - 720) / 2);
        var row = new FrameLayout(this);
        row.SetPadding(Dp(inset), 0, Dp(inset), Dp(4));
        var input = new EditText(this) { Text = settingsQuery, Hint = Localize(Resource.String.ui_search_settings), TextSize = 16, ContentDescription = Localize(Resource.String.ui_search_settings) };
        settingsSearchInput = input;
        input.SetSingleLine(true);
        input.SetMinimumHeight(Dp(48));
        input.Background = Surface(palette.Card, 16);
        input.SetPaddingRelative(Dp(44), Dp(10), Dp(16), Dp(10));
        StyleSearchEntry(input, 16);
        row.AddView(input, new FrameLayout.LayoutParams(-1, -2));
        var icon = new GlyphView(this, "search", palette.Muted) { ImportantForAccessibility = ImportantForAccessibility.No };
        row.AddView(icon, new FrameLayout.LayoutParams(Dp(18), Dp(18), GravityFlags.Start | GravityFlags.CenterVertical) { MarginStart = Dp(15) });
        input.TextChanged += (_, _) =>
        {
            RememberHomeScroll();
            settingsQuery = input.Text ?? "";
            homeScrollPositions.Remove(SettingsSearchScrollKey);
            RenderBody();
            RestoreHomeScroll();
        };
        input.ImeOptions = Android.Views.InputMethods.ImeAction.Done;
        input.EditorAction += (_, e) =>
        {
            HideKeyboard();
            e.Handled = true;
        };
        launcherKeyboard = new LauncherKeyboard(input, state, palette, regular, SampleKeyboardBackdrop,
            Localize(Resource.String.ui_done), HideKeyboard);
        shell.AddView(row, Match());
    }

    private void OpenSettingsSearch()
    {
        Navigate("Settings");
        var input = settingsSearchInput;
        input?.Post(() =>
        {
            if (ReferenceEquals(input, settingsSearchInput))
                launcherKeyboard?.Show();
        });
    }
    private void AddTodayHeader()
    {
        var header = Stack();
        header.SetPadding(0, 0, 0, Dp(16));
        var row = CreateSurfaceHeader(Localize(Resource.String.ui_today), out var title, insideBody: true);
        TrackPageText(title, palette.Text);
        header.AddView(row, Match());
        var date = Text(DateTime.Today.ToString("dddd, d MMMM", UiCulture), 17, color: palette.Muted);
        TrackPageText(date, palette.Muted);
        header.AddView(date, Match());

        var actions = Stack(true);
        actions.SetGravity(GravityFlags.End);
        actions.AddView(TodayIcon("edit", Resource.String.ui_capture_action, ShowCapture));
        actions.AddView(TodayIcon("search", Resource.String.ui_search, StartSearch));
        actions.AddView(TodayIcon("grip", Resource.String.ui_arrange, BeginTodayLayout));
        actions.AddView(TodayIcon("settings", Resource.String.settings_today_menu_title, ShowTodaySettingsMenu));
        int available = Dp(Resources!.Configuration!.ScreenWidthDp) - body.PaddingLeft - body.PaddingRight;
        float titleWidth = title.Paint!.MeasureText(title.Text) + title.PaddingLeft + title.PaddingRight;
        if (FontScale >= 1.4f || titleWidth + actions.ChildCount * Dp(48) > available)
            header.AddView(actions, Match());
        else
            row.AddView(actions, new LinearLayout.LayoutParams(-2, -2));

        if (BuildOverviewHighlight() is { } highlight)
            header.AddView(highlight, Match());
        if (!state.SetupCompleted)
        {
            Gap(header, 8);
            header.AddView(Button(Localize(Resource.String.ui_set_up_your_home), StartPermissionSetup), Match());
        }
        body.AddView(header, Match());
    }

    private LinearLayout? BuildOverviewHighlight()
    {
        long now = Now;
        var timer = state.RootHidden.Contains("timers") ? null :
            state.Timers.Where(item => item.EndsAt > now).MinBy(item => item.EndsAt);
        if (timer is not null)
        {
            var countdown = Text(TimerDisplay(timer), 36, true, palette.Accent);
            overviewTimerView = (timer, countdown);
            return OverviewHighlight(Localize(Resource.String.ui_running_timer), countdown, timer.Title, Localize(Resource.String.ui_pause_timer), () => ToggleTimer(timer));
        }

        if (state.CalendarVisible && !state.RootHidden.Contains("calendar") && AgendaReader.Allowed(this))
        {
            var next = agendaEvents.FirstOrDefault(item => item.Ends > now && item.Begins < now + 24 * 60 * 60 * 1000);
            if (next is not null)
                return OverviewHighlight(next.Begins <= now && !next.AllDay ? Localize(Resource.String.ui_on_now) : Localize(Resource.String.ui_on_your_agenda),
                    Text(next.Title, 24, true), AgendaTime(next), Localize(Resource.String.ui_open_in_calendar), () => OpenAgendaEvent(next));
        }

        var today = DateTime.Today;
        long start = new DateTimeOffset(today).ToUnixTimeMilliseconds();
        long end = new DateTimeOffset(today.AddDays(1)).ToUnixTimeMilliseconds();
        var reminder = state.RootHidden.Contains("reminders") ? null :
            state.Reminders.Where(item => !item.Completed && item.DueAt >= start && item.DueAt < end).MinBy(item => item.DueAt);
        return reminder is null ? null : OverviewHighlight(Localize(Resource.String.ui_reminder), Text(reminder.Title, 24, true),
            DateTimeOffset.FromUnixTimeMilliseconds(reminder.DueAt).ToLocalTime().ToString("t", UiCulture),
            Localize(Resource.String.ui_edit_reminder), () => EditReminder(reminder));
    }

    private LinearLayout OverviewHighlight(string caption, TextView title, string detail, string actionLabel, System.Action action)
    {
        var group = Stack();
        group.SetPadding(0, Dp(8), 0, Dp(8));
        var label = Text(caption, 12, true, palette.Accent);
        group.AddView(label, Match());
        title.SetPadding(0, Dp(4), 0, Dp(4));
        title.SetMaxLines(2);
        title.Ellipsize = Android.Text.TextUtils.TruncateAt.End;
        group.AddView(title, Match());
        var summary = Text(detail, 13, color: palette.Muted);
        summary.SetMaxLines(1);
        summary.Ellipsize = Android.Text.TextUtils.TruncateAt.End;
        group.AddView(summary, Match());
        group.AddView(RootAction(actionLabel, action), new LinearLayout.LayoutParams(-2, -2));
        return group;
    }
    private void ShowCapture() => Choose(Resource.String.ui_capture_something, [Localize(Resource.String.ui_note), Localize(Resource.String.ui_checklist), Localize(Resource.String.ui_reminder), Localize(Resource.String.ui_timer), Localize(Resource.String.ui_journey), Localize(Resource.String.ui_link)], i =>
    {
        if (i == 0)
            CreateNote("");
        else if (i == 1)
            EditChecklist();
        else if (i == 2)
            EditReminder();
        else if (i == 3)
            Prompt(Resource.String.ui_timer_duration, "10 min", CreateTimer);
        else if (i == 4)
            EditTicket(new(), true);
        else
            Prompt(Resource.String.ui_save_a_link, "", CreateNoteFromShare);
    });
    private void DismissSheets()
    {
        foreach (var dialog in activeSheets.ToArray())
            dialog.Dismiss();
    }
    private sealed class ButtonSemantics : View.AccessibilityDelegate
    {
        public override void OnInitializeAccessibilityNodeInfo(View host, AccessibilityNodeInfo info)
        {
            base.OnInitializeAccessibilityNodeInfo(host, info);
            info.ClassName = "android.widget.Button";
        }
    }
    private static void InstallPressMotion(View view)
    {
        var press = new AnimatorSet();
        press.PlayTogether(ObjectAnimator.OfFloat(view, "scaleX", .985f)!, ObjectAnimator.OfFloat(view, "scaleY", .985f)!);
        press.SetDuration(90);
        var release = new AnimatorSet();
        release.PlayTogether(ObjectAnimator.OfFloat(view, "scaleX", 1f)!, ObjectAnimator.OfFloat(view, "scaleY", 1f)!);
        release.SetDuration(160);
        var states = new StateListAnimator();
        states.AddState([Android.Resource.Attribute.StatePressed], press);
        states.AddState([], release);
        view.StateListAnimator = states;
    }
}
