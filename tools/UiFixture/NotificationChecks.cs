using Android.App;
using Android.Appwidget;
using Android.Content;
using Android.Graphics.Drawables;

namespace Launcher.UiFixture;

// Shell-only test entry point. All state and reported IDs belong to this fixture.
[BroadcastReceiver(Name = "com.launcher.uifixture.NotificationChecks", Exported = true, Permission = "android.permission.DUMP")]
public sealed class NotificationChecks : BroadcastReceiver
{
    private const string Alert = "launcher-check-alert";
    private const string Quiet = "launcher-check-silent";
    internal const string Tag = "launcher-notification-test";
    private static readonly Dictionary<int, string> Titles = new()
    {
        [41] = "Launcher QA swipe left", [42] = "Launcher QA swipe right", [43] = "Launcher QA direct reply",
        [44] = "Launcher QA ongoing", [45] = "Launcher QA silent"
    };

    public override void OnReceive(Context? context, Intent? intent)
    {
        if (context is null || intent is null) return;
        if (intent.GetStringExtra("operation") == "widget-label")
        {
            var component = ComponentName.UnflattenFromString(intent.GetStringExtra("component") ?? "");
            var provider = AppWidgetManager.GetInstance(context)?.InstalledProviders?
                .FirstOrDefault(p => p.Provider?.Equals(component) == true && p.Profile?.Equals(Android.OS.Process.MyUserHandle()) == true);
            var label = provider?.LoadLabel(context.PackageManager);
            ResultData = "label=" + (string.IsNullOrWhiteSpace(label) ? "" :
                Convert.ToBase64String(System.Text.Encoding.UTF8.GetBytes(label)));
            return;
        }
        var manager = (NotificationManager)context.GetSystemService(Context.NotificationService)!;
        var prefs = context.GetSharedPreferences(Tag, FileCreationMode.Private)!;
        switch (intent.GetStringExtra("operation"))
        {
            case "post" when Titles.TryGetValue(intent.GetIntExtra("id", 0), out var title):
                int id = intent.GetIntExtra("id", 0);
                manager.CreateNotificationChannel(new NotificationChannel(Alert, "Launcher checks", NotificationImportance.Default));
                manager.CreateNotificationChannel(new NotificationChannel(Quiet, "Silent launcher checks", NotificationImportance.Low));
                var builder = new Notification.Builder(context, id == 45 ? Quiet : Alert)
                    .SetGroup(Tag)
                    .SetCategory(Notification.CategoryMessage)
                    .SetSmallIcon(Android.Resource.Drawable.IcDialogEmail)
                    .SetContentTitle(title)
                    .SetContentText("Synthetic launcher notification")
                    .SetOngoing(id == 44);
                if (id == 43)
                {
                    var pending = PendingIntent.GetBroadcast(context, id, new Intent(context, typeof(CheckReply)),
                        PendingIntentFlags.UpdateCurrent | PendingIntentFlags.Mutable)!;
                    var action = new Notification.Action.Builder((Icon?)null, "Reply", pending)
                        .AddRemoteInput(new RemoteInput.Builder("reply").SetLabel("Reply").Build()).Build();
                    builder.AddAction(action);
                }
                manager.Notify(Tag, id, builder.Build());
                break;
            case "cleanup":
                foreach (int testId in Titles.Keys) manager.Cancel(Tag, testId);
                prefs.Edit()!.Clear()!.Commit();
                break;
        }
        var ids = (manager.GetActiveNotifications() ?? []).Where(n => n.Tag == Tag).Select(n => n.Id).Order();
        ResultData = "ids=" + string.Join(",", ids) + "|reply=" + prefs.GetBoolean("verified", false);
    }
}

[BroadcastReceiver(Name = "com.launcher.uifixture.CheckReply", Exported = false)]
public sealed class CheckReply : BroadcastReceiver
{
    public override void OnReceive(Context? context, Intent? intent)
    {
        if (context is null || intent is null) return;
        var result = RemoteInput.GetResultsFromIntent(intent)?.GetCharSequence("reply")?.ToString();
        context.GetSharedPreferences(NotificationChecks.Tag, FileCreationMode.Private)!.Edit()!
            .PutBoolean("verified", result == "LauncherFixtureReply")!.Commit();
    }
}
