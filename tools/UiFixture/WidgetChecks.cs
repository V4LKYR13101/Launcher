using Android.App;
using Android.Appwidget;
using Android.Content;
using Android.Widget;
using R = UiFixture.Resource;

namespace Launcher.UiFixture;

// Fixed RemoteViews collections provide scrollable data when personal apps have no entries.
public abstract class CollectionWidget : AppWidgetProvider
{
    protected abstract int Layout { get; }
    public override void OnUpdate(Context? context, AppWidgetManager? manager, int[]? ids)
    {
        if (context is null || manager is null || ids is null) return;
        var items = new RemoteViews.RemoteCollectionItems.Builder();
        for (int i = 1; i <= 48; i++)
        {
            var row = new RemoteViews(context.PackageName, R.Layout.qa_widget_item);
            row.SetTextViewText(R.Id.qa_item_title, $"Fixture entry {i:00}");
            items.AddItem(i, row);
        }
        var views = new RemoteViews(context.PackageName, Layout);
        views.SetRemoteAdapter(R.Id.qa_collection, items.SetHasStableIds(true)!.SetViewTypeCount(1)!.Build()!);
        manager.UpdateAppWidget(ids, views);
    }
}

[BroadcastReceiver(Name = "com.launcher.uifixture.ListWidget", Label = "Launcher QA list", Exported = false)]
[IntentFilter(["android.appwidget.action.APPWIDGET_UPDATE"])]
[MetaData("android.appwidget.provider", Resource = "@xml/qa_list_info")]
public sealed class ListWidget : CollectionWidget
{
    protected override int Layout => R.Layout.qa_widget_list;
}

[BroadcastReceiver(Name = "com.launcher.uifixture.GridWidget", Label = "Launcher QA grid", Exported = false)]
[IntentFilter(["android.appwidget.action.APPWIDGET_UPDATE"])]
[MetaData("android.appwidget.provider", Resource = "@xml/qa_grid_info")]
public sealed class GridWidget : CollectionWidget
{
    protected override int Layout => R.Layout.qa_widget_grid;
}
