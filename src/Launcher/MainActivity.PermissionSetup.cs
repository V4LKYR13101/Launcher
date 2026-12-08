using Android.App;
using Android.Content;
using Android.Content.PM;
using Android.Graphics;
using Android.Provider;
using Android.Views;
using Android.Widget;
using LauncherApp.Services;
using LauncherApp.UI;
using Uri = Android.Net.Uri;

namespace LauncherApp;

public partial class MainActivity
{
    private const string PermissionSetupPage = "Permission setup";
    private const int SetupRuntimeRequest = 943;
    // Preserve the saved values after retiring setup step 10.
    private enum SetupStep { Welcome, Home, Alerts, Listener, Usage, Calendar, Alarms, Bluetooth, Wifi, Files, Finish = 11, Closed }
    private sealed record PermissionStep(SetupStep Id, int Title, int Instructions, Func<bool> Granted, Action Request);

    private ISharedPreferences setupPrefs = null!;
    private long setupBuild;
    private SetupStep setupStep;
    private bool setupAttempted;
    private List<PermissionStep> setupSteps = [];
    private int setupPlan;
    private LinearLayout? setupHeader, setupFooter;

    private void InitializePermissionSetup()
    {
        setupPrefs = GetSharedPreferences("permission-setup", FileCreationMode.Private)!;
        using var package = InstalledPackage();
        setupBuild = OperatingSystem.IsAndroidVersionAtLeast(28) ? package.LongVersionCode : package.VersionCode;
        if (setupPrefs.GetLong("build", -1) == setupBuild)
        {
            setupStep = (SetupStep)setupPrefs.GetInt("step", 0);
            setupAttempted = setupPrefs.GetBoolean("attempted", false);
            setupPlan = setupPrefs.GetInt("plan", 0);
        }
        var capabilities = new DeviceCapabilities(this);
        setupSteps =
        [
            new(SetupStep.Home, Resource.String.ui_default_home_app, Resource.String.ui_setup_home_help, IsDefaultHome, RequestHome),
            new(SetupStep.Alerts, Resource.String.ui_timer_alerts, Resource.String.ui_setup_alerts_help,
                () => ((NotificationManager)GetSystemService(NotificationService)!).AreNotificationsEnabled(), RequestSetupAlerts),
            new(SetupStep.Listener, Resource.String.ui_notification_access, Resource.String.ui_setup_listener_help,
                () => ConversationService.Enabled(this), () => OpenSetupSettings("android.settings.ACTION_NOTIFICATION_LISTENER_SETTINGS")),
            new(SetupStep.Usage, Resource.String.ui_usage_access, Resource.String.ui_setup_usage_help,
                () => AppCatalog.HasUsageAccess(this), () => OpenSetupSettings(Settings.ActionUsageAccessSettings, forPackage: true, fallback: Settings.ActionUsageAccessSettings)),
            new(SetupStep.Calendar, Resource.String.ui_agenda, Resource.String.ui_setup_calendar_help,
                () => AgendaReader.Allowed(this), () => RequestSetupPermission(Android.Manifest.Permission.ReadCalendar))
        ];
        if (OperatingSystem.IsAndroidVersionAtLeast(31))
        {
            string alarmsAction = Settings.ActionRequestScheduleExactAlarm;
            string bluetoothPermission = Android.Manifest.Permission.BluetoothConnect;
            setupSteps.Add(new(SetupStep.Alarms, Resource.String.ui_setup_exact_alarms, Resource.String.ui_setup_alarms_help,
                () => capabilities.ExactTimers, () => OpenSetupSettings(alarmsAction, forPackage: true)));
            setupSteps.Add(new(SetupStep.Bluetooth, Resource.String.ui_bluetooth, Resource.String.ui_setup_bluetooth_help,
                () => connections.CanReadBluetooth, () => RequestSetupPermission(bluetoothPermission)));
        }
        setupSteps.Add(new(SetupStep.Wifi, Resource.String.ui_wi_fi, Resource.String.ui_setup_wifi_help,
            () => connections.CanReadWifiName, () => RequestSetupPermission(Android.Manifest.Permission.AccessFineLocation, Android.Manifest.Permission.AccessCoarseLocation)));
        if (!LauncherDistribution.IsPlay)
            setupSteps.Add(new(SetupStep.Files, Resource.String.ui_allow_file_access, Resource.String.ui_setup_files_help,
                () => SharedStorage.CanRead(this), () =>
                {
                    if (OperatingSystem.IsAndroidVersionAtLeast(30))
                        OpenSetupSettings(Settings.ActionManageAppAllFilesAccessPermission, forPackage: true, fallback: Settings.ActionManageAllFilesAccessPermission);
                    else
                        RequestSetupPermission(Android.Manifest.Permission.ReadExternalStorage);
                }));
    }

    private static bool IsSetupLaunch(Intent? intent) =>
        (intent?.Action is null || intent.Action == Intent.ActionMain) &&
        intent?.HasExtra(DownloadHomeExtra) != true && intent?.HasExtra("open_root") != true &&
        intent?.HasExtra("open_system_panel_settings") != true && intent?.HasExtra("system_panel_notification") != true &&
        intent?.HasExtra("system_panel_reply") != true && intent?.HasExtra("system_panel_player") != true;

    private void SaveSetupPosition(SetupStep step, bool attempted = false)
    {
        setupStep = step;
        setupAttempted = attempted;
        setupPrefs.Edit()!.PutLong("build", setupBuild)!.PutInt("step", (int)step)!.PutInt("plan", setupPlan)!
            .PutBoolean("attempted", attempted)!.Apply();
    }

    private void StartPermissionSetup()
    {
        setupPlan = 0;
        SaveSetupPosition(SetupStep.Welcome);
        Navigate(PermissionSetupPage);
    }

    private void AdvancePermissionSetup()
    {
        if (setupStep == SetupStep.Welcome)
        {
            setupPlan = 0;
            foreach (var step in setupSteps)
                if (!step.Granted()) setupPlan |= 1 << (int)step.Id;
        }
        var next = setupSteps.FirstOrDefault(s => InSetupPlan(s) && s.Id > setupStep);
        SaveSetupPosition(next?.Id ?? SetupStep.Finish);
        RenderBody();
        scroll.ScrollTo(0, 0);
    }

    private bool InSetupPlan(PermissionStep step) => (setupPlan & (1 << (int)step.Id)) != 0;

    private void ClosePermissionSetup()
    {
        SaveSetupPosition(SetupStep.Closed);
        if (!state.SetupCompleted)
        {
            state.SetupCompleted = true;
            Save();
        }
        if (!ReturnFromSettings())
            Navigate("Tiles");
    }

    private void RenderPermissionSetup()
    {
        if (setupHeader is null || setupFooter is null)
            return;
        var step = setupSteps.Find(s => s.Id == setupStep);
        bool welcome = setupStep == SetupStep.Welcome;
        bool finished = setupStep is SetupStep.Finish or SetupStep.Closed;
        if (step is null && !welcome && !finished)
        {
            AdvancePermissionSetup();
            return;
        }
        var config = Resources!.Configuration!;
        bool compact = config.ScreenHeightDp < 520;
        bool wide = compact && config.ScreenWidthDp >= 600;
        int inset = Dp(Math.Max(24, (config.ScreenWidthDp - (wide ? 780 : 480)) / 2));
        setupHeader.RemoveAllViews();
        setupHeader.SetGravity(GravityFlags.CenterVertical);
        setupHeader.SetPadding(inset, Dp(4), inset, 0);
        if (!welcome)
            setupHeader.AddView(IconButton("back", Localize(Resource.String.ui_back), HandleBack), new LinearLayout.LayoutParams(Dp(48), Dp(48)));
        var brand = Text("Launcher", 20, true);
        brand.Gravity = GravityFlags.CenterVertical;
        setupHeader.AddView(brand, new LinearLayout.LayoutParams(0, -2, 1));
        setupHeader.SetMinimumHeight(Dp(52));
        if (!finished)
            setupHeader.AddView(SetupTextButton(Localize(Resource.String.ui_setup_skip_all), ClosePermissionSetup));

        body.SetPadding(inset, Dp(compact ? 8 : 20), inset, Dp(16));
        body.SetGravity(GravityFlags.CenterVertical);
        var (headline, symbol, action) = setupStep switch
        {
            SetupStep.Home => (Resource.String.ui_setup_home_title, "house", Resource.String.ui_setup_choose_home),
            SetupStep.Alerts => (Resource.String.ui_setup_alerts_title, "bell", Resource.String.ui_setup_allow_alerts),
            SetupStep.Listener => (Resource.String.ui_setup_listener_title, "chats", Resource.String.ui_open_android_settings),
            SetupStep.Usage => (Resource.String.ui_setup_usage_title, "chart-bar", Resource.String.ui_open_android_settings),
            SetupStep.Calendar => (Resource.String.ui_setup_calendar_title, "calendar", Resource.String.ui_connect_calendar),
            SetupStep.Alarms => (Resource.String.ui_setup_alarms_title, "alarm", Resource.String.ui_open_android_settings),
            SetupStep.Bluetooth => (Resource.String.ui_setup_bluetooth_title, "bluetooth", Resource.String.ui_allow_nearby_devices),
            SetupStep.Wifi => (Resource.String.ui_setup_wifi_title, "wifi-high", Resource.String.ui_setup_location_action),
            SetupStep.Files => (Resource.String.ui_setup_files_title, "folder-open", Resource.String.ui_allow_file_access),
            SetupStep.Welcome => (Resource.String.ui_setup_welcome_title, null, Resource.String.ui_setup_review),
            _ => (Resource.String.ui_setup_finish_title, "check", Resource.String.ui_done)
        };
        var art = new SetupIllustration(this, palette, regular, symbol) { ClipToOutline = true };
        art.Background = ApplyGlassCard(art, 24) ? Background(Color.Transparent, 24) : Background(palette.Card, 24, palette.Divider);
        body.Orientation = wide ? Orientation.Horizontal : Orientation.Vertical;
        var copy = wide ? Stack() : body;
        if (wide)
        {
            body.AddView(art, new LinearLayout.LayoutParams(Dp(Math.Min(200, config.ScreenWidthDp / 4)), Dp(140))
                { MarginEnd = Dp(24) });
            body.AddView(copy, new LinearLayout.LayoutParams(0, -2, 1));
        }
        else
        {
            body.AddView(art, Match(Dp(compact ? 104 : welcome ? 142 : Math.Clamp(config.ScreenHeightDp / 3, 155, 265))));
            Gap(body, compact || welcome ? 12 : 24);
        }
        if (step is not null)
        {
            var plan = setupSteps.Where(InSetupPlan).ToList();
            int index = plan.IndexOf(step);
            var rail = Stack(true);
            rail.ImportantForAccessibility = ImportantForAccessibility.NoHideDescendants;
            for (int i = 0; i < plan.Count; i++)
                rail.AddView(new View(this) { Background = Background(i <= index ? palette.Accent : palette.Panel, 2) },
                    new LinearLayout.LayoutParams(0, Dp(3), 1) { MarginEnd = i == plan.Count - 1 ? 0 : Dp(4) });
            copy.AddView(rail, Match());
            Gap(copy, 12);
            var progress = Text(Localize(Resource.String.ui_setup_progress, index + 1, plan.Count) + "  ·  " + Localize(step.Title), 13, true, palette.Accent);
            copy.AddView(progress, Match());
            Gap(copy, 6);
        }
        var title = Text(Localize(headline), compact ? 28 : 34, true);
        if (OperatingSystem.IsAndroidVersionAtLeast(28))
            title.AccessibilityHeading = true;
        copy.AddView(title, Match());
        Gap(copy, 10);
        var description = Text(Localize(step?.Instructions ?? (welcome ? Resource.String.ui_setup_intro : Resource.String.ui_setup_finished)), 16, color: palette.Muted);
        description.SetLineSpacing(Dp(3), 1);
        copy.AddView(description, Match());
        if (welcome) AddSetupDrawerChoice(copy);
        bool granted = step?.Granted() == true;
        if (step is not null && (granted || setupAttempted))
        {
            Gap(copy, 12);
            copy.AddView(Text(Localize(granted ? Resource.String.ui_setup_enabled : Resource.String.ui_setup_declined),
                14, true, granted ? palette.Accent : palette.Text), Match());
        }
        setupFooter.RemoveAllViews();
        setupFooter.SetPadding(inset, Dp(6), inset, Dp(compact ? 4 : 14));
        Action primary = finished ? ClosePermissionSetup : AdvancePermissionSetup;
        if (step is not null && !granted)
            primary = () => RequestSetupStep(step);
        var button = Button(Localize(granted ? Resource.String.ui_continue : action), primary, true);
        button.SetMinimumHeight(Dp(52));
        setupFooter.Orientation = wide ? Orientation.Horizontal : Orientation.Vertical;
        setupFooter.SetGravity(GravityFlags.Center);
        LinearLayout.LayoutParams ActionSize() => wide ? new(0, -2, 1) : Match();
        if (step is not null && !granted && wide)
            setupFooter.AddView(SetupTextButton(Localize(Resource.String.ui_setup_skip_step), AdvancePermissionSetup), ActionSize());
        setupFooter.AddView(button, ActionSize());
        if (step is not null && !granted && !wide)
            setupFooter.AddView(SetupTextButton(Localize(Resource.String.ui_setup_skip_step), AdvancePermissionSetup), Match());
    }

    private void AddSetupDrawerChoice(LinearLayout parent)
    {
        Gap(parent, 14);
        var heading = Text(Localize(Resource.String.setup_drawer_title), 17, true);
        if (OperatingSystem.IsAndroidVersionAtLeast(28)) heading.AccessibilityHeading = true;
        parent.AddView(heading, Match());
        var options = new RadioGroup(this) { Orientation = Orientation.Vertical };
        foreach (var (style, label, description) in new[]
        {
            ("AllApps", Resource.String.ui_all_apps, Resource.String.setup_drawer_all_apps),
            ("Drawers", Resource.String.setup_drawer_groups, Resource.String.setup_drawer_grouped)
        })
        {
            string title = Localize(label), detail = Localize(description);
            var choice = new RadioButton(this)
            {
                Id = View.GenerateViewId(), Text = title + "\n" + detail, TextSize = 14, Typeface = regular,
                ContentDescription = title + ", " + detail, ButtonTintList = AccentTint()
            };
            choice.SetTextColor(palette.Text);
            choice.SetMinimumHeight(Dp(56));
            choice.SetPaddingRelative(Dp(6), Dp(5), Dp(5), Dp(5));
            options.AddView(choice, new RadioGroup.LayoutParams(-1, -2));
            if (state.EffectiveDrawerStyle == style) options.Check(choice.Id);
            BindToggleHaptics(choice);
            choice.Click += (_, _) =>
            {
                state.DrawerStyle = style;
                Save();
            };
        }
        parent.AddView(options, Match());
    }

    private TextView SetupTextButton(string label, Action action)
    {
        var button = Text(label, 14, true, palette.Muted);
        button.Gravity = GravityFlags.Center;
        button.SetMinimumHeight(Dp(48));
        button.SetPadding(Dp(8), 0, Dp(8), 0);
        TouchFeedback(button, 12);
        button.Click += (_, _) => action();
        return button;
    }

    private void RequestSetupStep(PermissionStep step)
    {
        SaveSetupPosition(step.Id, attempted: true);
        try { step.Request(); }
        catch (Exception e) when (e is ActivityNotFoundException or Java.Lang.SecurityException)
        {
            Toast(Localize(Resource.String.ui_no_app_is_available_for_this_action));
            RenderBody();
        }
    }

    private void OpenSetupSettings(string action, bool forPackage = false, string? fallback = null)
    {
        using var intent = new Intent(action, forPackage ? Uri.FromParts("package", PackageName, null) : null);
        try { StartActivity(intent); }
        catch (ActivityNotFoundException) when (fallback is not null) { OpenIntent(new Intent(fallback)); }
    }

    private void RequestSetupPermission(string permission, params string[] related)
    {
        string key = "requested:" + permission;
        if (setupPrefs.GetBoolean(key, false) && !ShouldShowRequestPermissionRationale(permission))
        {
            OpenSetupSettings(Settings.ActionApplicationDetailsSettings, forPackage: true);
            return;
        }
        setupPrefs.Edit()!.PutBoolean(key, true)!.Apply();
        RequestPermissions([permission, .. related], SetupRuntimeRequest);
    }

    private void RequestSetupAlerts()
    {
        if (OperatingSystem.IsAndroidVersionAtLeast(33) && CheckSelfPermission(Android.Manifest.Permission.PostNotifications) != Permission.Granted)
            RequestSetupPermission(Android.Manifest.Permission.PostNotifications);
        else if (OperatingSystem.IsAndroidVersionAtLeast(26))
            OpenIntent(new Intent(Settings.ActionAppNotificationSettings).PutExtra(Settings.ExtraAppPackage, PackageName));
        else
            OpenSetupSettings(Settings.ActionApplicationDetailsSettings, forPackage: true);
    }
}
