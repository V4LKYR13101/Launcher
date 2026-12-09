namespace LauncherApp.Services;

public sealed record SavedMessage(string Package, string Thread, string Title, string Sender, string Text, long Time, bool Outgoing);

internal sealed record ConversationInboxBadge(string Thread, string Text, long Time, bool ReplyUpdate, bool Answered = false)
{
    internal bool Counted => !ReplyUpdate && !Answered;

    internal bool SameIncomingAs(ConversationInboxBadge other) =>
        Thread == other.Thread && Text == other.Text && Time == other.Time;

    internal ConversationInboxBadge PreserveAnswerFrom(ConversationInboxBadge? previous) =>
        previous is { Answered: true } && SameIncomingAs(previous) ? this with { Answered = true } : this;
}

internal sealed record ConversationReplyTarget<TAction>(string Package, string Thread, TAction Action) where TAction : class
{
    internal bool Matches(string package, string thread) => Package == package && Thread == thread;

    internal static ConversationReplyTarget<TAction>? ForThread(
        ConversationReplyTarget<TAction>? active, ConversationReplyTarget<TAction>? followUp, string package, string thread)
    {
        if (active?.Matches(package, thread) == true)
            return active;
        return followUp?.Matches(package, thread) == true ? followUp : null;
    }

    internal bool IsRetargeted(string package, string thread, bool reusesReplyRoute) =>
        reusesReplyRoute && !Matches(package, thread);

    internal static ConversationReplyTarget<TAction>? ForUpdate(
        ConversationReplyTarget<TAction>? previous, string package, string thread, TAction? action)
    {
        if (action is not null)
            return new(package, thread, action);
        // A media update can omit the action while the same notification and thread are active.
        return previous?.Matches(package, thread) == true ? previous : null;
    }
}

internal static class ConversationTimeline
{
    private const long ReplyEchoWindowMs = 5000;

    internal static SavedMessage[] Merge(IReadOnlyList<SavedMessage> posted, IEnumerable<SavedMessage> local, string selfLabel, int limit = 100)
    {
        var messages = posted.Concat(local.Where(message => !message.Outgoing ||
                !posted.Any(item => item.Outgoing && IsSameReply(item, message))))
            .DistinctBy(message => (message.Package, message.Thread, message.Time, message.Sender, message.Text, message.Outgoing))
            .ToArray();

        var echoes = FindReplyEchoes(messages, messages.Where(message => message.Outgoing), selfLabel);
        return messages.Where(message => !echoes.Contains(message)).OrderBy(message => message.Time).TakeLast(limit).ToArray();
    }

    internal static HashSet<SavedMessage> FindReplyEchoes(IEnumerable<SavedMessage> messages, IEnumerable<SavedMessage> sentReplies, string selfLabel)
    {
        // Some apps repost a direct reply with a literal self label but mark it as incoming.
        // Match each sent reply to at most one nearby echo in its own thread.
        var candidates = messages.Where(message => !message.Outgoing && IsSelfLabel(message.Sender, selfLabel)).Distinct().ToArray();
        var echoes = new HashSet<SavedMessage>();
        foreach (var sent in sentReplies.OrderBy(message => message.Time))
        {
            var echo = candidates.Where(message => !echoes.Contains(message) && IsSameReply(message, sent))
                .MinBy(message => Math.Abs(message.Time - sent.Time));
            if (echo is not null)
                echoes.Add(echo);
        }

        return echoes;
    }

    internal static (bool ReplyUpdate, SavedMessage? Incoming) NotificationPreview(IEnumerable<SavedMessage> currentMessages,
        string preview, bool remoteReplyPreview = false)
    {
        var ordered = currentMessages.OrderBy(message => message.Time).ToArray();
        if (ordered.LastOrDefault() is not { } latest)
            return (false, null);
        bool replyUpdate = latest.Outgoing || (latest.Text != preview &&
            (remoteReplyPreview || ordered.Any(message => message.Outgoing && message.Text == preview)));
        return (replyUpdate, replyUpdate ? ordered.LastOrDefault(message => !message.Outgoing) : null);
    }

    internal static bool IsSelfLabel(string sender, string selfLabel) =>
        sender.Equals("You", StringComparison.OrdinalIgnoreCase) || sender.Equals(selfLabel, StringComparison.OrdinalIgnoreCase);

    internal static string RecipientTitle(string title, IEnumerable<string?> knownNames, string selfLabel, string fallback)
    {
        bool IsRecipientName(string? name) => !string.IsNullOrWhiteSpace(name) && name != fallback && !IsSelfLabel(name, selfLabel);
        return IsRecipientName(title) ? title : knownNames.FirstOrDefault(IsRecipientName) ?? fallback;
    }

    internal static bool IsSameReply(SavedMessage first, SavedMessage second) =>
        first.Package == second.Package && first.Thread == second.Thread && first.Text == second.Text &&
        Math.Abs(first.Time - second.Time) < ReplyEchoWindowMs;
}
