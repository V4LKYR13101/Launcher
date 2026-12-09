using Android.App;
using Android.Content;
using Android.Graphics.Drawables;
using Android.OS;
using Android.Service.Notification;
using Launcher.Core;
using LauncherApp.Services.Speech;

namespace LauncherApp.Services;

public sealed record Conversation(string Key, string Package, string Title, string Text, long Time, PendingIntent? Open,
    bool Dismissible = true, bool Ongoing = false, bool Silent = false, bool Secret = false)
{
    public bool CanPreviewOnHome => Dismissible && !Ongoing && !Silent && !Secret;
    internal string? ThreadId { get; init; }
    internal IReadOnlyList<SavedMessage> ThreadMessages { get; init; } = [];
    internal Icon? SenderAvatar { get; init; }
    internal Icon? NotificationAvatar { get; init; }
    internal ConversationInboxBadge? InboxBadge { get; init; }
}

[Service(Label = "@string/ui_launcher_notifications", Permission = "android.permission.BIND_NOTIFICATION_LISTENER_SERVICE", Exported = true)]
[IntentFilter(["android.service.notification.NotificationListenerService"])]
public sealed class ConversationService : NotificationListenerService
{
    private static readonly object Gate = new();
    private static readonly Dictionary<string, Conversation> Messages = new();
    private static readonly Dictionary<string, Conversation> Notifications = new();
    private static readonly Dictionary<string, BadgeSignal> BadgeSignals = new();
    private static readonly Dictionary<string, ConversationReplyTarget<Notification.Action>> ReplyActions = new();
    private static (Conversation Source, ConversationReplyTarget<Notification.Action> Target)? followUpReply;
    private static readonly List<SavedMessage> RecentReplies = [];
    public static event Action? Changed;
    public static event Action<Conversation>? HomeAlertPosted;
    private static ConversationService? current;

    internal static (Conversation[] Messages, Dictionary<string, int> ActiveCounts,
        HashSet<(string Package, string Thread)> ActiveThreads) InboxSnapshot()
    {
        lock (Gate)
        {
            var active = Notifications.Values.Where(notification => notification.InboxBadge?.Counted == true).ToArray();
            return (Messages.Values.OrderByDescending(m => m.Time).Take(100).ToArray(),
                active.GroupBy(notification => notification.Package).ToDictionary(group => group.Key, group => group.Count()),
                active.Select(notification => (notification.Package, Thread(notification))).ToHashSet());
        }
    }

    internal static Conversation[] ThreadSnapshot(string package, string thread)
    {
        lock (Gate)
            return Messages.Values.Concat(Notifications.Values)
                .Where(item => item.Package == package && Thread(item) == thread)
                .DistinctBy(item => item.Key).OrderByDescending(item => item.Time).ToArray();
    }

    public static IReadOnlyList<Conversation> NotificationSnapshot(LauncherState? quickPanel = null)
    {
        lock (Gate)
            return Notifications.Values.Where(n => quickPanel is null || VisibleInQuickPanel(quickPanel, n))
                .OrderByDescending(m => m.Time).ToArray();
    }

    public static int QuickPanelCount(LauncherState state)
    {
        lock (Gate)
            return Notifications.Values.Count(n => VisibleInQuickPanel(state, n));
    }

    private static bool VisibleInQuickPanel(LauncherState state, Conversation item) =>
        state.ShowsQuickPanelNotification(item.Package, item.Ongoing || !item.Dismissible, item.Silent);
    public static Dictionary<string, int> BadgeCounts()
    {
        lock (Gate)
            return NotificationBadges.Count(BadgeSignals.Values);
    }

    public static Conversation? FindNotification(string key)
    {
        lock (Gate) return Notifications.GetValueOrDefault(key);
    }

    public static bool Enabled(Context context) =>
        (Android.Provider.Settings.Secure.GetString(context.ContentResolver, "enabled_notification_listeners") ?? "")
        .Split(':').Any(c => c.StartsWith(context.PackageName + "/", StringComparison.Ordinal));

    public static bool TryOpenActivity(Context context, Conversation notification)
    {
        if (notification.Open is not { } pending || OperatingSystem.IsAndroidVersionAtLeast(31) && !pending.IsActivity)
            return false;
        try
        {
            using var options = ActivityOptions.MakeBasic()!;
            if (OperatingSystem.IsAndroidVersionAtLeast(36))
                options.SetPendingIntentBackgroundActivityStartMode(BackgroundActivityStartMode.AllowIfVisible);
            else if (OperatingSystem.IsAndroidVersionAtLeast(34))
            {
#pragma warning disable CA1422
                options.SetPendingIntentBackgroundActivityStartMode(BackgroundActivityStartMode.Allowed);
#pragma warning restore CA1422
            }
            using var bundle = options.ToBundle();
            pending.Send(context, 0, null, null, null, null, bundle);
            return true;
        }
        catch (Exception e) when (e is PendingIntent.CanceledException or ActivityNotFoundException or Java.Lang.SecurityException)
        {
            return false;
        }
    }

    public override void OnListenerConnected()
    {
        base.OnListenerConnected();
        current = this;
        lock (Gate)
        {
            Messages.Clear();
            Notifications.Clear();
            BadgeSignals.Clear();
            ReplyActions.Clear();
            followUpReply = null;
        }
        var rankings = CurrentRanking;
        foreach (var notification in GetActiveNotifications() ?? [])
            Capture(notification, rankings, out _);
        Changed?.Invoke();
    }

    public override void OnNotificationPosted(StatusBarNotification? sbn)
    {
        if (sbn is null)
            return;

        var previous = sbn.Key is { } key ? FindNotification(key) : null;
        var rankings = CurrentRanking;
        var entry = Capture(sbn, rankings, out bool replyUpdate);
        Changed?.Invoke();
        if (!replyUpdate && entry is { CanPreviewOnHome: true } &&
            (previous is null || (sbn.Notification?.Flags & NotificationFlags.OnlyAlertOnce) == 0 &&
                (previous.Title != entry.Title || previous.Text != entry.Text)))
        {
            using var ranking = new Ranking();
            if (rankings?.GetRanking(entry.Key, ranking) != true || ranking.MatchesInterruptionFilter() &&
                (!OperatingSystem.IsAndroidVersionAtLeast(28) ||
                    ((int)ranking.SuppressedVisualEffects & (int)SuppressedEffects.Peek) == 0))
                HomeAlertPosted?.Invoke(entry);
        }

        // Optional spoken announcement.
        // Filtering, deduplication and errors are handled internally.
        if (!replyUpdate)
            NotificationWhispers.Handle(this, sbn);
    }

    public override void OnInterruptionFilterChanged(InterruptionFilterType interruptionFilter) => Changed?.Invoke();

    public override void OnNotificationRemoved(StatusBarNotification? sbn)
    {
        if (sbn is null)
            return;
        lock (Gate)
        {
            Messages.Remove(sbn.Key!);
            Notifications.Remove(sbn.Key!);
            BadgeSignals.Remove(sbn.Key!);
            ReplyActions.Remove(sbn.Key!);
        }
        Changed?.Invoke();
    }

    public override void OnListenerDisconnected()
    {
        current = null;
        lock (Gate)
        {
            Messages.Clear();
            Notifications.Clear();
            BadgeSignals.Clear();
            ReplyActions.Clear();
            RecentReplies.Clear();
            followUpReply = null;
        }
        Changed?.Invoke();
        base.OnListenerDisconnected();
    }

    private static bool Silent(RankingMap? map, string key, bool fallback)
    {
        using var rank = new Ranking();
        if (map?.GetRanking(key, rank) != true)
            return fallback;
        if (OperatingSystem.IsAndroidVersionAtLeast(26) && rank.Channel is { } channel &&
            channel.Importance != NotificationImportance.Unspecified)
            return rank.IsAmbient || channel.Importance <= NotificationImportance.Low;
        return rank.IsAmbient || fallback;
    }

    public override void OnNotificationRankingUpdate(RankingMap? rankingMap)
    {
        bool changed = false;
        lock (Gate)
        {
            foreach (var key in rankingMap?.GetOrderedKeys() ?? [])
            {
                if (!Notifications.TryGetValue(key, out var entry))
                    continue;
                bool silent = Silent(rankingMap, key, entry.Silent);
                if (entry.Silent == silent)
                    continue;
                Notifications[key] = entry with { Silent = silent };
                if (Messages.TryGetValue(key, out var conversation))
                    Messages[key] = conversation with { Silent = silent };
                changed = true;
            }
        }
        if (changed) Changed?.Invoke();
    }

    private static Conversation? Capture(StatusBarNotification sbn, RankingMap? rankings, out bool replyUpdate)
    {
        replyUpdate = false;
        var n = sbn.Notification;
        if (n is null)
            return null;
        string key = sbn.Key!;
        var badge = new BadgeSignal(key, sbn.PackageName!, sbn.GroupKey ?? key, n.Number,
            (n.Flags & NotificationFlags.GroupSummary) != 0, sbn.IsClearable);
        if (badge.Summary)
        {
            lock (Gate)
            {
                TrackBadge(badge);
                Notifications.Remove(key);
                Messages.Remove(key);
                ReplyActions.Remove(key);
            }
            return null;
        }
        var extras = n.Extras;
        string selfLabel = Localize(Resource.String.ui_you);
        var title = extras?.GetCharSequence("android.conversationTitle")?.ToString()
            ?? extras?.GetCharSequence(Notification.ExtraTitle)?.ToString() ?? Localize(Resource.String.ui_message);
        var body = extras?.GetCharSequence(Notification.ExtraText)?.ToString()
            ?? (n.Category == Notification.CategoryMessage ? Localize(Resource.String.notification_new_message) : "");
        title = title[..Math.Min(300, title.Length)];
        body = body[..Math.Min(4000, body.Length)];
        string? shortcut = OperatingSystem.IsAndroidVersionAtLeast(26) ? n.ShortcutId : null;
        // The inbox also scopes by package. Titles can identify multiple chats.
        string? scope = ThreadScope(current, sbn.User);
        string thread = (scope ?? "notification-thread:unknown:") + (scope is not null && !string.IsNullOrEmpty(shortcut)
            ? "shortcut:" + shortcut : "key:" + sbn.Key + ":" + title);
        bool remoteReplyPreview = body.Length > 0 && OperatingSystem.IsAndroidVersionAtLeast(24) &&
            extras?.GetCharSequenceArray(Notification.ExtraRemoteInputHistory)?.FirstOrDefault()?.ToString() == body;
        // A reply echo can replace the title of a notification with the user's own label.
        if (body.Length > 0 && ConversationTimeline.IsSelfLabel(title, selfLabel))
        {
            lock (Gate)
            {
                var original = Messages.GetValueOrDefault(key) ??
                    (followUpReply is { } retained && retained.Source.Key == key ? retained.Source : null);
                if (original is not null && original.Package == sbn.PackageName &&
                    (string.IsNullOrEmpty(shortcut) || Thread(original) == thread))
                {
                    var echo = new SavedMessage(original.Package, Thread(original), title, title, body, sbn.PostTime, false);
                    if (RecentReplies.Any(sent => ConversationTimeline.IsSameReply(echo, sent)))
                    {
                        title = original.Title;
                        thread = echo.Thread;
                        remoteReplyPreview = true;
                    }
                }
            }
        }
        bool messageNotification = n.Category is Notification.CategoryMessage or Notification.CategoryEmail ||
            extras?.ContainsKey("android.messages") == true || remoteReplyPreview;
        int historicCount = 0;
        (SavedMessage Message, Icon? Icon)? latestSender = null;
        var items = messageNotification
            ? ReadThreadMessages(sbn, extras, thread, title, body, remoteReplyPreview, out historicCount, out latestSender) : [];
        if (items.Length > 0)
        {
            SavedMessage[] sent;
            lock (Gate)
                sent = RecentReplies.Where(reply => reply.Package == sbn.PackageName && reply.Thread == thread).ToArray();
            var echoes = ConversationTimeline.FindReplyEchoes(items, sent, selfLabel);
            if (latestSender is { } sender && echoes.Contains(sender.Message))
                latestSender = null;
            items = items.Select(item => echoes.Contains(item) ? item with { Sender = "You", Outgoing = true } : item).ToArray();
        }
        var preview = ConversationTimeline.NotificationPreview(items.Skip(historicCount), body, remoteReplyPreview);
        replyUpdate = preview.ReplyUpdate;
#pragma warning disable CA1422 // Before channels, Android delivered the posting app's priority.
        bool lowPriority = !OperatingSystem.IsAndroidVersionAtLeast(26) && n.Priority < (int)NotificationPriority.Default;
#pragma warning restore CA1422
        var entry = new Conversation(key, sbn.PackageName!, title, body, sbn.PostTime, n.ContentIntent,
            sbn.IsClearable, sbn.IsOngoing, Silent(rankings, sbn.Key!, lowPriority), n.Visibility == NotificationVisibility.Secret)
        {
            ThreadId = thread,
            ThreadMessages = items,
            SenderAvatar = latestSender?.Icon,
            NotificationAvatar = messageNotification ? n.GetLargeIcon() : null
        };
        var notification = !replyUpdate ? entry : preview.Incoming is { } incoming
            ? entry with { Text = incoming.Text, Time = incoming.Time } : null;
        var incomingMessage = preview.Incoming ?? items.Skip(historicCount).Where(message => !message.Outgoing)
            .MaxBy(message => message.Time);
        lock (Gate)
        {
            TrackBadge(badge with { Hidden = notification is null });
            if (notification is not null)
            {
                // A reply update may retain an older incoming preview for the notification feed.
                var inboxBadge = new ConversationInboxBadge(thread, incomingMessage?.Text ?? notification.Text,
                    incomingMessage?.Time ?? notification.Time, replyUpdate);
                notification = notification with
                {
                    InboxBadge = inboxBadge.PreserveAnswerFrom(Notifications.GetValueOrDefault(key)?.InboxBadge)
                };
                Notifications[key] = notification;
            }
            else
                Notifications.Remove(key);
            if (messageNotification)
                Messages[key] = entry;
            else
                Messages.Remove(key);
            if (Messages.Count > 100)
                Messages.Remove(Messages.Values.MinBy(m => m.Time)!.Key);
            var reply = n.Actions?.FirstOrDefault(a => a.ActionIntent is not null &&
                a.GetRemoteInputs()?.Any(i => i.AllowFreeFormInput) == true);
            if (followUpReply is { } retained && retained.Target.IsRetargeted(entry.Package, thread,
                key == retained.Source.Key || reply?.ActionIntent?.Equals(retained.Target.Action.ActionIntent) == true))
            {
                if (ReplyActions.TryGetValue(retained.Source.Key, out var oldTarget) &&
                    (key == retained.Source.Key || reply?.ActionIntent?.Equals(oldTarget.Action.ActionIntent) == true))
                    ReplyActions.Remove(retained.Source.Key);
                followUpReply = null;
            }
            var target = ConversationReplyTarget<Notification.Action>.ForUpdate(ReplyActions.GetValueOrDefault(key),
                entry.Package, Thread(entry), reply);
            if (target is not null)
                ReplyActions[key] = target;
            else
                ReplyActions.Remove(key);
        }
        if (items.Length > 0 && current is { } service)
        {
            var state = new StateStore(service).Load();
            bool protectedSource = state.HideProtectedPreviews && state.Apps.Any(p => p.Key.StartsWith(sbn.PackageName + "/", StringComparison.Ordinal) && p.Value.BiometricLocked);
            if (state.KeepMessageHistory && !protectedSource && !state.ConversationExcludedApps.Contains(sbn.PackageName!))
            {
                try
                {
                    using var history = new MessageHistory(service);
                    foreach (var item in items)
                        history.Add(item);
                }
                catch (Java.Lang.RuntimeException) { }
            }
        }
        return notification;
    }

    // The caller holds Gate while updating notification state.
    private static void TrackBadge(BadgeSignal badge)
    {
        BadgeSignals[badge.Key] = badge;
        if (BadgeSignals.Count > 500)
            BadgeSignals.Remove(BadgeSignals.Keys.First());
    }

    private static SavedMessage[] ReadThreadMessages(StatusBarNotification notification, Bundle? extras, string thread,
        string title, string preview, bool remoteReplyPreview, out int historicCount,
        out (SavedMessage Message, Icon? Icon)? latestSender)
    {
        historicCount = 0;
        latestSender = null;
        var items = new List<SavedMessage>();
        try
        {
#pragma warning disable CA1422 // Keep compatibility with notifications posted before Android 13.
            var recent = extras?.GetParcelableArray("android.messages") ?? [];
            var earlier = extras?.GetParcelableArray("android.messages.historic") ?? [];
            var self = OperatingSystem.IsAndroidVersionAtLeast(28)
                ? extras?.GetParcelable(Notification.ExtraMessagingPerson) as Person : null;
            string? selfName = OperatingSystem.IsAndroidVersionAtLeast(28) ? self?.Name : null;
            selfName ??= extras?.GetCharSequence(Notification.ExtraSelfDisplayName)?.ToString();
            foreach (var (value, historic) in earlier.Select(value => (value, true))
                         .Concat(recent.Select(value => (value, false))).TakeLast(50))
            {
                if (value is not Bundle message || message.GetCharSequence("text")?.ToString() is not { Length: > 0 } text)
                    continue;
                var person = OperatingSystem.IsAndroidVersionAtLeast(28)
                    ? message.GetParcelable("sender_person") as Person : null;
                string? sender = (OperatingSystem.IsAndroidVersionAtLeast(28) ? person?.Name : null)
                    ?? message.GetCharSequence("sender")?.ToString();
                bool outgoing = sender is null || (OperatingSystem.IsAndroidVersionAtLeast(28) && person is not null && self is not null
                    ? IsMessagingUser(person, self) : sender == selfName);
                long time = message.GetLong("time", notification.PostTime);
                if (time is <= 0 or > 253402300799999) time = notification.PostTime;
                string author = outgoing ? "You" : sender!;
                var item = new SavedMessage(notification.PackageName!, thread, title, author[..Math.Min(300, author.Length)],
                    text[..Math.Min(4000, text.Length)], time, outgoing);
                items.Add(item);
                if (!historic && !outgoing && OperatingSystem.IsAndroidVersionAtLeast(28) &&
                    (latestSender is null || latestSender.Value.Message.Time <= time))
                    latestSender = (item, person?.Icon);
                if (historic)
                    historicCount++;
            }
#pragma warning restore CA1422
        }
        catch (Java.Lang.RuntimeException) { }
        if (items.Count == historicCount && preview.Length > 0)
            items.Add(new(notification.PackageName!, thread, title, remoteReplyPreview ? "You" : title, preview,
                notification.PostTime, remoteReplyPreview));
        return items.ToArray();
    }

    [System.Runtime.Versioning.SupportedOSPlatform("android28.0")]
    private static bool IsMessagingUser(Person sender, Person self)
    {
        if (!string.IsNullOrEmpty(sender.Key) && !string.IsNullOrEmpty(self.Key))
            return sender.Key == self.Key;
        if (!string.IsNullOrEmpty(sender.Uri) && !string.IsNullOrEmpty(self.Uri))
            return sender.Uri == self.Uri;
        return sender.Name == self.Name;
    }

    public static bool Dismiss(string key)
    {
        ConversationService? service;
        lock (Gate)
        {
            if (!Notifications.TryGetValue(key, out var notification) || !notification.Dismissible)
                return false;
            service = current;
        }
        if (service is null) return false;
        try
        {
            service.CancelNotification(key);
            return true;
        }
        catch (Java.Lang.RuntimeException) { return false; }
    }
    public static bool Snooze(string key, long milliseconds)
    {
        if (!OperatingSystem.IsAndroidVersionAtLeast(26) || current is null)
            return false;
        try
        {
            current.SnoozeNotification(key, Math.Clamp(milliseconds, 60000, 86400000));
            return true;
        }
        catch (Java.Lang.RuntimeException) { return false; }
    }
    public static string Thread(Conversation notification) => notification.ThreadId ?? notification.Title;

    internal static string? ThreadScope(Context? context, UserHandle? profile)
    {
        if (profile is null || context?.GetSystemService(Context.UserService) is not UserManager users)
            return null;
        try
        {
            long serial = users.GetSerialNumberForUser(profile);
            return serial >= 0 ? $"notification-thread:{serial}:" : null;
        }
        catch (Java.Lang.SecurityException) { return null; }
    }
    public static bool CanReply(string key)
    {
        lock (Gate)
            return ReplyActions.ContainsKey(key);
    }

    internal static bool CanContinueReply(string package, string thread)
    {
        lock (Gate)
            return followUpReply is { } retained && retained.Target.Matches(package, thread);
    }

    internal static void EndReplySession()
    {
        lock (Gate)
            followUpReply = null;
    }

    internal static bool ReplyInThread(Context context, string package, string thread, string text, out SavedMessage? sent)
    {
        Conversation? source;
        lock (Gate)
        {
            source = ThreadSnapshot(package, thread).FirstOrDefault(item => ReplyActions.ContainsKey(item.Key));
            if (source is null && followUpReply is { } retained && retained.Target.Matches(package, thread))
                source = retained.Source;
        }
        sent = null;
        return source is not null && Reply(context, source, text, out sent, keepForFollowUp: true);
    }

    public static void CaptureAvailableHistory()
    {
        var service = current;
        var rankings = service?.CurrentRanking;
        foreach (var item in service?.GetActiveNotifications() ?? [])
            Capture(item, rankings, out _);
    }
    public static bool Reply(Context context, Conversation notification, string text) => Reply(context, notification, text, out _);

    private static bool Reply(Context context, Conversation notification, string text, out SavedMessage? sent, bool keepForFollowUp = false)
    {
        sent = null;
        if (((KeyguardManager?)context.GetSystemService(Context.KeyguardService))?.IsDeviceLocked == true)
            return false;
        ConversationReplyTarget<Notification.Action> target;
        PendingIntent pending;
        RemoteInput[] inputs;
        ConversationInboxBadge? answeredBadge;
        var reply = new SavedMessage(notification.Package, Thread(notification), notification.Title, "You", text,
            DateTimeOffset.Now.ToUnixTimeMilliseconds(), true);
        lock (Gate)
        {
            var continued = keepForFollowUp && followUpReply is { } retained && retained.Source.Key == notification.Key
                ? retained.Target : null;
            var candidate = ConversationReplyTarget<Notification.Action>.ForThread(ReplyActions.GetValueOrDefault(notification.Key),
                continued, notification.Package, reply.Thread);
            if (candidate?.Action.ActionIntent is not { } actionIntent ||
                candidate.Action.GetRemoteInputs()?.Where(i => i.AllowFreeFormInput).ToArray() is not { Length: > 0 } remoteInputs)
                return false;
            target = candidate;
            pending = actionIntent;
            inputs = remoteInputs;
            answeredBadge = Notifications.GetValueOrDefault(notification.Key)?.InboxBadge;
            // The app can remove the notification as soon as it receives the reply.
            if (keepForFollowUp)
            {
                bool shared = ReplyActions.Values.Any(other => !other.Matches(notification.Package, reply.Thread) &&
                    pending.Equals(other.Action.ActionIntent));
                followUpReply = shared ? null : (notification, target);
            }
            RecentReplies.Add(reply);
            if (RecentReplies.Count > 64)
                RecentReplies.RemoveAt(0);
        }
        try
        {
            using var fill = new Intent();
            using var results = new Bundle();
            foreach (var input in inputs)
                results.PutCharSequence(input.ResultKey, text);
            RemoteInput.AddResultsToIntent(inputs, fill, results);
            pending.Send(context, 0, fill);
        }
        catch (Exception e) when (e is PendingIntent.CanceledException or Java.Lang.RuntimeException)
        {
            lock (Gate)
            {
                RecentReplies.Remove(reply);
                if (ReplyActions.TryGetValue(notification.Key, out var latest) && ReferenceEquals(latest, target))
                    ReplyActions.Remove(notification.Key);
                if (followUpReply is { } retained && ReferenceEquals(retained.Target, target))
                    followUpReply = null;
            }
            return false;
        }
        sent = reply;
        bool badgeChanged = false;
        lock (Gate)
        {
            if (answeredBadge is not null && Notifications.TryGetValue(notification.Key, out var active) &&
                active.InboxBadge is { Answered: false } currentBadge && currentBadge.SameIncomingAs(answeredBadge))
            {
                Notifications[notification.Key] = active with { InboxBadge = currentBadge with { Answered = true } };
                badgeChanged = currentBadge.Counted;
            }
        }
        if (badgeChanged) Changed?.Invoke();
        // The PendingIntent has already been sent; a local history error must never invite a duplicate reply.
        try
        {
            var saved = new StateStore(context).Load();
            bool protectedSource = saved.HideProtectedPreviews && saved.Apps.Any(p => p.Key.StartsWith(notification.Package + "/", StringComparison.Ordinal) && p.Value.BiometricLocked);
            if (saved.KeepMessageHistory && !protectedSource)
            {
                using var history = new MessageHistory(context);
                history.Add(sent);
            }
        }
        catch (Exception e) when (e is IOException or Java.Lang.RuntimeException) { }
        return true;
    }
}
