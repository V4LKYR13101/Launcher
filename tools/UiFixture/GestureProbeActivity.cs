using Android.App;
using Android.Appwidget;
using Android.Graphics;
using Android.OS;
using Android.Views;
using Android.Widget;
using LauncherApp.UI;

namespace Launcher.UiFixture;

// RemoteViews prohibits HorizontalScrollView. Exercise the real host gesture arbiter with
// Android's native scrolling descendant in an isolated, content-free AppWidgetHostView.
[Activity(Name = "com.launcher.uifixture.GestureProbeActivity", Exported = true, Label = "Widget gesture check")]
public sealed class GestureProbeActivity : Activity
{
    private TodayScrollView today = null!;
    private HorizontalScrollView strip = null!;
    private TextView result = null!;
    private float downX, downY;
    private bool classified, claimed;

    protected override void OnCreate(Bundle? savedInstanceState)
    {
        base.OnCreate(savedInstanceState);
        int D(int dp) => (int)(dp * Resources!.DisplayMetrics!.Density + .5f);
        var root = new LinearLayout(this) { Orientation = Orientation.Vertical };
        var reset = new Button(this) { Text = "Reset horizontal probe" };
        result = new TextView(this);
        root.AddView(reset);
        root.AddView(result);
        today = new TodayScrollView(this);
        var page = new LinearLayout(this) { Orientation = Orientation.Vertical };
        today.AddView(page);
        page.AddView(new View(this), new LinearLayout.LayoutParams(-1, D(70)));
        var appWidget = new AppWidgetHostView(this);
        strip = new HorizontalScrollView(this) { ContentDescription = "Horizontal fixture viewport" };
        var items = new LinearLayout(this) { Orientation = Orientation.Horizontal };
        for (int i = 0; i < 18; i++)
        {
            var cell = new TextView(this) { Text = $"Item {i + 1}", Gravity = GravityFlags.Center, TextSize = 20 };
            cell.SetBackgroundColor(i % 2 == 0 ? Color.DarkGray : Color.Black);
            items.AddView(cell, new LinearLayout.LayoutParams(D(128), -1));
        }
        strip.AddView(items);
        appWidget.AddView(strip, new FrameLayout.LayoutParams(-1, -1));
        page.AddView(appWidget, new LinearLayout.LayoutParams(-1, D(160)));
        page.AddView(new View(this), new LinearLayout.LayoutParams(-1, D(1200)));
        root.AddView(today, new LinearLayout.LayoutParams(-1, 0, 1));
        reset.Click += (_, _) =>
        {
            strip.Fling(0);
            strip.ScrollTo(0, 0);
            today.ScrollTo(0, 0);
            classified = claimed = false;
            Report();
        };
        strip.ScrollChange += (_, _) => Report();
        SetContentView(root);
        Report();
    }

    public override bool DispatchTouchEvent(MotionEvent? ev)
    {
        if (ev is null) return false;
        if (ev.ActionMasked == MotionEventActions.Down)
        {
            downX = ev.RawX;
            downY = ev.RawY;
            classified = claimed = false;
        }
        if (ev.ActionMasked == MotionEventActions.Move && !classified)
        {
            float dx = ev.RawX - downX, dy = ev.RawY - downY;
            if (Math.Abs(dx) > ViewConfiguration.Get(this)!.ScaledTouchSlop && Math.Abs(dx) > Math.Abs(dy) * 1.3f)
            {
                classified = true;
                claimed = today.WidgetConsumesDrag(dx, dy);
            }
        }
        bool handled = base.DispatchTouchEvent(ev);
        if (ev.ActionMasked == MotionEventActions.Up) result.Post(Report);
        return handled;
    }

    private void Report() => result.Text = $"PROBE x={strip.ScrollX} y={today.ScrollY} classified={classified} claimed={claimed}";
}
