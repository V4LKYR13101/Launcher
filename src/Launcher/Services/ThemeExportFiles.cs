using Android.Content;
using Launcher.Core;

namespace LauncherApp.Services;

internal static class ThemeExportFiles
{
    internal static string? PathFor(Context context, string? id) =>
        Guid.TryParseExact(id, "N", out var guid) && guid.ToString("N") == id
            ? Path.Combine(Root(context), id, LauncherThemePackage.FileName)
            : null;

    internal static string Create(Context context, LauncherThemePackage package)
    {
        Prune(context);
        string id = Guid.NewGuid().ToString("N");
        string path = PathFor(context, id)!;
        string directory = Path.GetDirectoryName(path)!;
        Directory.CreateDirectory(directory);
        try
        {
            using var file = new FileStream(path, FileMode.CreateNew, FileAccess.Write, FileShare.None);
            package.Write(file);
            return id;
        }
        catch
        {
            TryRemove(path);
            throw;
        }
    }

    private static string Root(Context context) => Path.Combine(context.CacheDir!.AbsolutePath, "theme-exports");

    private static void Prune(Context context)
    {
        try
        {
            var root = Directory.CreateDirectory(Root(context));
            foreach (var entry in root.EnumerateDirectories())
                if (entry.LastWriteTimeUtc < DateTime.UtcNow.AddDays(-7) && PathFor(context, entry.Name) is { } path)
                    TryRemove(path);
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException) { }
    }

    private static void TryRemove(string path)
    {
        try
        {
            File.Delete(path);
            Directory.Delete(Path.GetDirectoryName(path)!);
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException) { }
    }
}
