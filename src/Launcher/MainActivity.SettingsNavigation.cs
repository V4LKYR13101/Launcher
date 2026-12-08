namespace LauncherApp;

public partial class MainActivity
{
    private const string SettingsSearchScrollKey = "Settings search";
    private readonly Stack<string> settingsBackPages = new();

    private static bool IsSettingsPage(string name) => name is "Settings" or HomeSettingsPage or "Appearance" or
        "Motion & depth" or TodaySettingsPage or DeviceSettingsPage or
        "Apps & drawers" or KeyboardSettingsPage or "Notifications & panels" or HomeNotificationSettingsPage or SearchSettingsPage or "Image search" or DocumentSearchPage or SpeechSettingsPage or "People" or DownloadsSettingsPage or
        "Automatic theme" or "Updates" or "Grayscale setup" or "Integrations" or "Desktop companion" or
        "Drawers" or "Hidden" or "Permissions" or "Root settings" or "Weather" or WearSettingsPage or PermissionSetupPage;

    private static string CurrentSettingsPage(string name) => name switch
    {
        "Theme & wallpaper" => "Appearance",
        "Tiles & icons" => "Apps & drawers",
        "Navigation & status" => HomeSettingsPage,
        _ => name
    };

    private void TrackSettingsNavigation(string target)
    {
        if (target == page)
            return;

        if (target == "Quick panel" && IsSettingsPage(page))
        {
            settingsBackPages.Push(page);
            return;
        }

        if (!IsSettingsPage(target))
        {
            settingsBackPages.Clear();
            return;
        }

        if (!IsSettingsPage(page))
        {
            settingsBackPages.Clear();
            settingsQuery = "";
            homeScrollPositions.Remove("Settings");
            homeScrollPositions.Remove(SettingsSearchScrollKey);
        }

        settingsBackPages.Push(page);
    }

    private bool ReturnFromSettings()
    {
        while (settingsBackPages.TryPeek(out var current) && current == page)
            settingsBackPages.Pop();
        if (!settingsBackPages.TryPeek(out var previous) ||
            !(IsSettingsPage(page) || page == "Quick panel" && IsSettingsPage(previous)))
            return false;

        settingsBackPages.Pop();
        Navigate(previous, returningFromSettings: true);
        return true;
    }
}
