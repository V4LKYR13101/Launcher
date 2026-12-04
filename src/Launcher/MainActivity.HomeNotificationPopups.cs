using Android.App;
using Android.Graphics;
using Android.Views;
using Android.Widget;
using LauncherApp.Services;
using AccessibilityManager = Android.Views.Accessibility.AccessibilityManager;
using ContentMode = Android.Views.Accessibility.ContentMode;

namespace LauncherApp;

public partial class MainActivity
{
    private readonly Dictionary<string, Conversation> homeAlertGroup = new(StringComparer.Ordinal);
    private HomeNotificationPeel? homeAlert;
    private Conversation? homeAlertLatest;
    private Action? homeAlertTimeout;
    private long homeAlertQuietUntil;

    private bool CanShowHomeAlert() => state.HomeNotificationPopups && resumed && IsWallpaperHome && HasWindowFocus &&
        !previewingHomeNotification && !capturingStudioHome && openSheetCount == 0 && pageSlide is null &&
        GetSystemService(KeyguardService) is KeyguardManager { IsDeviceLocked: false } &&
        GetSystemService(NotificationService) is NotificationManager { CurrentInterruptionFilter: InterruptionFilter.All };

    private bool CanShowHomeAlert(Conversation item) => item.CanPreviewOnHome &&
        !state.QuickPanelExcludedApps.Contains(item.Package);

    private void HomeAlertPosted(Conversation item) => RunOnUiThread(() =>
    {
        if (IsDestroyed || IsFinishing || !CanShowHomeAlert() || !CanShowHomeAlert(item) ||
            ConversationService.FindNotification(item.Key) is not { CanPreviewOnHome: true } ||
            System.Environment.TickCount64 < homeAlertQuietUntil)
            return;

        var currentAlert = homeAlert;
        if (currentAlert is null)
        {
            if (AddHomeNotificationPeel() is not { } alert) return;
            alert.DismissRequested += () => HideHomeNotification();
            alert.Click += (_, _) => OpenAlert(preferSource: false);
            alert.OpenSourceRequested += () => OpenAlert(preferSource: true);

            void OpenAlert(bool preferSource)
            {
                if (!ReferenceEquals(homeAlert, alert)) return;
                var latest = homeAlertLatest;
                HideHomeNotification();
                if (latest is not null && CanShowHomeAlert())
                {
                    OpenNotification(latest, preferSource);
                }
            }

            homeAlertGroup.Add(item.Key, item);
            homeAlertLatest = item;
            alert.ShowItem(item, 0);
            alert.Reveal();
            return;
        }

        // Update the existing banner without restarting the reveal or extending the idle timeout.
        homeAlertGroup[item.Key] = item;
        if (currentAlert.IsOpening) return;
        homeAlertLatest = item;
        currentAlert.ShowItem(item, homeAlertGroup.Count - 1);
    });

    private readonly record struct HomeNotificationLayout(int Width, int HeightLimit, int ContentTop);

    private HomeNotificationLayout MeasureHomeNotification()
    {
        int width = Math.Min(Dp(410), root.Width - root.PaddingLeft - root.PaddingRight - 2 * Dp(50));
        int cutout = 0;
        if (state.HomeNotificationNotchSpacing && OperatingSystem.IsAndroidVersionAtLeast(28) && root.RootWindowInsets is { } insets)
        {
            cutout = insets.DisplayCutout?.SafeInsetTop ?? 0;
            if (OperatingSystem.IsAndroidVersionAtLeast(30))
                cutout = Math.Max(cutout, insets.GetInsetsIgnoringVisibility(WindowInsets.Type.DisplayCutout()).Top);
        }
        int contentTop = Math.Max(0, cutout - root.PaddingTop) + Dp(10);
        int available = root.Height - root.PaddingTop - root.PaddingBottom;
        return new HomeNotificationLayout(width, available / 2, contentTop);
    }

    private HomeNotificationPeel? AddHomeNotificationPeel()
    {
        var layout = MeasureHomeNotification();
        if (layout.Width < Dp(136) || layout.HeightLimit < layout.ContentTop + Dp(34)) return null;
        var alert = new HomeNotificationPeel(this, layout, state.HomeNotificationStyle);
        homeAlert = alert;
        homeAlertTimeout = () => HideHomeNotification();
        alert.IdleChanged += SetHomeNotificationIdle;
        root.AddView(alert, new FrameLayout.LayoutParams(layout.Width, layout.HeightLimit, GravityFlags.Top | GravityFlags.CenterHorizontal));
        return alert;
    }

    private void RefreshVisibleHomeNotification()
    {
        if (homeAlert is null || homeAlertLatest is not { } latest) return;
        if (!CanShowHomeAlert())
        {
            HideHomeNotification(animate: false);
            return;
        }
        int previousCount = homeAlertGroup.Count;
        foreach (var key in homeAlertGroup.Keys.ToArray())
        {
            if (ConversationService.FindNotification(key) is not { } active || !CanShowHomeAlert(active))
                homeAlertGroup.Remove(key);
        }
        if (!homeAlertGroup.ContainsKey(latest.Key))
        {
            if (homeAlert.IsOpening || homeAlertGroup.Values.MaxBy(item => item.Time) is not { } replacement)
            {
                HideHomeNotification(animate: false);
                return;
            }
            homeAlertLatest = latest = replacement;
        }
        if (homeAlertGroup.Count != previousCount)
            homeAlert.ShowItem(latest, homeAlertGroup.Count - 1);
    }

    private void SetHomeNotificationIdle(bool idle)
    {
        if (homeAlertTimeout is not { } timeout) return;
        handler.RemoveCallbacks(timeout);
        if (!idle) return;
        int delay = 4000;
        if (GetSystemService(AccessibilityService) is AccessibilityManager accessibility)
        {
            if (accessibility.IsTouchExplorationEnabled) delay = 8000;
            if (OperatingSystem.IsAndroidVersionAtLeast(29))
                delay = accessibility.GetRecommendedTimeoutMillis(delay, ContentMode.Text | ContentMode.Controls);
        }
        handler.PostDelayed(timeout, delay);
    }

    private void HideHomeNotification(bool animate = true)
    {
        if (homeAlert is not { } alert)
        {
            EndHomeNotificationPreview();
            return;
        }
        bool wasPreview = previewingHomeNotification;
        SetHomeNotificationIdle(false);
        homeAlertTimeout = null;
        homeAlert = null;
        homeAlertLatest = null;
        homeAlertGroup.Clear();
        if (!wasPreview) homeAlertQuietUntil = System.Environment.TickCount64 + 700;
        if (animate) alert.Retract(RemoveAlert);
        else RemoveAlert();

        void RemoveAlert()
        {
            root.RemoveView(alert);
            if (wasPreview) EndHomeNotificationPreview();
        }
    }

    private bool TouchWithinHomeNotification(MotionEvent touch) => homeAlert is { } alert &&
        TouchWithin(alert, touch) && alert.ContainsVisiblePoint(touch.RawX, touch.RawY);
}
