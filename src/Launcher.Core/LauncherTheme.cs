namespace Launcher.Core;

public sealed record ThemeAppIcon(string AppId, bool UseOriginalIcon, string IconPack, string IconResource);

public sealed record LauncherTheme
{
    public string Theme { get; init; } = "Dark";
    public bool FollowSystemTheme { get; init; }
    public bool AutomaticLightTheme { get; init; }
    public double LightThemeLux { get; init; } = 1000;
    public double DarkThemeLux { get; init; } = 300;
    public int LightThemeDelaySeconds { get; init; } = 5;
    public string BackgroundSource { get; init; } = "System";
    public string BackgroundColour { get; init; } = "#242424";
    public bool UseWallpaper { get; init; }
    public bool WallpaperDepth { get; init; }
    public bool UseMediaArtworkWallpaper { get; init; } = true;
    public float BackgroundZoom { get; init; } = 1;
    public float BackgroundPositionX { get; init; } = .5f;
    public float BackgroundPositionY { get; init; } = .5f;
    public int WallpaperDim { get; init; } = 65;
    public bool HomeClockVisible { get; init; } = true;
    public string HomeClockAlignment { get; init; } = "Center";
    public HomeClockPosition? HomeClockPosition { get; init; }
    public string HomeClockFont { get; init; } = "Default";
    public string HomeClockStyle { get; init; } = "Classic";
    public int HomeClockOpacity { get; init; } = 100;
    public int HomeClockSize { get; init; } = 100;
    public int HomeClockWeight { get; init; } = 100;
    public bool ShowHomeBattery { get; init; } = true;
    public bool ShowHomeWeather { get; init; } = true;
    public string Accent { get; init; } = "#E4FF00";
    public bool UseArtworkPalette { get; init; }
    public bool AccentAppLabelsAndIcons { get; init; }
    public bool HomeAccentGlow { get; init; }
    public bool TouchGlow { get; init; }
    public bool LiquidGlassCards { get; init; } = true;
    public GlassAppearance GlassAppearance { get; init; } = GlassAppearance.Default;
    public bool DrawerIconGlass { get; init; } = true;
    public bool? TransparentDrawerBackground { get; init; }
    public string? DrawerStyle { get; init; }
    public string? DrawerLayout { get; init; }
    public bool? ShowDrawerAlphabetIndex { get; init; }
    public bool? LauncherKeyboardEnabled { get; init; }
    public bool? AutoKeyboardInAllApps { get; init; }
    public bool? TransparentKeyboardBackground { get; init; }
    public string? KeyboardTextColour { get; init; }
    public bool PinnedIconGlass { get; init; } = true;
    public bool LayeredInterface { get; init; } = true;
    public bool TiltDepth { get; init; }
    public bool PageTransitions { get; init; } = true;
    public string IconStyle { get; init; } = "Monochrome";
    public string IconPack { get; init; } = "";
    public int TileIconScale { get; init; } = 100;
    public int? FavoritesIconScale { get; init; }
    public bool ShowLabels { get; init; } = true;
    public int Columns { get; init; } = 4;
    public int TileHeight { get; init; } = 112;
    public int CornerRadius { get; init; } = 12;
    public ThemeAppIcon[] AppIcons { get; init; } = [];

    public static LauncherTheme Capture(LauncherState state, IEnumerable<AppEntry> apps) => CaptureAppearance(state) with
    {
        AppIcons = apps.Where(IsPersonalApp)
            .Where(app => state.Apps.TryGetValue(app.Id, out var rule) && !rule.Hidden && !rule.BiometricLocked)
            .Select(app => (app.Id, Rule: state.Apps[app.Id]))
            .Where(app => app.Rule.UseOriginalIcon || app.Rule.IconPackage.Length > 0 && app.Rule.IconResource.Length > 0)
            .Select(app => new ThemeAppIcon(app.Id, app.Rule.UseOriginalIcon, app.Rule.IconPackage, app.Rule.IconResource))
            .Take(512).ToArray()
    };

    private static LauncherTheme CaptureAppearance(LauncherState state) => new()
    {
        Theme = state.Theme,
        FollowSystemTheme = state.FollowSystemTheme,
        AutomaticLightTheme = state.AutomaticLightTheme,
        LightThemeLux = state.LightThemeLux,
        DarkThemeLux = state.DarkThemeLux,
        LightThemeDelaySeconds = state.LightThemeDelaySeconds,
        BackgroundSource = state.BackgroundSource,
        BackgroundColour = state.BackgroundColour,
        UseWallpaper = state.UseWallpaper,
        WallpaperDepth = state.WallpaperDepth,
        UseMediaArtworkWallpaper = state.UseMediaArtworkWallpaper,
        BackgroundZoom = state.BackgroundZoom,
        BackgroundPositionX = state.BackgroundPositionX,
        BackgroundPositionY = state.BackgroundPositionY,
        WallpaperDim = state.WallpaperDim,
        HomeClockVisible = state.ShowHomeClock,
        HomeClockAlignment = state.HomeClockAlignment,
        HomeClockPosition = state.HomeClockPosition,
        HomeClockFont = state.HomeClockFont,
        HomeClockStyle = state.HomeClockStyle,
        HomeClockOpacity = state.HomeClockOpacity,
        HomeClockSize = state.HomeClockSize,
        HomeClockWeight = state.HomeClockWeight,
        ShowHomeBattery = state.ShowHomeBattery,
        ShowHomeWeather = state.Weather.Enabled,
        Accent = state.Accent,
        UseArtworkPalette = state.UseArtworkPalette,
        AccentAppLabelsAndIcons = state.AccentAppLabelsAndIcons,
        HomeAccentGlow = state.HomeAccentGlow,
        TouchGlow = state.TouchGlow,
        LiquidGlassCards = state.LiquidGlassCards,
        GlassAppearance = state.GlassAppearance,
        DrawerIconGlass = state.DrawerIconGlass,
        TransparentDrawerBackground = state.TransparentDrawerBackground,
        DrawerStyle = state.EffectiveDrawerStyle,
        DrawerLayout = state.DrawerLayout ?? "Vertical",
        ShowDrawerAlphabetIndex = state.ShowDrawerAlphabetIndex,
        LauncherKeyboardEnabled = state.LauncherKeyboardEnabled,
        AutoKeyboardInAllApps = state.AutoKeyboardInAllApps,
        TransparentKeyboardBackground = state.TransparentKeyboardBackground,
        KeyboardTextColour = state.KeyboardTextColour,
        PinnedIconGlass = state.PinnedIconGlass != false,
        LayeredInterface = state.LayeredInterface,
        TiltDepth = state.TiltDepth,
        PageTransitions = state.PageTransitions,
        IconStyle = state.IconStyle,
        IconPack = state.IconPack,
        TileIconScale = state.TileIconScale,
        FavoritesIconScale = state.FavoritesIconScale,
        ShowLabels = state.ShowLabels,
        Columns = state.Columns,
        TileHeight = state.TileHeight,
        CornerRadius = state.CornerRadius,
    };

    private void CopyAppearance(LauncherState state)
    {
        state.Theme = Theme;
        state.FollowSystemTheme = FollowSystemTheme;
        state.AutomaticLightTheme = AutomaticLightTheme;
        state.LightThemeLux = LightThemeLux;
        state.DarkThemeLux = DarkThemeLux;
        state.LightThemeDelaySeconds = LightThemeDelaySeconds;
        state.BackgroundSource = BackgroundSource;
        state.BackgroundColour = BackgroundColour;
        state.UseWallpaper = UseWallpaper;
        state.WallpaperDepth = WallpaperDepth;
        state.UseMediaArtworkWallpaper = UseMediaArtworkWallpaper;
        state.BackgroundZoom = BackgroundZoom;
        state.BackgroundPositionX = BackgroundPositionX;
        state.BackgroundPositionY = BackgroundPositionY;
        state.WallpaperDim = WallpaperDim;
        state.HomeClockVisible = HomeClockVisible;
        state.HomeClockAlignment = HomeClockAlignment;
        state.HomeClockPosition = HomeClockPosition;
        state.HomeClockFont = HomeClockFont;
        state.HomeClockStyle = HomeClockStyle;
        state.HomeClockOpacity = HomeClockOpacity;
        state.HomeClockSize = HomeClockSize;
        state.HomeClockWeight = HomeClockWeight;
        state.ShowHomeBattery = ShowHomeBattery;
        state.Weather.Enabled = ShowHomeWeather;
        state.Accent = Accent;
        state.UseArtworkPalette = UseArtworkPalette;
        state.AccentAppLabelsAndIcons = AccentAppLabelsAndIcons;
        state.HomeAccentGlow = HomeAccentGlow;
        state.TouchGlow = TouchGlow;
        state.LiquidGlassCards = LiquidGlassCards;
        state.GlassAppearance = GlassAppearance;
        state.DrawerIconGlass = DrawerIconGlass;
        state.TransparentDrawerBackground = TransparentDrawerBackground ?? state.TransparentDrawerBackground;
        state.DrawerStyle = DrawerStyle ?? state.DrawerStyle;
        state.DrawerLayout = DrawerLayout ?? state.DrawerLayout;
        state.ShowDrawerAlphabetIndex = ShowDrawerAlphabetIndex ?? state.ShowDrawerAlphabetIndex;
        state.LauncherKeyboardEnabled = LauncherKeyboardEnabled ?? state.LauncherKeyboardEnabled;
        state.AutoKeyboardInAllApps = AutoKeyboardInAllApps ?? state.AutoKeyboardInAllApps;
        state.TransparentKeyboardBackground = TransparentKeyboardBackground ?? state.TransparentKeyboardBackground;
        state.KeyboardTextColour = KeyboardTextColour ?? state.KeyboardTextColour;
        state.PinnedIconGlass = PinnedIconGlass;
        state.LayeredInterface = LayeredInterface;
        state.TiltDepth = TiltDepth;
        state.PageTransitions = PageTransitions;
        state.IconStyle = IconStyle;
        state.IconPack = IconPack;
        state.TileIconScale = TileIconScale;
        state.FavoritesIconScale = FavoritesIconScale;
        state.ShowLabels = ShowLabels;
        state.Columns = Columns;
        state.TileHeight = TileHeight;
        state.CornerRadius = CornerRadius;
    }

    internal LauncherTheme Normalized()
    {
        var appearance = new LauncherState { BackgroundPhoto = Guid.Empty.ToString("N") };
        CopyAppearance(appearance);
        appearance.IconPack = IconToken(IconPack);
        appearance.Normalize();
        return CaptureAppearance(appearance) with
        {
            TransparentDrawerBackground = TransparentDrawerBackground,
            DrawerStyle = DrawerStyle == appearance.DrawerStyle ? DrawerStyle : null,
            DrawerLayout = appearance.DrawerLayout,
            ShowDrawerAlphabetIndex = ShowDrawerAlphabetIndex,
            LauncherKeyboardEnabled = LauncherKeyboardEnabled,
            AutoKeyboardInAllApps = AutoKeyboardInAllApps,
            TransparentKeyboardBackground = TransparentKeyboardBackground,
            KeyboardTextColour = KeyboardTextColour is null ? null : appearance.KeyboardTextColour,
            AppIcons = (AppIcons ?? []).Where(icon => icon is not null && IsComponentId(icon.AppId))
                .Select(icon => icon.UseOriginalIcon ? icon with { IconPack = "", IconResource = "" }
                    : icon with { IconPack = IconToken(icon.IconPack), IconResource = IconToken(icon.IconResource) })
                .Where(icon => icon.UseOriginalIcon || icon.IconPack.Length > 0 && icon.IconResource.Length > 0)
                .DistinctBy(icon => icon.AppId, StringComparer.Ordinal).Take(512).ToArray()
        };
    }

    public LauncherState ApplyTo(LauncherState current, IEnumerable<AppEntry> apps, string? photoKey)
    {
        var theme = Normalized();
        if (theme.BackgroundSource == "Photo" && !Guid.TryParseExact(photoKey, "N", out _))
            throw new InvalidDataException("The setup wallpaper is missing.");
        var next = LauncherState.Deserialize(current.Serialize());
        theme.CopyAppearance(next);
        next.BackgroundPhoto = theme.BackgroundSource == "Photo" ? photoKey! : "";
        var icons = theme.AppIcons.ToDictionary(icon => icon.AppId, StringComparer.Ordinal);
        foreach (var app in apps.Where(IsPersonalApp))
        {
            if (!icons.TryGetValue(app.Id, out var icon)) continue;
            if (!next.Apps.TryGetValue(app.Id, out var rule)) next.Apps[app.Id] = rule = new();
            if (rule.Hidden || rule.BiometricLocked) continue;
            rule.UseOriginalIcon = icon.UseOriginalIcon;
            rule.IconPackage = icon.IconPack;
            rule.IconResource = icon.IconResource;
        }
        return next;
    }

    private static bool IsPersonalApp(AppEntry app) =>
        app.ProfileSerial < 0 && !app.PrivateProfile && string.IsNullOrEmpty(app.ShortcutId);

    private static bool IsComponentId(string? id)
    {
        if (id is null || id.Length > 512) return false;
        int slash = id.IndexOf('/');
        return slash > 0 && ComponentToken(id.AsSpan(0, slash)) && ComponentToken(id.AsSpan(slash + 1));
    }

    private static bool ComponentToken(ReadOnlySpan<char> value)
    {
        if (value.IsEmpty) return false;
        foreach (char c in value)
            if (!char.IsAsciiLetterOrDigit(c) && c is not ('.' or '_' or '$')) return false;
        return true;
    }

    private static string IconToken(string? value) =>
        value is { Length: > 0 and <= 250 } && value.All(c => char.IsAsciiLetterOrDigit(c) || c is '.' or '_' or '-' or ':')
            ? value : "";
}
