namespace Launcher.Core;

public sealed record StudioSetup(Guid Id, string Name, DateTime SavedAtUtc)
{
    public string FileName => Name + StudioLibrary.Extension;
}

public sealed class StudioLibrary(string directory)
{
    public const string Extension = ".launcher";
    public const int MaxNameLength = 48;

    public IReadOnlyList<StudioSetup> List()
    {
        if (!Directory.Exists(directory)) return [];
        return new DirectoryInfo(directory).EnumerateFiles("*" + Extension)
            .Select(ReadEntry).OfType<StudioSetup>()
            .OrderByDescending(setup => setup.SavedAtUtc).ThenBy(setup => setup.Name, StringComparer.CurrentCultureIgnoreCase)
            .ToArray();
    }

    public StudioSetup Save(string name, LauncherThemePackage package)
    {
        if (name != CleanName(name) || name.Length == 0)
            throw new ArgumentException("Invalid setup name.", nameof(name));

        Directory.CreateDirectory(directory);
        var setup = new StudioSetup(Guid.NewGuid(), name, DateTime.UtcNow);
        Write(setup, package, replace: false);
        return setup;
    }

    public void SavePreview(StudioSetup setup, LauncherThemePackage package, byte[] preview)
    {
        if (!File.Exists(PathFor(setup))) return;
        Write(setup, package with { Preview = preview }, replace: true);
    }

    private void Write(StudioSetup setup, LauncherThemePackage package, bool replace)
    {
        string path = PathFor(setup);
        string temporary = path + ".tmp";
        try
        {
            using (var output = new FileStream(temporary, FileMode.CreateNew, FileAccess.Write, FileShare.None))
            {
                package.Write(output);
                output.Flush(flushToDisk: true);
            }
            if (replace) File.SetLastWriteTimeUtc(temporary, setup.SavedAtUtc);
            File.Move(temporary, path, overwrite: replace);
        }
        finally { File.Delete(temporary); }
    }

    public Stream Open(StudioSetup setup) => File.OpenRead(PathFor(setup));

    public void Remove(StudioSetup setup) => File.Delete(PathFor(setup));

    public static string CleanName(string? value)
    {
        string name = new string((value ?? "").Where(c => !char.IsControl(c) && c is not ('/' or '\\' or ':' or '*' or '?' or '"' or '<' or '>' or '|')).ToArray());
        name = name.Trim(' ', '.');
        if (name.Length <= MaxNameLength) return name;
        int end = MaxNameLength;
        if (char.IsHighSurrogate(name[end - 1])) end--;
        return name[..end].TrimEnd(' ', '.');
    }

    public static bool IsFileName(string name)
    {
        if (!name.EndsWith(Extension, StringComparison.Ordinal) || name.Length <= Extension.Length) return false;
        string title = name[..^Extension.Length];
        return title == CleanName(title);
    }

    private string PathFor(StudioSetup setup)
    {
        if (!IsFileName(setup.FileName)) throw new ArgumentException("Invalid setup file name.", nameof(setup));
        return Path.Combine(directory, $"{setup.Id:N}~{setup.FileName}");
    }

    private static StudioSetup? ReadEntry(FileInfo file)
    {
        string name = file.Name;
        if (name.Length <= 33 || name[32] != '~' ||
            !Guid.TryParseExact(name.AsSpan(0, 32), "N", out var id) || !IsFileName(name[33..]))
            return null;
        return new(id, name[33..^Extension.Length], file.LastWriteTimeUtc);
    }
}
