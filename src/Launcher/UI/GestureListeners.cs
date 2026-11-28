using Android.App;
using Android.Views;
using Android.Views.Animations;

namespace LauncherApp.UI;

public sealed class SheetDragListener(View sheet, Dialog dialog, float threshold, Action<View>? committed = null) : Java.Lang.Object, View.IOnTouchListener
{
    private float startY;
    private long started;
    public bool OnTouch(View? view, MotionEvent? e)
    {
        if (e is null)
            return false;
        switch (e.ActionMasked)
        {
            case MotionEventActions.Down:
                startY = e.RawY;
                started = System.Environment.TickCount64;
                sheet.Animate()?.Cancel();
                view?.Parent?.RequestDisallowInterceptTouchEvent(true);
                return true;
            case MotionEventActions.Move:
                sheet.TranslationY = Math.Max(0, e.RawY - startY);
                return true;
            case MotionEventActions.Up:
                float distance = Math.Max(0, e.RawY - startY);
                float velocity = distance / Math.Max(.001f, (System.Environment.TickCount64 - started) / 1000f);
                if (distance > threshold || distance > threshold * .3f && velocity > threshold * 5)
                {
                    committed?.Invoke(view ?? sheet);
                    sheet.Animate()!.TranslationY(sheet.Height).SetDuration(180).WithEndAction(new Java.Lang.Runnable(dialog.Dismiss)).Start();
                }
                else
                    sheet.Animate()!.TranslationY(0).SetDuration(180).SetInterpolator(new DecelerateInterpolator()).Start();
                return true;
            case MotionEventActions.Cancel:
                sheet.Animate()!.TranslationY(0).SetDuration(180).Start();
                return true;
        }
        return true;
    }
}

/// <summary>Arbitrates swipes before child action buttons while leaving vertical motion to the scroll view.</summary>
internal sealed class NotificationSwipeRow : Android.Widget.LinearLayout
{
    private static readonly Android.OS.Handler Main = new(Android.OS.Looper.MainLooper!);
    private readonly bool dismissible;
    private readonly Func<bool> dismiss;
    private readonly Action persistent;
    private readonly Action<View, bool> feedback;
    private readonly Action? touchStarted;
    private readonly float density;
    private readonly int slop;
    private float startX, startY;
    private long startTime;
    private bool dragging, vertical, settling;

    public NotificationSwipeRow(Android.Content.Context context, bool dismissible, Func<bool> dismiss, Action persistent,
        Action<View, bool> feedback, Action? touchStarted = null) : base(context)
    {
        this.dismissible = dismissible;
        this.dismiss = dismiss;
        this.persistent = persistent;
        this.feedback = feedback;
        this.touchStarted = touchStarted;
        density = Resources!.DisplayMetrics!.Density;
        slop = ViewConfiguration.Get(context)!.ScaledTouchSlop;
        Orientation = Android.Widget.Orientation.Vertical;
    }

    public override bool DispatchTouchEvent(MotionEvent? e)
    {
        if (e is null) return false;
        if (settling) return true;
        float dx = e.RawX - startX, dy = e.RawY - startY;
        switch (e.ActionMasked)
        {
            case MotionEventActions.Down:
                touchStarted?.Invoke();
                Animate()!.Cancel();
                TranslationX = 0;
                Alpha = 1;
                startX = e.RawX;
                startY = e.RawY;
                startTime = e.EventTime;
                dragging = vertical = false;
                break;
            case MotionEventActions.Move:
                if (!dragging && !vertical)
                {
                    if (Math.Abs(dy) > slop && Math.Abs(dy) >= Math.Abs(dx)) vertical = true;
                    if (!vertical && Math.Abs(dx) > slop && Math.Abs(dx) > Math.Abs(dy) * 1.3f)
                    {
                        using var cancel = MotionEvent.Obtain(e)!;
                        cancel.Action = MotionEventActions.Cancel;
                        base.DispatchTouchEvent(cancel);
                        CancelLongPress();
                        Parent?.RequestDisallowInterceptTouchEvent(true);
                        dragging = true;
                    }
                }
                if (dragging)
                {
                    TranslationX = dismissible ? dx : Math.Clamp(dx * .22f, -24 * density, 24 * density);
                    Alpha = dismissible ? 1 - Math.Min(.65f, Math.Abs(dx) / Math.Max(1, Width)) : 1;
                    return true;
                }
                break;
            case MotionEventActions.Up when dragging:
                dragging = false;
                Parent?.RequestDisallowInterceptTouchEvent(false);
                float travel = Math.Abs(dx);
                float speed = travel / Math.Max(1, e.EventTime - startTime) * 1000;
                bool committed = travel >= Width * .35f || travel >= 32 * density && speed >= 850 * density;
                if (committed && dismissible)
                {
                    feedback(this, true);
                    settling = true;
                    Animate()!.TranslationX(Math.Sign(dx) * Width).Alpha(0).SetDuration(150).Start();
                    // A listener update may detach this view while it animates. Still deliver
                    // the user's dismissal once and let Android's removal callback update the feed.
                    Main.PostDelayed(() =>
                    {
                        bool requested = dismiss();
                        if (IsAttachedToWindow) PostDelayed(Restore, requested ? 400 : 0);
                    }, 150);
                }
                else
                {
                    if (committed && !dismissible) { feedback(this, false); persistent(); }
                    Restore();
                }
                return true;
            case MotionEventActions.Cancel:
            case MotionEventActions.PointerDown:
                if (dragging)
                {
                    dragging = false;
                    vertical = true;
                    Parent?.RequestDisallowInterceptTouchEvent(false);
                    Restore();
                    return true;
                }
                vertical = true;
                break;
        }
        return base.DispatchTouchEvent(e);
    }

    private void Restore()
    {
        settling = false;
        Animate()!.TranslationX(0).Alpha(1).SetDuration(170).SetInterpolator(new DecelerateInterpolator())!.Start();
    }
}
