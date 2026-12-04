namespace Launcher.Core;

public readonly record struct GlassAppearance(int EdgeDepth, int InteriorBlur, int ColourDistortion, int BackgroundTint)
{
    public const int DefaultBackgroundOpacity = 30;
    public string? BackgroundColour { get; init; }
    public int BackgroundOpacity { get; init; } = DefaultBackgroundOpacity;
    public const int MaxStrength = 200;
    public const int MaxBlur = 100;
    public static GlassAppearance Default => new(100, 0, 100, 100);

    public static bool IsRgbHex(string? value) =>
        value is { Length: 7 } && value[0] == '#' && value.Skip(1).All(Uri.IsHexDigit);

    public GlassAppearance ResetBackground() => this with { BackgroundColour = null, BackgroundOpacity = DefaultBackgroundOpacity };

    public GlassAppearance Normalized() => new GlassAppearance(
        Math.Clamp(EdgeDepth, 0, MaxStrength),
        Math.Clamp(InteriorBlur, 0, MaxBlur),
        Math.Clamp(ColourDistortion, 0, MaxStrength),
        Math.Clamp(BackgroundTint, 0, MaxStrength))
    {
        BackgroundColour = IsRgbHex(BackgroundColour) ? BackgroundColour!.ToUpperInvariant() : null,
        BackgroundOpacity = IsRgbHex(BackgroundColour) ? Math.Clamp(BackgroundOpacity, 0, 100) : DefaultBackgroundOpacity
    };
}
