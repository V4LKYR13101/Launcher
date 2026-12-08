using Android.App;
using Android.Content;
using Android.Graphics;
using Android.Views;
using Android.Widget;
using Launcher.Core;
using LauncherApp.Services;
using LauncherApp.UI;
namespace LauncherApp;

public partial class MainActivity
{
    private readonly List<(WorkspaceTimer Timer, TextView Text)> workspaceTimerViews = [];
    private (WorkspaceTimer Timer, TextView Text)? overviewTimerView;
    private static readonly string[] DefaultTodayOrder = new LauncherState().RootOrder.ToArray();
    private bool EmptyAgenda => state.CalendarVisible && AgendaReader.Allowed(this) &&
        agendaUpdated > 0 && !agendaLoading && agendaError is null && agendaEvents.Length == 0;

    private bool QuietTodayCard(string id) => id switch
    {
        "calendar" => EmptyAgenda,
        "notes" => state.Notes.Count == 0,
        "timers" => state.Timers.Count == 0,
        "reminders" => state.Reminders.All(reminder => reminder.Completed),
        _ => false
    };

    private IEnumerable<string> PrioritizeDefaultTodayCards(IEnumerable<string> order) =>
        state.RootOrder.Where(id => id != "overview").SequenceEqual(DefaultTodayOrder)
            ? order.OrderBy(id => !state.RootPinned.Contains(id) && QuietTodayCard(id))
            : order;

    private void RenderWorkspace()
    {
        workspaceTimerViews.Clear();
        overviewTimerView = null;
        var cards = new Dictionary<string, Action>();
        if (state.CalendarVisible && !state.RootHidden.Contains("calendar")) RefreshAgenda();
        bool emptyAgenda = EmptyAgenda;
        if (state.CalendarVisible)
            cards["calendar"] = () => RootCard("calendar", Localize(Resource.String.ui_agenda), "calendar", BuildAgenda,
                agendaEvents.FirstOrDefault()?.Title ?? Localize(emptyAgenda ?
                    Resource.String.ui_no_upcoming_events_in_the_next_seven_days : Resource.String.ui_your_upcoming_events),
                collapseByDefault: emptyAgenda);
        if (!string.IsNullOrEmpty(state.Weather.City))
            cards["weather"] = () => RootCard("weather", Localize(Resource.String.ui_weather), "cloud", panel => BuildForecast(panel, details: true));
        if (state.ShowMediaCard && media.Controller is not null)
            cards["media"] = () => RootCard("media", Localize(Resource.String.ui_now_playing), "music", panel =>
        {
            var old = body;
            body = panel;
            AddMediaPlayer();
            body = old;
            if (panel.ChildCount == 0)
                Paragraph(Localize(Resource.String.ui_start_playback_in_a_media_app_to_show_its), panel);
        }, media.Controller?.Metadata?.GetString(Android.Media.MediaMetadata.MetadataKeyTitle) ?? Localize(Resource.String.ui_no_active_player));
        if (state.FocusCardVisible)
            cards["focus"] = () => RootCard("focus", Localize(Resource.String.ui_focus), "focus", panel =>
        {
            timerText = Text(FocusTime(), 38, true);
            panel.AddView(timerText, Match());
            var buttons = Stack(true);
            buttons.BaselineAligned = false;
            foreach (int minutes in new[] { 15, 25, 50 })
            {
                var choice = RootAction(minutes + Localize(Resource.String.ui_min), () => { state.Focus = true; state.FocusEndsAt = Now + minutes * 60000; Save(); Render(); });
                choice.Background = Background(Color.Transparent, 10, palette.Divider);
                var lp = new LinearLayout.LayoutParams(0, -1, 1);
                lp.SetMargins(0, Dp(8), Dp(6), 0);
                buttons.AddView(choice, lp);
            }
            panel.AddView(buttons, Match());
            if (state.Focus)
                RootActions(panel, (Localize(Resource.String.ui_end_focus), () => { state.Focus = false; state.FocusEndsAt = 0; Save(); Render(); }
                ));
        }, FocusTime());
        if (state.NotesVisible)
            cards["notes"] = () => RootCard("notes", Localize(Resource.String.ui_notes), "note", BuildTodayNotes,
                liveSummary: () => Counted(state.Notes.Count, Resource.Plurals.saved_note), collapseByDefault: QuietTodayCard("notes"));
        cards["timers"] = () => RootCard("timers", Localize(Resource.String.ui_timers), "clock", panel =>
        {
            TodayActions(panel, ("plus", Resource.String.ui_new_timer_action, () => Prompt(Resource.String.ui_timer_duration, "10 min", CreateTimer)));
            foreach (var timer in state.Timers.ToArray())
            {
                var item = timer;
                var title = Text(item.Title, 12, color: palette.Muted);
                title.SetPadding(0, Dp(12), 0, Dp(4));
                panel.AddView(title, Match());
                var label = Text(TimerDisplay(item), 30, true, palette.Accent);
                workspaceTimerViews.Add((item, label));
                panel.AddView(label, Match());
                TodayActions(panel, (item.EndsAt > 0 ? "pause" : "play", item.EndsAt > 0 ? Resource.String.ui_pause : Resource.String.ui_start, () => ToggleTimer(item)),
                    ("refresh", Resource.String.ui_reset, () => { TimerAlerts.Cancel(this, item); item.EndsAt = 0; item.RemainingMs = item.DurationMs; Save(); RenderBody(); }
                ),
                    ("trash", Resource.String.ui_remove, () => { TimerAlerts.Cancel(this, item); state.Timers.Remove(item); Save(); RenderBody(); }
                ));
            }
        }, Localize(Resource.String.ui_value_running_value_timers, state.Timers.Count(t => t.EndsAt > 0), state.Timers.Count),
            collapseByDefault: QuietTodayCard("timers"));
        if (state.Reminders.Count > 0)
            cards["reminders"] = () => RootCard("reminders", Localize(Resource.String.ui_reminders), "clock", BuildReminders,
                Counted(state.Reminders.Count(r => !r.Completed), Resource.Plurals.upcoming_reminder), collapseByDefault: QuietTodayCard("reminders"));
        if (state.CalculatorVisible)
            cards["calculator"] = () => RootCard("calculator", Localize(Resource.String.ui_calculator), "calculator", panel =>
        {
            var input = new EditText(this) { Hint = "(24 + 6) × 3", TextSize = 21, Typeface = regular };
            input.SetSingleLine(true);
            StyleEntry(input);
            var answer = Text("=", 30, true, palette.Accent);
            input.TextChanged += (_, _) => answer.Text = "= " + Calculator.Evaluate(input.Text ?? "");
            panel.AddView(input, Match());
            panel.AddView(answer, Match());
        }, Localize(Resource.String.ui_quick_arithmetic));
        if (state.ResourcesVisible)
            cards["resources"] = () => RootCard("resources", Localize(Resource.String.ui_phone_resources), "resources", BuildResources, Localize(Resource.String.ui_battery_memory_storage));
        cards["feeds"] = () => RootCard("feeds", Localize(Resource.String.ui_news_feeds), "rss", BuildFeeds, Counted(Sources.Count(s => s.Enabled), Resource.Plurals.enabled_source));
        cards["tickets"] = () => RootCard("tickets", Localize(Resource.String.ui_tickets), "file", BuildTickets, Localize(Resource.String.ui_value_saved_journeys, state.Tickets.Count));
        foreach (var extra in state.ExtraCards.ToArray())
        {
            var item = extra;
            cards[item.Id] = () => RootCard(item.Id, item.Title.Length > 0 ? item.Title : item.Kind, "file", p => BuildOnlineCard(p, item), item.Query);
        }
        foreach (var widget in state.Widgets.ToArray())
        {
            var item = widget;
            cards["widget:" + item.Id] = () => RenderWidget(item);
        }
        var order = PrioritizeDefaultTodayCards(state.RootOrder.Concat(cards.Keys).Distinct().Where(cards.ContainsKey)
            .OrderByDescending(key => state.RootPinned.Contains(key)));
        if (todayLayoutEditor is { } editor)
        {
            editor.Render(cards, order.Where(key => !state.RootHidden.Contains(key)).ToArray());
            return;
        }
        if (!state.RootHidden.Contains("overview"))
            AddTodayHeader();
        foreach (string key in order)
            if (!state.RootHidden.Contains(key))
                cards[key]();
        TodayActions(body, ("plus", Resource.String.ui_add_card_action, ShowAddCard), ("grip", Resource.String.ui_arrange, BeginTodayLayout), ("grid", Resource.String.ui_add_widget_action, AddWidget));
    }
    private void RootOptions(string id, string title) => Choose(title, [state.RootPinned.Contains(id) ? Localize(Resource.String.ui_unpin) : Localize(Resource.String.ui_pin_to_top), Localize(Resource.String.ui_move_earlier), Localize(Resource.String.ui_move_later), Localize(Resource.String.ui_hide_card), Localize(Resource.String.ui_remove_card)], i =>
    {
        if (i == 0)
        {
            if (!state.RootPinned.Remove(id))
                state.RootPinned.Add(id);
        }
        else if (i is 1 or 2)
        {
            MoveTodayCard(id, i == 1 ? -1 : 1);
        }
        else if (i == 3)
        {
            if (!state.RootHidden.Contains(id))
                state.RootHidden.Add(id);
        }
        else
            Confirm(Localize(Resource.String.ui_remove_2) + title + "?", Localize(Resource.String.ui_remove_this_card_and_its_content), Localize(Resource.String.ui_remove), () =>
        {
            if (state.ExtraCards.RemoveAll(c => c.Id == id) == 0)
                state.RootHidden.Add(id);
            Save();
            RenderBody();
        });
        Save();
        RenderBody();
    });
    private void ManageRootCards() => Sheet(Localize(Resource.String.ui_root_cards), (panel, dialog) =>
    {
        Paragraph(Localize(Resource.String.ui_hold_any_card_header_to_pin_move_hide_or), panel);
        foreach (string id in state.RootHidden.ToArray())
            panel.AddView(Button(Localize(Resource.String.ui_restore) + CardLabel(id), () => { if (id == "resources") state.ResourcesVisible = true; state.RootHidden.Remove(id); Save(); dialog.Dismiss(); RenderBody(); }), Match());
        if (page != "Root settings")
            panel.AddView(Button(Localize(Resource.String.ui_today_cards_settings), () => { dialog.Dismiss(); Navigate("Root settings"); }), Match());
    });
    private void CreateTimer(string duration)
    {
        try
        {
            if (state.Timers.Count >= 20)
            {
                Toast(Localize(Resource.String.ui_the_timer_limit_is_20));
                return;
            }
            long ms = RootCommand.TimerDuration(duration);
            state.Timers.Add(new()
            {
                Title = LauncherState.CleanName(duration + " timer", "Timer"),
                DurationMs = ms,
                RemainingMs = ms
            });
            Save();
            Navigate("Root");
        }
        catch (ArgumentException e) { Toast(PromptError(e)); }
    }
    private string TimerDisplay(WorkspaceTimer timer)
    {
        long ms = timer.EndsAt > 0 ? Math.Max(0, timer.EndsAt - Now) : timer.RemainingMs;
        var time = TimeSpan.FromMilliseconds(ms);
        return $"{(int)time.TotalHours:00}:{time.Minutes:00}:{time.Seconds:00}";
    }
    private void UpdateWorkspaceTimers()
    {
        if (overviewTimerView is { } overview && overview.Text.IsAttachedToWindow)
            UpdateLabel(overview.Timer, overview.Text);
        foreach (var (timer, label) in workspaceTimerViews)
            UpdateLabel(timer, label);

        void UpdateLabel(WorkspaceTimer timer, TextView label)
        {
            string value = TimerDisplay(timer);
            if (label.Text != value)
                label.Text = value;
        }
    }
    private void ToggleTimer(WorkspaceTimer timer)
    {
        if (timer.EndsAt > 0)
        {
            timer.RemainingMs = Math.Max(0, timer.EndsAt - Now);
            timer.EndsAt = 0;
            TimerAlerts.Cancel(this, timer);
        }
        else
        {
            if (timer.RemainingMs <= 0)
                timer.RemainingMs = timer.DurationMs;
            timer.EndsAt = Now + timer.RemainingMs;
            TimerAlerts.Schedule(this, timer);
        }
        Save();
        RenderBody();
    }
    private string WeatherSummary() => string.IsNullOrEmpty(state.Weather.City) ? Localize(Resource.String.ui_choose_a_city) : state.Weather.City + " · " + Degrees(state.Weather.Temperature) + " · " + WeatherLabel(state.Weather.Code);
    private void BuildForecast(LinearLayout panel, bool details)
    {
        if (string.IsNullOrEmpty(state.Weather.City))
        {
            Paragraph(Localize(Resource.String.ui_choose_a_city_to_show_the_forecast), panel);
            RootActions(panel, (Localize(Resource.String.ui_set_location), () => Navigate("Weather")));
            return;
        }
        string localHour = DateTime.UtcNow.AddSeconds(state.Weather.UtcOffsetSeconds)
            .ToString("yyyy-MM-ddTHH:00", System.Globalization.CultureInfo.InvariantCulture);
        var hours = (state.Weather.Hours ?? []).Where(h => string.CompareOrdinal(h.Time, localHour) >= 0).Take(24).ToArray();

        var current = Stack(true);
        current.SetGravity(GravityFlags.CenterVertical);
        if (state.Weather.Temperature.HasValue)
            current.AddView(Text(Degrees(state.Weather.Temperature), 34, true, palette.Accent), new LinearLayout.LayoutParams(-2, -2));
        var condition = Stack();
        condition.SetPadding(state.Weather.Temperature.HasValue ? Dp(12) : 0, 0, Dp(6), 0);
        string status = state.Weather.Temperature.HasValue ? WeatherLabel(state.Weather.Code) :
            Localize(weatherLoading ? Resource.String.ui_updating : Resource.String.interface_weather_unavailable);
        condition.AddView(Text(status, 15, true), Match());
        condition.AddView(Text(state.Weather.City, 13, color: palette.Muted), Match());
        current.AddView(condition, new LinearLayout.LayoutParams(0, -2, 1));
        if (!details && hours.Length > 1 && FontScale < 1.4f)
            current.AddView(new ForecastTrend(this, hours.Select(h => (float)h.Temperature).ToArray(), palette.Accent),
                new LinearLayout.LayoutParams(Dp(60), Dp(26)));
        panel.AddView(current, Match());
        if (state.Weather.High.HasValue || state.Weather.Low.HasValue)
        {
            var range = Text(Localize(Resource.String.ui_high_value_low_value, Degrees(state.Weather.High), Degrees(state.Weather.Low)), 13, color: palette.Muted);
            range.SetPadding(0, Dp(6), 0, Dp(12));
            panel.AddView(range, Match());
        }
        if (!details)
            return;

        if (hours.Length > 0)
            panel.AddView(new HistoryChart(this, hours.Select(h => (float)(state.Weather.Fahrenheit ? h.Temperature * 1.8 + 32 : h.Temperature)).ToArray(), hours.Select(h => h.Time.Split('T').Last()).ToArray(), palette.Accent, palette.Text, unit: "°"), Match(Dp(155)));
        foreach (var day in state.Weather.Days ?? [])
        {
            var row = Stack(true);
            row.SetGravity(GravityFlags.CenterVertical);
            string label = DateTime.TryParse(day.Date, out var date) ? date.ToString("ddd", UiCulture) : day.Date;
            row.AddView(Text(label, 12, true), new LinearLayout.LayoutParams(Dp(42), -2));
            row.AddView(new GlyphView(this, WeatherCondition.Glyph(day.Code), palette.Muted), new LinearLayout.LayoutParams(Dp(17), Dp(17)));
            var description = Text(WeatherLabel(day.Code), 11, color: palette.Muted);
            description.SetPadding(Dp(8), 0, Dp(6), 0);
            description.SetSingleLine(true);
            description.Ellipsize = Android.Text.TextUtils.TruncateAt.End;
            row.AddView(description, new LinearLayout.LayoutParams(0, -2, 1));
            row.AddView(Text(Degrees(day.High) + " / " + Degrees(day.Low), 12));
            row.SetMinimumHeight(Dp(38));
            row.SetPadding(0, Dp(7), 0, Dp(7));
            panel.AddView(row, Match());
        }

    }
}
