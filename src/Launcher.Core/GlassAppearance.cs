namespace Launcher.Core;

public readonly record struct GlassAppearance(int EdgeDepth, int InteriorBlur, int ColourDistortion, int BackgroundTint)
{
    public const int MaxStrength = 200;
    public const int MaxBlur = 100;
    public static GlassAppearance Default => new(100, 0, 100, 100);

    public GlassAppearance Normalized() => new(
        Math.Clamp(EdgeDepth, 0, MaxStrength),
        Math.Clamp(InteriorBlur, 0, MaxBlur),
        Math.Clamp(ColourDistortion, 0, MaxStrength),
        Math.Clamp(BackgroundTint, 0, MaxStrength));
}
