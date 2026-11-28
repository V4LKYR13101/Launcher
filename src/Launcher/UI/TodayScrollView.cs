using Android.Appwidget;
using Android.Content;
using Android.Graphics;
using Android.Views;
using Android.Widget;

namespace LauncherApp.UI;

/// <summary>Lets an Android widget scroll before the enclosing Today page takes the drag.</summary>
internal sealed class TodayScrollView(Context context) : ScrollView(context)
{
    private readonly int touchSlop = ViewConfiguration.Get(context)!.ScaledTouchSlop;
    private readonly int[] screenLocation = new int[2];
    private AppWidgetHostView? touchedWidget;
    private float downX, downY;
    private bool widgetOwnsDrag;

    public override bool DispatchTouchEvent(MotionEvent? touch)
    {
        if (touch is null)
            return base.DispatchTouchEvent(touch);

        if (touch.ActionMasked == MotionEventActions.Down)
        {
            downX = touch.RawX;
            downY = touch.RawY;
            using var bounds = new Rect();
            touchedWidget = FindWidget(GetChildAt(0), bounds);
            widgetOwnsDrag = false;
        }

        try
        {
            return base.DispatchTouchEvent(touch);
        }
        finally
        {
            if (touch.ActionMasked is MotionEventActions.Up or MotionEventActions.Cancel)
            {
                touchedWidget = null;
                widgetOwnsDrag = false;
            }
        }
    }

    public override bool OnInterceptTouchEvent(MotionEvent? touch)
    {
        if (touch is null)
            return base.OnInterceptTouchEvent(touch);

        if (touch.ActionMasked == MotionEventActions.Down)
        {
            bool intercept = base.OnInterceptTouchEvent(touch);
            if (!intercept || touchedWidget is null)
                return intercept;

            using var bounds = new Rect();
            if (!CanScrollAt(touchedWidget, false, 1, bounds) && !CanScrollAt(touchedWidget, false, -1, bounds) &&
                !CanScrollAt(touchedWidget, true, 1, bounds) && !CanScrollAt(touchedWidget, true, -1, bounds))
                return true;

            // ScrollView normally takes DOWN during a fling. Let its native touch
            // handler stop the fling, but still dispatch this DOWN to the widget.
            base.OnTouchEvent(touch);
            return false;
        }

        if (touch.ActionMasked == MotionEventActions.Move && touchedWidget is not null)
        {
            if (widgetOwnsDrag)
                return false;

            float dx = touch.RawX - downX, dy = touch.RawY - downY;
            // ScrollView may still consider itself dragging after a stopped
            // fling. Wait for intent before allowing it to intercept again.
            if (Math.Max(Math.Abs(dx), Math.Abs(dy)) <= touchSlop)
                return false;

            widgetOwnsDrag = WidgetConsumesDrag(dx, dy);
            if (widgetOwnsDrag)
                return false;
            if (Math.Abs(dy) >= Math.Abs(dx))
                touchedWidget = null;
        }

        return base.OnInterceptTouchEvent(touch);
    }

    private AppWidgetHostView? FindWidget(View? view, Rect bounds)
    {
        if (view is null || !ContainsDown(view, bounds))
            return null;
        if (view is AppWidgetHostView widget)
            return widget;
        if (view is ViewGroup group)
            for (int i = group.ChildCount - 1; i >= 0; i--)
                if (FindWidget(group.GetChildAt(i), bounds) is { } child)
                    return child;
        return null;
    }

    internal bool WidgetConsumesDrag(float dx, float dy)
    {
        if (touchedWidget is null) return false;
        if (widgetOwnsDrag) return true;
        bool horizontal = Math.Abs(dx) > Math.Abs(dy);
        using var bounds = new Rect();
        return CanScrollAt(touchedWidget, horizontal, (horizontal ? dx : dy) < 0 ? 1 : -1, bounds);
    }

    private bool CanScrollAt(View? view, bool horizontal, int direction, Rect bounds)
    {
        if (view is null || !ContainsDown(view, bounds))
            return false;
        if (horizontal ? view.CanScrollHorizontally(direction) : view.CanScrollVertically(direction))
            return true;
        if (view is ViewGroup group)
            for (int i = group.ChildCount - 1; i >= 0; i--)
                if (CanScrollAt(group.GetChildAt(i), horizontal, direction, bounds))
                    return true;
        return false;
    }

    private bool ContainsDown(View view, Rect bounds)
    {
        if (view.Visibility != ViewStates.Visible || !view.GetLocalVisibleRect(bounds))
            return false;
        view.GetLocationOnScreen(screenLocation);
        return bounds.Contains((int)Math.Floor(downX - screenLocation[0]),
            (int)Math.Floor(downY - screenLocation[1]));
    }
}
