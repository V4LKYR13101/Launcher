namespace Launcher.Core;

public static class BackupRestore
{
    public static LauncherState Select(LauncherState current, LauncherState backup, bool appearance, bool apps, bool notes, bool workspace)
    {
        var original = LauncherState.Deserialize(current.Serialize());
        var incoming = LauncherState.Deserialize(backup.Serialize());
        var result = appearance ? incoming : original;
        var organisation = apps ? incoming : original;
        result.Apps = organisation.Apps;
        result.Drawers = organisation.Drawers;
        result.QuickAccessApps = organisation.QuickAccessApps;
        var content = notes ? incoming : original;
        result.Notes = content.Notes;
        result.Note = content.Note;
        result.DeletedNoteIds = content.DeletedNoteIds;
        content = workspace ? incoming : original;
        result.Reminders = content.Reminders;
        result.Timers = content.Timers;
        result.Tickets = content.Tickets;
        result.ExtraCards = content.ExtraCards;
        if (workspace)
        {
            var localWidgets = original.Widgets.Select(w => "widget:" + w.Id).ToHashSet();
            result.RootOrder = RestoreCardList(incoming.RootOrder, original.RootOrder, localWidgets);
            result.RootHidden = RestoreCardList(incoming.RootHidden, original.RootHidden, localWidgets);
            result.RootPinned = RestoreCardList(incoming.RootPinned, original.RootPinned, localWidgets);
        }
        else
        {
            result.RootOrder = original.RootOrder;
            result.RootHidden = original.RootHidden;
            result.RootPinned = original.RootPinned;
        }
        result.CollapsedCards = content.CollapsedCards;
        result.RssSources = content.RssSources;
        result.SavedArticles = content.SavedArticles;
        result.ReadArticleUrls = content.ReadArticleUrls;
        result.CalendarVisible = content.CalendarVisible;
        result.NotesVisible = content.NotesVisible;
        result.FocusCardVisible = content.FocusCardVisible;
        result.CalculatorVisible = content.CalculatorVisible;
        result.ResourcesVisible = content.ResourcesVisible;
        result.ShowMediaCard = content.ShowMediaCard;
        result.Weather = content.Weather;
        result.FeedImages = content.FeedImages;
        result.FeedArticleCount = content.FeedArticleCount;
        result.FeedUnreadOnly = content.FeedUnreadOnly;
        // Device grants, setup and widget bindings never come from a backup.
        result.Widgets = original.Widgets;
        result.Shortcuts = original.Shortcuts;
        result.CalendarIds = original.CalendarIds;
        result.SystemPanelEnabled = original.SystemPanelEnabled;
        result.KeepMessageHistory = original.KeepMessageHistory;
        result.SetupCompleted = original.SetupCompleted;
        result.Normalize();
        return result;
    }

    private static List<string> RestoreCardList(List<string> incoming, List<string> current, HashSet<string> localWidgets)
    {
        var cards = incoming.Where(id => !id.StartsWith("widget:", StringComparison.Ordinal)).ToList();
        for (int i = 0; i < current.Count; i++)
            if (localWidgets.Contains(current[i]))
                cards.Insert(Math.Min(i, cards.Count), current[i]);
        return cards;
    }
}
