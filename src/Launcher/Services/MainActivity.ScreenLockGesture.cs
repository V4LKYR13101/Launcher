
using Android.Views;
using Android.Widget;
using LauncherApp.Services;

namespace LauncherApp;

public partial class MainActivity
{
    private long lastEmptyTapAt;
    private float lastEmptyTapX;
    private float lastEmptyTapY;

    private long homeTouchSequence, lastEmptyTapSequence;

    private void AttachScreenLockGesture(LinearLayout surface)
    {
        bool tap = false;
        float downX = 0, downY = 0;
        var config = ViewConfiguration.Get(this)!;
        int slop = config.ScaledTouchSlop, doubleTapSlop = config.ScaledDoubleTapSlop;
        // Observe the coordinates without consuming touch events.
        // Existing scrolling, swiping and long presses remain intact.
        surface.Touch += (_, args) =>
        {
            if (args.Event is { } touch)
            {
                switch (touch.ActionMasked)
                {
                    case MotionEventActions.Down:
                        tap = true;
                        downX = touch.RawX;
                        downY = touch.RawY;
                        break;
                    case MotionEventActions.PointerDown:
                    case MotionEventActions.Cancel:
                        tap = false;
                        break;
                    case MotionEventActions.Move:
                    case MotionEventActions.Up:
                        tap &= Math.Abs(touch.RawX - downX) <= slop && Math.Abs(touch.RawY - downY) <= slop;
                        if (touch.ActionMasked == MotionEventActions.Up && tap &&
                            touch.EventTime - touch.DownTime < ViewConfiguration.LongPressTimeout)
                            HandleBackgroundTap(touch.RawX, touch.RawY, touch.EventTime, doubleTapSlop);
                        break;
                }
            }

            args.Handled = false;
        };
    }

    private void HandleBackgroundTap(float x, float y, long now, int doubleTapSlop)
    {
        if (!state.DoubleTapToLock ||
            searching ||
            openSheetCount > 0 ||
            appLayer is not null ||
            page is not ("Root" or "Tiles") ||
            TouchWithin(statusTime, x, y) || TouchWithin(statusDate, x, y) ||
            TouchWithin(statusNotificationText, x, y) || TouchWithin(homeBattery, x, y) ||
            TouchWithin(homeWeatherSlot, x, y))
        {
            lastEmptyTapAt = 0;
            return;
        }

        // Exclude visible content regions, including non-clickable
        // labels, cards and widget surfaces.
        for (int i = 0; i < body.ChildCount; i++)
        {
            var child = body.GetChildAt(i);

            if (child is null or Space ||
                child.Visibility != ViewStates.Visible)
                continue;

            if (TouchWithin(child, x, y))
            {
                lastEmptyTapAt = 0;
                return;
            }
        }

        bool withinTime =
            lastEmptyTapAt > 0 && lastEmptyTapSequence + 1 == homeTouchSequence &&
            now - lastEmptyTapAt <= ViewConfiguration.DoubleTapTimeout;
        float dx = x - lastEmptyTapX, dy = y - lastEmptyTapY;
        bool withinDistance = dx * dx + dy * dy <= doubleTapSlop * doubleTapSlop;

        if (withinTime && withinDistance)
        {
            lastEmptyTapAt = 0;
            LockScreenFromGesture();
            return;
        }

        lastEmptyTapAt = now;
        lastEmptyTapSequence = homeTouchSequence;
        lastEmptyTapX = x;
        lastEmptyTapY = y;
    }

    private void LockScreenFromGesture()
    {
        if (!HasScreenLockConsent)
        {
            bool connected = SystemPanelService.IsEnabled(this);
            ShowScreenLockConsent(connected ? Resource.String.gesture_lock_consent_lock_now : Resource.String.gesture_lock_consent_settings, () =>
            {
                if (!connected)
                    OpenGestureAccessibilitySettings();
                else if (state.DoubleTapToLock)
                    LockScreenFromGesture();
            });
            return;
        }
        if (!SystemPanelService.IsEnabled(this))
        {
            Toast(
                Localize(Resource.String.gesture_lock_enable_access));
            return;
        }

        Haptic(root, HapticCue.Commit);

        if (!SystemPanelService.TryLockScreen())
        {
            Toast(
                Localize(Resource.String.ui_android_could_not_lock_the_screen) +
                Localize(Resource.String.ui_check_that_launcher_accessibility_is_connected));
        }
    }
}
