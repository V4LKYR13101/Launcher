namespace LauncherWear;

internal readonly record struct RollAppearance(int Glass, int Wash, string? Clock)
{
    // Zero means off; every colour actually sampled is opaque, including black.
    internal const string MatchGlass = "match_glass";
    internal const string MatchClock = "match_clock_style";
    internal const string MatchWallpaper = "match_wallpaper_colour";
    internal const string GlassKey = "glass_tint";
    internal const string WashKey = "wallpaper_wash";
    internal const string ClockKey = "clock_style";

    internal const byte Clear = 1;
    internal const byte Smoked = 2;

    internal static RollAppearance FromLauncher(bool matchGlass, bool glassEnabled, bool light, int glassTint,
        int glassOpacity, bool matchWallpaper, int? wallpaper, bool matchClock, string clockFont, int clockWeight)
    {
        int glass = 0;
        if (matchGlass && glassEnabled && glassOpacity > 0)
            glass = ((light ? Clear : Smoked) << 24) | (glassTint & 0xFFFFFF);
        int wash = matchWallpaper && wallpaper is int colour ? colour | unchecked((int)0xFF000000) : 0;
        string? clock = matchClock ? clockFont switch
        {
            "Default" => clockWeight == 700 ? "rb" : "r",
            "Sans" or "Serif" or "Mono" => clockWeight == 700 ? "sb" : "s",
            _ => null
        } : null;
        return new(glass, wash, clock);
    }

    internal static RollAppearance FromWire(int glass, int wash, string? clock) => new(
        (glass >> 24) is Clear or Smoked ? glass : 0,
        (wash >>> 24) == 255 ? wash : 0,
        clock is "r" or "rb" or "s" or "sb" ? clock : null);
}
