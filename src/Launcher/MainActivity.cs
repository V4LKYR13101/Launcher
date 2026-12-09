using Android.App;
using Android.App.Roles;
using Android.Appwidget;
using Android.Content;
using Android.Content.PM;
using Android.Graphics;
using Android.Graphics.Drawables;
using Android.OS;
using Android.Text;
using Android.Text.Style;
using Android.Views;
using Android.Views.InputMethods;
using Android.Widget;
using Launcher.Core;
using LauncherApp.Services;
using LauncherApp.UI;
using System.Text;
using System.Text.RegularExpressions;
using Color = Android.Graphics.Color;
using Uri = Android.Net.Uri;

namespace LauncherApp;

[Activity(Name = "com.launcher.home.MainActivity", Label = LauncherDistribution.ActivityLabel, MainLauncher = true,
    Exported = true, LaunchMode = LaunchMode.SingleTask,
    ConfigurationChanges = ConfigChanges.Orientation | ConfigChanges.ScreenSize | ConfigChanges.KeyboardHidden,
    WindowSoftInputMode = SoftInput.AdjustResize)]
[IntentFilter([Intent.ActionMain], Categories = [Intent.CategoryHome, Intent.CategoryDefault])]
[IntentFilter([Intent.ActionSend], Categories = [Intent.CategoryDefault], DataMimeType = "text/plain")]
[IntentFilter([Intent.ActionView], Categories = [Intent.CategoryDefault], DataScheme = "content", DataMimeType = LauncherThemePackage.MimeType)]
[IntentFilter([Intent.ActionView], Categories = [Intent.CategoryDefault], DataScheme = "content", DataHost = "*",
    DataMimeType = "*/*", DataPathSuffix = ".launcher", DataPathPattern = @".*\\.launcher")]
[IntentFilter([Intent.ActionView], Categories = [Intent.CategoryDefault], DataScheme = "content", DataHost = "*",
    DataPathSuffix = ".launcher", DataPathPattern = @".*\\.launcher")]
[IntentFilter(["android.content.pm.action.CONFIRM_PIN_SHORTCUT", "android.content.pm.action.CONFIRM_PIN_APPWIDGET"], Categories = [Intent.CategoryDefault])]
public partial class MainActivity : Activity
{
    private LauncherState state = new();
    private StateStore store = null!;
    private Palette palette = null!;
    private List<AppEntry> apps = [];
    private Dictionary<string, long> usage = new();
    private bool usageAccess;
    private FrameLayout root = null!, scene = null!;
    private LinearLayout shell = null!, body = null!;
    private ScrollView scroll = null!;
    private EditText? searchInput;
    private TextView? timerText;
    private TextView? statusTime, statusDate;
    private TextView? statusNotificationText;
    private Android.Window.IOnBackInvokedCallback? backCallback;
    private string page = "Tiles", query = "";
    private bool searching, resumed, loading;
    private bool? appliedWallpaper;
    private int? appliedBackdropColor;
    private int openSheetCount;
    private long nextWeatherCheck;
    private readonly Handler handler = new(Looper.MainLooper!);
    private readonly List<(TextView View, string Package)> badgeViews = [];
    private Dictionary<string, int> badgeCounts = new();
    private readonly Dictionary<string, Drawable> iconCache = new();
    private readonly Dictionary<string, IconGeometry> iconGeometryCache = new();
    private readonly Dictionary<string, (bool Mono, bool Blank)> iconQualityCache = new();
    private bool catalogLoaded, catalogDirty = true;
    private bool catalogBodyDirty, drawerUsageDirty;
    private int catalogRevision;
    private AppCatalogWatcher catalogWatcher = null!;
    private Action? pendingCatalogRefresh;
    private bool searchOpening;
    private Action? pendingSearch;
    private Action? tick;
    private AppWidgetHost widgetHost = null!;
    private ConnectionMonitor connections = null!;
    private MediaMonitor media = null!;
    private int pendingWidget = -1;
    private Typeface regular = Typeface.Create("sans-serif", TypefaceStyle.Normal)!;
    private Typeface bold = Typeface.Create("sans-serif", TypefaceStyle.Bold)!;

    protected override void OnCreate(Bundle? savedInstanceState)
    {
        base.OnCreate(savedInstanceState);
        Window!.SetBackgroundDrawable(new ColorDrawable(Color.Transparent));
        Window.SetFormat(Format.Translucent);
#if DEBUG
        if (Intent?.GetBooleanExtra("qa_keep_awake", false) == true)
            Window!.AddFlags(WindowManagerFlags.KeepScreenOn);
#endif
        store = new(this);
        state = store.Load();
        companion = new(this);
        ambient = new(this);
        depthMotion = new(this, ApplyDeviceDepth);
        if (savedInstanceState is not null)
        {
            pendingThemeExportId = savedInstanceState.GetString("pending-theme-export");
            pendingWidget = savedInstanceState.GetInt("pending-widget", -1);
            todayNoteId = savedInstanceState.GetString("today-note");
            attachingTicket = savedInstanceState.GetString("attaching-ticket");
            page = CurrentSettingsPage(savedInstanceState.GetString("page") ?? "Tiles");
            if (IsDrawerPage(page))
                page = DrawerOpenPage;
            if (page == AllAppsDrawerPage)
            {
                drawerSearchQuery = savedInstanceState.GetString("drawer-search-query") ?? "";
                drawerSearchActive = savedInstanceState.GetBoolean("drawer-search-active") || drawerSearchQuery.Length > 0;
            }
            drawerListPosition = savedInstanceState.GetInt("drawer-list-position", 0);
            drawerListOffset = savedInstanceState.GetInt("drawer-list-offset", 0);
            firstPagedRow = savedInstanceState.GetInt("drawer-page-row", 0);
            var scrollPages = savedInstanceState.GetStringArray("scroll-pages") ?? ["Root", "Tiles", "Conversations", GroupedDrawerPage, AllAppsDrawerPage];
            foreach (string name in scrollPages)
                homeScrollPositions[name] = Math.Max(0, savedInstanceState.GetInt("scroll:" + name, 0));
            settingsQuery = savedInstanceState.GetString("settings-query") ?? "";
            foreach (var name in (savedInstanceState.GetStringArray("settings-back") ?? []).Reverse())
                settingsBackPages.Push(CurrentSettingsPage(name));
            if (page == "Root" && savedInstanceState.GetStringArray("today-edit-order") is { } draft)
                todayLayoutEditor = new TodayLayoutEditor(this, draft);
        }
        try
        {
            regular = Typeface.CreateFromAsset(Assets, "Outfit-Regular.ttf")!;
            bold = Typeface.CreateFromAsset(Assets, "Outfit-Bold.ttf")!;
        }
        catch (Java.Lang.RuntimeException) { }
        widgetHost = new AppWidgetHost(this, 2106);
        pageTouchSlop = ViewConfiguration.Get(this)!.ScaledTouchSlop;
        connections = new ConnectionMonitor(this, () => RunOnUiThread(() => { if (resumed && page == "Quick panel") RenderBody(); }));
        InitializePermissionSetup();
        media = new MediaMonitor(this, MediaChanged);
        root = new FrameLayout(this);
        root.SetOnApplyWindowInsetsListener(new InsetListener(
            () => HidesAndroidStatusBar && (IsQuickPanelOrSettings || IsNotificationSurface || page == "Root" || state.StatusPlacement == "Top"),
            ApplyQuickPanelBottomInset,
            (view, insets) =>
            {
                UpdateOutgoingPageTopInset();
                launcherKeyboard?.ObserveSystemKeyboard(view, insets);
            }));
        // Android 15+ enforces edge-to-edge; older versions opt in here.
        if (OperatingSystem.IsAndroidVersionAtLeast(30) && !OperatingSystem.IsAndroidVersionAtLeast(35))
            Window!.SetDecorFitsSystemWindows(false);
        SetContentView(root);
        // The root supplies the app background. A transparent window lets Android draw behind it.
        Window!.SetBackgroundDrawable(new ColorDrawable(Color.Transparent));
        catalogWatcher = new(this, CatalogChanged);
        catalogWatcher.Start();
        ConversationService.Changed += ConversationsChanged;
        ConversationService.HomeAlertPosted += HomeAlertPosted;
        badgeCounts = ConversationService.BadgeCounts();
        if (OperatingSystem.IsAndroidVersionAtLeast(33))
        {
            backCallback = new BackCallback(HandleBack);
            OnBackInvokedDispatcher.RegisterOnBackInvokedCallback(0, backCallback);
        }
        if (setupStep != SetupStep.Closed && savedInstanceState is null && IsSetupLaunch(Intent))
            page = PermissionSetupPage;
        else if (page == PermissionSetupPage && setupStep == SetupStep.Closed)
            page = "Tiles";
        if (Intent?.GetBooleanExtra(DownloadHomeExtra, false) == true)
        {
            Intent.RemoveExtra(DownloadHomeExtra);
            page = "Tiles";
        }
        else if (Intent?.GetBooleanExtra("open_root", false) == true)
            page = "Root";
        StateStore.WorkspaceChanged += WorkspaceUpdated;
        var alertOwner = ApplicationContext ?? this;
        _ = Task.Run(() => TimerAlerts.Restore(alertOwner));
        SyncSystemTheme();
        Render();
        HandleSharedContent(Intent);
        HandlePinRequest(Intent);
        HandleSystemPanelIntent(Intent);
        HandleThemeFileIntent(Intent);
        if (Intent?.GetBooleanExtra("open_system_panel_settings", false) == true)
        {
            Intent.RemoveExtra("open_system_panel_settings");
            handler.Post(ShowSystemPanelSettings);
        }
    }
    protected override void OnSaveInstanceState(Bundle outState)
    {
        RememberHomeScroll();
        foreach (var saved in homeScrollPositions)
            outState.PutInt("scroll:" + saved.Key, saved.Value);
        outState.PutStringArray("scroll-pages", homeScrollPositions.Keys.ToArray());
        outState.PutString("settings-query", settingsQuery);
        outState.PutStringArray("settings-back", settingsBackPages.ToArray());
        if (todayLayoutEditor is { } editor)
            outState.PutStringArray("today-edit-order", editor.Order);
        outState.PutInt("pending-widget", pendingWidget);
        outState.PutString("today-note", todayNoteId);
        outState.PutString("attaching-ticket", attachingTicket);
        outState.PutString("pending-theme-export", pendingThemeExportId);
        outState.PutString("page", previewingHomeNotification ? HomeNotificationSettingsPage :
            pageSlide is { } slide && (pageSwipeActive || slide.ReturnToOrigin) ? slide.Origin :
            page == ConversationThreadPage ? "Conversations" : page);
        outState.PutInt("drawer-list-position", drawerListPosition);
        outState.PutInt("drawer-list-offset", drawerListOffset);
        outState.PutInt("drawer-page-row", firstPagedRow);
        if (page == AllAppsDrawerPage && drawerSearchActive)
        {
            outState.PutString("drawer-search-query", drawerSearchQuery);
            outState.PutBoolean("drawer-search-active", true);
        }
        base.OnSaveInstanceState(outState);
    }
    protected override void OnStart()
    {
        base.OnStart();
        try
        {
            widgetHost.StartListening();
        }
        catch (Java.Lang.RuntimeException) { }
    }
    protected override void OnStop()
    {
        widgetHost.StopListening();
        base.OnStop();
    }
    protected override void OnResume()
    {
        base.OnResume();
        if (pendingDeviceBrightness is { } requestedLevel)
        {
            pendingDeviceBrightness = null;
            if (Android.Provider.Settings.System.CanWrite(this)) WriteDeviceLevel(requestedLevel, true);
        }
        WearRollPublisher.Start(this, state.Timers);
        string previousTheme = state.Theme;
        SyncSystemTheme();
        if (previousTheme != state.Theme)
            Render();
        state.SystemPanelEnabled = store.Load().SystemPanelEnabled;
        RefreshSystemPanelSettings();
        SystemPanelService.Refresh();
        resumed = true;
        if (refreshPrivateSurface)
        {
            refreshPrivateSurface = false;
            RenderBody();
        }
        if (page == PermissionSetupPage)
            RenderBody();
        if (page == ConversationThreadPage)
        {
            if (openThread is null || !CanReadConversations) CloseConversationThread();
            else RefreshBodyInPlace();
        }
        _ = CheckWatchFaceUpdateAsync();
        DownloadHistory.Changed += RefreshDownloadHistory;
        RefreshDownloadHistory();
        if (notificationAccessBeforeSettings is { } previousAccess)
        {
            notificationAccessBeforeSettings = null;
            if (previousAccess != ConversationService.Enabled(this))
                RefreshBodyInPlace();
        }
        RefreshLiquidGlassWallpaper();
        UpdateStatusNotifications();
        connections.Start();
        systemWallpaperColours = null;
        StartWallpaperAccentUpdates();
        media.Start();
        if (media.Controller is null && (homeMediaTransport is not null || homeMediaArtwork is not null || pendingCover is not null || state.UseArtworkPalette)) MediaChanged();
        SyncRollAccent();
        SyncRollAppearance();
        StartBatteryUpdates();
        RefreshApps();
        ScheduleDrawerIconWarmup();
        RefreshWeather();
        SyncDepthMotion();
        ResumeUpdateInstall();
        UpdateFileSearchAccess();
        ResumeImageSearch();
        WorkspaceUpdated();
        if (companionSession)
            companion.Start();
        SyncAutomaticTheme();
        tick = () =>
        {
            if (!resumed)
                return;
            if (state.FocusEndsAt > 0 && Now >= state.FocusEndsAt)
            {
                state.FocusEndsAt = 0;
                state.Focus = false;
                Save();
                Render();
            }
            if (timerText is not null && timerText.Text != FocusTime())
                timerText.Text = FocusTime();
            var now = DateTime.Now;
            if (homePreview is not null && previewMinute != now.Ticks / TimeSpan.TicksPerMinute)
                RefreshHomePreview();
            string time = StatusClockText(now);
            if (statusTime is HomeClockDepthText homeClock && state.HomeClockStyle != "Classic")
                UpdateHomeClockFace(homeClock, now);
            else if (statusTime is not null && statusTime.Text != time)
            {
                statusTime.Text = time;
                MatchHomeDateWidth();
            }
            string date = HomeStatusDateText(now);
            if (statusDate is not null && statusDate.Text != date)
            {
                statusDate.Text = date;
                MatchHomeDateWidth();
            }
            UpdateMediaProgress();
            UpdateWorkspaceTimers();
            UpdateResources();
            UpdateHomeDownloads();
            UpdateImageSearchUi();
            UpdateDocumentSearchUi();
            UpdateKokoroModelUi();
            EvaluateAutomaticTheme();
            if (Now >= nextWeatherCheck)
            {
                nextWeatherCheck = Now + 60_000L;
                RefreshWeather();
            }
            handler.PostDelayed(tick!, 1000);
        };
        handler.Post(tick);
        if (pendingAppInspect is { } inspect)
        {
            pendingAppInspect = null;
            handler.Post(inspect);
        }
        SyncGoogleDiscover();
    }
    protected override void OnPause()
    {
        HideHomeEdgeControl(animate: false);
        HideHomeNotification(animate: false);
        PauseGoogleDiscover();
        DownloadHistory.Changed -= RefreshDownloadHistory;
        touchGlow?.Clear();
        EndPageSlideForInterruption();
        FlushNoteSaves();
        CancelBodyRefresh();
        CancelDrawerIconWarmup();
        depthMotion.Stop();
        depthTouchActive = false;
        ResetDeviceDepth();
        StopRootFolds();
        StopAppLayer();
        resumed = false;
        if (page == ConversationThreadPage && openThread is { } thread && PackageLocked(thread.Package))
            ResetConversationThread();
        ambient.Stop();
        lightCandidate = null;
        WorkspaceEditing.NoteId = null;
        companion.Stop();
        connections.Stop();
        media.Stop();
        StopWallpaperAccentUpdates();
        StopBatteryUpdates();
        if (tick is not null)
            handler.RemoveCallbacks(tick);
        base.OnPause();
    }
    protected override void OnDestroy()
    {
        wallpaperDepthDownload?.Cancel();
        wallpaperDepthWork?.Cancel();
        DisposeGoogleDiscover();
        FlushNoteSaves();
        ResetFileSearch();
        StopPageSlide();
        StopAppLayer();
        StopDrawerAnimations();
        if (OperatingSystem.IsAndroidVersionAtLeast(31) && appIconEdges is { } effects)
        {
            foreach (var effect in effects.Values)
                effect.Dispose();
            appIconEdges = null;
        }
        feedLifetime?.Cancel();
        feedLifetime?.Dispose();
        feedImageLifetime?.Cancel();
        feedImageLifetime?.Dispose();
        catalogWatcher.Stop();
        catalogWatcher.Dispose();
        if (pendingCatalogRefresh is not null)
            handler.RemoveCallbacks(pendingCatalogRefresh);
        if (pendingSearch is not null)
            handler.RemoveCallbacks(pendingSearch);
        depthMotion.Dispose();
        StopRootFolds();
        ambient.Dispose();
        companion.Dispose();
        StateStore.WorkspaceChanged -= WorkspaceUpdated;
        pendingAppInspect = null;
        appAuthentication?.Cancel();
        credentialAction = null;
        authenticationPending = false;
        updateLifetime.Cancel();
        ConversationService.Changed -= ConversationsChanged;
        ConversationService.HomeAlertPosted -= HomeAlertPosted;
        ConversationService.EndReplySession();
        if (OperatingSystem.IsAndroidVersionAtLeast(33) && backCallback is not null)
            OnBackInvokedDispatcher.UnregisterOnBackInvokedCallback(backCallback);
        base.OnDestroy();
    }

    public override void OnWindowFocusChanged(bool hasFocus)
    {
        base.OnWindowFocusChanged(hasFocus);
        if (!hasFocus) HideHomeNotification(animate: false);
    }
    public override void OnConfigurationChanged(Android.Content.Res.Configuration newConfig)
    {
        base.OnConfigurationChanged(newConfig);
        UiText.Refresh(ApplicationContext ?? this);
        SyncSystemTheme();
        FlushNoteSaves();
        if (openSheetCount == 0)
            Render();
        else
            root.RequestLayout();
    }
    protected override void OnNewIntent(Intent? intent)
    {
        base.OnNewIntent(intent);
        if (HandleThemeFileIntent(intent)) return;
        bool setupLaunch = IsSetupLaunch(intent);
        HandleSystemPanelIntent(intent);
        HandleSharedContent(intent);
        HandlePinRequest(intent);
        if (intent?.GetBooleanExtra("open_system_panel_settings", false) == true)
        {
            intent.RemoveExtra("open_system_panel_settings");
            handler.Post(ShowSystemPanelSettings);
        }
        if (intent?.GetBooleanExtra("open_root", false) == true)
        {
            WorkspaceUpdated();
            Navigate("Root");
            return;
        }
#if DEBUG
        if (intent?.GetBooleanExtra("qa_keep_awake", false) == true)
            Window!.AddFlags(WindowManagerFlags.KeepScreenOn);
#endif
        if (intent?.HasCategory(Intent.CategoryHome) == true)
        {
            if (page == PermissionSetupPage && setupStep == SetupStep.Home && setupAttempted)
            {
                RenderBody();
                return;
            }
            intent.RemoveExtra(DownloadHomeExtra);
            DismissSheets();
            HideKeyboard();
            if (page == "Tiles" && !searching)
                scroll.ScrollTo(0, 0);
            Navigate("Tiles");
        }
        if (page == "Tiles" && setupStep != SetupStep.Closed && setupLaunch)
            Navigate(PermissionSetupPage);
    }
    public override void OnBackPressed() => HandleBack();
    private void HandleBack()
    {
        if (hideHomeEdgeControl is not null)
        {
            HideHomeEdgeControl();
            return;
        }
        if (homeAlert is not null || previewingHomeNotification)
        {
            HideHomeNotification();
            return;
        }
        if (launcherKeyboard?.DismissPunctuationMenu() == true || launcherKeyboard?.Hide() == true)
            return;
        if (page == ConversationThreadPage)
        {
            CloseConversationThread();
            return;
        }
        if (page == AllAppsDrawerPage && LauncherKeyboard.SystemKeyboardVisible(root))
        {
            HideKeyboard();
            return;
        }
        if (page == AllAppsDrawerPage && drawerSearchActive)
        {
            CloseDrawerSearch();
            return;
        }
        if (page == PermissionSetupPage)
        {
            if (setupStep == SetupStep.Welcome)
                ClosePermissionSetup();
            else
            {
                var previous = setupSteps.LastOrDefault(s => InSetupPlan(s) && s.Id < setupStep);
                SaveSetupPosition(previous?.Id ?? SetupStep.Welcome);
                RenderBody();
                scroll.ScrollTo(0, 0);
            }
            return;
        }
        if (todayLayoutEditor is not null)
        {
            FinishTodayLayout(false);
            return;
        }
        if (appLayer is not null)
        {
            AnimateAppLayer(false);
            return;
        }
        if (searching)
        {
            CloseSearch();
            return;
        }
        if (page == "Root" && todayNoteId is not null && !state.CollapsedCards.GetValueOrDefault("notes"))
        {
            ShowTodayNoteList();
            return;
        }
        if (ReturnFromSettings())
            return;
        if (IsDrawerPage(page))
            Navigate("Tiles");
        else if (page != "Tiles")
            Navigate(IsHomePage || page is "Settings" or "Quick panel" ? "Tiles" : "Settings", returningFromSettings: true);
        else
            scroll.SmoothScrollTo(0, 0);
    }
    private void CatalogChanged()
    {
        // Remove private identities immediately; reload only after profile access is checked.
        bool hadPrivateProfile = catalogHasPrivateProfile;
        catalogHasPrivateProfile = false;
        if (apps.RemoveAll(a => a.PrivateProfile) > 0 || hadPrivateProfile)
        {
            if (resumed)
            {
                EndPageSlideForInterruption();
                RenderBody();
            }
            else
                refreshPrivateSurface = true;
        }
        catalogDirty = true;
        catalogRevision++;
        if (resumed)
            ScheduleCatalogRefresh();
    }
    private void ScheduleCatalogRefresh()
    {
        if (pendingCatalogRefresh is not null)
            handler.RemoveCallbacks(pendingCatalogRefresh);
        pendingCatalogRefresh = () => { pendingCatalogRefresh = null; if (resumed && !IsDestroyed) RefreshApps(); };
        handler.PostDelayed(pendingCatalogRefresh, 200);
    }
    private async void RefreshApps(bool force = false)
    {
        if (force)
        {
            catalogDirty = true;
            catalogRevision++;
        }
        if (loading)
            return;
        bool reload = !catalogLoaded || catalogDirty, successful = false;
        int revision = catalogRevision;
        if (reload)
            catalogDirty = false;
        loading = true;
        try
        {
            var result = await Task.Run(() =>
            {
                var profiles = reload ? ProfileCatalog.Profiles(this) : null;
                bool canReadUsage = AppCatalog.HasUsageAccess(this);
                return (Catalog: reload ? AppCatalog.Load(this, profiles) : null,
                    HasPrivateProfile: profiles?.Any(p => p.Private) == true, UsageAccess: canReadUsage,
                    Usage: AppCatalog.UsageToday(this, canReadUsage));
            });
            if (IsDestroyed || revision != catalogRevision)
                return;
            if (result.Catalog is { } updated)
            {
                apps = updated;
                catalogHasPrivateProfile = result.HasPrivateProfile;
                catalogLoaded = true;
                catalogBodyDirty = true;
                packageLabels.Clear();
                iconCache.Clear();
                iconQualityCache.Clear();
                iconGeometryCache.Clear();
                int previousRuleCount = state.Apps.Count;
                AppOrganization.Reconcile(state, apps);
                if (state.Apps.Count != previousRuleCount) Save();
            }
            drawerUsageDirty |= IsDrawerPage(page) && !searching && state.ShowUsage &&
                (usageAccess != result.UsageAccess || usage.Count != result.Usage.Count ||
                    usage.Any(entry => result.Usage.GetValueOrDefault(entry.Key) != entry.Value));
            usage = result.Usage;
            usageAccess = result.UsageAccess;
            successful = true;
            if (resumed && (catalogBodyDirty || (drawerUsageDirty && IsDrawerPage(page) && !searching && state.ShowUsage)))
            {
                if (UsesSearchList)
                {
                    searchOpening = false;
                    if (appSearchAdapter is not null)
                    {
                        RefreshAppSearch();
                        catalogBodyDirty = false;
                    }
                    else
                        RenderBody();
                }
                else if (!searching)
                {
                    if (appLayer is not null)
                        pendingLayerRefresh = true;
                    else
                        RefreshBodyInPlace();
                }
            }
        }
        catch (Exception e) when (e is Java.Lang.RuntimeException or InvalidOperationException)
        {
            if (reload)
                catalogDirty = true;
            Toast(Localize(Resource.String.ui_could_not_refresh_apps_reopen_launcher_to_retry));
        }
        finally
        {
            loading = false;
            if (catalogDirty && resumed && !IsDestroyed && (successful || revision != catalogRevision))
                ScheduleCatalogRefresh();
        }
    }
    private void ConversationsChanged() => RunOnUiThread(() =>
    {
        badgeCounts = ConversationService.BadgeCounts();

        UpdateStatusNotifications();
        RefreshVisibleHomeNotification();

        if (!resumed)
            return;

        if (page is "Conversations" or ConversationThreadPage || page == "Quick panel" && !searching)
        {
            RefreshBodyInPlace();
        }
        else
        {
            foreach (var update in drawerBadgeUpdates) update();
            foreach (var (badge, package) in badgeViews)
            {
                UpdateBadge(badge, package);
            }
        }
    });

    private static long Now => DateTimeOffset.Now.ToUnixTimeMilliseconds();
    private void Save()
    {
        FlushNoteSaves();
        try
        {
            store.Save(state);
            WearRollPublisher.Start(this, state.Timers);
            SystemPanelService.Refresh();
            GrayscaleService.RulesChanged();
            SyncAutomaticTheme();
            SyncDepthMotion();
        }
        catch (Exception e) when (e is IOException or InvalidDataException or UnauthorizedAccessException) { Toast(Localize(Resource.String.ui_changes_are_kept_in_this_session_could_not_save)); }
    }
    private int Dp(float value) => (int)(value * Resources!.DisplayMetrics!.Density + .5f);
    private LinearLayout Stack(bool horizontal = false) => new(this) { Orientation = horizontal ? Orientation.Horizontal : Orientation.Vertical };
    private static LinearLayout.LayoutParams Match(int height = -2) => new(-1, height);
    private GradientDrawable Background(Color color, int radius = 12, Color? stroke = null)
    {
        var bg = new GradientDrawable();
        bg.SetColor(color);
        bg.SetCornerRadius(Dp(radius));
        if (stroke.HasValue)
            bg.SetStroke(Dp(1), stroke.Value);
        return bg;
    }
    private Android.Content.Res.ColorStateList AccentTint() => new(
        [new[] { -Android.Resource.Attribute.StateEnabled }, new[] { Android.Resource.Attribute.StateChecked }, Array.Empty<int>()],
        [new Color(palette.Muted.R, palette.Muted.G, palette.Muted.B, (byte)100).ToArgb(), palette.Accent.ToArgb(), palette.Muted.ToArgb()]);
    private Android.Content.Res.ColorStateList SwitchTrackTint() => new(
        [new[] { -Android.Resource.Attribute.StateEnabled }, new[] { Android.Resource.Attribute.StateChecked }, Array.Empty<int>()],
        [new Color(palette.Muted.R, palette.Muted.G, palette.Muted.B, (byte)35).ToArgb(), new Color(palette.Accent.R, palette.Accent.G, palette.Accent.B, (byte)85).ToArgb(), new Color(palette.Muted.R, palette.Muted.G, palette.Muted.B, (byte)65).ToArgb()]);
    private TextView Text(string value, float size = 14, bool strong = false, Color? color = null, TextView? view = null)
    {
        view ??= new TextView(this);
        view.Text = value;
        view.TextSize = size;
        view.Typeface = strong ? bold : regular;
        view.SetTextColor(color ?? palette.Text);
        view.SetIncludeFontPadding(false);
        if (state.LiquidGlassCards || HasTransparentDrawer) Com.Kevlog.Launcher.Glass.GlassInk.Watch(view);
        return view;
    }
    private TextView Button(string value, Action action, bool filled = false)
    {
        var view = Text(value, 14, true, filled ? palette.OnAccent : palette.Text);
        view.SetTextColor(new Android.Content.Res.ColorStateList([new[] { -Android.Resource.Attribute.StateEnabled }, Array.Empty<int>()], [palette.Muted.ToArgb(), (filled ? palette.OnAccent : palette.Text).ToArgb()]));
        view.Gravity = GravityFlags.Center;
        view.SetPadding(Dp(14), Dp(10), Dp(14), Dp(10));
        view.SetMinimumHeight(Dp(48));
        view.Background = Background(filled ? palette.Accent : Color.Transparent, 12, filled ? null : palette.Divider);
        if (filled)
            view.BackgroundTintList = new Android.Content.Res.ColorStateList([new[] { -Android.Resource.Attribute.StateEnabled }, Array.Empty<int>()], [palette.Panel.ToArgb(), palette.Accent.ToArgb()]);
        TouchFeedback(view);
        view.Click += (_, _) => action();
        return view;
    }
    private View IconButton(string glyph, string description, Action action, Color? color = null)
    {
        var frame = new FrameLayout(this) { ContentDescription = description };
        frame.SetMinimumWidth(Dp(48));
        frame.SetMinimumHeight(Dp(48));
        frame.AddView(new GlyphView(this, glyph, color ?? palette.Text), new FrameLayout.LayoutParams(Dp(22), Dp(22), GravityFlags.Center));
        TouchFeedback(frame, 24);
        frame.Click += (_, _) => action();
        return frame;
    }
    private void Gap(LinearLayout parent, int height = 12) => parent.AddView(new View(this), Match(Dp(height)));
    private void Paragraph(string text, LinearLayout? parent = null, TextAlignment alignment = TextAlignment.TextStart)
    {
        if (FilteringSettings &&
            (parent is null || ReferenceEquals(parent, body)))
            return;

        var v = Text(text, 13, color: palette.Muted);

        // Highlight text enclosed in *asterisks*
        ApplyAccentMarkers(v, text);

        v.SetLineSpacing(Dp(3), 1);
        v.SetPadding(0, Dp(4), 0, Dp(8));
        v.TextAlignment = alignment;

        (parent ?? body).AddView(v, Match());
    }
    private new void Title(string title)
    {
        if (!IsHomePage)
            return; // Settings pages already have a fixed, accessible title.
        var v = Text(title, 26, true);
        v.SetPadding(0, Dp(8), 0, Dp(16));
        body.AddView(v, Match());
    }
    private void Toast(string message) => Android.Widget.Toast.MakeText(this, message, ToastLength.Short)!.Show();
    private bool IsQuickPanelOrSettings => page == "Quick panel" || (page != PermissionSetupPage && IsSettingsPage(page));
    private bool HidesAndroidStatusBar => state.MinimalStatusBar && (IsHomePage || IsQuickPanelOrSettings);
    private bool UsesLauncherStatusBar => state.MinimalStatusBar && IsAppsSurface;

    private void ApplySystemBars()
    {
        bool light = palette.Light && !state.UseWallpaper && !IsWallpaperHome && !HasTransparentDrawer;
        if (OperatingSystem.IsAndroidVersionAtLeast(30))
        {
            const int lightStatus = 8, lightNavigation = 16;
            Window!.InsetsController?.SetSystemBarsAppearance(light ? lightStatus | lightNavigation : 0, lightStatus | lightNavigation);
            if (HidesAndroidStatusBar)
                Window.InsetsController?.Hide(WindowInsets.Type.StatusBars());
            else
                Window.InsetsController?.Show(WindowInsets.Type.StatusBars());
        }
        else
        {
#pragma warning disable CA1422 // Legacy bar appearance for Android 7–10.
            var flags = light ? SystemUiFlags.LightStatusBar : 0;
            if (light && OperatingSystem.IsAndroidVersionAtLeast(26))
                flags |= SystemUiFlags.LightNavigationBar;
            Window!.DecorView.SystemUiFlags = flags;
            if (HidesAndroidStatusBar)
                Window.AddFlags(WindowManagerFlags.Fullscreen);
            else
                Window.ClearFlags(WindowManagerFlags.Fullscreen);
#pragma warning restore CA1422
        }
    }
    private void Render() => Render(pageTransition: false);

    private void Render(bool pageTransition, bool openDrawerKeyboard = false)
    {
        bool drawerPrefersSystemKeyboard = page == AllAppsDrawerPage && drawerSearchInput is not null && launcherKeyboard?.UsesSystemKeyboard == true;
        bool reopenKeyboard = (searching || page is "Settings" or AllAppsDrawerPage) && launcherKeyboard?.IsOpen == true ||
            drawerPrefersSystemKeyboard && drawerSearchInput?.HasFocus == true && launcherKeyboard?.SystemKeyboardRequested == true;
        CancelDrawerSearchRefresh();
        launcherKeyboard = null;
        threadReplyInput = null;
        threadReplyField = null;
        threadSendButton = threadOpenAppButton = null;
        searchInput = null;
        settingsSearchInput = null;
        drawerSearchInput = null;
        updateDrawerSearchHeader = null;
        RestoreHomeNotificationSettingsPage();
        HideHomeEdgeControl(animate: false);
        HideHomeNotification(animate: false);
        RefreshLauncherWallpaper();
        SyncWallpaperDepth();
        ClearDrawerDrag();
        if (pageSlide is { } slide && (pageSwipeActive || slide.ReturnToOrigin))
        {
            page = slide.Origin;
            reopenKeyboard = slide.OriginKeyboardOpen;
            openDrawerKeyboard = false;
        }
        if (!SearchingFiles)
            ResetFileSearch();
        StopPageSlide();
        CancelBodyRefresh();
        RememberHomeScroll();
        depthMotion.Stop();
        ResetDeviceDepth();
        StopAppLayer();
        palette = new(state, ArtworkPaletteHex());
        timerText = null;
        statusTime = null;
        statusDate = null;
        launcherStatusRow = null;
        homeWeatherSlot = null;
        homeBattery = null;
        homeChargingPeel = null;
        homeDrawerMarker = null;
        statusNotificationText = null;
        batteryIcon = null;
        batteryPercentText = null;
        homeBrightnessSwipeArea = homeVolumeSwipeArea = homeControlSwipeTarget = null;
        homeControlSwipeClaimed = false;
        root.RemoveAllViews();
        ApplyWallpaperVisibility(pageTransition);
        ApplyBackdrop(PageDimming);
        ApplySystemBars();
        homeAccentGlow = null;
        if (IsHomePage && !searching && !HasTransparentDrawer && (!IsWallpaperHome || state.HomeAccentGlow || pageTransition))
        {
            homeAccentGlow = new AccentGlowDrawable(Color.ParseColor(palette.SourceAccent), (byte)(palette.Light ? 23 : 40));
            var accentLighting = new View(this)
            {
                Background = homeAccentGlow,
                ImportantForAccessibility = ImportantForAccessibility.No
            };
            root.AddView(accentLighting, new FrameLayout.LayoutParams(-1, -1));
        }
        scene = new FrameLayout(this);
        if (HasTransparentDrawer) Com.Kevlog.Launcher.Glass.GlassInk.SetSurface(scene, true);
        ConfigureLiquidGlass();
        root.AddView(scene, new FrameLayout.LayoutParams(-1, -1));
        shell = Stack();
        scene.AddView(shell, new FrameLayout.LayoutParams(-1, -1));
        if (IsHomePage && !IsDrawerPage(page) && (UsesLauncherStatusBar || IsWallpaperHome && state.ShowHomeClock))
            AddMinimalStatus();
        if (IsDrawerPage(page) && !searching)
            AddDrawerHeader(drawerPrefersSystemKeyboard);
        homePreview = null;
        quickPanelControls = null;
        quickPanelCaret = null;
        setupHeader = setupFooter = null;
        if (page == PermissionSetupPage)
        {
            setupHeader = Stack(true);
            shell.AddView(setupHeader, Match());
        }
        else if (page == "Quick panel")
        {
            AddQuickPanelHeader();
            AddFixedQuickPanelControls();
        }
        else if (page == ConversationThreadPage && openThread is { } thread)
            AddConversationThreadHeader(thread);
        else if (!IsHomePage)
            AddPageHeader(page);
        if (page == "Settings")
            AddSettingsSearch();
        if (page == "Root")
            AddTodayLayoutControls();
        body = Stack();
        int side = SurfaceInset;
        body.SetPadding(side, page == "Root" || IsNotificationSurface ? 0 : Dp(12), side, page == "Quick panel" ? 0 : Dp(12));

        body.HapticFeedbackEnabled = false;
        body.LongClick += (_, _) => { if (page == "Tiles" && !searching) { Haptic(body, HapticCue.Hold); QuickControls(); } };
        scroll = page == "Root" ? new TodayScrollView(this) : new ScrollView(this);
        scroll.FillViewport = true;
        scroll.VerticalScrollBarEnabled = false;
        scroll.OverScrollMode = OverScrollMode.Never;
        scroll.VerticalFadingEdgeEnabled = state.LayeredInterface;
        if (IsWallpaperHome)
            scroll.ScrollChange += (_, _) =>
            {
                PositionHomeBattery();
                PositionHomeDownloads();
            };
        scroll.SetBackgroundColor(Color.Transparent);
        scroll.SetClipToPadding(false);
        scroll.SetFadingEdgeLength(Dp(14));
        if (UsesSearchList || page == AllAppsDrawerPage)
            shell.AddView(body, new LinearLayout.LayoutParams(-1, 0, 1));
        else
        {
            scroll.AddView(body, new ScrollView.LayoutParams(-1, -2));
            if (page == HomeSettingsPage)
                AddHomePreviewLayout();
            else
                shell.AddView(scroll, new LinearLayout.LayoutParams(-1, 0, 1));
        }
        if (page == PermissionSetupPage)
        {
            setupFooter = Stack();
            shell.AddView(setupFooter, Match());
        }
        drawerTopMatch = page == AllAppsDrawerPage ? Stack() : null;
        RenderBody();
        AddAppPlacementUndo();
        if (drawerTopMatch is { } match)
        {
            match.SetPadding(SurfaceInset, 0, SurfaceInset, Dp(5));
            shell.AddView(match, Match());
        }
        if (todayLayoutEditor is null && CanSearchPage)
            AddSearchBar();
        if (page == ConversationThreadPage && openThread is { } currentThread)
            AddConversationComposer(currentThread);
        if (todayLayoutEditor is null && IsHomePage && !IsDrawerPage(page) && page != ConversationThreadPage)
            AddHomeNavigation();
        if (launcherKeyboard is { } keyboard)
        {
            shell.AddView(keyboard, Match());
            if (openDrawerKeyboard || reopenKeyboard)
                keyboard.Show(animate: false, focusInput: reopenKeyboard);
        }
        if (IsWallpaperHome)
            AddHomeControlShortcuts();
        if (batteryIcon is not null || IsWallpaperHome)
            UpdateBatteryUi();
        root.RequestApplyInsets();
        RestoreHomeScroll();
        SyncDepthMotion();
        SyncRollAccent();
        SyncRollAppearance();
    }
    private bool IsNotificationSurface => page is "Conversations" or ConversationThreadPage;
    private bool IsHomePage => IsAppsSurface || page == "Root" || IsNotificationSurface;
    private bool IsWallpaperHome => page == "Tiles" && !searching;

    private void ApplyWallpaperVisibility(bool pageTransition = false)
    {
        bool visible = !HasLocalBackground && (IsWallpaperHome || HasTransparentDrawer || page == HomeSettingsPage || state.UseWallpaper || pageTransition);
        if (appliedWallpaper == visible)
            return;
        if (visible)
            Window!.AddFlags(WindowManagerFlags.ShowWallpaper);
        else
            Window!.ClearFlags(WindowManagerFlags.ShowWallpaper);
        appliedWallpaper = visible;
    }

    private void ApplyBackdrop(float dimmingFraction)
    {
        UpdateHomeClockDepth();
        var color = palette.Base;
        int dimming = ShowPageBackground ? state.WallpaperDim : 100;
        color = new Color(color.R, color.G, color.B, (byte)(dimming * 255 * dimmingFraction / 100));
        if (HasMediaWallpaper && homeArtworkWallpaper is { } artwork)
        {
            int shade = MediaArtworkShade(dimmingFraction);
            artwork.SetShade(new Color(palette.Base.R, palette.Base.G, palette.Base.B, (byte)shade));
            if (!ReferenceEquals(root.Background, artwork)) root.Background = artwork;
            appliedBackdropColor = null;
            return;
        }
        if (launcherWallpaper is { } image && color.A < 255)
        {
            image.SetShade(color);
            if (!ReferenceEquals(root.Background, image)) root.Background = image;
            appliedBackdropColor = null;
            return;
        }
        if (state.BackgroundSource == "Colour")
            color = AccentGlowDrawable.Blend(Color.ParseColor(state.BackgroundColour), palette.Base, color.A / 255f);
        if (appliedBackdropColor == color.ToArgb())
            return;
        root.SetBackgroundColor(color);
        appliedBackdropColor = color.ToArgb();
    }
    private int SurfaceInset => Dp(Math.Max(16, (Resources!.Configuration!.ScreenWidthDp - 720) / 2));

    private View HeaderAction(string glyph, string label, Action action, Color? color = null)
    {
        var button = IconButton(glyph, label, action, color);
        button.LayoutParameters = new LinearLayout.LayoutParams(Dp(48), Dp(48));
        if (OperatingSystem.IsAndroidVersionAtLeast(26)) button.TooltipText = label;
        return button;
    }

    private LinearLayout CreateSurfaceHeader(string label, out TextView heading, bool insideBody = false, View? leading = null)
    {
        var row = Stack(true);
        row.BaselineAligned = false;
        row.SetMinimumHeight(Dp(56));
        row.SetPaddingRelative(insideBody ? 0 : SurfaceInset, 0, insideBody ? 0 : SurfaceInset, 0);
        row.SetGravity(GravityFlags.CenterVertical);
        if (leading is not null) row.AddView(leading);
        heading = Text(label, 24, true);
        heading.SetMaxLines(2);
        heading.Ellipsize = Android.Text.TextUtils.TruncateAt.End;
        heading.SetPaddingRelative(0, Dp(4), Dp(8), Dp(4));
        if (OperatingSystem.IsAndroidVersionAtLeast(28))
            heading.AccessibilityHeading = true;
        row.AddView(heading, new LinearLayout.LayoutParams(0, -2, 1));
        return row;
    }

    private void AddPageHeader(string title)
    {
        string label = title switch
        {
            "Updates" => Localize(Resource.String.ui_app_updates),
            "Root settings" => Localize(Resource.String.ui_today_cards),
            "Grayscale setup" => Localize(Resource.String.ui_app_grayscale),
            "Integrations" => Localize(Resource.String.ui_online_cards),
            "Hidden" => Localize(Resource.String.ui_hidden_apps),
            PermissionSetupPage => Localize(Resource.String.ui_setup_permissions),
            _ => PageLabel(title)
        };
        var row = CreateSurfaceHeader(label, out var heading, leading: HeaderAction("back", Localize(Resource.String.ui_back), HandleBack));
        TrackPageText(heading, palette.Text);
        if (IsSettingsPage(title) && title is not ("Settings" or PermissionSetupPage))
            row.AddView(HeaderAction("search", Localize(Resource.String.ui_search_settings), OpenSettingsSearch));
        shell.AddView(row, Match());
    }
    private void RenderBody()
    {
        depthAllowed = new DeviceCapabilities(this).AllowDepth;
        if (appLayer is not null)
        {
            pendingLayerRefresh = true;
            return;
        }
        catalogBodyDirty = false;
        ResetDeviceDepth();
        if (OperatingSystem.IsAndroidVersionAtLeast(33))
            (liquidGlass ?? dockGlass)?.ClearPanels(keepPersistent: true);
        conversationFilterScroll = null;
        if (conversationAvatarStrip is { } previousAvatarStrip)
        {
            if (previousAvatarStrip.IsLaidOut)
                conversationAvatarOffset = previousAvatarStrip.ScrollX;
            if (previousAvatarStrip.Parent == shell)
                shell.RemoveView(previousAvatarStrip);
        }
        conversationAvatarStrip = null;
        depthHeadings.Clear();
        StopRootFolds();
        scroll.VerticalFadingEdgeEnabled = state.LayeredInterface;
        resourcesPanel = null;
        memoryDonut = null;
        storageDonut = null;
        powerDonut = null;
        memoryAmount = null;
        storageAmount = null;
        powerStatus = null;
        resourcesFootnote = null;
        feedImageLifetime?.Cancel();
        feedRows.Clear();
        feedPanel = null;
        feedStatus = null;
        feedRefresh = null;
        feedRefreshGlyph = null;
        feedRefreshProgress = null;
        StopDrawerAnimations();
        appSearchAdapter = null;
        appSearchList = null;
        appSearchTitle = null;
        appSearchCount = null;
        groupedDrawerRows?.Stop();
        groupedDrawerRows = null;
        drawerList = null;
        drawerPager = null;
        drawerAlphabetRail = null;
        ShowDrawerTopMatch(null);
        body.RemoveAllViews();
        badgeViews.Clear();
        drawerBadgeUpdates.Clear();
        timerText = null;
        if (homeMediaTimeline?.Parent == scene) scene.RemoveView(homeMediaTimeline);
        homeMediaTimeline = null;
        homeMediaTransport = null;
        mediaSeeking = false;
        if (mediaProgress is ArtworkSeekBar oldWave) homeWaveTime = oldWave.FlowTime;
        mediaProgress = null;
        mediaTime = null;
        body.SetGravity(GravityFlags.Top);
        if (searching)
        {
            if (UsesSearchList)
            {
                RenderAppSearch();
                return;
            }
            if (searchOpening)
            {
                Title(Localize(Resource.String.ui_search));
                Paragraph(page == "Conversations" ? Localize(Resource.String.ui_find_a_notification)
                    : page == "Root" ? Localize(Resource.String.ui_choose_a_card_or_type_a_command) : Localize(Resource.String.ui_find_an_app_by_name));
            }
            else
                RenderSearchResults();
            return;
        }
        switch (page)
        {
            case PermissionSetupPage:
                RenderPermissionSetup();
                break;
            case "Tiles":
                RenderTiles();
                break;
            case GroupedDrawerPage:
            case AllAppsDrawerPage:
                RenderAppDrawer();
                break;
            case "Root":
                RenderRoot();
                break;
            case "Conversations":
                RenderConversations();
                break;
            case ConversationThreadPage:
                RenderConversationThread();
                break;
            case "Settings":
                RenderSettings();
                break;
            case "Updates":
                RenderUpdates();
                break;
            case WearSettingsPage:
                RenderWearSettings();
                break;
            case "Grayscale setup":
                RenderGrayscaleSetup();
                break;
            case "Integrations":
                RenderIntegrations();
                break;
            case "Desktop companion":
                RenderCompanion();
                break;
            case HomeSettingsPage:
                RenderHomeSettings();
                break;
            case "Appearance":
                RenderAppearance();
                break;
            case TodaySettingsPage:
                RenderTodaySettings();
                break;
            case DeviceSettingsPage:
                RenderDeviceSettings();
                break;
            case "Apps & drawers":
                RenderAppsAndDrawersSettings();
                break;
            case KeyboardSettingsPage:
                RenderKeyboardSettings();
                break;
            case "Image search":
                RenderImageSearchSettings();
                break;
            case SearchSettingsPage:
                RenderSearchSettings();
                break;
            case DownloadsSettingsPage:
                RenderDownloadsSettings();
                break;
            case DocumentSearchPage:
                RenderDocumentSearchSettings();
                break;
            case SpeechSettingsPage:
                RenderSpeechSettings();
                break;
            case "People":
                RenderPeopleSettings();
                break;
            case "Notifications & panels":
                RenderNotificationSettings();
                break;
            case HomeNotificationSettingsPage:
                RenderHomeNotificationSettings();
                break;
            case "Motion & depth":
                AddAppearanceMotionSettings(AddSettingsCard(), action => action());
                break;
            case "Automatic theme":
                RenderAutomaticTheme();
                break;
            case "Drawers":
                RenderDrawerSettings();
                break;
            case "Hidden":
                RenderHidden();
                break;
            case "Permissions":
                RenderPermissions();
                break;
            case "Root settings":
                RenderRootSettings();
                break;
            case "Quick panel":
                RenderQuickPanel();
                break;
            case "Weather":
                RenderWeatherSettings();
                break;
        }
    }
    private void AddSearchBar()
    {
        int barHeight = (int)Math.Max(52, 15 * FontScale * 1.3f + 8);
        var bottom = Stack();
        bottom.SetPadding(Dp(16), Dp(4), Dp(16), 0);
        var pill = Stack(true);
        pill.SetGravity(GravityFlags.CenterVertical);
        if (!ApplyGlassCard(pill, 30, persistent: true))
            pill.Background = Background(palette.Card, 30);
        bool today = page == "Root";
        const int notificationHint = Resource.String.ui_search_notifications;
        if (searching)
        {
            pill.AddView(IconButton("back", Localize(Resource.String.ui_close_search), CloseSearch), new LinearLayout.LayoutParams(Dp(44), Dp(barHeight)));
            if (today)
                AddSearchModeToggle(pill);
            int hint = today ? searchMode switch
            {
                SearchMode.Files => Resource.String.ui_search_files,
                SearchMode.Download => Resource.String.ui_paste_a_download_url,
                SearchMode.Apps => Resource.String.ui_search_apps,
                _ => Resource.String.ui_type_a_command
            } : notificationHint;
            var input = new EditText(this) { Text = query, Hint = Localize(hint), TextSize = 15, Typeface = regular };
            if (SearchingDownloads)
            {
                input.InputType = Android.Text.InputTypes.ClassText | Android.Text.InputTypes.TextVariationUri;
                input.Typeface = regular;
            }
            searchInput = input;
            searchInput.SetSingleLine(true);
            searchInput.SetTextColor(palette.Text);
            searchInput.SetHintTextColor(palette.Muted);
            searchInput.Background = null;
            StyleEntry(input);
            searchInput.SetPadding(Dp(4), 0, Dp(12), 0);
            searchInput.ImeOptions = SearchingDownloads ? ImeAction.Go : ImeAction.Search;
            View? downloadButton = null;
            if (IsDownloadInput && DownloadRequest.Enabled(this))
            {
                downloadButton = IconButton("download", Localize(Resource.String.ui_download_file), DownloadSearchUrl, palette.Accent);
                UpdateDownloadButton(downloadButton);
            }
            searchInput.TextChanged += (_, _) =>
            {
                if (!ReferenceEquals(input, searchInput)) return;
                query = input.Text ?? "";
                if (downloadButton is not null) UpdateDownloadButton(downloadButton);
                if (SearchingDownloads) return;
                if (pendingSearch is not null)
                    handler.RemoveCallbacks(pendingSearch);
                pendingSearch = () => { pendingSearch = null; if (searching) { if (UsesSearchList) RefreshAppSearch(); else RenderBody(); } };
                handler.PostDelayed(pendingSearch, 40);
            };
            void SubmitSearch()
            {
                if (SearchingDownloads || IsDownloadInput && DirectFileTransfer.TryGetUrl(query, out _))
                    DownloadSearchUrl();
                else if (UsesSearchList)
                    OpenFirstSearchResult();
                else if (today)
                    ExecuteRootCommand(query);
                else
                    HideKeyboard();
            }
            launcherKeyboard = new LauncherKeyboard(input, state, palette, regular, SampleKeyboardBackdrop,
                Localize(SearchingDownloads ? Resource.String.ui_download : Resource.String.ui_search), SubmitSearch, searchWithSystemKeyboard);
            searchInput.EditorAction += (_, e) =>
            {
                SubmitSearch();
                e.Handled = true;
            };
            pill.AddView(searchInput, new LinearLayout.LayoutParams(0, Dp(barHeight), 1));
            if (downloadButton is not null)
                pill.AddView(downloadButton, new LinearLayout.LayoutParams(Dp(44), Dp(barHeight)));
        }
        else
        {
            if (today)
                AddSearchModeToggle(pill);
            else
            {
                var control = IconButton("search", Localize(Resource.String.ui_search_hold_for_launcher_controls), StartSearch);
                BindHoldHaptics(control);
                control.LongClick += (_, _) => QuickControls();
                pill.AddView(control, new LinearLayout.LayoutParams(Dp(44), Dp(barHeight)));
            }
            var prompt = Text(Localize(FontScale >= 1.4f ? Resource.String.ui_search : today
                ? Resource.String.ui_type_a_command : notificationHint), 15, color: palette.Muted);
            prompt.SetSingleLine(true);
            prompt.Ellipsize = Android.Text.TextUtils.TruncateAt.End;
            prompt.ContentDescription = Localize(today ? Resource.String.ui_search_today_or_enter_a_command : notificationHint);
            prompt.SetPadding(Dp(4), 0, Dp(12), 0);
            prompt.Gravity = GravityFlags.CenterVertical;
            BindTapHaptics(prompt);
            prompt.Click += (_, _) => StartSearch();
            pill.AddView(prompt, new LinearLayout.LayoutParams(0, Dp(barHeight), 1));
            BindHoldHaptics(pill);
            pill.LongClick += (_, _) => QuickControls();
        }
        bottom.AddView(pill, Match(Dp(barHeight)));
        shell.AddView(bottom, Match());
    }
    private bool CanSearchPage => page == "Root" || (page == "Conversations" && !state.ShowsConversationMessages);
    private void StartSearch() => BeginSearch(SearchMode.Commands, keepQuery: false);

    private LauncherKeyboard? launcherKeyboard;
    private bool searchWithSystemKeyboard;

    private void CloseSearch()
    {
        HideKeyboard();
        searching = false;
        query = "";
        Render();
    }

    private void BeginSearch(SearchMode mode, bool keepQuery)
    {
        if (!CanSearchPage)
            return;

        if (pendingSearch is not null)
        {
            handler.RemoveCallbacks(pendingSearch);
            pendingSearch = null;
        }
        searchWithSystemKeyboard = searching && launcherKeyboard?.UsesSystemKeyboard == true;
        searching = true;
        searchMode = mode;
        bool files = mode == SearchMode.Files;
        fileSearchAccess = files && SharedStorage.CanRead(this);
        searchOpening = true;
        if (!keepQuery)
            query = "";
        if (files && !fileSearchAccess)
            HideKeyboard();
        Render();
        if (files)
        {
            if (!fileSearchAccess)
                return;
            _ = LoadSearchFilesAsync();
        }
        FocusSearchInput();
    }

    private void FocusSearchInput()
    {
        var input = searchInput;
        input?.RequestFocus();
        input?.Post(() =>
        {
            if (!searching ||
                !ReferenceEquals(searchInput, input) || !input.IsAttachedToWindow || IsDestroyed)
                return;
            launcherKeyboard?.Show();
            searchOpening = false;
            if (!UsesSearchList)
                handler.Post(() => { if (searching) RenderBody(); });
        });
    }
    private void HideKeyboard()
    {
        if (launcherKeyboard is { } keyboard)
        {
            keyboard.Hide();
            keyboard.HideSystemKeyboard();
        }
        else
            ((InputMethodManager?)GetSystemService(InputMethodService))?.HideSoftInputFromWindow(root.WindowToken, HideSoftInputFlags.None);
    }
    public override bool DispatchTouchEvent(MotionEvent? ev)
    {
        if (previewingHomeNotification && ev is not null)
        {
            if (ev.ActionMasked == MotionEventActions.Down && !TouchWithinHomeNotification(ev))
            {
                HideHomeNotification();
                return true;
            }
            return base.DispatchTouchEvent(ev);
        }
        if (ev is not null)
        {
            launcherKeyboard?.DismissPunctuationOnOutsideTap(ev);
            lastHomeTouch = System.Environment.TickCount64;
            TrackTouchGlow(ev, Window?.DecorView, ref touchGlow);
        }
        if (ev?.ActionMasked == MotionEventActions.Down)
        {
            depthTouchActive = true;
            if (hideHomeEdgeControl is not null && !TouchWithinHomeEdgeControl(ev)) HideHomeEdgeControl();
        }
        else if (ev?.ActionMasked is MotionEventActions.Up or MotionEventActions.Cancel)
            depthTouchActive = false;
        if (ev?.ActionMasked == MotionEventActions.Down)
            drawerTouchActive = false;
        if (appLayer is null && ev is not null && HandlePageSwipe(ev))
            return true;
        return base.DispatchTouchEvent(ev);
    }
    private void Launch(AppEntry app)
    {
        var rule = state.Apps[app.Id];
        if (rule.DailyGoalMinutes > 0 && usage.GetValueOrDefault(app.PackageName) >= rule.DailyGoalMinutes * 60_000L)
            Confirm(Localize(Resource.String.ui_your_daily_goal), Localize(Resource.String.ui_you_have_used_value_for_value_today_open_it, app.Label, AppOrganization.FormatDuration(usage.GetValueOrDefault(app.PackageName))), Localize(Resource.String.ui_open_app), () => LaunchDirect(app));
        else
            LaunchDirect(app);
    }
    private void LaunchDirect(AppEntry app) => WithAppUnlock(app.PackageName, () => StartAppDirect(app));
    private void StartAppDirect(AppEntry app)
    {
        try
        {
            HideKeyboard();
            if (app.ProfileSerial >= 0 || app.ShortcutId.Length > 0)
            {
                var launcher = GetSystemService(LauncherAppsService) as LauncherApps;
                var user = ProfileCatalog.User(this, app.ProfileSerial);
                if (launcher is null || user is null)
                {
                    Toast(Localize(Resource.String.ui_this_profile_is_no_longer_available));
                    return;
                }
                if (app.ShortcutId.Length > 0 && OperatingSystem.IsAndroidVersionAtLeast(25))
                    launcher.StartShortcut(app.PackageName, app.ShortcutId, null, null, user);
                else
                    launcher.StartMainActivity(new ComponentName(app.PackageName, app.ActivityName), user, null, null);
                return;
            }
            var intent = new Intent(Intent.ActionMain).AddCategory(Intent.CategoryLauncher)!
                .SetComponent(new ComponentName(app.PackageName, app.ActivityName))!.AddFlags(ActivityFlags.NewTask | ActivityFlags.ResetTaskIfNeeded);
            StartActivity(intent);
        }
        catch (Exception e) when (e is ActivityNotFoundException or Java.Lang.SecurityException) { Toast(Localize(Resource.String.ui_this_app_is_no_longer_available)); RefreshApps(true); }
    }
    private void OpenIntent(Intent intent)
    {
        try
        {
            StartActivity(intent);
        }
        catch (Exception e) when (e is ActivityNotFoundException or Java.Lang.SecurityException) { Toast(Localize(Resource.String.ui_no_app_is_available_for_this_action)); }
    }
    private void OpenUrl(string url) => OpenIntent(new Intent(Intent.ActionView, Uri.Parse(url)));
    private bool ApplyQuickPanelBottomInset(int inset)
    {
        if (page != "Quick panel" || scroll is null)
            return false;
        if (scroll.PaddingBottom != inset)
            scroll.SetPadding(0, 0, 0, inset);
        return true;
    }

    private sealed class InsetListener(Func<bool>? drawAtTop = null, Func<int, bool>? drawAtBottom = null,
        Action<View, WindowInsets>? insetsChanged = null) : Java.Lang.Object, View.IOnApplyWindowInsetsListener
    {
        public WindowInsets OnApplyWindowInsets(View? v, WindowInsets? insets)
        {
            if (insets is null)
                return null!;
            if (OperatingSystem.IsAndroidVersionAtLeast(30))
            {
                var i = insets.GetInsets(WindowInsets.Type.SystemBars() | WindowInsets.Type.Ime() | WindowInsets.Type.DisplayCutout());
                int top = drawAtTop?.Invoke() == true ? insets.GetInsets(WindowInsets.Type.SystemBars() | WindowInsets.Type.Ime()).Top : i.Top;
                int bottom = drawAtBottom?.Invoke(i.Bottom) == true ? 0 : i.Bottom;
                v?.SetPadding(i.Left, top, i.Right, bottom);
            }
            else
            {
#pragma warning disable CA1422 // Compatibility branch for Android 7–10.
                v?.SetPadding(insets.SystemWindowInsetLeft, insets.SystemWindowInsetTop, insets.SystemWindowInsetRight, insets.SystemWindowInsetBottom);
#pragma warning restore CA1422
            }
            if (v is not null) insetsChanged?.Invoke(v, insets);
            return insets;
        }
    }
    private sealed class BackCallback(Action action) : Java.Lang.Object, Android.Window.IOnBackInvokedCallback
    {
        public void OnBackInvoked() => action();
    }

    private void ApplyAccentMarkers(TextView view, string value)
    {
        var matches = Regex.Matches(value, @"\*([^*\r\n]+)\*");

        if (matches.Count == 0)
            return;

        var plain = new StringBuilder(value.Length);
        var spans = new List<(int Start, int Length)>();

        int position = 0;

        foreach (Match match in matches)
        {
            plain.Append(value, position, match.Index - position);

            string highlighted = match.Groups[1].Value;

            spans.Add((plain.Length, highlighted.Length));
            plain.Append(highlighted);

            position = match.Index + match.Length;
        }

        plain.Append(value, position, value.Length - position);

        var formatted = new SpannableString(plain.ToString());

        foreach (var span in spans)
        {
            formatted.SetSpan(
                new ForegroundColorSpan(palette.Accent),
                span.Start,
                span.Start + span.Length,
                SpanTypes.ExclusiveExclusive
            );
        }

        view.SetText(formatted, TextView.BufferType.Spannable);
    }
}
