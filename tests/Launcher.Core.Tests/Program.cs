using Launcher.Core;
using LauncherApp.Services;
using LauncherWear;
using System.IO.Compression;

int checks = 0;
void Check(bool result, string name) { checks++; if (!result) throw new Exception("FAIL: " + name); }
void Reject(Action action, string name) { bool rejected = false; try { action(); } catch (Exception e) when (e is InvalidDataException or System.Text.Json.JsonException) { rejected = true; } Check(rejected, name); }

var wearAccent = new WearAccentSync();
foreach (bool glass in new[] { false, true })
foreach (bool wash in new[] { false, true })
foreach (bool clock in new[] { false, true })
{
    var theme = RollAppearance.FromLauncher(glass, true, true, 0xAA66B3, 30, wash, 0x1632A1, clock, "Default", 700);
    Check(theme.Glass == (glass ? 0x01AA66B3 : 0) &&
        theme.Wash == (wash ? unchecked((int)0xFF1632A1) : 0) && theme.Clock == (clock ? "rb" : null),
        "Roll glass, wallpaper colour, and clock matches are independent");
    Check(theme == RollAppearance.FromWire(theme.Glass, theme.Wash, theme.Clock), "Roll theme snapshot survives transport");
}
Check(RollAppearance.FromLauncher(true, false, true, 0xAA66B3, 30, true, null, true, "Sans", 100)
    == new RollAppearance(0, 0, "s"), "Roll handles disabled phone glass and unavailable wallpaper");
Check(RollAppearance.FromLauncher(true, true, false, 0x112233, 40, false, null, true, "Mono", 700)
    == new RollAppearance(0x02112233, 0, "sb"), "Roll keeps smoked glass and a sharp bold clock");
Check(RollAppearance.FromWire(0, 0, null) == default, "older phones have no phone theme overrides");
Check(RollAppearance.FromWire(0x03112233, 0x17112233, "unknown") == default, "unknown wire values fall back safely");
void CheckWearAccent(string sourceAccent, int rgb, string name, bool force = false)
{
    int color = rgb | unchecked((int)0xFF000000);
    Check(wearAccent.Update(sourceAccent, matchAccent: true, preview: false, force: force) &&
        wearAccent.Take() == (color, force), name);
    wearAccent.Published(color);
}
CheckWearAccent("#235Cb6", 0x235CB6, "Roll sync sends a custom manual accent on first sync");
CheckWearAccent("#7CB53C", 0x7CB53C, "Roll sync updates to the wallpaper's accent");
CheckWearAccent("#DB8B20", 0xDB8B20, "Roll sync picks up a wallpaper colour change");
CheckWearAccent("#C571E2", 0xC571E2, "Roll sync updates to the current album art accent");
CheckWearAccent("#629EE9", 0x629EE9, "Roll sync picks up an album artwork change");
Check(wearAccent.Update("#629EE9", true, false, false) && wearAccent.Take() is null,
    "unchanged rendered accents do not rewrite the Data Layer");
Check(!wearAccent.Update("#F2238C", true, true, true) && wearAccent.Take() is null,
    "a temporary Studio capture does not queue or force its accent");
CheckWearAccent("#629EE9", 0x629EE9, "explicit Roll sync can resend the current accent", force: true);
Check(wearAccent.Update("#629EE9", false, false, false) &&
    wearAccent.Take() == (AccentData.DefaultColor, false), "turning Match Launcher accent off restores the Roll default");
wearAccent.Published(AccentData.DefaultColor);
Check(wearAccent.Update("#DD4FE1", false, false, false) && wearAccent.Take() is null,
    "artwork changes with matching off do not rewrite the Roll default");
CheckWearAccent("#DD4FE1", 0xDD4FE1, "turning matching back on sends the current rendered accent");
Check(wearAccent.Update("#AA3366", true, false, false) &&
    wearAccent.Take() == (unchecked((int)0xFFAA3366), false), "an accent update can start a write");
Check(wearAccent.Update("#9077BE", true, false, true), "explicit sync can queue during a write");
wearAccent.Published(unchecked((int)0xFFAA3366));
Check(wearAccent.Take() == (unchecked((int)0xFF9077BE), true),
    "the pending write uses the latest colour and preserves the explicit resend");

string[] languages = ["en", "es", "it", "sv"];
var widgetNames = WidgetPickerNames.Resolve([
    ("search.StocksWidgetReceiver", "Google"), ("search.GoogleSearchWidgetProvider", "Google"),
    ("one.WidgetProvider", "Clock"), ("two.WidgetProvider", "Clock"), ("search.LocalWeather", "Hourly forecast")], "Google");
Check(widgetNames["search.StocksWidgetReceiver"] == "Stocks" && widgetNames["search.GoogleSearchWidgetProvider"] == "Google Search",
    "duplicate app labels expose the specific widget before binding");
Check(widgetNames["one.WidgetProvider"] == "Clock (1)" && widgetNames["two.WidgetProvider"] == "Clock (2)",
    "widgets with identical generic provider names stay distinguishable");
Check(widgetNames["search.LocalWeather"] == "Hourly forecast", "a descriptive widget label survives grouping");
Check(LauncherLanguages.FirstSupported(["sv-SE", "en"], languages) == "sv-SE", "Swedish in Sweden keeps regional formatting");
Check(LauncherLanguages.FirstSupported(["sv-FI"], languages) == "sv-FI", "Swedish in Finland resolves through sv resources");
Check(LauncherLanguages.FirstSupported(["it-IT", "en"], languages) == "it-IT", "Italian follows the first supported system preference");
Check(LauncherLanguages.Match("it-CH", languages) == "it", "Swiss Italian resolves through Italian resources");
Check(LauncherLanguages.FirstSupported(["fi-FI", "es-MX", "en"], languages) == "es-MX", "first supported Android preference wins");
Check(LauncherLanguages.FirstSupported(["fi-FI", "de-DE"], languages) is null, "unsupported list uses the caller's English fallback");
Check(LauncherLanguages.Match("SV-Fi", languages) == "sv", "language selector matches regional Android overrides case-insensitively");
Check(LauncherState.Deserialize("{}").HapticFeedback == "Subtle", "older layouts receive subtle haptics");
Check(LauncherState.Deserialize("{}").HomeNotificationPopups &&
    !LauncherState.Deserialize(new LauncherState { HomeNotificationPopups = false }.Serialize()).HomeNotificationPopups,
    "Home notification pop-ups default on and an explicit off preference persists");
Check(LauncherState.Deserialize("{}").HomeNotificationNotchSpacing &&
    !LauncherState.Deserialize(new LauncherState { HomeNotificationNotchSpacing = false }.Serialize()).HomeNotificationNotchSpacing,
    "Home notification notch spacing defaults on and the preference persists");
Check(!LauncherState.Deserialize("{}").HomeControlEdgeSwipes &&
    LauncherState.Deserialize(new LauncherState { HomeControlEdgeSwipes = true }.Serialize()).HomeControlEdgeSwipes,
    "Home control shortcuts default to icons and retain the edge swipe preference");
Check(LauncherState.Deserialize("{}").HomeNotificationStyle == "Compact" &&
    LauncherState.Deserialize(new LauncherState { HomeNotificationStyle = "Detailed" }.Serialize()).HomeNotificationStyle == "Detailed" &&
    LauncherState.Deserialize(new LauncherState { HomeNotificationStyle = "AppOnly" }.Serialize()).HomeNotificationStyle == "AppOnly" &&
    LauncherState.Deserialize("{\"HomeNotificationStyle\":\"obsolete\"}").HomeNotificationStyle == "Compact",
    "notification preview styles persist and older settings use Compact");
var oldBackdrop = LauncherState.Deserialize("{\"UseWallpaper\":true}");
Check(oldBackdrop.BackgroundSource == "System" && oldBackdrop.UseWallpaper, "existing system wallpaper preference survives migration");
Check(!oldBackdrop.WallpaperDepth && LauncherState.Deserialize(new LauncherState { WallpaperDepth = true }.Serialize()).WallpaperDepth,
    "wallpaper depth defaults off and survives a saved layout");
var sampleInk = Enumerable.Repeat(unchecked((int)0xff000000), 8).ToArray();
int[] clockColumns = [0, 0, 1, 1, 2, 2, 3, 3];
var depthCutoff = WallpaperOcclusion.FindCutoff([3000, 3000, 3000, 52000, 3000, 3000, 52000, 3000], sampleInk, clockColumns);
Check(depthCutoff is { } cutoff && cutoff.Opacity(52000) == 255 && cutoff.Opacity(3000) == 0,
    "foreground masks clock strokes above the depth threshold");
Check(WallpaperOcclusion.FindCutoff([3000, 3000, 52000, 52000, 3000, 3000, 56000, 3000], sampleInk, clockColumns)
    is { } readable && readable.Opacity(52000) is > 0 and <= 127 && readable.Opacity(56000) == 255,
    "wallpaper depth adjusts an aggressive cutoff while keeping every digit readable");
Check(WallpaperOcclusion.FindCutoff([3300, 3400, 3400, 6400, 3500, 3500, 6700, 3400], sampleInk, clockColumns) is not null,
    "wallpaper depth preserves small but distinct local foreground layers");
Check(WallpaperOcclusion.FindCutoff([3000, 3000, 52000, 52000, 3000, 3000, 56000, 3000],
    sampleInk, [0, 1, 2, 3], 4, groupsByRow: true) is { } stackedCutoff &&
    stackedCutoff.Opacity(52000) is > 0 and <= 127 && stackedCutoff.Opacity(56000) == 255,
    "wallpaper depth keeps each line of a stacked clock readable");
Check(WallpaperOcclusion.FindCutoff([3000, 3000, 2990, 3010, 3000, 3000, 3000, 3000], sampleInk, clockColumns) is null,
    "wallpaper depth skips flat depth maps");
var framed = new LauncherState { BackgroundSource = "Photo", BackgroundPhoto = Guid.NewGuid().ToString("N"),
    BackgroundZoom = 2.25f, BackgroundPositionX = .22f, BackgroundPositionY = .79f };
var savedFrame = LauncherState.Deserialize(framed.Serialize());
Check(savedFrame.BackgroundPhoto == framed.BackgroundPhoto && savedFrame.BackgroundSource == "Photo" &&
    savedFrame.BackgroundZoom == 2.25f && savedFrame.BackgroundPositionX == .22f && savedFrame.BackgroundPositionY == .79f,
    "photo and exact framing survive serialization");
var invalidFrame = LauncherState.Deserialize("{\"BackgroundSource\":\"Photo\",\"BackgroundPhoto\":\"../file\",\"BackgroundZoom\":12,\"BackgroundPositionX\":-1,\"BackgroundPositionY\":6}");
Check(invalidFrame.BackgroundSource == "System" && invalidFrame.BackgroundPhoto == "" && invalidFrame.BackgroundZoom == 5 &&
    invalidFrame.BackgroundPositionX == 0 && invalidFrame.BackgroundPositionY == 1, "invalid gallery keys and framing are bounded on import");
var colour = LauncherState.Deserialize("{\"BackgroundSource\":\"Colour\",\"BackgroundColour\":\"#3F5278\"}");
Check(colour.BackgroundSource == "Colour" && colour.BackgroundColour == "#3F5278", "custom background colour is preserved independently of accent");
foreach (string mode in new[] { "Off", "Subtle", "Crisp" })
{
    var hapticState = new LauncherState { HapticFeedback = mode };
    Check(LauncherState.Deserialize(hapticState.Serialize()).HapticFeedback == mode, "haptic preference survives backup: " + mode);
}
Check(LauncherState.Deserialize("{\"HapticFeedback\":\"invalid\"}").HapticFeedback == "Subtle", "invalid haptic preference normalizes");
Check(!LauncherState.Deserialize("{}").SystemPanelEnabled && !LauncherState.Deserialize("{}").SystemPanelStatus, "system panel and status strip remain opt-in for existing layouts");
var panelState = LauncherState.Deserialize("{\"SystemPanelEnabled\":true,\"SystemPanelOpacity\":0,\"SystemPanelOffset\":0,\"SystemPanelSide\":\"invalid\",\"SystemPanelTheme\":\"invalid\",\"SystemPanelControls\":[\"Sound\",\"Sound\",\"invalid\"]}");
Check(panelState.SystemPanelOpacity == 90 && panelState.SystemPanelOffset == 16 && panelState.SystemPanelSide == "Right" && panelState.SystemPanelTheme == "Follow Launcher", "imported panel appearance is bounded");
Check(panelState.SystemPanelControls.Count == 6 && panelState.SystemPanelControls[0] == "Sound", "panel controls retain order while repairing duplicates and missing controls");
Check(LauncherState.Deserialize(panelState.Serialize()).SystemPanelEnabled, "panel preference survives backup");
var notificationFilters = LauncherState.Deserialize("{}");
Check(notificationFilters.ShowsQuickPanelNotification("fixture", true, true), "existing layouts show every quick panel notification");
notificationFilters.QuickPanelHideSilent = true;
Check(!notificationFilters.ShowsQuickPanelNotification("fixture", false, true) &&
    notificationFilters.ShowsQuickPanelNotification("fixture", true, false), "silent filtering is independent of persistence");
notificationFilters.QuickPanelHidePersistent = true;
notificationFilters.QuickPanelExcludedApps.Add("fixture.hidden");
var restoredFilters = LauncherState.Deserialize(notificationFilters.Serialize());
Check(!restoredFilters.ShowsQuickPanelNotification("fixture", true, false) &&
    !restoredFilters.ShowsQuickPanelNotification("fixture", false, true) &&
    !restoredFilters.ShowsQuickPanelNotification("fixture.hidden", false, false) &&
    restoredFilters.ShowsQuickPanelNotification("fixture", false, false), "every quick panel filter survives backup");
Check(!restoredFilters.ConversationExcludedApps.Contains("fixture.hidden"), "panel filters keep Notification Centre preferences independent");
Check(LauncherState.Deserialize("{\"QuickPanelExcludedApps\":null}").ShowsQuickPanelNotification("fixture", false, false),
    "null imported notification filter repairs to show all");
var legacyAppFilters = LauncherState.Deserialize("""{"ConversationExcludedApps":["fixture.chat","fixture.chat",""]}""");
Check(legacyAppFilters.NotificationExcludedApps.SetEquals(["fixture.chat"]),
    "legacy shared app filters migrate to Notifications");
legacyAppFilters.NotificationExcludedApps.Clear();
legacyAppFilters.NotificationExcludedApps.Add("fixture.mail");
var splitAppFilters = LauncherState.Deserialize(legacyAppFilters.Serialize());
Check(splitAppFilters.ConversationExcludedApps.SequenceEqual(["fixture.chat"]) &&
    splitAppFilters.NotificationExcludedApps.SetEquals(["fixture.mail"]) &&
    splitAppFilters.QuickPanelExcludedApps.Count == 0, "each view retains its own app filters");
Check(LauncherState.Deserialize("""{"ConversationExcludedApps":["fixture.chat"],"NotificationExcludedApps":[]}""")
    .NotificationExcludedApps.Count == 0, "an explicitly cleared Notifications filter stays cleared");
Check(LauncherState.Deserialize("{}").TileIconScale == 100, "existing layouts keep their default icon size");
var homeDefaults = LauncherState.Deserialize("{}");
var legacyGlass = LauncherState.Deserialize("""{"GlassAppearance":{"EdgeDepth":70,"InteriorBlur":12,"ColourDistortion":120,"BackgroundTint":55}}""").GlassAppearance;
Check(legacyGlass == new GlassAppearance(70, 12, 120, 55), "legacy glass keeps its optics and automatic background");
foreach (int opacity in new[] { 0, 30, 100 })
{
    var custom = legacyGlass with { BackgroundColour = "#42aabb", BackgroundOpacity = opacity };
    var restoredGlass = LauncherState.Deserialize(new LauncherState { GlassAppearance = custom }.Serialize()).GlassAppearance;
    Check(restoredGlass == (custom with { BackgroundColour = "#42AABB" }), "custom glass colour and opacity survive restart");
    Check(restoredGlass.ResetBackground() == legacyGlass, "reset background preserves the other glass settings");
}
Check((legacyGlass with { BackgroundColour = "#broken", BackgroundOpacity = 88 }).Normalized() == legacyGlass,
    "invalid imported glass colours restore automatic");
Check((legacyGlass with { BackgroundColour = "#112233", BackgroundOpacity = 300 }).Normalized().BackgroundOpacity == 100,
    "imported opacity remains in range");
var setupApps = new[]
{
    new AppEntry("example.maps/.Map", "example.maps", ".Map", "Maps"),
    new AppEntry("example.private/.Start", "example.private", ".Start", "Private"),
    new AppEntry("example.work/.Start@profile:19", "example.work", ".Start", "Work", ProfileSerial: 19)
};
var sourceSetup = new LauncherState
{
    BackgroundSource = "Photo", BackgroundPhoto = Guid.NewGuid().ToString("N"),
    BackgroundZoom = 2.25f, BackgroundPositionX = .28f, BackgroundPositionY = .7f,
    WallpaperDepth = true, WallpaperDim = 42, UseMediaArtworkWallpaper = false,
    HomeClockPosition = new(.71f, .23f), HomeClockFont = "Mono", HomeClockSize = 118, HomeClockWeight = 700,
    HomeClockVisible = false, ShowHomeBattery = false, Weather = new() { Enabled = false, City = "private city" },
    Accent = "#BADA55", UseArtworkPalette = true, AccentAppLabelsAndIcons = true,
    GlassAppearance = legacyGlass with { BackgroundColour = "#42ABAC", BackgroundOpacity = 0 },
    TransparentDrawerBackground = true, DrawerStyle = "Drawers", DrawerLayout = "Category", ShowDrawerAlphabetIndex = false,
    LauncherKeyboardEnabled = false, AutoKeyboardInAllApps = false, TransparentKeyboardBackground = false, KeyboardTextColour = "White",
    PinnedIconGlass = false, IconPack = "example.icons", IconStyle = "Grayscale", TileIconScale = 123,
    Note = "private note that must not be exported"
};
sourceSetup.Apps[setupApps[0].Id] = new() { IconPackage = "example.icons", IconResource = "maps_alt", SearchAliases = "private alias" };
sourceSetup.Apps[setupApps[1].Id] = new() { UseOriginalIcon = true, BiometricLocked = true };
sourceSetup.Apps[setupApps[2].Id] = new() { UseOriginalIcon = true };
var photoTheme = LauncherTheme.Capture(sourceSetup, setupApps);
byte[] photoBytes = [137, 80, 78, 71, 13, 10, 26, 10];
using var setupArchive = new MemoryStream();
new LauncherThemePackage(photoTheme, photoBytes).Write(setupArchive);
setupArchive.Position = 0;
using (var zip = new ZipArchive(setupArchive, ZipArchiveMode.Read, leaveOpen: true))
{
    Check(zip.Entries.Select(entry => entry.FullName).SequenceEqual(["setup.json", "wallpaper.image"]), "photo setup contains only its manifest and wallpaper");
    using var manifest = new StreamReader(zip.GetEntry("setup.json")!.Open());
    string settings = manifest.ReadToEnd();
    Check(!settings.Contains("private", StringComparison.Ordinal) && !settings.Contains("example.work", StringComparison.Ordinal) &&
        !settings.Contains(sourceSetup.BackgroundPhoto, StringComparison.Ordinal), "the setup excludes private content, work apps and local photo IDs");
}
setupArchive.Position = 0;
var sharedSetup = LauncherThemePackage.Read(setupArchive);
string importedPhoto = Guid.NewGuid().ToString("N");
var recipient = new LauncherState
{
    SetupCompleted = true, SystemPanelEnabled = true, DrawerStyle = "AllApps", DrawerLayout = "Horizontal",
    Notes = [new WorkspaceNote { Text = "keep this note" }],
    Weather = new() { Enabled = true, City = "Recipient City", Fahrenheit = true }
};
recipient.Apps[setupApps[0].Id] = new() { Pinned = true, DrawerId = "essentials", SearchAliases = "keep this alias" };
var appliedSetup = sharedSetup.Theme.ApplyTo(recipient, setupApps, importedPhoto);
Check(sharedSetup.Wallpaper!.SequenceEqual(photoBytes) && appliedSetup.BackgroundPhoto == importedPhoto &&
    appliedSetup.BackgroundZoom == sourceSetup.BackgroundZoom && appliedSetup.BackgroundPositionX == sourceSetup.BackgroundPositionX &&
    appliedSetup.BackgroundPositionY == sourceSetup.BackgroundPositionY && appliedSetup.WallpaperDepth &&
    appliedSetup.WallpaperDim == 42 && !appliedSetup.UseMediaArtworkWallpaper, "the wallpaper bytes and framing round trip exactly");
Check(appliedSetup.HomeClockPosition == sourceSetup.HomeClockPosition && appliedSetup.HomeClockFont == "Mono" &&
    appliedSetup.HomeClockSize == 118 && appliedSetup.HomeClockWeight == 700 && appliedSetup.Accent == "#BADA55" &&
    appliedSetup.UseArtworkPalette && appliedSetup.AccentAppLabelsAndIcons && appliedSetup.GlassAppearance == sourceSetup.GlassAppearance &&
    !appliedSetup.ShowPinnedIconGlass && appliedSetup.IconStyle == "Grayscale" && appliedSetup.TileIconScale == 123, "visual settings transfer together");
Check(appliedSetup.SetupCompleted && appliedSetup.SystemPanelEnabled && appliedSetup.Notes.Single().Text == "keep this note" &&
    appliedSetup.Apps[setupApps[0].Id].Pinned && appliedSetup.Apps[setupApps[0].Id].DrawerId == "essentials" &&
    appliedSetup.Apps[setupApps[0].Id].SearchAliases == "keep this alias" && appliedSetup.Apps[setupApps[0].Id].IconResource == "maps_alt",
    "import keeps existing app organisation, notes and permissions");
Check(appliedSetup.Apps.Count == 1, "theme icon choices apply only to matching personal apps");
Check(appliedSetup is { TransparentDrawerBackground: true, EffectiveDrawerStyle: "Drawers",
        DrawerLayout: "Category", ShowDrawerAlphabetIndex: false },
    "drawer icon background, view, layout and disabled alphabetical index survive export and import");
Check(appliedSetup is { LauncherKeyboardEnabled: false, AutoKeyboardInAllApps: false,
        TransparentKeyboardBackground: false, KeyboardTextColour: "White" },
    "keyboard toggles and text colour survive export and import");
using (var legacyArchive = new MemoryStream())
{
    using (var zip = new ZipArchive(legacyArchive, ZipArchiveMode.Create, leaveOpen: true))
    using (var manifest = new StreamWriter(zip.CreateEntry("setup.json").Open()))
        manifest.Write("""{"Version":1,"Theme":{"Accent":"#112233"}}""");
    legacyArchive.Position = 0;
    var legacyApplied = LauncherThemePackage.Read(legacyArchive).Theme.ApplyTo(appliedSetup, setupApps, null);
    Check(legacyApplied is { Accent: "#112233", TransparentDrawerBackground: true, EffectiveDrawerStyle: "Drawers",
            DrawerLayout: "Category", ShowDrawerAlphabetIndex: false, LauncherKeyboardEnabled: false,
            AutoKeyboardInAllApps: false, TransparentKeyboardBackground: false, KeyboardTextColour: "White" },
        "older files with missing drawer and keyboard settings preserve device preferences");
}
using (var defaultLayoutArchive = new MemoryStream())
{
    var defaultLayout = LauncherTheme.Capture(new LauncherState { DrawerStyle = "AllApps", KeyboardTextColour = "Black" }, []);
    new LauncherThemePackage(defaultLayout, null).Write(defaultLayoutArchive);
    defaultLayoutArchive.Position = 0;
    var defaultsApplied = LauncherThemePackage.Read(defaultLayoutArchive).Theme.ApplyTo(appliedSetup, setupApps, null);
    Check(defaultsApplied is { TransparentDrawerBackground: false, EffectiveDrawerStyle: "AllApps",
            DrawerLayout: "Vertical", ShowDrawerAlphabetIndex: true, LauncherKeyboardEnabled: true,
            AutoKeyboardInAllApps: true, TransparentKeyboardBackground: true, KeyboardTextColour: "Black" },
        "explicit theme defaults override previously customised drawer and keyboard settings");
}
var invalidDrawerOptions = new LauncherTheme { DrawerStyle = "invalid", DrawerLayout = "invalid", KeyboardTextColour = "invalid" };
Check(invalidDrawerOptions.ApplyTo(recipient, setupApps, null) is
    { EffectiveDrawerStyle: "AllApps", DrawerLayout: "Horizontal", KeyboardTextColour: "Automatic" },
    "unrecognised theme settings use supported drawer layouts and keyboard colours");
Check(!appliedSetup.ShowHomeClock && !appliedSetup.ShowHomeBattery && !appliedSetup.Weather.Enabled &&
    appliedSetup.Weather.City == "Recipient City" && appliedSetup.Weather.Fahrenheit,
    "clock, battery and weather visibility transfer while the recipient keeps their weather location and units");
foreach (string mode in new[] { "Colour", "System" })
{
    using var noPhoto = new MemoryStream();
    var theme = photoTheme with { BackgroundSource = mode, BackgroundColour = "#112233", UseWallpaper = true };
    new LauncherThemePackage(theme, null).Write(noPhoto);
    noPhoto.Position = 0;
    var restoredTheme = LauncherThemePackage.Read(noPhoto);
    Check(restoredTheme.Wallpaper is null && restoredTheme.Theme.BackgroundSource == mode &&
        restoredTheme.Theme.BackgroundColour == "#112233" && restoredTheme.Theme.UseWallpaper,
        "solid and Follow Android settings travel without an image attachment");
}
Reject(() => new LauncherThemePackage(photoTheme, null).Write(Stream.Null), "photo setups require an embedded image");
Reject(() => LauncherThemePackage.Read(new MemoryStream([1, 2, 3])), "a corrupt setup is rejected");
using var unexpectedEntry = new MemoryStream();
using (var zip = new ZipArchive(unexpectedEntry, ZipArchiveMode.Create, leaveOpen: true))
    zip.CreateEntry("unrelated.txt");
unexpectedEntry.Position = 0;
Reject(() => LauncherThemePackage.Read(unexpectedEntry), "setup packages reject unexpected contents");
string studioFolder = Path.Combine(Path.GetTempPath(), "launcher-studio-" + Guid.NewGuid().ToString("N"));
try
{
    var studio = new StudioLibrary(studioFolder);
    Check(studio.List().Count == 0, "new Studio starts empty");
    var exported = studio.Save("Blue wallpaper", sharedSetup);
    var imported = studio.Save("Evening", new LauncherThemePackage(photoTheme with { BackgroundSource = "Colour", Accent = "#FF8800" }, null));
    var reopenedStudio = new StudioLibrary(studioFolder);
    Check(reopenedStudio.List().Select(setup => setup.Id).ToHashSet().SetEquals([exported.Id, imported.Id]),
        "imports and exports remain in Studio after reopening it");
    using (var first = reopenedStudio.Open(exported))
    using (var second = reopenedStudio.Open(imported))
    {
        Check(LauncherThemePackage.Read(first).Wallpaper!.SequenceEqual(photoBytes) &&
            LauncherThemePackage.Read(second).Theme.Accent == "#FF8800", "Studio setups open with their own saved appearance");
    }
    using var sharedCopy = new MemoryStream();
    var preview = new byte[] { 255, 216, 255, 217 };
    reopenedStudio.SavePreview(exported, sharedSetup, preview);
    using (var first = reopenedStudio.Open(exported)) first.CopyTo(sharedCopy);
    reopenedStudio.Remove(exported);
    Check(reopenedStudio.List().Single().Id == imported.Id, "removal affects only the selected Studio entry");
    sharedCopy.Position = 0;
    var exportedCopy = LauncherThemePackage.Read(sharedCopy);
    Check(exportedCopy.Wallpaper!.SequenceEqual(photoBytes) && exportedCopy.Preview!.SequenceEqual(preview),
        "removing a Studio entry leaves its exported wallpaper and Home preview usable");
    Check(StudioLibrary.CleanName(" ../My:setup ") == "Mysetup" &&
        !StudioLibrary.IsFileName("../outside.launcher") && exported.FileName == "Blue wallpaper.launcher",
        "Studio preserves friendly names and rejects path separators");
    Reject(() => studio.Save("Incomplete", new LauncherThemePackage(photoTheme, null)), "failed setup creation is rejected");
    Check(Directory.EnumerateFiles(studioFolder).Count() == 1, "failed creation leaves no partial Studio entry");
}
finally
{
    if (Directory.Exists(studioFolder))
    {
        foreach (string file in Directory.EnumerateFiles(studioFolder)) File.Delete(file);
        Directory.Delete(studioFolder);
    }
}
Check(homeDefaults.ShowHomeClock == homeDefaults.MinimalStatusBar && homeDefaults.HomeClockAlignment == "Center", "existing clock follows the original home layout");
var legacyClock = LauncherState.Deserialize("""{"MinimalStatusBar":false}""");
Check(!legacyClock.ShowHomeClock, "legacy system status bar keeps its original clock appearance");
legacyClock.HomeClockVisible = true;
legacyClock.HomeClockAlignment = "Right";
var restoredClock = LauncherState.Deserialize(legacyClock.Serialize());
Check(restoredClock.ShowHomeClock && restoredClock.HomeClockAlignment == "Right", "clock visibility and alignment survive a layout restore");
Check(LauncherState.Deserialize("""{"HomeClockAlignment":"invalid","HomeClockVisible":false}""").HomeClockAlignment == "Center", "unknown clock alignment uses the original centered layout");
var customClock = new LauncherState { HomeClockPosition = new(.23f, .71f) };
Check(homeDefaults.HomeClockPosition is null &&
    LauncherState.Deserialize(customClock.Serialize()).HomeClockPosition == customClock.HomeClockPosition,
    "custom clock positions survive restore and older layouts keep their alignment");
Check(LauncherState.Deserialize("""{"HomeClockPosition":{"X":-1,"Y":2}}""").HomeClockPosition == new HomeClockPosition(0, 1),
    "imported clock positions stay within the screen");
Check(homeDefaults.LiquidGlassCards && !homeDefaults.SwipeRightOpensDiscover, "glass defaults on and Today remains the default Home swipe");
var homePreferences = LauncherState.Deserialize("{\"LiquidGlassNotifications\":false,\"SwipeRightOpensDiscover\":true}");
var restoredHomePreferences = LauncherState.Deserialize(homePreferences.Serialize());
Check(homeDefaults.HomeClockFont == "Default" && homeDefaults.HomeClockSize == 100 && homeDefaults.HomeClockWeight == 100, "older layouts retain the original home clock");
var homeClock = new LauncherState { HomeClockFont = "Mono", HomeClockSize = 115, HomeClockWeight = 700 };
var restoredHomeClock = LauncherState.Deserialize(homeClock.Serialize());
Check(restoredHomeClock.HomeClockFont == "Mono" && restoredHomeClock.HomeClockSize == 115 && restoredHomeClock.HomeClockWeight == 700, "clock customisation survives backup");
Check(homeDefaults.HomeClockStyle == "Classic" &&
    LauncherState.Deserialize("""{"HomeClockStyle":"Unknown"}""").HomeClockStyle == "Classic",
    "older and unknown clock styles use the original clock");
Check(homeDefaults.HomeClockOpacity == 100 &&
    LauncherState.Deserialize("""{"HomeClockOpacity":-1}""").HomeClockOpacity == 0 &&
    LauncherState.Deserialize("""{"HomeClockOpacity":101}""").HomeClockOpacity == 100,
    "clock opacity is full by default and bounded after restore");
var translucentClock = LauncherState.Deserialize(new LauncherState { HomeClockOpacity = 37 }.Serialize());
Check(LauncherTheme.Capture(translucentClock, []).ApplyTo(new LauncherState(), [], null).HomeClockOpacity == 37,
    "clock opacity survives backup and theme restore");
var splitWeather = new LauncherState { HomeClockStyle = "SplitWeekday" };
splitWeather.Weather.Enabled = false;
Check(splitWeather.UseHomeClockWeather &&
    !new LauncherState { HomeClockStyle = "SplitWeekday", HomeClockVisible = false }.UseHomeClockWeather,
    "weather in Split weekday is independent of the weather strip and follows clock visibility");
foreach (string style in new[] { "Classic", "Stacked", "Greeting", "Weekday", "Calendar", "Flip", "SplitWeekday", "Words" })
{
    var clock = LauncherState.Deserialize(new LauncherState { HomeClockStyle = style }.Serialize());
    Check(LauncherTheme.Capture(clock, []).ApplyTo(new LauncherState(), [], null).HomeClockStyle == style,
        "clock style survives backup and theme restore: " + style);
}
var invalidClock = LauncherState.Deserialize("{\"HomeClockFont\":\"Invalid\",\"HomeClockSize\":900,\"HomeClockWeight\":123}");
Check(invalidClock.HomeClockFont == "Default" && invalidClock.HomeClockSize == 130 && invalidClock.HomeClockWeight == 100, "invalid clock settings normalize");
Check(!restoredHomePreferences.LiquidGlassCards && restoredHomePreferences.SwipeRightOpensDiscover, "restore preserves glass opt-out and Discover selection");
Check(homeDefaults.ShowPinnedIconGlass && !restoredHomePreferences.ShowPinnedIconGlass, "pinned icons inherit glass for new and existing layouts");
var glassOff = LauncherState.Deserialize(new LauncherState
    { LiquidGlassCards = false, DrawerIconGlass = false, PinnedIconGlass = true }.Serialize());
Check(homeDefaults.DrawerIconGlass && !glassOff.ShowPinnedIconGlass && glassOff.PinnedIconGlass == true && !glassOff.DrawerIconGlass,
    "the glass master switch hides favourite glass without overwriting either icon preference");
var glassSetup = LauncherTheme.Capture(glassOff, []).ApplyTo(new LauncherState(), [], null);
glassSetup.LiquidGlassCards = true;
Check(glassSetup.ShowPinnedIconGlass && !glassSetup.DrawerIconGlass &&
    !new LauncherState { LiquidGlassCards = true, PinnedIconGlass = false }.ShowPinnedIconGlass,
    "setups preserve both icon preferences while master glass is off");
var iconState = new LauncherState { TileIconScale = 135 };
Check(LauncherState.Deserialize(iconState.Serialize()).TileIconScale == 135, "icon size survives layout backup");
Check(LauncherState.Deserialize("{\"TileIconScale\":900}").TileIconScale == 150 && LauncherState.Deserialize("{\"TileIconScale\":1}").TileIconScale == 60, "imported icon size is bounded");
Check(homeDefaults.EffectiveFavoritesIconScale == 100 &&
    LauncherState.Deserialize("""{"TileIconScale":135}""").EffectiveFavoritesIconScale == 135,
    "new Favorites use the current default size and old layouts inherit their tile size");
iconState.FavoritesIconScale = 60;
var smallFavorites = LauncherState.Deserialize(iconState.Serialize());
Check(smallFavorites.EffectiveFavoritesIconScale == 60 && smallFavorites.TileIconScale == 135,
    "an explicit small Favorites size round-trips independently");
smallFavorites.FavoritesIconScale = 150;
Check(LauncherTheme.Capture(smallFavorites, []).ApplyTo(new LauncherState(), [], null).EffectiveFavoritesIconScale == 150,
    "Studio setups preserve an explicit large Favorites size");
Check(BackupRestore.Select(iconState, smallFavorites, true, false, false, false).EffectiveFavoritesIconScale == 150 &&
    BackupRestore.Select(iconState, smallFavorites, false, true, false, false).EffectiveFavoritesIconScale == 60,
    "backup restore treats Favorites size as appearance");
smallFavorites.FavoritesIconScale = null;
Check(LauncherState.Deserialize(smallFavorites.Serialize()).EffectiveFavoritesIconScale == 135 &&
    LauncherState.Deserialize("""{"TileIconScale":135,"FavoritesIconScale":1000}""").EffectiveFavoritesIconScale == 150,
    "reset follows the tile size again and out-of-range Favorites sizes are normalized");
var state = new LauncherState();
AppEntry[] apps = [new("phone/main", "com.android.dialer", "main", "Phone"), new("chat/main", "org.telegram.messenger", "main", "Telegram"), new("video/main", "com.youtube", "main", "YouTube"), new("video/second", "com.youtube", "second", "YouTube Studio")];
Check(LauncherState.Deserialize("{}").DrawerLayout is null, "legacy drawer surface default is preserved");
Check(LauncherState.Deserialize("{}").EffectiveDrawerStyle == "Drawers" &&
    LauncherState.Deserialize("""{"DrawerLayout":"Horizontal"}""").EffectiveDrawerStyle == "AllApps",
    "legacy drawer settings keep their opening surface");
Check(LauncherState.Deserialize(new LauncherState { DrawerStyle = "Drawers", DrawerLayout = "Horizontal" }.Serialize())
    is { EffectiveDrawerStyle: "Drawers", DrawerLayout: "Horizontal" },
    "the drawer style is independent of the saved All apps layout");
Check(LauncherState.Deserialize("{}").ShowDrawerAlphabetIndex &&
    !LauncherState.Deserialize(new LauncherState { ShowDrawerAlphabetIndex = false }.Serialize()).ShowDrawerAlphabetIndex,
    "the drawer alphabet index defaults to visible and persists an opt-out");
foreach (string layout in new[] { "Vertical", "Horizontal", "Category" })
{
    var preferences = LauncherState.Deserialize(new LauncherState { DrawerLayout = layout }.Serialize());
    Check(preferences.DrawerLayout == layout, "drawer layout survives restore: " + layout);
}
Check(LauncherState.Deserialize("{}").AutoKeyboardInAllApps &&
    !LauncherState.Deserialize("""{"AutoKeyboardInAllApps":false}""").AutoKeyboardInAllApps,
    "All apps opens the keyboard by default and respects a saved opt-out");
Check(LauncherState.Deserialize("""{"DrawerLayout":"Vertical","OpenKeyboardOnDrawerSwipe":true}""").DrawerLayout == "Vertical",
    "older swipe preferences do not prevent restoring a drawer layout");
Check(LauncherState.Deserialize("""{"DrawerLayout":"Unknown"}""").DrawerLayout is null, "invalid drawer layout returns to legacy surface");
var categories = new[] { "games", "audio", "video", "images", "social", "news", "maps", "productivity", "accessibility" };
for (int i = 0; i < categories.Length; i++)
    Check(AppOrganization.Category(apps[1] with { Category = i }) == categories[i], "Android category metadata takes precedence over package hints: " + i);
Check(AppOrganization.Category(apps[1]) == "messaging" && AppOrganization.Category(new("q/m", "org.example.q", "m", "Q")) == "other", "uncategorised applications use package hints or the fallback drawer");
Check(AppOrganization.GuessDrawer(new("q/m", "org.example.w4b", "m", "Business")) == "messaging", "legacy alphanumeric package tokens remain recognisable");
var packing = new LauncherState();
AppOrganization.Reconcile(packing, apps);
packing.Apps[apps[0].Id].Wide = true;
packing.Apps[apps[1].Id].Wide = true;
var packedRows = AppOrganization.TileRows(packing, apps, 3).ToArray();
Check(packedRows.Select(r => r.Length).SequenceEqual(new[] { 1, 2, 1 }) && packedRows.SelectMany(r => r).SequenceEqual(apps),
    "wide apps keep their full span across row and page boundaries without losing app order");
var singleColumnRows = AppOrganization.TileRows(packing, apps, 1).ToArray();
Check(singleColumnRows.All(row => row.Length == 1) && singleColumnRows.SelectMany(row => row).SequenceEqual(apps)
    && AppOrganization.TileSpan(packing.Apps[apps[0].Id], 1) == 1, "single-column rows fit every app, including wide apps");
var doubleColumnRows = AppOrganization.TileRows(packing, apps, 2).ToArray();
Check(doubleColumnRows.Select(row => row.Length).SequenceEqual(new[] { 1, 1, 2 })
    && doubleColumnRows.SelectMany(row => row).SequenceEqual(apps), "two-column rows keep wide apps full width and pair regular apps");
Check(LauncherState.Deserialize(new LauncherState { Columns = 1 }.Serialize()).Columns == 1
    && LauncherState.Deserialize(new LauncherState { Columns = 2 }.Serialize()).Columns == 2, "one and two columns survive backup and restore");
AppOrganization.Reconcile(state, apps);
Check(state.Apps.Count == 4, "separate launcher components are retained");
Check(AppOrganization.GuessDrawer(new("a/b", "com.jbl.headphones", "b", "JBL Headphones")) != "essentials", "headphones aren't mistaken for Phone");
Check(AppOrganization.GuessDrawer(new("a/b", "com.chromecast.home", "b", "Home")) != "essentials", "Chromecast isn't mistaken for Chrome");
state.Apps["chat/main"].Pinned = true;
state.Apps["video/main"].Hidden = true;
state.Focus = true;
var visible = AppOrganization.Visible(state, apps).ToArray();
Check(visible.Length == 3 && visible.Any(a => a.Id == "phone/main") && visible.Any(a => a.Id == "chat/main"), "outlined focus keeps non-hidden apps available");
Check(AppOrganization.Visible(state, apps, "youtube").All(a => a.Id != "video/main"), "outlined focus still respects hidden apps in search");
state.Apps["chat/main"].Label = "Family";
Check(AppOrganization.Visible(state, apps, "family").Count() == 1, "custom labels are searchable");
Check(AppOrganization.Visible(state, apps, "telegram").Count() == 1, "original labels remain searchable");
state.RemoveDrawer("messaging");
Check(state.Apps["chat/main"].DrawerId == "other", "deleting drawer rehomes apps");
state.RemoveDrawer("other");
Check(state.Drawers.Any(d => d.Id == "other"), "fallback drawer cannot be removed");
state.Note = "A note with \"quotes\", 漢字 and newlines\nnext line";
state.FocusCardVisible = false;
var restored = LauncherState.Deserialize(state.Serialize());
Check(restored.Note == "" && restored.Notes.Any(n => n.Text == state.Note) && restored.Apps["chat/main"].Pinned, "backup preserves legacy notes through migration and customization");
Check(!restored.FocusCardVisible, "focus card visibility survives backup and restore");
restored.Columns = 999;
restored.CornerRadius = -1;
restored.Apps["chat/main"].DrawerId = "missing";
restored.Theme = "invalid";
restored.Accent = "bad";
restored.Normalize();
Check(restored.Columns == 6 && restored.CornerRadius == 0 && restored.Theme == "Dark" && restored.Accent == "#E4FF00", "import sanitizes invalid settings");
Check(restored.Apps["chat/main"].DrawerId == "other", "import repairs missing drawer references");
var damaged = LauncherState.Deserialize("{\"Drawers\":null,\"Apps\":null,\"Widgets\":null,\"Note\":null,\"CollapsedCards\":null}");
Check(damaged.Drawers.Count > 0 && damaged.Apps.Count == 0 && damaged.Note == "", "null import collections recovered");
Reject(() => LauncherState.Deserialize("{\"Version\":999}"), "future backup version rejected");
Reject(() => LauncherState.Deserialize("null"), "null backup rejected");
Reject(() => LauncherState.Deserialize(new string(' ', 2_000_001)), "oversized backup rejected");
var before = state.Apps["chat/main"].Label;
AppOrganization.Reconcile(state, apps);
Check(state.Apps["chat/main"].Label == before, "refresh preserves user changes");
Check(AppOrganization.FormatDuration(90 * 60_000) == "1h 30m", "usage time format");
Check(AppOrganization.FormatDuration(-1) == "0m", "negative usage clamped");
foreach (var (hex, dark) in new[] { ("#E4FF00", true), ("#222222", false), ("#808080", true), ("#FF0000", true), ("#0000FF", false), ("#00FF00", true) })
    Check(ColorContrast.UseDarkText(hex) == dark, "accent contrast " + hex);
var badges = NotificationBadges.Count([new("summary", "mail", "g", 5, true, true), new("one", "mail", "g", 1, false, true), new("two", "mail", "g", 2, false, true), new("music", "player", "p", 1, false, false), new("onlysummary", "chat", "c", 4, true, true)]);
Check(badges["mail"] == 3, "badges don't double-count group summaries");
Check(badges["chat"] == 4, "summary-only notifications supply a badge count");
Check(!badges.ContainsKey("player"), "ongoing services don't become unread badges");
Check(NotificationBadges.Label(120) == "99+", "large badge counts stay compact");
var sentReply = new SavedMessage("chat.fixture", "thread", "Contact", "You", "Got it", 100_000, true);
var incomingEcho = sentReply with { Time = 100_900, Outgoing = false };
var genuineResponse = incomingEcho with { Time = 101_300, Sender = "Contact" };
Check(ConversationTimeline.Merge([incomingEcho, genuineResponse], [sentReply, sentReply], "You")
    .SequenceEqual([sentReply, genuineResponse]), "A reposted reply appears once and a matching incoming response from a contact remains");
Check(ConversationTimeline.Merge([], [incomingEcho, sentReply], "You").SequenceEqual([sentReply]),
    "Opening saved history removes an existing incoming copy of a sent reply");
var secondSend = sentReply with { Time = 102_000 };
var secondEcho = incomingEcho with { Sender = "Du", Time = 102_150 };
Check(ConversationTimeline.Merge([incomingEcho, secondEcho], [sentReply, secondSend], "Du").SequenceEqual([sentReply, secondSend]),
    "Repeated replies stay separate when both are reposted as incoming");
var otherThread = incomingEcho with { Thread = "other thread", Time = 101_000 };
var laterIncoming = incomingEcho with { Time = 106_000 };
Check(ConversationTimeline.Merge([incomingEcho, otherThread, laterIncoming], [sentReply], "You")
    .SequenceEqual([sentReply, otherThread, laterIncoming]), "Reply matching stays within the thread and the repost window");
var acknowledged = sentReply with { Time = 101_000 };
Check(ConversationTimeline.Merge([acknowledged], [sentReply], "You").SequenceEqual([acknowledged]),
    "A correctly attributed notification still replaces the local reply");
Check(ConversationTimeline.NotificationPreview([sentReply], sentReply.Text) == (true, null),
    "A sent reply by itself does not produce a launcher notification");
var unread = genuineResponse with { Text = "Can we talk?", Time = 90_000 };
Check(ConversationTimeline.NotificationPreview([unread, sentReply], sentReply.Text) == (true, unread),
    "A reply update keeps the incoming message as the notification preview");
Check(ConversationTimeline.NotificationPreview([unread], sentReply.Text, remoteReplyPreview: true) == (true, unread) &&
    ConversationTimeline.NotificationPreview([genuineResponse], genuineResponse.Text, remoteReplyPreview: true) == (false, null),
    "Android remote reply history identifies a repost without suppressing a matching incoming response");
Check(ConversationTimeline.NotificationPreview([sentReply, genuineResponse], genuineResponse.Text) == (false, null),
    "A new incoming message with the same text remains a notification");
var inboxBadge = new ConversationInboxBadge(unread.Thread, unread.Text, unread.Time, ReplyUpdate: false);
var answeredBadge = inboxBadge with { Answered = true };
Check(inboxBadge.Counted && !answeredBadge.Counted,
    "Replying clears the original notification from the Conversations badge");
Check(!(inboxBadge with { ReplyUpdate = true }).Counted,
    "An outgoing reply update does not count even when an older received message remains in the preview");
Check(!inboxBadge.PreserveAnswerFrom(answeredBadge).Counted &&
    (inboxBadge with { Time = genuineResponse.Time }).PreserveAnswerFrom(answeredBadge).Counted &&
    (inboxBadge with { Thread = otherThread.Thread }).PreserveAnswerFrom(answeredBadge).Counted,
    "Reposts preserve the cleared count while new messages and threads count independently");
Check(ConversationTimeline.Merge([], [unread, sentReply], "You").SequenceEqual([unread, sentReply]),
    "A previously viewed thread can reopen after the active notification is gone");
Check(NotificationBadges.Count([new("summary", "chat", "g", 2, true, true), new("reply", "chat", "g", 1, false, true, Hidden: true)]).Count == 0,
    "A group summary cannot turn a hidden reply into an app badge");
var replyTarget = ConversationReplyTarget<string>.ForUpdate(null, "chat.fixture", "thread-one", "first action");
Check(replyTarget is not null &&
    ReferenceEquals(replyTarget, ConversationReplyTarget<string>.ForUpdate(replyTarget, "chat.fixture", "thread-one", null)),
    "A media update without an inline action preserves the reply target of the active thread");
Check(ConversationReplyTarget<string>.ForUpdate(replyTarget, "chat.fixture", "thread-two", null) is null &&
    ConversationReplyTarget<string>.ForUpdate(replyTarget, "chat.other", "thread-one", null) is null,
    "A reused notification key cannot carry a reply target into another app or conversation");
Check(ConversationReplyTarget<string>.ForUpdate(replyTarget, "chat.fixture", "thread-one", "replacement")?.Action == "replacement",
    "A fresh inline action replaces the previous reply target");
Check(ReferenceEquals(replyTarget, ConversationReplyTarget<string>.ForThread(null, replyTarget, "chat.fixture", "thread-one")),
    "A follow-up can use the same thread's reply action after the notification disappears");
var replacementReply = ConversationReplyTarget<string>.ForUpdate(replyTarget, "chat.fixture", "thread-one", "new action");
Check(ReferenceEquals(replacementReply, ConversationReplyTarget<string>.ForThread(replacementReply, replyTarget, "chat.fixture", "thread-one")),
    "A follow-up prefers the current notification action");
Check(ConversationReplyTarget<string>.ForThread(null, replyTarget, "chat.fixture", "thread-two") is null &&
    ConversationReplyTarget<string>.ForThread(null, replyTarget, "chat.other", "thread-one") is null,
    "A follow-up never reuses another app or conversation's action");
Check(replyTarget is not null && replyTarget.IsRetargeted("chat.fixture", "thread-two", reusesReplyRoute: true) &&
    !replyTarget.IsRetargeted("chat.fixture", "thread-two", reusesReplyRoute: false) &&
    !replyTarget.IsRetargeted("chat.fixture", "thread-one", reusesReplyRoute: true),
    "A follow-up action is invalidated when its route is reused for a different thread");
Check(ConversationTimeline.RecipientTitle("You", ["You", "Message", "Contact", "Another name"], "You", "Message") == "Contact",
    "An outgoing preview uses the known recipient name when the notification title is the self label");
Check(ConversationTimeline.RecipientTitle("Group chat", ["Participant"], "You", "Message") == "Group chat" &&
    ConversationTimeline.RecipientTitle("Du", [null, "You"], "Du", "Meddelande") == "Meddelande",
    "An outgoing preview preserves a group title and falls back safely when the recipient is unknown");
state.Drawers[0].Icon = "diamond";
state.StatusPlacement = "Safe";
state.ConversationExcludedApps = ["com.example.mail"];
state.Weather.City = "Cape Town";
state.Weather.Latitude = -33.9;
state.Weather.Longitude = 18.4;
var customized = LauncherState.Deserialize(state.Serialize());
Check(customized.Drawers[0].Icon == "diamond", "drawer icon selection survives restart");
Check(customized.StatusPlacement == "Safe", "status placement preference persists");
Check(customized.ConversationExcludedApps.SequenceEqual(new[] { "com.example.mail" }), "conversation source filters persist");
var oldConversationSettings = LauncherState.Deserialize("""{"ConversationMessagesOnly":true}""");
Check(oldConversationSettings.ConversationAvatarPosition == "Top" && oldConversationSettings.ConversationTabMode == "Both" &&
    oldConversationSettings.ShowsConversationMessages, "existing layouts keep both tabs, their selection and the top avatar strip");
var notificationLayout = LauncherState.Deserialize(new LauncherState
{
    ConversationMessagesOnly = true, ConversationTabMode = "Notifications", ConversationAvatarPosition = "Bottom"
}.Serialize());
Check(notificationLayout.ConversationAvatarPosition == "Bottom" && notificationLayout.ConversationTabMode == "Notifications" &&
    !notificationLayout.ShowsConversationMessages, "the avatar placement and only-visible tab survive reload");
var conversationLayout = LauncherState.Deserialize(new LauncherState
{
    ConversationTabMode = "Conversations", ConversationAvatarPosition = "Off"
}.Serialize());
Check(conversationLayout.ConversationAvatarPosition == "Off" && conversationLayout.ShowsConversationMessages,
    "Conversations-only mode overrides the remembered tab and the avatar strip can be disabled");
var invalidConversationLayout = LauncherState.Deserialize("""{"ConversationTabMode":"invalid","ConversationAvatarPosition":null}""");
Check(invalidConversationLayout.ConversationTabMode == "Both" && invalidConversationLayout.ConversationAvatarPosition == "Top",
    "unsupported conversation settings fall back to the established layout");
Check(customized.Weather.City == "Cape Town" && customized.Weather.Latitude == -33.9, "weather location preference persists");
Check(WeatherCondition.Label(95) == "Thunderstorms" && WeatherCondition.Glyph(61) == "rain", "weather conditions use actual WMO codes");
foreach (var (expression, expected) in new[] { ("(24 + 6) × 3", "90"), ("2+3*4", "14"), ("-5 + 10", "5"), ("200 * 15%", "30"), ("1/0", "Check expression"), ("2+", "Check expression"), ("System.IO.File.Delete()", "Check expression"), ("2(3)", "Check expression"), (".5 + .25", "0.75") })
    Check(Calculator.Evaluate(expression) == expected, "calculator: " + expression);
var updateBytes = System.Text.Encoding.UTF8.GetBytes("verified fixture APK bytes");
var release = new AppRelease("1.0.1", 2, "https://kevlog.co.za/downloads/projects/launcher/test/",
    Convert.ToHexString(System.Security.Cryptography.SHA256.HashData(updateBytes)), updateBytes.Length);
Check(AppUpdates.Validate(release).Host == "kevlog.co.za", "update accepts the Launcher release host");
foreach (var bad in new[]{release with{Url="http://kevlog.co.za/downloads/projects/launcher/test/"},
    release with{Url="https://evil.example/downloads/projects/launcher/test/"},
    release with{Url="https://kevlog.co.za/downloads/projects/another/test/"},
    release with{Bytes=0},release with{Sha256="bad"},release with{Build=-1}})
    Reject(() => AppUpdates.Validate(bad), "invalid update manifest rejected");
using (var http = new HttpClient(new FixtureHandler(_ => new(System.Net.HttpStatusCode.OK)
{
    Content = new StringContent(
    System.Text.Json.JsonSerializer.Serialize(new
    {
        android = release
    }))
})))
    Check((await AppUpdates.CheckAsync(client: http)).Build == 2, "lowercase live manifest deserializes with source generation");
var updatePath = Path.Combine(Path.GetTempPath(), "launcher-update-test-" + Guid.NewGuid().ToString("N") + ".apk");
try
{
    using var http = new HttpClient(new FixtureHandler(_ => new(System.Net.HttpStatusCode.OK) { Content = new ByteArrayContent(updateBytes) }));
    int progress = 0;
    await AppUpdates.DownloadAsync(release, updatePath, p => progress = p, client: http);
    Check(File.ReadAllBytes(updatePath).SequenceEqual(updateBytes) && progress == 100, "verified download finishes at 100 percent");
    foreach (var invalid in new[]{release with{Bytes=updateBytes.Length+1},release with{Bytes=updateBytes.Length-1},
        release with{Sha256=new string('0',64)}})
    {
        bool failed = false;
        try
        {
            await AppUpdates.DownloadAsync(invalid, updatePath, _ => { }, client: http);
        }
        catch (InvalidDataException) { failed = true; }
        Check(failed && !File.Exists(updatePath + ".part") && File.ReadAllBytes(updatePath).SequenceEqual(updateBytes),
            "truncated, oversized or corrupt update cannot replace a verified file");
    }
}
finally { File.Delete(updatePath); File.Delete(updatePath + ".part"); }
foreach (string content in new[] { new string('漢', 20000), string.Concat(Enumerable.Repeat("🌍", 10000)) })
{
    var collection = new LauncherState { Notes = Enumerable.Range(0, 200).Select(i => new WorkspaceNote { Title = "Note " + i, Text = content }).ToList() };
    collection.Normalize();
    var loaded = LauncherState.Deserialize(collection.Serialize());
    Check(loaded.Notes.Count == 200 && loaded.Notes.All(n => n.Text == content), "maximum Unicode note collection round-trips");
}
var originalLayout = new LauncherState { Theme = "Light", Notes = [new() { Title = "Keep me", Text = "Original" }], SystemPanelEnabled = true, KeepMessageHistory = true, Widgets = [new() { Id = 17 }] };
var incomingLayout = new LauncherState { Theme = "Sun", Notes = [new() { Title = "Imported", Text = "Backup" }], SystemPanelEnabled = false, Widgets = [new() { Id = 99 }] };
var appearanceOnly = BackupRestore.Select(originalLayout, incomingLayout, true, false, false, false);
Check(appearanceOnly.Theme == "Sun" && appearanceOnly.Notes.Single().Text == "Original" && appearanceOnly.Widgets.Single().Id == 17, "selective appearance restore keeps notes and device widget bindings");
Check(appearanceOnly.SystemPanelEnabled && appearanceOnly.KeepMessageHistory, "restore preserves local feature consent");
var notesOnly = BackupRestore.Select(originalLayout, incomingLayout, false, false, true, false);
Check(notesOnly.Theme == "Light" && notesOnly.Notes.Single().Text == "Backup", "notes-only restore keeps appearance");
originalLayout.RootOrder = ["overview", "widget:17", "calendar"];
originalLayout.RootPinned = ["widget:17"];
incomingLayout.RootOrder = ["overview", "calculator", "widget:99"];
incomingLayout.RootHidden = ["widget:17", "widget:99", "notes"];
incomingLayout.CalendarVisible = false;
incomingLayout.Reminders = [new() { Title = "Tomorrow" }];
foreach (bool appearance in new[] { true, false })
{
    var cards = BackupRestore.Select(originalLayout, incomingLayout, appearance, false, false, true);
    Check(!cards.CalendarVisible && cards.RootOrder.SequenceEqual(["overview", "widget:17", "calculator"])
        && cards.RootPinned.SequenceEqual(["widget:17"]) && cards.RootHidden.SequenceEqual(["notes"]), "workspace restore retains local widget placement and imports native card preferences");
    cards.Reminders[0].Title = "Edited";
    Check(incomingLayout.Reminders[0].Title == "Tomorrow" && originalLayout.RootOrder.Contains("calendar"), "restore keeps source snapshots independent");
}
Check(BackupRestore.Select(originalLayout, incomingLayout, true, false, false, false).CalendarVisible, "appearance-only restore preserves card visibility");
Check(LauncherState.Deserialize("""{"Weather":{"UpdatedAt":9223372036854775807,"Temperature":21}}""").Weather.UpdatedAt == 0,
    "a bad cached weather timestamp can be refreshed and displayed safely");
using (var document = System.Text.Json.JsonDocument.Parse("""{"current":{"temperature_2m":21,"weather_code":1,"is_day":1},"hourly":{"time":["12:00","13:00"],"temperature_2m":[20,21],"weather_code":[null,1]},"daily":{"time":["2026-11-15","2026-11-16"],"temperature_2m_max":[25,26],"temperature_2m_min":[15,16],"weather_code":[null,2]}}"""))
{
    var forecast = WeatherParser.Parse(document.RootElement);
    Check(forecast.Hours.Single().Time == "13:00" && forecast.Days.Single().Code == 2, "missing weather codes skip only the affected forecast rows");
}
foreach (string invalid in new[] { "{}", "null", "{\"current\":{},\"daily\":{},\"hourly\":{}}", "{\"current\":0,\"daily\":[],\"hourly\":{}}" })
{
    using var document = System.Text.Json.JsonDocument.Parse(invalid);
    Reject(() => WeatherParser.Parse(document.RootElement), "incomplete forecast is a recoverable data error");
}
using (var document = System.Text.Json.JsonDocument.Parse("""{"current":{"temperature_2m":21,"weather_code":0,"is_day":1},"hourly":{"time":["2026-11-15T12:00","2026-11-15T13:00"],"temperature_2m":[21],"weather_code":[0,1]},"daily":{"time":["2026-11-15"],"temperature_2m_max":[25],"temperature_2m_min":[15],"weather_code":[0]},"utc_offset_seconds":7200}"""))
{
    var forecast = WeatherParser.Parse(document.RootElement);
    Check(forecast.Temperature == 21 && forecast.Hours.Count == 1 && forecast.Days.Count == 1, "forecast parsing bounds mismatched provider arrays");
}
Check(LauncherState.Deserialize("{}").HideProtectedPreviews && !LauncherState.Deserialize("{}").ShowHomeNavigation, "layouts without a page-tab preference default to hidden tabs");
Check(LauncherState.Deserialize(new LauncherState { ShowHomeNavigation = true }.Serialize()).ShowHomeNavigation, "explicitly enabled page tabs remain enabled after reload");
var favoriteState = LauncherState.Deserialize(new LauncherState { QuickAccessApps = ["b", "a", "b", "", "c", "d", "e", "f"] }.Serialize());
Check(favoriteState.QuickAccessApps!.SequenceEqual(["b", "a", "c", "d", "e", "f"]), "quick access keeps every unique choice in order");
Check(BackupRestore.Select(new LauncherState(), favoriteState, false, true, false, false).QuickAccessApps!
    .SequenceEqual(favoriteState.QuickAccessApps!), "restoring app organisation keeps all chosen favorites");
Check(LauncherState.Deserialize(new LauncherState { QuickAccessApps = [] }.Serialize()).QuickAccessApps?.Count == 0,
    "an explicitly empty quick access list remains empty");
var dockApps = new[] { "a", "b", "c", "d", "e", "f", "g" }.Select(id => new AppEntry(id, id, "Main", id)).ToArray();
var dockState = new LauncherState();
foreach (var app in dockApps)
    dockState.Apps.Add(app.Id, new AppRule { DrawerId = "essentials" });
Check(AppOrganization.QuickAccessEntries(dockState, dockApps).Length == 5, "unpinned layouts retain the Essentials fallback");
foreach (var app in dockApps.Skip(1))
    AppOrganization.SetFavorite(dockState, app.Id, true);
Check(AppOrganization.QuickAccessEntries(dockState, dockApps).SequenceEqual(dockApps.Skip(1)), "the dock considers every explicitly pinned app");
dockState.QuickAccessApps = [.. favoriteState.QuickAccessApps!];
AppOrganization.SetFavorite(dockState, "g", true);
AppOrganization.SetFavorite(dockState, "a", false);
Check(dockState.QuickAccessApps.SequenceEqual(["b", "c", "d", "e", "f", "g"]), "pin and unpin update the custom dock in order");
var defaultDock = HomeDockLayout.ForIconScale(100);
var largeDock = HomeDockLayout.ForIconScale(150);
Check(HomeDockLayout.Capacity(269, defaultDock.CellWidth) == 4 &&
    HomeDockLayout.Capacity(320, defaultDock.CellWidth) == 5 &&
    HomeDockLayout.Capacity(324, defaultDock.CellWidth) == 6, "dock capacity responds to measured width");
Check(HomeDockLayout.Capacity(360, largeDock.CellWidth) == 5 &&
    HomeDockLayout.Capacity(360, HomeDockLayout.ForIconScale(60).CellWidth) == 7 &&
    largeDock.IconSize == 30, "dock capacity responds to icon size without shrinking larger icons");
Check(SigningTrust.Accepts([SigningTrust.LegacyCertificate], [SigningTrust.LegacyCertificate], []), "bridge update retains current signing identity");
Check(SigningTrust.Accepts([SigningTrust.LegacyCertificate], [SigningTrust.ProductionCertificate], [SigningTrust.LegacyCertificate, SigningTrust.ProductionCertificate]), "verified production signer rotation is accepted");
Check(!SigningTrust.Accepts([SigningTrust.LegacyCertificate], [SigningTrust.ProductionCertificate], []), "new signer without verified lineage is rejected");
Check(!SigningTrust.Accepts([SigningTrust.ProductionCertificate], [SigningTrust.LegacyCertificate], [SigningTrust.LegacyCertificate, SigningTrust.ProductionCertificate]), "signer downgrade is rejected");
Check(!SigningTrust.Accepts([SigningTrust.LegacyCertificate], [new string('A', 64)], [SigningTrust.LegacyCertificate, new string('A', 64)]), "untrusted rotation is rejected");
var migrationRelease = release with { Version = "1.5.1", Build = 27 };
using (var http = new HttpClient(new FixtureHandler(_ => new(System.Net.HttpStatusCode.OK) { Content = new StringContent(System.Text.Json.JsonSerializer.Serialize(new { android = release, androidProduction = migrationRelease })) })))
    Check((await AppUpdates.CheckAsync(client: http)).Build == 27, "migration-aware updater selects production while retaining a legacy bridge manifest");
var checklistText = "[ ] Pack passport\n[x] Charge phone\n書類";
var longChecklist = "\r\nBuy milk  \r\n\r\n" + string.Join("\n", Enumerable.Range(1, 110).Select(i => "Task " + i));
Check(Checklist.Toggle(longChecklist, 0, true) == longChecklist.Replace("Buy milk", "[x] Buy milk"), "toggling keeps every other line, whitespace and tasks beyond the first hundred");
Check(Checklist.Read(longChecklist).Length == 111 && Checklist.Toggle(longChecklist, 110, true).EndsWith("[x] Task 110"), "long checklists retain accessible tasks at the end");
Check(Checklist.Toggle(checklistText, 99, true) == checklistText, "a missing checklist item leaves the note untouched");
Check(Checklist.Read(checklistText).Length == 3 && Checklist.Read(Checklist.Toggle(checklistText, 0, true))[0].Done, "checklists toggle one item and preserve Unicode items");
Check(Checklist.Read(Checklist.Toggle(checklistText, 0, true))[1].Done, "checklist toggles preserve other completion states");
var searchable = new LauncherState { Notes = [new() { Title = "Trip", Text = "Remember the airport shuttle" }], Tickets = [new() { Title = "Flight", Reference = "ABC123" }], SavedArticles = [new() { Title = "Garden ideas", Url = "https://example.com/garden" }], Reminders = [new() { Title = "Collect passport" }] };
Check(LocalSearch.Find(searchable, "airport shuttle").Single().Kind == "Note", "local search finds note content using all terms");
Check(LocalSearch.Find(searchable, "ABC123").Single().Kind == "Journey" && LocalSearch.Find(searchable, "garden").Single().Kind == "Saved story" && LocalSearch.Find(searchable, "passport").Single().Kind == "Reminder", "local search includes journeys, saved stories and reminders");
Check(LocalSearch.Find(searchable, "unrelated").Length == 0, "local search does not return unrelated content");
var ordered = new LauncherState { RootOrder = Enumerable.Range(0, 250).Select(i => "card-" + i).Prepend("overview").ToList(), RootHidden = ["overview"] };
var orderedCopy = LauncherState.Deserialize(ordered.Serialize());
Check(orderedCopy.RootOrder.Count == 251 && orderedCopy.RootHidden.Contains("overview"), "large card orders and removable overview survive reload");
var legacyNotes = new LauncherState { Notes = [new() { Id = "a", Title = "Trip", Text = "Tickets" }, new() { Id = "b", Checklist = true, Text = "[ ] Pack" }],
    RootOrder = ["overview", "note:a", "calendar", "note:b"], RootHidden = ["notes", "note:b", "weather"],
    RootPinned = ["note:a"], CollapsedCards = new() { ["note:a"] = true, ["calendar"] = true } };
var mergedNotes = LauncherState.Deserialize(legacyNotes.Serialize());
Check(mergedNotes.RootOrder.SequenceEqual(["overview", "notes", "calendar"]) && mergedNotes.RootPinned.SequenceEqual(["notes"]) &&
    mergedNotes.RootHidden.SequenceEqual(["weather"]) && mergedNotes.CollapsedCards.Keys.SequenceEqual(["calendar"]), "old individual card layout becomes one visible Notes card");
Check(mergedNotes.Notes[0].Text == "Tickets" && mergedNotes.Notes[1].Checklist && mergedNotes.Notes[1].Text == "[ ] Pack", "grouping preserves note bodies and checklists");
var navigation = new LauncherState { HomeNavigationPages = ["Root", "Root", "unknown", "Conversations"] };
navigation.Normalize();
Check(navigation.HomeNavigationPages.SequenceEqual(new[] { "Root", "Conversations" }), "page buttons reject unknown destinations and duplicate entries");
navigation.HomeNavigationPages = [];
Check(LauncherState.Deserialize(navigation.Serialize()).HomeNavigationPages.Count == 0, "all individual page buttons can remain hidden after reload");
Check(ColorContrast.ForDarkSurface("#000000") != "#000000" && ColorContrast.ForDarkSurface("#123456") != "#123456", "dark custom accents remain visible on dark surfaces");
Check(ColorContrast.ForDarkSurface("#9BCBFF") == "#9BCBFF" && ColorContrast.ForDarkSurface("#E4FF00") == "#E4FF00", "readable dark-theme accents retain the chosen colour");
var delivered = new LauncherState { Timers = [new() { Id = "timer", EndsAt = 0, RemainingMs = 0, LastAlertEndsAt = 100 }], Reminders = [new() { Id = "repeat", DueAt = 200, LastAlertDueAt = 100, RepeatDays = 1 }, new() { Id = "once", DueAt = 100, LastAlertDueAt = 100, Completed = true }] };
var staleAlerts = new LauncherState { Theme = "Light", Timers = [new() { Id = "timer", EndsAt = 100, RemainingMs = 50 }], Reminders = [new() { Id = "repeat", DueAt = 100 }, new() { Id = "once", DueAt = 100 }] };
WorkspaceReconciliation.PreserveDeliveredAlerts(staleAlerts, delivered);
Check(staleAlerts.Timers[0].EndsAt == 0 && staleAlerts.Timers[0].RemainingMs == 0 && staleAlerts.Theme == "Light", "a stale screen save cannot revive a delivered timer or overwrite user preferences");
Check(staleAlerts.Reminders[0].DueAt == 200 && !staleAlerts.Reminders[0].Completed, "stale saves retain the next occurrence of a repeating reminder");
Check(staleAlerts.Reminders[1].Completed, "stale saves retain completion of a one-shot reminder");
staleAlerts.Timers[0].EndsAt = 300;
WorkspaceReconciliation.PreserveDeliveredAlerts(staleAlerts, delivered);
Check(staleAlerts.Timers[0].EndsAt == 300, "an explicitly restarted timer keeps its new deadline");
staleAlerts.Timers = [];
staleAlerts.Reminders = [];
WorkspaceReconciliation.PreserveDeliveredAlerts(staleAlerts, delivered);
Check(staleAlerts.Timers.Count == 0 && staleAlerts.Reminders.Count == 0, "alert reconciliation never restores deleted items");
Console.WriteLine($"PASS · {checks} core behavior checks");

sealed class FixtureHandler(Func<HttpRequestMessage, HttpResponseMessage> response) : HttpMessageHandler
{
    protected override Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken cancellationToken)
        => Task.FromResult(response(request));
}
