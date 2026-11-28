using Android.App;
using Android.Views;
using Android.Widget;
using LauncherApp.Services;

namespace LauncherApp;

public partial class MainActivity
{
    private void PickConversationSources() => PickNotificationSources(false);
    private void PickQuickPanelSources() => PickNotificationSources(true);

    private void PickNotificationSources(bool quickPanel)
    {
        var options = apps.Select(a => (Package: a.PackageName, Name: a.Label))
            .Concat(ConversationService.NotificationSnapshot().Select(n => (Package: n.Package, Name: apps.FirstOrDefault(a => a.PackageName == n.Package)?.Label ?? n.Package)))
            .DistinctBy(p => p.Package).OrderBy(p => p.Name).ToArray();
        var excluded = new HashSet<string>(quickPanel ? state.QuickPanelExcludedApps : state.ConversationExcludedApps);
        bool messagesOnly = state.ConversationMessagesOnly;
        bool hidePersistent = state.QuickPanelHidePersistent, hideSilent = state.QuickPanelHideSilent;
        Sheet(Localize(quickPanel ? Resource.String.quick_notification_filters : Resource.String.ui_notification_sources), (panel, dialog) =>
        {
            Paragraph(Localize(quickPanel ? Resource.String.quick_notification_filters_description :
                Resource.String.ui_choose_which_apps_appear_in_conversations_this_doesnt_change), panel);
            var controls = Stack(true);
            LinearLayout list = Stack();
            string query = "";
            void Rebuild()
            {
                list.RemoveAllViews();
                foreach (var option in options.Where(o => o.Name.Contains(query, StringComparison.CurrentCultureIgnoreCase) || o.Package.Contains(query, StringComparison.OrdinalIgnoreCase)))
                {
                    var check = new CheckBox(this) { Text = option.Name, Checked = !excluded.Contains(option.Package), TextSize = 15, Typeface = regular, ButtonTintList = AccentTint() };
                    BindToggleHaptics(check);
                    check.SetTextColor(palette.Text);
                    check.SetMinimumHeight(Dp(50));
                    check.CheckedChange += (_, e) => { if (e.IsChecked) excluded.Remove(option.Package); else excluded.Add(option.Package); };
                    list.AddView(check, Match());
                }
            }
            if (quickPanel)
            {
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
            else
                ToggleRow(panel, Localize(Resource.String.ui_messages_only), messagesOnly, v => messagesOnly = v);
            controls.AddView(Button(Localize(Resource.String.ui_select_all), () => { excluded.Clear(); Rebuild(); }), new LinearLayout.LayoutParams(0, -2, 1));
            controls.AddView(Button(Localize(Resource.String.ui_clear), () => { excluded.UnionWith(options.Select(o => o.Package)); Rebuild(); }), new LinearLayout.LayoutParams(0, -2, 1));
            panel.AddView(controls, Match());
            Gap(panel);
            var search = new EditText(this) { Hint = Localize(Resource.String.ui_filter_apps), TextSize = 15, Typeface = regular, Background = Background(palette.Panel, 14) };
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
            if (quickPanel)
            {
                state.QuickPanelExcludedApps = excluded;
                state.QuickPanelHidePersistent = hidePersistent;
                state.QuickPanelHideSilent = hideSilent;
            }
            else
            {
                state.ConversationExcludedApps = excluded.ToList();
                state.ConversationMessagesOnly = messagesOnly;
                conversationFilter = "All";
            }
            Save();
            dialog.Dismiss();
            Render();
        }, true), Match()));
    }
}
