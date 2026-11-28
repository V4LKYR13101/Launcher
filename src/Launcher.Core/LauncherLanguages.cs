namespace Launcher.Core;

public static class LauncherLanguages
{
    public static string? Match(string tag, IReadOnlyList<string> supported)
    {
        while (tag.Length > 0)
        {
            foreach (string language in supported)
                if (language.Equals(tag, StringComparison.OrdinalIgnoreCase))
                    return language;
            int separator = tag.LastIndexOf('-');
            if (separator < 0)
                break;
            tag = tag[..separator];
        }
        return null;
    }

    public static string? FirstSupported(IEnumerable<string> preferred, IReadOnlyList<string> supported) =>
        preferred.FirstOrDefault(tag => Match(tag, supported) is not null);
}
