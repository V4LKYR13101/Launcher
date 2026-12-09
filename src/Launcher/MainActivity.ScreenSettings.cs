using Android.App;
using Android.Graphics;
using Android.Views;
using Android.Widget;
using LauncherApp.Services;
using LauncherApp.UI;

namespace LauncherApp;

public partial class MainActivity
{
    private sealed record ScreenSetting(int Title, string Glyph, Action Open, string? Detail = null, Color? Swatch = null);
    private static readonly string[] AvatarStripPositions = ["Top", "Bottom", "Off"];
    private static readonly string[] ConversationTabModes = ["Conversations", "Notifications", "Both"];

    private void QuickControls()
    {
        List<ScreenSetting> items =
        [
            new(Resource.String.wallpaper_title, "photo", ShowWallpaperChoice, WallpaperSummary()),
            new(Resource.String.ui_accent, "photo", ShowAccentChoice, AccentChoiceLabel, Color.ParseColor(palette.SourceAccent))
        ];
        if (OperatingSystem.IsAndroidVersionAtLeast(33))
            items.Add(new(Resource.String.glass_title, "focus", ShowGlassSettings));
        items.Add(new(Resource.String.studio_title, "photo", ShowStudio));
        items.Add(new(Resource.String.ui_quick_access, "pin", ShowQuickAccess));
        if (page == "Tiles")
            items.Add(new(Resource.String.ui_favorites_icon_size, "photo", ShowFavoritesIconSize, FavoritesIconSizeLabel(state.FavoritesIconScale)));
        items.Add(page == "Root" ? new(Resource.String.ui_add_widget, "plus", AddWidget)
            : new(Resource.String.ui_add_drawer, "plus", NewDrawer));
        ShowScreenSettingsMenu(Resource.String.ui_customize_home, items);
    }

    private void ShowTodaySettingsMenu() => ShowScreenSettingsMenu(Resource.String.settings_today_menu_title,
    [
        new(Resource.String.ui_arrange, "grip", BeginTodayLayout),
        new(Resource.String.ui_today_cards_settings, "grid", () => Navigate("Root settings")),
        new(Resource.String.ui_add_a_card, "plus", ShowAddCard),
        new(Resource.String.ui_add_widget, "grid", AddWidget),
        new(Resource.String.settings_today_title, "calendar", () => Navigate(TodaySettingsPage), Localize(Resource.String.settings_today_summary))
    ], softenBackdrop: true);

    private void ShowConversationSettingsMenu() => ShowScreenSettingsMenu(Resource.String.settings_conversations_menu_title,
    [
        new(Resource.String.thread_active_tabs, "grid", PickConversationTabMode, ConversationTabModeLabel(state.ConversationTabMode)),
        new(Resource.String.thread_avatar_strip, "photo", PickAvatarStripPosition, AvatarStripPositionLabel(state.ConversationAvatarPosition)),
        new(Resource.String.thread_filter_conversation_apps, "filter", PickConversationSources),
        new(Resource.String.ui_filter_notification_apps, "filter", PickNotificationSources),
        new(Resource.String.ui_message_history, "message", MessageHistorySettings, Localize(state.KeepMessageHistory
            ? Resource.String.ui_on_saving_new_messages : Resource.String.ui_off_optional_local_history)),
        new(Resource.String.ui_notification_access, "lock", OpenNotificationAccessSettings, Localize(ConversationService.Enabled(this)
            ? Resource.String.ui_on_manage_in_android_settings : Resource.String.ui_off_enable_to_show_notifications_in_launcher))
    ], softenBackdrop: true);

    private static string AvatarStripPositionLabel(string position) => Localize(position switch
    {
        "Bottom" => Resource.String.ui_bottom,
        "Off" => Resource.String.ui_off,
        _ => Resource.String.ui_top
    });

    private static string ConversationTabModeLabel(string mode) => Localize(mode switch
    {
        "Conversations" => Resource.String.thread_conversations,
        "Notifications" => Resource.String.ui_notifications,
        _ => Resource.String.thread_both_tabs
    });

    private void PickAvatarStripPosition()
    {
        var menu = Choose(Resource.String.thread_avatar_strip, AvatarStripPositions.Select(AvatarStripPositionLabel).ToArray(), index =>
        {
            string position = AvatarStripPositions[index];
            if (state.ConversationAvatarPosition == position) return;
            state.ConversationAvatarPosition = position;
            Save();
            RenderBody();
        }, selected: Array.IndexOf(AvatarStripPositions, state.ConversationAvatarPosition), floating: true);
        SoftenSettingsBackdrop(menu);
    }

    private void PickConversationTabMode()
    {
        var menu = Choose(Resource.String.thread_active_tabs, ConversationTabModes.Select(ConversationTabModeLabel).ToArray(), index =>
        {
            string mode = ConversationTabModes[index];
            if (state.ConversationTabMode == mode) return;
            state.ConversationTabMode = mode;
            state.ConversationMessagesOnly = state.ShowsConversationMessages;
            RefreshConversationTab();
        }, selected: Array.IndexOf(ConversationTabModes, state.ConversationTabMode), floating: true);
        SoftenSettingsBackdrop(menu);
    }

    private void ShowScreenSettingsMenu(int title, IEnumerable<ScreenSetting> items, bool softenBackdrop = false)
    {
        var menu = Sheet(Localize(title), (panel, dialog) =>
        {
            // Keep the same contrast treatment as Home's floating menu over glass and wallpaper.
            var ink = palette.Light ? Color.Black : Color.White;
            var backing = palette.Light ? new Color(255, 255, 255, 166) : new Color(0, 0, 0, 166);
            bool opening = false;
            foreach (var item in items)
                AddRow(item);
            AddRow(new(Resource.String.ui_settings, "settings", () => Navigate("Settings")));

            void AddRow(ScreenSetting item)
            {
                var row = Stack(true);
                row.SetGravity(GravityFlags.CenterVertical);
                row.SetMinimumHeight(Dp(56));
                var labels = Stack();
                labels.SetGravity(GravityFlags.CenterVertical);
                labels.SetPaddingRelative(0, Dp(6), Dp(10), Dp(6));
                labels.AddView(Text(Localize(item.Title), 16, true, ink), Match());
                if (!string.IsNullOrEmpty(item.Detail))
                {
                    var caption = Text(item.Detail, 12, color: ink);
                    caption.Background = Background(backing, 6);
                    caption.SetPaddingRelative(Dp(6), Dp(2), Dp(6), Dp(2));
                    labels.AddView(caption, new LinearLayout.LayoutParams(-2, -2) { TopMargin = Dp(3) });
                }
                row.AddView(labels, new LinearLayout.LayoutParams(0, -2, 1));
                var indicator = new FrameLayout(this)
                {
                    Background = Background(backing, 16),
                    ImportantForAccessibility = ImportantForAccessibility.NoHideDescendants
                };
                View mark = item.Swatch is { } color
                    ? new View(this) { Background = Background(color, 10, ink) }
                    : new GlyphView(this, item.Glyph, ink);
                indicator.AddView(mark, new FrameLayout.LayoutParams(Dp(19), Dp(19), GravityFlags.Center));
                row.AddView(indicator, new LinearLayout.LayoutParams(Dp(30), Dp(30)));
                TouchFeedback(row);
                row.Click += (_, _) =>
                {
                    if (opening) return;
                    opening = true;
                    // Release the outgoing sheet's glass before opening the next surface.
                    dialog.DismissEvent += OpenAfterDismiss;
                    dialog.Dismiss();
                };
                panel.AddView(row, Match());

                void OpenAfterDismiss(object? sender, EventArgs args)
                {
                    dialog.DismissEvent -= OpenAfterDismiss;
                    item.Open();
                }
            }
        }, floating: true);

        if (softenBackdrop)
            SoftenSettingsBackdrop(menu);
    }

    private void SoftenSettingsBackdrop(Dialog menu)
    {
        var backdrop = root;
        if (OperatingSystem.IsAndroidVersionAtLeast(31) && backdrop.IsHardwareAccelerated)
        {
            using var blur = RenderEffect.CreateBlurEffect(Dp(4), Dp(4), Shader.TileMode.Clamp!);
            backdrop.SetRenderEffect(blur);
            menu.DismissEvent += (_, _) =>
            {
                if (OperatingSystem.IsAndroidVersionAtLeast(31))
                    backdrop.SetRenderEffect(null);
            };
        }
    }
}
