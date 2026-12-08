using Android.Views;
using Android.Widget;
using LauncherApp.Services;

namespace LauncherApp;

public partial class MainActivity
{
    private const string TodaySettingsPage = "Today & widgets";
    private const string DeviceSettingsPage = "Device & data";
    private string? settingsResultPath;

    private sealed record SettingsSection(int Title, Action<LinearLayout> AddRows);

    private void AddSettingsDestinations(LinearLayout parent)
    {
        AddHomeSettingsLink(parent);
        SettingRow(parent, PageLabel("Apps & drawers"), Localize(Resource.String.settings_apps_summary),
            () => Navigate("Apps & drawers"), "grid");
        SettingRow(parent, PageLabel("Appearance"), Localize(Resource.String.settings_visual_summary),
            () => Navigate("Appearance"), "sun");
        SettingRow(parent, PageLabel(TodaySettingsPage), Localize(Resource.String.settings_today_summary),
            () => Navigate(TodaySettingsPage), "calendar");
        SettingRow(parent, PageLabel("Notifications & panels"), Localize(Resource.String.settings_notifications_summary),
            () => Navigate("Notifications & panels"), "message");
        AddKeyboardSetting(parent);
        AddSearchSettingsLink(parent);
        SettingRow(parent, PageLabel(DeviceSettingsPage), Localize(Resource.String.settings_device_summary),
            () => Navigate(DeviceSettingsPage), "phone");
    }

    private SettingsSection[] AppearanceSections() =>
    [
        new(Resource.String.ui_theme, AddThemeSettings),
        new(Resource.String.wallpaper_title, AddWallpaperSettings),
        new(Resource.String.settings_effects_title, AddVisualEffectsSettings)
    ];

    private SettingsSection[] DrawerSections() =>
    [
        new(Resource.String.settings_layout_title, parent =>
        {
            AddDrawerLayoutSettings(parent);
            AddDrawerColumnsSetting(parent, action => action());
            ToggleRow(parent, Localize(Resource.String.drawer_alphabet_index), state.ShowDrawerAlphabetIndex, enabled =>
            {
                state.ShowDrawerAlphabetIndex = enabled;
                Save();
            }, Localize(Resource.String.drawer_alphabet_index_keywords));
            AddDrawerHeadingSettings(parent, action => action());
        }),
        new(Resource.String.drawer_appearance, parent =>
        {
            AddDrawerBackgroundSetting(parent);
            AddAppearanceTileSettings(parent, action => action());
        }),
        new(Resource.String.ui_organise_apps, AddAppOrganisationSettings),
        new(Resource.String.ui_focus, AddFocusSetting)
    ];

    private SettingsSection[] TodaySections() =>
    [
        new(Resource.String.ui_today_cards, parent =>
        {
            SettingRow(parent, Localize(Resource.String.ui_today_cards_settings), Localize(Resource.String.ui_notes_cards_and_android_widgets),
                () => Navigate("Root settings"), "grid");
            AddMediaCardSetting(parent);
        }),
        new(Resource.String.ui_cards_feeds_weather, parent => AddContentSettings(parent, action => action())),
        new(Resource.String.ui_speech_audio, AddSpeechSettingsLink)
    ];

    private SettingsSection[] DeviceSections() =>
    [
        new(Resource.String.ui_setup_permissions, parent => AddDeviceSettings(parent, action => action())),
        new(Resource.String.ui_backup_restore, parent => AddBackupSettings(parent, action => action())),
        new(Resource.String.settings_device_title, AddDeviceLinks),
        new(Resource.String.ui_help, AddHelpLinks)
    ];

    private void RenderSections(IEnumerable<SettingsSection> sections)
    {
        foreach (var section in sections)
            section.AddRows(AddSettingsCard(Localize(section.Title)));
    }

    private void RenderAppearance() => RenderSections(AppearanceSections());
    private void RenderAppsAndDrawersSettings() => RenderSections(DrawerSections());
    private void RenderTodaySettings() => RenderSections(TodaySections());
    private void RenderDeviceSettings() => RenderSections(DeviceSections());

    private void AddVisualEffectsSettings(LinearLayout parent)
    {
        AddGlassSetting(parent);
        AddTouchGlowSetting(parent);
        SettingRow(parent, Localize(Resource.String.ui_haptic_feedback), state.HapticFeedback == "Off"
                ? Localize(Resource.String.ui_off)
                : HapticName(state.HapticFeedback) + Localize(Resource.String.ui_follows_android_touch_vibration),
            ShowHapticSettings, "phone", Localize(Resource.String.settings_motion_keywords));
        SettingRow(parent, PageLabel("Motion & depth"), state.LayeredInterface ? Localize(Resource.String.ui_layered_interface_on) : Localize(Resource.String.ui_layered_interface_off),
            () => Navigate("Motion & depth"), "focus", Localize(Resource.String.settings_motion_keywords));
    }

    private void AddMediaCardSetting(LinearLayout parent) =>
        ToggleRow(parent, Localize(Resource.String.ui_media_playback_card), state.ShowMediaCard, value =>
        {
            state.ShowMediaCard = value;
            Save();
        }, Localize(Resource.String.ui_music_now_playing));

    private void AddSystemPanelSetting(LinearLayout parent) =>
        SettingRow(parent, Localize(Resource.String.ui_system_panel), state.SystemPanelEnabled
                ? SystemPanelService.IsEnabled(this) ? Localize(Resource.String.ui_on_available_across_apps) : Localize(Resource.String.ui_on_enable_accessibility_access)
                : Localize(Resource.String.ui_off_controls_across_apps),
            ShowSystemPanelSettings, "phone");

    private void AddDeviceLinks(LinearLayout parent)
    {
        AddLanguageSetting(parent);
        SettingRow(parent, Localize(Resource.String.ui_privacy), Localize(Resource.String.ui_protected_previews_and_message_history),
            ShowPrivacyRecovery, "lock", Localize(Resource.String.ui_privacy_recovery));
        AddWearSettingsLink(parent);
        SettingRow(parent, Localize(Resource.String.ui_app_updates),
            Localize(LauncherDistribution.IsPlay ? Resource.String.ui_play_manages_updates : Resource.String.ui_check_for_a_new_launcher_version),
            () => Navigate("Updates"), "down");
    }

    private void AddHelpLinks(LinearLayout parent)
    {
        if (LauncherDistribution.IsPlay)
            SettingRow(parent, Localize(Resource.String.ui_play_privacy_policy), Localize(Resource.String.ui_play_privacy_summary), ShowPlayPrivacy, "lock");
        SettingRow(parent, Localize(Resource.String.ui_how_to_use_launcher), Localize(Resource.String.ui_gestures_drawers_and_customisation), ShowGuide, "note");
    }

    private void AddSettingsSearchGroup(string path, Action<LinearLayout> addRows)
    {
        int before = matchingSettings;
        var heading = Text(path, 12, true, palette.Muted);
        heading.SetPadding(0, Dp(12), 0, Dp(5));
        if (OperatingSystem.IsAndroidVersionAtLeast(28))
            heading.AccessibilityHeading = true;
        body.AddView(heading, Match());
        settingsResultPath = path;
        try { addRows(body); }
        finally { settingsResultPath = null; }
        if (matchingSettings == before)
            body.RemoveView(heading);
    }

    private void IndexSettingsSections(string pageName, IEnumerable<SettingsSection> sections)
    {
        foreach (var section in sections)
            AddSettingsSearchGroup(SettingsPath(pageName, Localize(section.Title)), section.AddRows);
    }

    private static string SettingsPath(string pageName, string section) => PageLabel(pageName) + " › " + section;

    private void RenderSettingsSearchResults()
    {
        IndexSettingsSections("Apps & drawers", DrawerSections());
        IndexSettingsSections("Appearance", AppearanceSections());
        AddSettingsSearchGroup(SettingsPath("Appearance", PageLabel("Motion & depth")),
            parent => AddAppearanceMotionSettings(parent, action => action()));

        AddSettingsSearchGroup(SettingsPath(HomeSettingsPage, Localize(Resource.String.ui_home_settings_details)), AddHomeDetailsSettings);
        AddSettingsSearchGroup(SettingsPath(HomeSettingsPage, Localize(Resource.String.ui_home_settings_clock)),
            parent => AddHomeClockSettings(parent, RenderBody));
        AddSettingsSearchGroup(SettingsPath(HomeSettingsPage, Localize(Resource.String.ui_home_settings_navigation)), AddHomeNavigationSettings);
        IndexSettingsSections(TodaySettingsPage, TodaySections());
        AddSettingsSearchGroup(SettingsPath(TodaySettingsPage, Localize(Resource.String.ui_today_cards)), AddTodayCardVisibilitySettings);
        AddSettingsSearchGroup(SettingsPath(TodaySettingsPage, PageLabel(SpeechSettingsPage)), AddSpeechActions);
        AddSettingsSearchGroup(PageLabel("Notifications & panels"), parent => RenderNotificationSettings(parent));
        AddSettingsSearchGroup(PageLabel(KeyboardSettingsPage), AddKeyboardOptions);
        AddSettingsSearchGroup(PageLabel(SearchSettingsPage), AddSearchOptions);
        AddSettingsSearchGroup(SettingsPath(SearchSettingsPage, PageLabel(DownloadsSettingsPage)), AddDownloadOptions);
        IndexSettingsSections(DeviceSettingsPage, DeviceSections());
        AddSettingsSearchGroup(PageLabel("Settings"), AddSettingsDestinations);

        if (matchingSettings == 0)
        {
            var empty = Text(Localize(Resource.String.ui_no_settings_match_value_try_theme_icon_voice_permissions, settingsQuery.Trim()), 14, color: palette.Muted);
            empty.SetPadding(0, Dp(20), 0, Dp(20));
            body.AddView(empty, Match());
        }
    }
}
