using Android.App;
using Android.Text;
using Android.Views;
using Android.Views.InputMethods;
using Android.Widget;
using LauncherApp.Services;
using LauncherApp.UI;

namespace LauncherApp;

public partial class MainActivity
{
    private const string ConversationThreadPage = "Conversation thread";
    private sealed record InboxThread(string Package, string Id, string Title, string Preview, long Time,
        bool Outgoing = false, string? RecipientHint = null);
    private InboxThread? openThread;
    private readonly List<SavedMessage> submittedThreadReplies = [];
    private readonly Dictionary<(string Package, string Thread), SavedMessage[]> viewedConversationMessages = [];
    private readonly HashSet<string> collapsedConversationApps = [];
    private string threadDraft = "";
    private bool threadScrollToEnd;
    private EditText? threadReplyInput;
    private ReplyProgressField? threadReplyField;
    private View? threadSendButton, threadOpenAppButton;
    private bool threadReplyAvailable;

    private bool CanReadConversations => ConversationService.Enabled(this) &&
        ((KeyguardManager?)GetSystemService(KeyguardService))?.IsDeviceLocked != true;

    private void AddNotificationHeader()
    {
        var toolbar = Stack(true);
        toolbar.SetGravity(GravityFlags.End | GravityFlags.CenterVertical);
        int available = Dp(Resources!.Configuration!.ScreenWidthDp) - 2 * SurfaceInset;
        bool showTabs = state.ConversationTabMode == "Both";
        bool showFilterShortcut = available >= Dp(showTabs ? 192 : 96);
        if (showTabs)
            toolbar.AddView(NotificationTabs(available, showFilterShortcut), new LinearLayout.LayoutParams(0, -2, 1));
        if (showFilterShortcut)
            toolbar.AddView(state.ShowsConversationMessages
                ? HeaderAction("filter", Localize(Resource.String.thread_filter_conversation_apps), PickConversationSources, palette.Muted)
                : HeaderAction("filter", Localize(Resource.String.ui_filter_notification_apps), PickNotificationSources, palette.Muted));
        if (!showTabs)
            toolbar.AddView(new Space(this), new LinearLayout.LayoutParams(0, 1, 1));
        toolbar.AddView(HeaderAction("settings", Localize(Resource.String.settings_conversations_menu_title), ShowConversationSettingsMenu, palette.Muted));
        body.AddView(toolbar, Match());
        bool compactAvatarSpacing = !showTabs && state.ShowsConversationMessages && state.ConversationAvatarPosition == "Top";
        Gap(body, compactAvatarSpacing ? 4 : 8);
    }

    private LinearLayout NotificationTabs(int available, bool showFilterShortcut)
    {
        var tabs = Stack(true);
        tabs.Tag = "notification-tabs";
        var labels = new[] { Localize(Resource.String.thread_conversations), Localize(Resource.String.ui_notifications) };
        var text = labels.Select(label => Text(label, 15, true)).ToArray();
        int tabWidth = (available - Dp(48) * (showFilterShortcut ? 2 : 1)) / 2;
        int compactLabelWidth = Math.Min(available / 4, tabWidth);
        int labelInset = Dp(4);
        bool compactLabels = text.Any(label => label.Paint!.MeasureText(label.Text) + 2 * labelInset > compactLabelWidth);
        for (int i = 0; i < labels.Length; i++)
        {
            bool conversations = i == 0;
            bool selected = state.ShowsConversationMessages == conversations;
            var label = text[i];
            label.Gravity = GravityFlags.Center;
            label.SetPaddingRelative(labelInset, Dp(8), labelInset, Dp(10));
            label.SetSingleLine(true);
            label.Ellipsize = TextUtils.TruncateAt.End;
            if (compactLabels)
                label.TextSize = 13;
            label.ImportantForAccessibility = ImportantForAccessibility.No;
            TrackPageText(label, selected ? palette.Text : palette.Muted);
            var tab = new FrameLayout(this)
            {
                Selected = selected, ContentDescription = labels[i], ImportantForAccessibility = ImportantForAccessibility.Yes
            };
            tab.SetMinimumHeight(Dp(52));
            tab.AddView(label, new FrameLayout.LayoutParams(-1, -2, GravityFlags.CenterVertical));
            if (selected)
            {
                var indicator = new View(this) { Background = Background(palette.Accent, 1) };
                tab.AddView(indicator, new FrameLayout.LayoutParams(-1, Dp(2), GravityFlags.Bottom)
                {
                    LeftMargin = Dp(8), RightMargin = Dp(8)
                });
            }
            TouchFeedback(tab, 12);
            tab.Click += (_, _) =>
            {
                if (selected) return;
                state.ConversationMessagesOnly = conversations;
                RefreshConversationTab();
            };
            tabs.AddView(tab, new LinearLayout.LayoutParams(0, -1, 1));
        }
        return tabs;
    }

    private void RefreshConversationTab()
    {
        conversationFilter = "All";
        Save();
        if (searching) CloseSearch();
        else Render();
        var target = scroll;
        target.Post(() => target.ScrollTo(0, 0));
    }

    private Conversation[] ThreadNotifications(InboxThread thread) => ConversationService.ThreadSnapshot(thread.Package, thread.Id);

    private SavedMessage[] ReadConversationHistory(InboxThread? thread = null)
    {
        if (!state.KeepMessageHistory) return [];
        try
        {
            using var history = new MessageHistory(this);
            return history.Read(thread?.Package, thread?.Id);
        }
        catch (Java.Lang.RuntimeException) { return []; }
    }

    private void RenderConversationInbox()
    {
        string selfLabel = Localize(Resource.String.ui_you);
        string unknownTitle = Localize(Resource.String.ui_message);
        var (messages, activeCounts, activeThreads) = ConversationService.InboxSnapshot();
        var visible = messages.Select(n =>
        {
            var latest = n.ThreadMessages.Reverse().MaxBy(message => message.Time);
            string? recipient = latest is { Outgoing: true }
                ? n.ThreadMessages.LastOrDefault(message => !message.Outgoing)?.Sender : null;
            return new InboxThread(n.Package, ConversationService.Thread(n), n.Title, latest?.Text ?? n.Text,
                latest?.Time ?? n.Time, latest?.Outgoing == true, recipient);
        });
        // Older history can still be read from Saved conversations. Its title-based keys cannot safely join live threads.
        var saved = ReadConversationHistory().Where(m => m.Thread.StartsWith("notification-thread:", StringComparison.Ordinal))
            .Select(m => new InboxThread(m.Package, m.Thread, m.Title, m.Text, m.Time, m.Outgoing, m.Outgoing ? null : m.Sender));
        var viewed = viewedConversationMessages.Values.Where(messages => messages.Length > 0)
            .Select(messages =>
            {
                var latest = messages[^1];
                return new InboxThread(latest.Package, latest.Thread, latest.Title, latest.Text, latest.Time, latest.Outgoing,
                    messages.LastOrDefault(message => !message.Outgoing)?.Sender);
            });
        var threads = visible.Concat(saved).Concat(viewed)
            .Where(t => !state.ConversationExcludedApps.Contains(t.Package))
            .OrderByDescending(t => t.Time).GroupBy(t => (t.Package, t.Id))
            .Select(group =>
            {
                var latest = group.First();
                if (!latest.Outgoing)
                    return latest;
                string title = ConversationTimeline.RecipientTitle(latest.Title,
                    group.Select(thread => (string?)thread.Title).Concat(group.Select(thread => thread.RecipientHint)), selfLabel, unknownTitle);
                return latest with { Title = title };
            })
            .ToArray();
        if (threads.Length == 0)
        {
            Paragraph(Localize(Resource.String.thread_no_conversations));
            return;
        }

        bool HasActiveNotification(InboxThread thread) => activeThreads.Contains((thread.Package, thread.Id));
        if (state.ConversationAvatarPosition != "Off")
            AddConversationAvatars(threads.Take(ConversationAvatarLimit).OrderByDescending(HasActiveNotification), messages);

        // Stable ordering keeps recent conversations first within each active or inactive group.
        foreach (var group in threads.GroupBy(thread => thread.Package).OrderByDescending(group => activeCounts.ContainsKey(group.Key)))
        {
            string package = group.Key;
            string label = PackageLabel(package);
            var section = Stack();
            section.Tag = "conversation-app:" + package;
            int count = activeCounts.GetValueOrDefault(package);
            string? countDescription = null;
            TextView? badge = null;
            if (count > 0)
            {
                countDescription = LocalizeQuantity(Resource.Plurals.thread_active_notifications, count);
                badge = Text(count.ToString(UiCulture), 12, true, palette.OnAccent);
                badge.ImportantForAccessibility = ImportantForAccessibility.No;
                badge.Gravity = GravityFlags.Center;
                badge.SetMinimumWidth(Dp(24));
                badge.SetPaddingRelative(Dp(6), Dp(2), Dp(6), Dp(2));
                badge.Background = Background(palette.Accent, 10);
            }
            var header = CreateNotificationAppHeader(package, label, palette.Text, badge);
            if (badge is not null && OperatingSystem.IsAndroidVersionAtLeast(26))
                header.TooltipText = countDescription;
            var caret = new GlyphView(this, "down", palette.Muted) { ImportantForAccessibility = ImportantForAccessibility.No };
            header.AddView(caret, new LinearLayout.LayoutParams(Dp(18), Dp(18)));
            if (OperatingSystem.IsAndroidVersionAtLeast(28))
                header.AccessibilityHeading = true;
            TouchFeedback(header);
            section.AddView(header, Match());

            var rows = Stack();
            foreach (var thread in group.OrderByDescending(HasActiveNotification))
                rows.AddView(ConversationInboxRow(thread), new LinearLayout.LayoutParams(-1, -2) { BottomMargin = Dp(8) });
            section.AddView(rows, Match());

            void ApplyExpansion()
            {
                bool expanded = !collapsedConversationApps.Contains(package);
                rows.Visibility = expanded ? ViewStates.Visible : ViewStates.Gone;
                caret.Rotation = expanded ? 180 : 0;
                header.ContentDescription = (countDescription is null ? label : label + ", " + countDescription) +
                    Localize(expanded ? Resource.String.ui_expanded : Resource.String.ui_collapsed);
            }

            header.Click += (_, _) =>
            {
                if (!collapsedConversationApps.Add(package))
                    collapsedConversationApps.Remove(package);
                ApplyExpansion();
            };
            ApplyExpansion();
            body.AddView(section, new LinearLayout.LayoutParams(-1, -2) { BottomMargin = Dp(8) });
        }
    }

    private View ConversationInboxRow(InboxThread thread)
    {
        bool concealed = ConcealPreview(thread.Package);
        var row = Stack(true);
        row.SetGravity(GravityFlags.CenterVertical);
        row.SetMinimumHeight(Dp(76));
        row.SetPaddingRelative(Dp(12), Dp(8), Dp(12), Dp(8));
        if (!ApplyGlassCard(row, 16))
            row.Background = Background(palette.Card, 16, palette.Divider);
        var labels = Stack();
        var time = DateTimeOffset.FromUnixTimeMilliseconds(thread.Time).ToLocalTime();
        var name = Text(concealed ? Localize(Resource.String.ui_protected_notification) : thread.Title, 16, true);
        name.SetMaxLines(2);
        name.Ellipsize = TextUtils.TruncateAt.End;
        labels.AddView(name, Match());
        var detail = Text(time.ToString(time.Date == DateTime.Today ? "HH:mm" : "d MMM", UiCulture), 11, color: palette.Muted);
        detail.SetPadding(0, Dp(3), 0, Dp(4));
        labels.AddView(detail, Match());
        string previewText = concealed ? Localize(Resource.String.ui_protected_conversation_unlock_to_read) : thread.Outgoing
            ? Localize(Resource.String.thread_reply_preview, thread.Preview) : thread.Preview;
        var preview = Text(previewText, 13, color: palette.Muted);
        preview.SetMaxLines(2);
        preview.Ellipsize = TextUtils.TruncateAt.End;
        labels.AddView(preview, Match());
        row.AddView(labels, new LinearLayout.LayoutParams(0, -2, 1));
        row.ContentDescription = string.Join("\n", name.Text, detail.Text, preview.Text);
        labels.ImportantForAccessibility = ImportantForAccessibility.NoHideDescendants;
        TouchFeedback(row, 16);
        row.Click += (_, _) => OpenInboxThread(thread);
        return row;
    }

    private void OpenInboxThread(InboxThread thread) => WithAppUnlock(thread.Package, () =>
    {
        if (!CanReadConversations || page != "Conversations") return;
        openThread = thread;
        threadScrollToEnd = true;
        Navigate(ConversationThreadPage);
    });

    private void AddConversationThreadHeader(InboxThread thread)
    {
        var header = CreateSurfaceHeader(thread.Title, out _, leading: HeaderAction("back", Localize(Resource.String.ui_back), CloseConversationThread));
        header.AddView(HeaderAction("link", Localize(Resource.String.thread_open_in_app, PackageLabel(thread.Package)),
            () => OpenConversationSource(thread)));
        shell.AddView(header, Match());
        var source = Text(PackageLabel(thread.Package), 12, color: palette.Muted);
        source.SetPaddingRelative(SurfaceInset + Dp(48), 0, SurfaceInset, Dp(12));
        shell.AddView(source, Match());
    }

    private void RenderConversationThread()
    {
        if (openThread is not { } thread || !CanReadConversations)
        {
            Paragraph(Localize(Resource.String.ui_unlock_your_phone_to_view_message_previews));
            UpdateThreadReplyControls(false);
            return;
        }
        var live = ThreadNotifications(thread);
        var posted = live.SelectMany(item => item.ThreadMessages).ToArray();
        var key = (thread.Package, thread.Id);
        var viewed = viewedConversationMessages.GetValueOrDefault(key) ?? [];
        var messages = ConversationTimeline.Merge(posted, ReadConversationHistory(thread).Concat(viewed).Concat(submittedThreadReplies),
            Localize(Resource.String.ui_you));
        if (messages.Length > 0)
        {
            if (viewedConversationMessages.Count >= 32 && !viewedConversationMessages.ContainsKey(key))
                viewedConversationMessages.Remove(viewedConversationMessages.Keys.First());
            viewedConversationMessages[key] = messages;
        }
        if (messages.Length == 0)
            Paragraph(Localize(Resource.String.thread_no_recent_messages));
        foreach (var message in messages)
        {
            var bubble = Stack();
            bubble.SetPaddingRelative(Dp(12), Dp(8), Dp(12), Dp(9));
            bubble.Background = Background(message.Outgoing ? palette.Panel : palette.Card, 16, palette.Divider);
            int side = Dp(36);
            var position = new LinearLayout.LayoutParams(-2, -2)
            {
                Gravity = message.Outgoing ? GravityFlags.End : GravityFlags.Start,
                MarginStart = message.Outgoing ? side : 0,
                MarginEnd = message.Outgoing ? 0 : side,
                BottomMargin = Dp(10)
            };
            var meta = Text((message.Outgoing ? Localize(Resource.String.ui_you) : message.Sender) + " · " +
                DateTimeOffset.FromUnixTimeMilliseconds(message.Time).ToLocalTime().ToString("g", UiCulture), 11, true,
                message.Outgoing ? palette.Accent : palette.Muted);
            bubble.AddView(meta, Match());
            var text = Text(message.Text, 15);
            text.SetPadding(0, Dp(4), 0, 0);
            bubble.AddView(text, Match());
            TouchFeedback(bubble, 16);
            bubble.Click += (_, _) => OpenConversationSource(thread, message);
            body.AddView(bubble, position);
        }
        UpdateThreadReplyControls(live.Any(n => ConversationService.CanReply(n.Key)) ||
            ConversationService.CanContinueReply(thread.Package, thread.Id));
        if (threadScrollToEnd)
        {
            threadScrollToEnd = false;
            var viewport = scroll;
            viewport.Post(() =>
            {
                if (ReferenceEquals(viewport, scroll) && page == ConversationThreadPage)
                    viewport.ScrollTo(0, body.Height);
            });
        }
    }

    private void AddConversationComposer(InboxThread thread)
    {
        var footer = Stack();
        footer.SetPaddingRelative(SurfaceInset, Dp(4), SurfaceInset, Dp(4));
        var row = Stack(true);
        row.SetGravity(GravityFlags.Bottom);
        var input = threadReplyInput = new EditText(this)
        {
            Text = threadDraft,
            Hint = Localize(Resource.String.ui_your_reply),
            InputType = InputTypes.ClassText | InputTypes.TextFlagMultiLine | InputTypes.TextFlagCapSentences,
            ImeOptions = ImeAction.Send | (ImeAction)ImeFlags.NoExtractUi
        };
        input.SetMaxLines(4);
        input.SetFilters([new InputFilterLengthFilter(4000)]);
        input.SetMinimumHeight(Dp(48));
        input.Background = Background(palette.Card, 16, palette.Divider);
        input.SetPaddingRelative(Dp(12), Dp(8), Dp(12), Dp(8));
        StyleEntry(input);
        var field = threadReplyField = new ReplyProgressField(input, palette.Accent, Dp(16));
        var send = threadSendButton = IconButton("send", Localize(Resource.String.ui_send_reply), SubmitConversationReply, palette.Accent);
        input.TextChanged += (_, _) =>
        {
            if (!ReferenceEquals(input, threadReplyInput)) return;
            threadDraft = input.Text ?? "";
            send.Enabled = threadReplyAvailable && !string.IsNullOrWhiteSpace(threadDraft);
        };
        input.EditorAction += (_, e) =>
        {
            if (e.ActionId != ImeAction.Send) return;
            e.Handled = true;
            SubmitConversationReply();
        };
        launcherKeyboard = new LauncherKeyboard(input, state, palette, regular, SampleKeyboardBackdrop,
            Localize(Resource.String.ui_send_reply), SubmitConversationReply);
        row.AddView(field, new LinearLayout.LayoutParams(0, -2, 1));
        row.AddView(send, new LinearLayout.LayoutParams(Dp(48), Dp(48)) { MarginStart = Dp(6) });
        footer.AddView(row, Match());
        threadOpenAppButton = Button(Localize(Resource.String.thread_open_in_app, PackageLabel(thread.Package)),
            () => OpenConversationSource(thread));
        footer.AddView(threadOpenAppButton, Match());
        shell.AddView(footer, Match());
        UpdateThreadReplyControls(threadReplyAvailable);
    }

    private void UpdateThreadReplyControls(bool available)
    {
        threadReplyAvailable = available;
        bool hasDraft = !string.IsNullOrWhiteSpace(threadDraft);
        if (threadReplyField is { } field)
        {
            field.Visibility = available || hasDraft || field.ShowingSubmission ? ViewStates.Visible : ViewStates.Gone;
            if (!available && !hasDraft) HideKeyboard();
        }
        if (threadSendButton is { } send)
        {
            send.Visibility = available ? ViewStates.Visible : ViewStates.Gone;
            send.Enabled = available && hasDraft;
        }
        if (threadOpenAppButton is { } open)
            open.Visibility = !available && CanReadConversations ? ViewStates.Visible : ViewStates.Gone;
    }

    private void SubmitConversationReply()
    {
        if (openThread is not { } thread || !CanReadConversations || threadDraft.Trim() is not { Length: > 0 } text) return;
        if (!ConversationService.ReplyInThread(this, thread.Package, thread.Id, text, out var sent) || sent is null)
        {
            if (threadReplyInput is { } input) input.Error = Localize(Resource.String.ui_this_reply_action_is_no_longer_available_open_the);
            UpdateThreadReplyControls(ThreadNotifications(thread).Any(item => ConversationService.CanReply(item.Key)) ||
                ConversationService.CanContinueReply(thread.Package, thread.Id));
            return;
        }
        submittedThreadReplies.Add(sent);
        threadDraft = "";
        if (threadReplyInput is { } field) field.Text = "";
        if (threadReplyField is { } progress)
        {
            progress.ShowSubmission(() =>
            {
                if (ReferenceEquals(progress, threadReplyField))
                    UpdateThreadReplyControls(threadReplyAvailable);
            });
        }
        threadScrollToEnd = true;
        RenderBody();
    }

    private void OpenConversationSource(InboxThread thread, SavedMessage? message = null)
    {
        if (!CanReadConversations) return;
        WithAppUnlock(thread.Package, () =>
        {
            if (!CanReadConversations || openThread?.Package != thread.Package || openThread.Id != thread.Id) return;
            HideKeyboard();
            var live = ThreadNotifications(thread).Where(item => item.Open is not null).ToArray();
            var source = message is not null ? live.FirstOrDefault(item => item.ThreadMessages.Contains(message)) : null;
            source ??= live.FirstOrDefault();
            if (source is not null && ConversationService.TryOpenActivity(this, source))
                return;
            var scope = ConversationService.ThreadScope(this, Android.OS.Process.MyUserHandle());
            if (scope is not null && thread.Id.StartsWith(scope, StringComparison.Ordinal))
            {
                var launch = PackageManager?.GetLaunchIntentForPackage(thread.Package);
                if (launch is not null)
                {
                    OpenIntent(launch);
                    return;
                }
            }
            Toast(Localize(Resource.String.ui_this_notification_no_longer_has_an_available_app_screen));
        });
    }

    private void CloseConversationThread() => Navigate("Conversations", returningFromSettings: true);

    private void ResetConversationThread()
    {
        ConversationService.EndReplySession();
        openThread = null;
        threadDraft = "";
        submittedThreadReplies.Clear();
        threadScrollToEnd = false;
        threadReplyAvailable = false;
        threadReplyInput = null;
        threadReplyField = null;
        threadSendButton = threadOpenAppButton = null;
    }
}
