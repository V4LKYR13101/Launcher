using Android.Views;
using Android.Widget;
using Android.App;
using Android.Graphics;
using LauncherApp.Services;
using LauncherApp.UI;
namespace LauncherApp;

public partial class MainActivity
{
    private readonly Dictionary<string, string> packageLabels = [];
    private readonly HashSet<string> expandedNotificationApps = [];
    private LiquidGlass? liquidGlass, dockGlass;
    private Task<Bitmap?>? glassWallpaper;
    private int? readableWallpaperId;

    private void ConfigureLiquidGlass()
    {
        liquidGlass = dockGlass = null;
        PrepareFilteredWallpaper();
        bool drawDock = (IsWallpaperHome || page == HomeSettingsPage) && state.ShowPinnedIconGlass;
        if (!OperatingSystem.IsAndroidVersionAtLeast(33) || !state.LiquidGlassCards
            || (!IsHomePage && page != "Quick panel" && !IsSettingsPage(page)))
            return;
        var glass = new LiquidGlass(scene, palette, pageLighting: !IsWallpaperHome && page != HomeSettingsPage);
        liquidGlass = glass;
        if (drawDock) dockGlass = glass;
        scene.Background = glass;
        LoadGlassWallpaper(glass);
    }

    private void RefreshLiquidGlassWallpaper()
    {
        if (!HasLocalBackground && OperatingSystem.IsAndroidVersionAtLeast(33) &&
            Android.OS.Environment.IsExternalStorageManager)
        {
            int? id = WallpaperManager.GetInstance(this)?.GetWallpaperId(WallpaperManagerFlags.System);
            if (readableWallpaperId != id)
            {
                glassWallpaper = null;
                systemStatusWallpaper = null;
            }
            readableWallpaperId = id;
        }
        if (OperatingSystem.IsAndroidVersionAtLeast(33) && (liquidGlass ?? dockGlass) is { } glass)
            LoadGlassWallpaper(glass);
    }

    [System.Runtime.Versioning.SupportedOSPlatform("android33.0")]
    private bool ApplyMediaGlassWallpaper(LiquidGlass glass)
    {
        if (!HasMediaWallpaper || homeMediaArtwork is not { } cover) return false;
        glass.SetWallpaper(cover, MediaArtworkShade(PageDimming) * 100 / 255, true, root);
        return true;
    }

    [System.Runtime.Versioning.SupportedOSPlatform("android33.0")]
    private async void LoadGlassWallpaper(LiquidGlass glass)
    {
        int dim = IsWallpaperHome ? 0 : ShowPageBackground ? state.WallpaperDim : 100;
        bool visible = ShowPageBackground || IsWallpaperHome || page == HomeSettingsPage;
        if (ApplyMediaGlassWallpaper(glass)) return;
        if (HasLocalBackground)
        {
            glass.SetWallpaper(filteredWallpaper ?? launcherWallpaperBitmap, dim, true, root, state.BackgroundZoom, state.BackgroundPositionX,
                state.BackgroundPositionY, state.BackgroundSource == "Colour" ? Color.ParseColor(state.BackgroundColour) : null, launcherWallpaperBitmap);
            return;
        }
        // Android 13+ may substitute its stock image when wallpaper access is
        // restricted. A live wallpaper is a separate compositor layer as well.
        if (!visible || !Android.OS.Environment.IsExternalStorageManager ||
            WallpaperManager.GetInstance(this)?.WallpaperInfo is not null)
        {
            glass.SetWallpaper(null, dim, visible);
            return;
        }
        var task = glassWallpaper ??= Task.Run(ReadGlassWallpaper);
        var image = await task;
        if (!IsDestroyed && !HasMediaWallpaper && ReferenceEquals(task, glassWallpaper) && ReferenceEquals(glass, liquidGlass ?? dockGlass))
        {
            glass.SetWallpaper(image, dim, visible, root);
            if (systemStatusWallpaper is null && image is not null)
            {
                systemStatusWallpaper = new LauncherWallpaperDrawable(image);
                HomeBackdropChanged?.Invoke();
            }
        }
    }

    private bool ApplyGlassCard(View card, float cornerDp = 22, Color? surface = null, NotificationGroup.StackDepth? stack = null,
        bool persistent = false, bool recycled = false, bool appIcon = false)
    {
        if (!OperatingSystem.IsAndroidVersionAtLeast(33) || liquidGlass is not { } glass)
            return false;
        if (recycled)
            glass.AddRecycledPanel(card, cornerDp, surface, stack, appIcon);
        else
            glass.AddPanel(card, cornerDp, surface, stack, persistent, appIcon);
        return true;
    }

    private Bitmap? ReadGlassWallpaper()
    {
        try
        {
            var manager = WallpaperManager.GetInstance(ApplicationContext!);
            using var probe = manager?.GetWallpaperFile(WallpaperManagerFlags.System);
            if (probe is null)
                return null;
            using var options = new BitmapFactory.Options { InJustDecodeBounds = true };
            BitmapFactory.DecodeFileDescriptor(probe.FileDescriptor, null, options);
            int sample = 1;
            while (Math.Max(options.OutWidth, options.OutHeight) / sample > 1600)
                sample *= 2;
            using var file = manager?.GetWallpaperFile(WallpaperManagerFlags.System);
            options.InJustDecodeBounds = false;
            options.InSampleSize = sample;
            using var raw = file is null ? null : BitmapFactory.DecodeFileDescriptor(file.FileDescriptor, null, options);
            return raw is null ? null : GlassPhotoFilter.TryCreate(raw);
        }
        catch (Java.Lang.RuntimeException) { return null; }
        catch (Java.IO.IOException) { return null; }
        catch (Java.Lang.OutOfMemoryError) { return null; }
        catch (OutOfMemoryException) { return null; }
    }
    private string PackageLabel(string package)
    {
        if (apps.FirstOrDefault(a => a.PackageName == package) is { } entry)
            return entry.Label;
        if (packageLabels.TryGetValue(package, out string? label))
            return label;
        try
        {
            var info = PackageManager!.GetApplicationInfo(package, Android.Content.PM.PackageInfoFlags.MetaData);
            label = PackageManager.GetApplicationLabel(info);
        }
        catch (Android.Content.PM.PackageManager.NameNotFoundException) { label = package.Split('.').Last(); }
        return packageLabels[package] = string.IsNullOrWhiteSpace(label) ? package : label;
    }

    private LinearLayout CreateNotificationAppHeader(string package, string label, Color ink, View? badge = null)
    {
        var header = Stack(true);
        header.SetGravity(GravityFlags.CenterVertical);
        header.SetMinimumHeight(Dp(48));
        header.SetPaddingRelative(Dp(4), Dp(6), Dp(4), Dp(6));
        var icon = NotificationIcon(package);
        icon.ImportantForAccessibility = ImportantForAccessibility.No;
        header.AddView(icon, new LinearLayout.LayoutParams(Dp(24), Dp(24)));
        var name = Text(label, 14, true, ink);
        name.SetPaddingRelative(Dp(10), 0, Dp(8), 0);
        name.SetMaxLines(2);
        name.Ellipsize = Android.Text.TextUtils.TruncateAt.End;
        var nameSpace = new LinearLayout.LayoutParams(0, -2, 1);
        if (badge is null)
        {
            header.AddView(name, nameSpace);
        }
        else
        {
            var title = Stack(true);
            title.SetGravity(GravityFlags.CenterVertical);
            title.AddView(name, new LinearLayout.LayoutParams(-2, -2, 1));
            title.AddView(badge, new LinearLayout.LayoutParams(-2, -2));
            var titleSpace = new FrameLayout(this);
            titleSpace.AddView(title, new FrameLayout.LayoutParams(-2, -2, GravityFlags.Start));
            header.AddView(titleSpace, nameSpace);
        }
        return header;
    }

    private void AddNotificationGroups(LinearLayout feed, IEnumerable<Conversation> notifications, bool actions = false)
    {
        // GroupBy keeps the order of first occurrence, so the latest item sets the app's position.
        foreach (var group in notifications.OrderByDescending(item => item.Time).GroupBy(item => item.Package))
        {
            string label = PackageLabel(group.Key);
            var items = group.ToArray();
            var section = Stack();
            section.Tag = "notification-group:" + group.Key;
            bool glass = liquidGlass is not null;
            var header = CreateNotificationAppHeader(group.Key, label, actions ? palette.Text : palette.Accent);
            int total = items.Length;
            View? chevron = null;
            if (total > 1)
            {
                chevron = new GlyphView(this, "down", actions ? palette.Muted : palette.Accent) { ImportantForAccessibility = ImportantForAccessibility.No };
                var count = Text(total.ToString(), 12, true, palette.Accent);
                count.ImportantForAccessibility = ImportantForAccessibility.No;
                if (actions)
                {
                    count.Gravity = GravityFlags.Center;
                    count.SetMinimumWidth(Dp(26));
                    count.SetPadding(Dp(7), Dp(3), Dp(7), Dp(3));
                    count.Background = glass ? Background(new Color(palette.Text.R, palette.Text.G, palette.Text.B, (byte)18), 10)
                        : Background(palette.Panel, 10, palette.Divider);
                    header.AddView(count, new LinearLayout.LayoutParams(-2, -2) { MarginEnd = Dp(6) });
                    header.AddView(chevron, new LinearLayout.LayoutParams(Dp(18), Dp(18)));
                }
                else
                {
                    header.AddView(chevron, new LinearLayout.LayoutParams(Dp(18), Dp(18)) { MarginEnd = Dp(8) });
                    header.AddView(count, new LinearLayout.LayoutParams(-2, -2));
                }
                TouchFeedback(header);
            }
            section.AddView(header, Match());
            (View Row, Action<bool> SetCollapsed)? front = actions && total > 1
                ? NotificationCard(items[0], label, actions) : null;
            NotificationGroup.AddRows(section, header, chevron, label, items, expandedNotificationApps,
                item => NotificationCard(item, label, actions).Row, palette.Muted, glass: false,
                animate: () => LayerMotionEnabled && state.PageTransitions, front: front, rowSpacing: Dp(6));
            var layout = Match();
            layout.BottomMargin = Dp(HomeCardSpacingDp);
            feed.AddView(section, layout);
        }
    }

    private (View Row, Action<bool> SetCollapsed) NotificationCard(Conversation item, string app, bool actions)
    {
        bool concealed = ConcealPreview(item.Package);
        var card = new NotificationSwipeRow(this, item.Dismissible, () => ConversationService.Dismiss(item.Key),
            () => Toast(Localize(Resource.String.ui_android_keeps_this_notification_while_its_service_is_active)),
            (view, success) => Haptic(view, success ? HapticCue.Commit : HapticCue.Reject), () => swipeOnNotification = true);
        card.SetMinimumHeight(Dp(48));
        card.SetPaddingRelative(Dp(14), Dp(10), Dp(14), Dp(10));
        card.Tag = "notification:" + item.Key;
        if (!ApplyGlassCard(card, 16, recycled: true))
            card.Background = Background(palette.Card, 16, palette.Divider);
        TouchFeedback(card);
        var summary = Stack(true);
        summary.BaselineAligned = false;
        var title = Text(concealed ? Localize(Resource.String.ui_protected_notification) : item.Title, 15, true);
        title.SetMaxLines(2);
        title.Ellipsize = Android.Text.TextUtils.TruncateAt.End;
        summary.AddView(title, new LinearLayout.LayoutParams(0, -2, 1));
        var posted = DateTimeOffset.FromUnixTimeMilliseconds(item.Time).ToLocalTime();
        var time = Text(posted.ToString(posted.Date == DateTime.Today ? "HH:mm" : "d MMM", UiCulture), 11,
            color: Palette.ReadableOn(palette.Muted, palette.Card));
        if (liquidGlass is not null) TrackPageText(time, palette.Muted, palette.Card);
        time.SetPaddingRelative(Dp(8), Dp(2), 0, 0);
        time.ContentDescription = posted.ToString("f", UiCulture);
        summary.AddView(time);
        card.AddView(summary, Match());
        TextView? preview = null;
        if (item.Text.Length > 0 || concealed)
        {
            preview = Text(concealed ? Localize(Resource.String.ui_unlock_to_open_this_notification) : item.Text, 13, color: palette.Muted);
            preview.SetLineSpacing(Dp(2), 1);
            preview.SetMaxLines(3);
            preview.Ellipsize = Android.Text.TextUtils.TruncateAt.End;
            preview.SetPadding(0, Dp(3), 0, 0);
            card.AddView(preview, Match());
        }
        LinearLayout? controls = null;
        if (actions || ConversationService.CanReply(item.Key))
        {
            var buttons = new List<(string Title, Action Action)>();

            if (ConversationService.CanReply(item.Key))
            {
                buttons.Add((
                    Localize(Resource.String.ui_reply),
                    () => ReplyTo(item)
                ));
            }

            if (actions && state.KeepMessageHistory)
            {
                buttons.Add((
                    Localize(Resource.String.ui_history),
                    () => WithAppUnlock(
                        item.Package,
                        () => ShowMessageHistory(
                            item.Package,
                            ConversationService.Thread(item)))
                ));
            }

            if (buttons.Count > 0)
            {
                controls = Stack(true);
                controls.SetGravity(GravityFlags.Right);

                foreach (var button in buttons)
                {
                    var action = RootAction(
                        button.Title,
                        button.Action);

                    action.TextSize = 12;

                    controls.AddView(
                        action,
                        FontScale >= 1.4f ? new LinearLayout.LayoutParams(0, -2, 1) : new LinearLayout.LayoutParams(-2, -2));
                }

                card.AddView(controls, Match());
            }
        }
        card.Click += (_, _) => OpenNotification(item);
        BindHoldHaptics(card);
        card.LongClick += (_, _) =>
        {
            var menu = new List<(string Label, Action Run)>
            {
                (Localize(Resource.String.notification_open), () => OpenNotification(item)),
                item.Dismissible
                    ? (Localize(Resource.String.notification_dismiss), () => ConversationService.Dismiss(item.Key))
                    : (Localize(Resource.String.notification_persistent), () => Toast(Localize(Resource.String.ui_android_keeps_this_notification_while_its_service_is_active)))
            };
            if (OperatingSystem.IsAndroidVersionAtLeast(26))
                menu.Add((Localize(Resource.String.notification_snooze), () =>
                {
                    if (!ConversationService.Snooze(item.Key, 3600000))
                        Toast(Localize(Resource.String.ui_android_could_not_snooze_this_notification));
                }));
            if (actions)
                menu.Add((Localize(Resource.String.ui_read_aloud), () => ShowNotificationSpeech(item)));
            Choose(app, menu.Select(option => option.Label).ToArray(), i => menu[i].Run());
        };
        return (card, collapsed =>
        {
            title.SetMaxLines(collapsed ? 1 : 2);
            preview?.SetMaxLines(collapsed ? 1 : 3);
            if (controls is not null)
                controls.Visibility = collapsed ? ViewStates.Gone : ViewStates.Visible;
        });
    }
}
