global using Resource = global::Launcher.Resource;
global using static LauncherApp.UiText;

using System.Globalization;
using Launcher.Core;
using Android.App;
using Android.Content;
using Android.Content.Res;
using Android.OS;
using Android.Runtime;
using Java.Util;
using System.Xml;

namespace LauncherApp;

[Application]
public sealed class LauncherApplication(IntPtr handle, JniHandleOwnership ownership) : Application(handle, ownership)
{
    public override void OnCreate()
    {
        base.OnCreate();
        UiText.Refresh(this);
    }

    public override void OnConfigurationChanged(Configuration newConfig)
    {
        base.OnConfigurationChanged(newConfig);
        UiText.Refresh(this);
    }
}

internal static class UiText
{
    private const string DefaultLanguage = "en";
    private const string AndroidNamespace = "http://schemas.android.com/apk/res/android";
    private const string PreferenceKey = "language";
    private static Language[] languages = [];
    private static string[] languageTags = [];
    private static volatile Translation? current;

    internal sealed record Language(string Tag, string Name);
    private sealed record Translation(Context Context, CultureInfo Culture);

    internal static IReadOnlyList<Language> Languages => languages;
    internal static string EffectiveLanguage => UiCulture.Name;
    internal static CultureInfo UiCulture => (current ?? throw new InvalidOperationException()).Culture;

    internal static string Localize(int id) =>
        (current?.Context ?? Application.Context).GetString(id);

    internal static string Localize(int id, params object?[] args)
    {
        var translation = current ?? throw new InvalidOperationException();
        return string.Format(translation.Culture, translation.Context.GetString(id), args);
    }

    internal static string LocalizeQuantity(int id, int count)
    {
        var translation = current ?? throw new InvalidOperationException();
        return string.Format(translation.Culture, translation.Context.Resources!.GetQuantityString(id, count), count);
    }

    internal static string LanguageOverride(Context context)
    {
        if (OperatingSystem.IsAndroidVersionAtLeast(33) && context.GetSystemService(Context.LocaleService) is LocaleManager manager)
            return FirstSupported(manager.ApplicationLocales) is { } tag ? LauncherLanguages.Match(tag, languageTags) ?? "" : "";
        return LanguagePreferences(context).GetString(PreferenceKey, "") ?? "";
    }

    internal static void SetLanguageOverride(Context context, string tag)
    {
        var editor = LanguagePreferences(context).Edit()!;
        if (OperatingSystem.IsAndroidVersionAtLeast(33) && context.GetSystemService(Context.LocaleService) is LocaleManager manager)
        {
            using var locales = LocaleList.ForLanguageTags(tag);
            manager.ApplicationLocales = locales!;
            editor.Remove(PreferenceKey);
        }
        else if (tag.Length == 0)
            editor.Remove(PreferenceKey);
        else
            editor.PutString(PreferenceKey, tag);
        editor.Apply();

        Refresh(context.ApplicationContext ?? context);
    }

    internal static void Refresh(Context context)
    {
        if (languages.Length == 0)
        {
            languages = ReadLanguages(context.Resources!);
            languageTags = languages.Select(language => language.Tag).ToArray();
        }

        string? selection;
        if (OperatingSystem.IsAndroidVersionAtLeast(33) && context.GetSystemService(Context.LocaleService) is LocaleManager manager)
        {
            var preferences = LanguagePreferences(context);
            if (preferences.Contains(PreferenceKey))
            {
                var legacy = LauncherLanguages.Match(preferences.GetString(PreferenceKey, "") ?? "", languageTags);
                if (manager.ApplicationLocales.IsEmpty && legacy is not null)
                {
                    using var locales = LocaleList.ForLanguageTags(legacy);
                    manager.ApplicationLocales = locales!;
                }
                preferences.Edit()!.Remove(PreferenceKey)!.Apply();
            }
            selection = FirstSupported(manager.ApplicationLocales) ?? FirstSupported(manager.SystemLocales);
        }
        else
            selection = LauncherLanguages.Match(LanguageOverride(context), languageTags) ?? FirstSupported(Resources.System?.Configuration?.Locales);
        selection ??= DefaultLanguage;

        // A single supported locale makes Android resource fallback and .NET formatting agree.
        using var configuration = new Configuration(context.Resources!.Configuration);
        configuration.Locales = LocaleList.ForLanguageTags(selection);
        bool languageChanged = current?.Culture.Name != selection;
        current = new(context.CreateConfigurationContext(configuration)!, CultureInfo.GetCultureInfo(selection));
        if (languageChanged)
            Services.WearRollPublisher.LanguageChanged();
    }

    private static string? FirstSupported(LocaleList? locales) =>
        LauncherLanguages.FirstSupported(Tags(locales), languageTags);

    private static IEnumerable<string> Tags(LocaleList? locales)
    {
        for (int i = 0; i < (locales?.Size() ?? 0); i++)
        {
            using var locale = locales!.Get(i);
            if (locale?.ToLanguageTag() is { } tag)
                yield return tag;
        }
    }

    private static Language[] ReadLanguages(Resources resources)
    {
        using var parser = resources.GetXml(Resource.Xml.launcher_locales);
        var supported = new List<Language>();
        while (parser.Read())
        {
            if (parser.NodeType != XmlNodeType.Element || parser.LocalName != "locale")
                continue;

            var tag = parser.GetAttribute("name", AndroidNamespace);
            if (string.IsNullOrEmpty(tag))
                continue;

            using var locale = Locale.ForLanguageTag(tag)!;
            var name = CultureInfo.GetCultureInfo(tag).TextInfo.ToTitleCase(locale.GetDisplayName(locale)!);
            supported.Add(new(tag, name));
        }

        return [.. supported];
    }

    private static ISharedPreferences LanguagePreferences(Context context) =>
        context.GetSharedPreferences("launcher-language", FileCreationMode.Private)!;
}
