using System.Globalization;
using LauncherWear;

namespace LauncherApp.Services;

internal sealed class WearAccentSync
{
    private int? desiredColor;
    private int? publishedColor;
    private bool resend;

    internal bool Update(string sourceAccent, bool matchAccent, bool preview, bool force)
    {
        if (preview) return false;

        int color = AccentData.DefaultColor;
        if (matchAccent)
        {
            if (sourceAccent.Length != 7 || sourceAccent[0] != '#' ||
                !int.TryParse(sourceAccent.AsSpan(1), NumberStyles.AllowHexSpecifier, CultureInfo.InvariantCulture, out int rgb))
                return false;
            color = rgb | unchecked((int)0xFF000000);
        }

        desiredColor = color;
        resend |= force;
        return true;
    }

    internal (int Color, bool Resend)? Take()
    {
        if (desiredColor is not int color || (!resend && color == publishedColor))
            return null;

        var update = (color, resend);
        resend = false;
        return update;
    }

    internal void Published(int color) => publishedColor = color;

    internal void Retry(bool forced) => resend |= forced;
}
