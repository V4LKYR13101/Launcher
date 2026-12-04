using LauncherApp.Services;

namespace LauncherApp;

public partial class MainActivity
{
    private const string HomeNotificationSettingsPage = "Home notification pop-ups";
    private static readonly string[] HomeNotificationStyles = ["Compact", "Detailed", "AppOnly"];
    private bool previewingHomeNotification;

    private static string HomeNotificationStyleLabel(string style) => Localize(style switch
    {
        "Detailed" => Resource.String.home_notification_detailed,
        "AppOnly" => Resource.String.home_notification_app_only,
        _ => Resource.String.home_notification_compact
    });

    private void RenderHomeNotificationSettings()
    {
        var options = AddSettingsCard();
        ToggleRow(options, Localize(Resource.String.home_notification_popups), state.HomeNotificationPopups, enabled =>
        {
            state.HomeNotificationPopups = enabled;
            Save();
            if (enabled && !ConversationService.Enabled(this)) OpenNotificationAccessSettings();
        });
        SettingRow(options, Localize(Resource.String.home_notification_style), HomeNotificationStyleLabel(state.HomeNotificationStyle),
            () => Choose(Resource.String.home_notification_style, HomeNotificationStyles.Select(HomeNotificationStyleLabel).ToArray(), index =>
            {
                state.HomeNotificationStyle = HomeNotificationStyles[index];
                Save();
                RenderBody();
            }, Array.IndexOf(HomeNotificationStyles, state.HomeNotificationStyle)), "message");
        ToggleRow(options, Localize(Resource.String.home_notification_notch_spacing), state.HomeNotificationNotchSpacing, enabled =>
        {
            state.HomeNotificationNotchSpacing = enabled;
            Save();
        });
        if (!ConversationService.Enabled(this)) AddNotificationAccessSetting(options);
        Gap(options, 8);
        options.AddView(Button(Localize(Resource.String.home_notification_preview), ShowHomeNotificationPreview), Match());
    }

    private void ShowHomeNotificationPreview()
    {
        if (page != HomeNotificationSettingsPage || previewingHomeNotification) return;
        Navigate("Tiles", returningFromSettings: true);
        previewingHomeNotification = true;
        scene.ImportantForAccessibility = Android.Views.ImportantForAccessibility.NoHideDescendants;
        var previewScene = scene;
        var observer = root.ViewTreeObserver;
        if (observer?.IsAlive != true)
        {
            root.Post(ShowSampleOnHome);
            return;
        }

        bool queued = false;
        void AfterDraw(object? sender, EventArgs args)
        {
            if (queued) return;
            queued = true;
            root.Post(() =>
            {
                if (observer.IsAlive) observer.Draw -= AfterDraw;
                if (ReferenceEquals(scene, previewScene)) ShowSampleOnHome();
            });
        }
        observer.Draw += AfterDraw;
        root.Invalidate();
    }

    private void ShowSampleOnHome()
    {
        if (!previewingHomeNotification || !IsWallpaperHome || IsDestroyed || IsFinishing) return;
        if (AddHomeNotificationPeel() is not { } preview)
        {
            EndHomeNotificationPreview();
            return;
        }

        preview.ShowSample();
        preview.Click += (_, _) => HideHomeNotification();
        preview.DismissRequested += () => HideHomeNotification();
        preview.OpenSourceRequested += () => HideHomeNotification();
        preview.Reveal();
    }

    private void RestoreHomeNotificationSettingsPage()
    {
        if (!previewingHomeNotification) return;
        previewingHomeNotification = false;
        if (page == "Tiles") page = HomeNotificationSettingsPage;
    }

    private void EndHomeNotificationPreview()
    {
        if (!previewingHomeNotification) return;
        RestoreHomeNotificationSettingsPage();
        if (!IsDestroyed && !IsFinishing) Render();
    }
}
