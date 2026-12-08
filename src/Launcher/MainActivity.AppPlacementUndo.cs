using Android.Views;
using Android.Widget;
using Launcher.Core;

namespace LauncherApp;

public partial class MainActivity
{
    private readonly record struct AppPlacement(string Drawer, int Order, bool Hidden)
    {
        internal static AppPlacement Capture(AppRule rule) => new(rule.DrawerId, rule.Order, rule.Hidden);
    }

    private sealed record PlacementChange(string AppId, AppRule Rule, AppPlacement Before, AppPlacement After);
    private sealed record AppPlacementUndo(LauncherState Owner, int Message, PlacementChange[] Changes);
    private AppPlacementUndo? appPlacementUndo;
    private View? appPlacementNotice;

    private void ChangeAppPlacement(int message, IEnumerable<string> ids, Action change)
    {
        var original = ids.Distinct().Where(state.Apps.ContainsKey)
            .Select(id => (Id: id, Rule: state.Apps[id], Before: AppPlacement.Capture(state.Apps[id]))).ToArray();
        change();
        var changed = original.Select(app => new PlacementChange(app.Id, app.Rule, app.Before, AppPlacement.Capture(app.Rule)))
            .Where(app => app.Before != app.After).ToArray();
        if (changed.Length == 0) return;
        var undo = new AppPlacementUndo(state, message, changed);
        appPlacementUndo = undo;
        handler.PostDelayed(() => DismissAppPlacementUndo(undo), 8000);
    }

    private void AddAppPlacementUndo()
    {
        appPlacementNotice = null;
        if (appPlacementUndo is not { } undo || !ReferenceEquals(undo.Owner, state)) return;
        var bar = Stack(true);
        bar.SetGravity(GravityFlags.CenterVertical);
        bar.SetPadding(Dp(14), 0, Dp(4), 0);
        bar.Background = Background(palette.Sheet, 14, palette.Divider);
        bar.AccessibilityLiveRegion = AccessibilityLiveRegion.Polite;
        bar.AddView(Text(Localize(undo.Message), 13), new LinearLayout.LayoutParams(0, -2, 1));
        bar.AddView(Button(Localize(Resource.String.ui_undo), () => WithProtectedSettings(() => RestoreAppPlacement(undo))),
            new LinearLayout.LayoutParams(-2, -2));
        bar.AddView(IconButton("close", Localize(Resource.String.ui_dismiss_layout_confirmation), () => DismissAppPlacementUndo(undo)),
            new LinearLayout.LayoutParams(Dp(48), Dp(48)));
        var position = Match();
        position.SetMargins(Dp(12), Dp(4), Dp(12), Dp(6));
        shell.AddView(bar, position);
        appPlacementNotice = bar;
    }

    private void DismissAppPlacementUndo(AppPlacementUndo undo)
    {
        if (!ReferenceEquals(appPlacementUndo, undo)) return;
        appPlacementUndo = null;
        if (appPlacementNotice is { Parent: ViewGroup parent } notice)
            parent.RemoveView(notice);
        appPlacementNotice = null;
    }

    private void RestoreAppPlacement(AppPlacementUndo undo)
    {
        if (!ReferenceEquals(appPlacementUndo, undo) || !ReferenceEquals(state, undo.Owner)) return;
        DismissAppPlacementUndo(undo);
        foreach (var app in undo.Changes)
        {
            if (!state.Apps.TryGetValue(app.AppId, out var rule) || !ReferenceEquals(rule, app.Rule) ||
                AppPlacement.Capture(rule) != app.After || !state.Drawers.Any(drawer => drawer.Id == app.Before.Drawer))
                return;
        }
        foreach (var app in undo.Changes)
            (app.Rule.DrawerId, app.Rule.Order, app.Rule.Hidden) = (app.Before.Drawer, app.Before.Order, app.Before.Hidden);
        Save();
        Render();
    }
}
