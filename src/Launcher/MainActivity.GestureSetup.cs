using Android.Content;
using Android.Provider;
using LauncherApp.Services;

namespace LauncherApp;

public partial class MainActivity
{
    private bool returnToGestureSettings;
    private const string ScreenLockConsent = "accepted-screen-lock-disclosure-v2";
    private ISharedPreferences GesturePermissions => GetSharedPreferences("gesture-permissions", FileCreationMode.Private)!;
    private bool HasScreenLockConsent => !LauncherDistribution.IsPlay || GesturePermissions.GetBoolean(ScreenLockConsent, false);

    private void AcceptScreenLockDisclosure() =>
        GesturePermissions.Edit()!.PutBoolean(ScreenLockConsent, true)!.Apply();

    private void ShowScreenLockConsent(int actionLabel, Action accepted) =>
        Sheet(Localize(Resource.String.gesture_lock_consent_title), (panel, _) =>
        {
            var disclosure = Text(Localize(Resource.String.gesture_lock_disclosure), 13, color: palette.Text);
            disclosure.SetLineSpacing(Dp(3), 1);
            disclosure.SetPadding(0, Dp(4), 0, Dp(8));
            panel.AddView(disclosure, Match());
        }, (footer, dialog) =>
        {
            DialogActions(footer,
                (Localize(Resource.String.gesture_lock_consent_decline), dialog.Dismiss),
                (Localize(actionLabel), () =>
                {
                    dialog.Dismiss();
                    AcceptScreenLockDisclosure();
                    accepted();
                }));
        });

    private void OpenGestureAccessibilitySettings()
    {
        returnToGestureSettings = true;
        OpenIntent(new Intent(Settings.ActionAccessibilitySettings));
    }

    private void SetLockGesture(bool enabled)
    {
        state.DoubleTapToLock = enabled;
        lastEmptyTapAt = 0;
        if (LauncherDistribution.IsPlay && !enabled)
            GesturePermissions.Edit()!.Remove(ScreenLockConsent)!.Apply();
        Save();
    }

    private void ShowGestureSetup() => Sheet(Localize(Resource.String.ui_screen_gestures), (panel, dialog) =>
    {
        if (!OperatingSystem.IsAndroidVersionAtLeast(28))
        {
            Paragraph(Localize(Resource.String.gesture_lock_requires_android), panel);
            return;
        }

        bool access = SystemPanelService.IsEnabled(this);
        ToggleRow(panel, Localize(Resource.String.ui_double_tap_to_lock_screen), state.DoubleTapToLock, enabled =>
        {
            if (enabled && !HasScreenLockConsent)
            {
                dialog.Dismiss();
                AskForConsent(enableGesture: true);
                return;
            }
            SetLockGesture(enabled);
            if (enabled && !access)
                RequestAccess();
        });
        Paragraph(Localize(Resource.String.ui_double_tap_an_empty_area_on_the_today_or) +
            Localize(Resource.String.ui_tapping_app_icons_widgets_and_other_controls_will_continue), panel);
        SectionCaption(panel, Localize(Resource.String.ui_required_access));
        SettingRow(panel, Localize(Resource.String.ui_launcher_accessibility),
            Localize(!access ? Resource.String.ui_not_connected_required_for_screen_locking :
                HasScreenLockConsent ? Resource.String.ui_connected_screen_locking_available : Resource.String.gesture_lock_consent_required),
            RequestAccess, "lock");

        if (access)
            panel.AddView(Button(Localize(Resource.String.ui_test_screen_lock), () =>
            {
                if (!state.DoubleTapToLock)
                {
                    Toast(Localize(Resource.String.gesture_lock_enable_toggle));
                    return;
                }
                dialog.Dismiss();
                LockScreenFromGesture();
            }), Match());

        void RequestAccess()
        {
            if (LauncherDistribution.IsPlay)
            {
                dialog.Dismiss();
                AskForConsent(enableGesture: false);
                return;
            }
            Confirm(Localize(Resource.String.ui_launcher_accessibility),
                Localize(Resource.String.gesture_panel_disclosure),
                Localize(Resource.String.gesture_lock_open_settings), () =>
                {
                    dialog.Dismiss();
                    OpenGestureAccessibilitySettings();
                });
        }

        void AskForConsent(bool enableGesture) =>
            ShowScreenLockConsent(access ? Resource.String.gesture_lock_consent_allow : Resource.String.gesture_lock_consent_settings, () =>
            {
                if (enableGesture)
                    SetLockGesture(true);
                if (access)
                    ShowGestureSetup();
                else
                    OpenGestureAccessibilitySettings();
            });
    }, (footer, dialog) => footer.AddView(Button(Localize(Resource.String.ui_done), dialog.Dismiss, true), Match()));
}
