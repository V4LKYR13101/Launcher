using System.Text.RegularExpressions;

namespace Launcher.Core;

public static class WidgetPickerNames
{
    // Component names are the last source of a meaningful distinction on older providers.
    public static Dictionary<string, string> Resolve(IEnumerable<(string Component, string Label)> providers, string appName)
    {
        var comparer = StringComparer.CurrentCultureIgnoreCase;
        var titles = new Dictionary<string, string>();
        foreach (var group in providers.GroupBy(p => p.Label.Trim(), comparer))
        {
            bool repeated = group.Count() > 1;
            foreach (var item in group.OrderBy(p => p.Component, StringComparer.Ordinal))
            {
                var title = group.Key;
                if (repeated || comparer.Equals(title, appName))
                {
                    var simple = item.Component.Split('.', '$')[^1];
                    var hint = Regex.Replace(simple, @"(?:AppWidget|Widget|Provider|Receiver)+$", "");
                    hint = Regex.Replace(hint, @"(?<=[a-z0-9])(?=[A-Z])|(?<=[A-Z])(?=[A-Z][a-z])", " ").Replace('_', ' ').Trim();
                    if (hint.Length > 1 && !comparer.Equals(title, hint))
                        title = comparer.Equals(title, appName) ? hint : $"{title} · {hint}";
                }
                titles.Add(item.Component, title);
            }
        }
        foreach (var group in titles.ToArray().GroupBy(p => p.Value, comparer).Where(g => g.Count() > 1))
        {
            int variant = 0;
            foreach (var item in group.OrderBy(p => p.Key, StringComparer.Ordinal))
                titles[item.Key] = $"{item.Value} ({++variant})";
        }
        return titles;
    }
}
