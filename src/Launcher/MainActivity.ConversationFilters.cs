using Android.Graphics;
using Android.Views;
using Android.Widget;
using LauncherApp.Services;

namespace LauncherApp;

public partial class MainActivity
{
    private enum NotificationSourceView { Conversations, Notifications, QuickPanel }

    private void PickConversationSources() => PickSources(NotificationSourceView.Conversations);
    private void PickNotificationSources() => PickSources(NotificationSourceView.Notifications);
    private void PickQuickPanelSources() => PickSources(NotificationSourceView.QuickPanel);

    private void PickSources(NotificationSourceView view)
    {
        bool quickPanel = view == NotificationSourceView.QuickPanel;
        var excluded = new HashSet<string>(view switch
        {
            NotificationSourceView.Conversations => state.ConversationExcludedApps,
            NotificationSourceView.Notifications => state.NotificationExcludedApps,
            _ => state.QuickPanelExcludedApps
        }, StringComparer.Ordinal);
        var options = apps.Select(app => app.PackageName)
            .Concat(ConversationService.NotificationSnapshot().Select(notification => notification.Package))
            .Distinct(StringComparer.Ordinal)
            .Select(package => (Package: package, Name: PackageLabel(package)))
            .OrderBy(option => option.Name).ToArray();
        int title = view switch
        {
            NotificationSourceView.Conversations => Resource.String.thread_filter_conversation_apps,
            NotificationSourceView.Notifications => Resource.String.ui_filter_notification_apps,
            _ => Resource.String.quick_notification_filters
        };
        bool hidePersistent = state.QuickPanelHidePersistent, hideSilent = state.QuickPanelHideSilent;
        Sheet(Localize(title), (panel, _) =>
        {
            var controls = Stack(true);
            var list = Stack();
            var rowTint = new Color(palette.Muted.R, palette.Muted.G, palette.Muted.B, (byte)18);
            string query = "";
            void Rebuild()
            {
                list.RemoveAllViews();
                foreach (var option in options.Where(o => o.Name.Contains(query, StringComparison.CurrentCultureIgnoreCase) || o.Package.Contains(query, StringComparison.OrdinalIgnoreCase)))
                {
                    var row = CreateNotificationAppHeader(option.Package, option.Name, palette.Text);
                    row.Background = Background(rowTint, 14);
                    row.SetPaddingRelative(Dp(10), Dp(4), Dp(10), Dp(4));
                    row.SetMinimumHeight(Dp(56));
                    row.ImportantForAccessibility = ImportantForAccessibility.No;
                    var status = Text("", 12, true);
                    status.ImportantForAccessibility = ImportantForAccessibility.No;
                    row.AddView(status, new LinearLayout.LayoutParams(-2, -2) { MarginEnd = Dp(8) });
                    var toggle = new Switch(this)
                    {
                        Checked = !excluded.Contains(option.Package),
                        ContentDescription = option.Name,
                        ThumbTintList = AccentTint(),
                        TrackTintList = SwitchTrackTint()
                    };
                    row.AddView(toggle, new LinearLayout.LayoutParams(-2, Dp(48)));
                    BindToggleHaptics(toggle);
                    UpdateStatus();
                    toggle.CheckedChange += (_, e) =>
                    {
                        if (e.IsChecked) excluded.Remove(option.Package);
                        else excluded.Add(option.Package);
                        UpdateStatus();
                    };
                    TouchFeedback(row, 14);
                    row.Click += (_, _) => toggle.Toggle();
                    list.AddView(row, new LinearLayout.LayoutParams(-1, -2) { BottomMargin = Dp(4) });

                    void UpdateStatus()
                    {
                        status.Text = Localize(toggle.Checked ? Resource.String.thread_source_shown : Resource.String.thread_source_hidden);
                        status.SetTextColor(toggle.Checked ? palette.Accent : palette.Muted);
                    }
                }
            }
            if (quickPanel)
            {
                Paragraph(Localize(Resource.String.quick_notification_filters_description), panel);
                var rules = Stack();
                void ShowRules()
                {
                    rules.RemoveAllViews();
                    ToggleRow(rules, Localize(Resource.String.quick_hide_persistent), hidePersistent, v => hidePersistent = v);
                    ToggleRow(rules, Localize(Resource.String.quick_hide_silent), hideSilent, v => hideSilent = v);
                }
                ShowRules();
                panel.AddView(rules, Match());
                panel.AddView(Button(Localize(Resource.String.quick_show_all_notifications), () =>
                {
                    hidePersistent = hideSilent = false;
                    excluded.Clear();
                    ShowRules();
                    Rebuild();
                }), Match());
                SectionCaption(panel, Localize(Resource.String.ui_notification_sources));
            }
            controls.AddView(Button(Localize(Resource.String.thread_sources_show_all), () => { excluded.Clear(); Rebuild(); }),
                new LinearLayout.LayoutParams(0, -2, 1) { MarginEnd = Dp(6) });
            controls.AddView(Button(Localize(Resource.String.thread_sources_hide_all), () => { excluded.UnionWith(options.Select(o => o.Package)); Rebuild(); }),
                new LinearLayout.LayoutParams(0, -2, 1));
            panel.AddView(controls, Match());
            Gap(panel);
            var search = new EditText(this) { Hint = Localize(Resource.String.ui_search_apps), TextSize = 15, Typeface = regular, Background = Background(palette.Panel, 14) };
            search.SetSingleLine(true);
            search.SetTextColor(palette.Text);
            search.SetHintTextColor(palette.Muted);
            search.SetPadding(Dp(14), Dp(12), Dp(14), Dp(12));
            StyleSearchEntry(search, 14, inSheet: true);
            search.TextChanged += (_, _) => { query = search.Text ?? ""; Rebuild(); };
            panel.AddView(search, Match());
            Gap(panel, 8);
            panel.AddView(list, Match());
            Rebuild();
        }, (footer, dialog) => footer.AddView(Button(Localize(Resource.String.ui_apply_filters), () =>
        {
            switch (view)
            {
                case NotificationSourceView.Conversations:
                    state.ConversationExcludedApps = excluded.ToList();
                    break;
                case NotificationSourceView.Notifications:
                    state.NotificationExcludedApps = excluded;
                    conversationFilter = "All";
                    break;
                case NotificationSourceView.QuickPanel:
                    state.QuickPanelExcludedApps = excluded;
                    state.QuickPanelHidePersistent = hidePersistent;
                    state.QuickPanelHideSilent = hideSilent;
                    break;
            }
            Save();
            dialog.Dismiss();
            Render();
        }, true), Match()));
    }
}
