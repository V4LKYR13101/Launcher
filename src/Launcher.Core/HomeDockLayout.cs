namespace Launcher.Core;

public readonly record struct HomeDockLayout(int IconSize, int PlateSize, int CellWidth)
{
    public const int MinimumIconScale = 60;
    public const int MaximumIconScale = 150;

    public static HomeDockLayout ForIconScale(int percent)
    {
        int icon = (20 * Math.Clamp(percent, MinimumIconScale, MaximumIconScale) + 50) / 100;
        int plate = icon + 16;
        return new(icon, plate, Math.Max(48, plate + 18));
    }

    public static int Capacity(int availableWidth, int cellWidth) => Math.Max(0, availableWidth) / cellWidth;
}
