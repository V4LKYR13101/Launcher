using Android.Graphics;
using Launcher.Core;

namespace LauncherApp.UI;

public sealed class Palette(LauncherState state, string? artworkAccent = null)
{
    public string SourceAccent => state.UseArtworkPalette && artworkAccent is not null ? artworkAccent : state.Accent;
    internal GlassAppearance GlassAppearance => state.GlassAppearance;
    private string? cachedSource;
    private bool cachedLight;
    private string resolvedAccent = "#E4FF00";
    private string ResolvedAccent
    {
        get
        {
            if (cachedSource != SourceAccent || cachedLight != Light)
            {
                cachedSource = SourceAccent;
                cachedLight = Light;
                if (state.UseArtworkPalette && artworkAccent is not null)
                {
                    var colour = ReadableOn(Color.ParseColor(cachedSource), Light ? Panel : Color.Rgb(55, 57, 52));
                    resolvedAccent = $"#{colour.R:X2}{colour.G:X2}{colour.B:X2}";
                }
                else
                    resolvedAccent = Light ? ColorContrast.ForLightSurface(cachedSource) : ColorContrast.ForDarkSurface(cachedSource);
            }
            return resolvedAccent;
        }
    }
    public bool Light => state.Theme != "Dark";
    public Color Base => Color.ParseColor(Light ? state.Theme == "Sun" ? "#FFFFFF" : "#EAEAE7" : "#080808");
    public Color Card => Color.ParseColor(Light ? "#E1E1DD" : "#191B18");
    public Color Panel => Color.ParseColor(Light ? "#D2D2CD" : "#292C26");
    public Color Sheet => Color.ParseColor(Light ? "#F2F2EE" : "#1D1D1B");
    public Color Divider => new(Muted.R, Muted.G, Muted.B, (byte)46);
    public Color Action => Accent;
    public Color Text => Color.ParseColor(Light ? "#131313" : "#F5F5F2");
    public Color Muted => Color.ParseColor(Light ? "#5D5D58" : "#A3A39F");
    public Color Accent => Color.ParseColor(ResolvedAccent);
    // Adjust only as far toward black or white as the actual surface requires.
    public static Color ReadableOn(Color ink, Color surface)
    {
        static double Luminance(Color c)
        {
            static double Linear(byte v) => v <= 10 ? v / 3294.6 : Math.Pow((v / 255d + .055) / 1.055, 2.4);
            return .2126 * Linear(c.R) + .7152 * Linear(c.G) + .0722 * Linear(c.B);
        }
        double bg = Luminance(surface);
        double Ratio(Color c)
        {
            double fg = Luminance(c);
            return (Math.Max(fg, bg) + .05) / (Math.Min(fg, bg) + .05);
        }
        if (Ratio(ink) >= 4.5) return ink;
        Color pole = Ratio(Color.Black) > Ratio(Color.White) ? Color.Black : Color.White;
        // On dark glass, brighten the same hue before mixing in white. Mixing
        // immediately washes out saturated artwork swatches such as orange.
        if (pole == Color.White)
        {
            var hsv = new float[3];
            Color.ColorToHSV(ink, hsv);
            hsv[2] = 1;
            var bright = Color.HSVToColor(hsv);
            if (Ratio(bright) >= 4.5) pole = bright;
            else ink = bright;
        }
        float lo = 0, hi = 1;
        for (int i = 0; i < 10; i++)
        {
            float mid = (lo + hi) / 2;
            if (Ratio(AccentGlowDrawable.Blend(ink, pole, mid)) >= 4.5) hi = mid;
            else lo = mid;
        }
        return AccentGlowDrawable.Blend(ink, pole, hi);
    }
    public Color OnAccent
    {
        get
        {
            return ColorContrast.UseDarkText(ResolvedAccent) ? Color.Black : Color.White;
        }
    }
}
