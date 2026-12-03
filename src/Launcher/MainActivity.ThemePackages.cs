using Android.Content;
using Android.Graphics;
using Launcher.Core;
using LauncherApp.Services;
using Uri = Android.Net.Uri;

namespace LauncherApp;

public partial class MainActivity
{
    private const int SaveThemePackageRequest = 716;
    private const int OpenThemePackageRequest = 717;
    private string? pendingThemeExportId;
    private bool themeTransferBusy;

    private void AddThemePackageSettings(Android.Widget.LinearLayout parent)
    {
        SettingRow(parent, Localize(Resource.String.setup_export), Localize(Resource.String.setup_export_summary),
            ExportThemePackage, "file");
        SettingRow(parent, Localize(Resource.String.setup_import), Localize(Resource.String.setup_import_summary),
            PickThemePackage, "file");
    }

    private async void ExportThemePackage()
    {
        if (themeTransferBusy) return;
        themeTransferBusy = true;
        var theme = LauncherTheme.Capture(state, apps);
        string photoKey = state.BackgroundPhoto;
        var context = ApplicationContext!;
        string id;
        try
        {
            id = await Task.Run(() =>
            {
                byte[]? photo = theme.BackgroundSource == "Photo"
                    ? LauncherBackgroundPhoto.ReadSetupPhoto(context, photoKey) : null;
                return ThemeExportFiles.Create(context, new LauncherThemePackage(theme, photo));
            });
        }
        catch (Exception ex) when (IsThemeFileError(ex))
        {
            if (!IsDestroyed && !IsFinishing) Toast(Localize(Resource.String.setup_export_error));
            return;
        }
        finally { themeTransferBusy = false; }

        if (IsDestroyed || IsFinishing) return;
        Sheet(Localize(Resource.String.setup_export), (panel, _) =>
        {
            Paragraph(Localize(Resource.String.setup_ready), panel);
            Paragraph(Localize(Resource.String.setup_contents), panel);
        }, (footer, dialog) => DialogActions(footer,
            (Localize(Resource.String.setup_save_file), () => { dialog.Dismiss(); ChooseThemeSaveLocation(id); }),
            (Localize(Resource.String.setup_share_file), () => { dialog.Dismiss(); ShareThemePackage(id); })));
    }

    private void ShareThemePackage(string id)
    {
        using var uri = SharedFileProvider.ThemeUri(id);
        using var intent = new Intent(Intent.ActionSend);
        intent.SetType(LauncherThemePackage.MimeType);
        intent.PutExtra(Intent.ExtraStream, uri);
        intent.ClipData = ClipData.NewRawUri(LauncherThemePackage.FileName, uri);
        intent.AddFlags(ActivityFlags.GrantReadUriPermission);
        using var chooser = Intent.CreateChooser(intent, Localize(Resource.String.setup_share_file));
        try { StartActivity(chooser); }
        catch (Java.Lang.RuntimeException) { Toast(Localize(Resource.String.setup_share_error)); }
    }

    private void ChooseThemeSaveLocation(string id)
    {
        using var intent = new Intent(Intent.ActionCreateDocument);
        intent.AddCategory(Intent.CategoryOpenable);
        intent.SetType(LauncherThemePackage.MimeType);
        intent.PutExtra(Intent.ExtraTitle, LauncherThemePackage.FileName);
        pendingThemeExportId = id;
        try { StartActivityForResult(intent, SaveThemePackageRequest); }
        catch (Java.Lang.RuntimeException)
        {
            pendingThemeExportId = null;
            Toast(Localize(Resource.String.setup_export_error));
        }
    }

    private async void SaveThemePackage(Uri? uri)
    {
        string? id = pendingThemeExportId;
        pendingThemeExportId = null;
        if (uri is null) return;
        var context = ApplicationContext!;
        try
        {
            await Task.Run(() =>
            {
                string path = ThemeExportFiles.PathFor(context, id) ?? throw new IOException("Setup file unavailable.");
                using var input = File.OpenRead(path);
                using var output = context.ContentResolver!.OpenOutputStream(uri, "wt") ?? throw new IOException("No destination.");
                input.CopyTo(output);
            });
            if (!IsDestroyed && !IsFinishing) Toast(Localize(Resource.String.setup_saved));
        }
        catch (Exception ex) when (IsThemeFileError(ex))
        {
            if (!IsDestroyed && !IsFinishing) Toast(Localize(Resource.String.setup_export_error));
        }
    }

    private void PickThemePackage()
    {
        if (themeTransferBusy) return;
        using var intent = new Intent(Intent.ActionOpenDocument);
        intent.AddCategory(Intent.CategoryOpenable);
        intent.SetType("*/*");
        intent.AddFlags(ActivityFlags.GrantReadUriPermission);
        try { StartActivityForResult(intent, OpenThemePackageRequest); }
        catch (Java.Lang.RuntimeException) { Toast(Localize(Resource.String.setup_import_error)); }
    }

    private async void ReadThemePackage(Uri uri)
    {
        if (themeTransferBusy) return;
        themeTransferBusy = true;
        var context = ApplicationContext!;
        LauncherThemePackage package;
        try
        {
            package = await Task.Run(() =>
            {
                using var input = context.ContentResolver!.OpenInputStream(uri) ?? throw new IOException("Setup file unavailable.");
                return LauncherThemePackage.Read(input);
            });
        }
        catch (Exception ex) when (IsThemeFileError(ex))
        {
            if (!IsDestroyed && !IsFinishing) Toast(Localize(Resource.String.setup_import_error));
            return;
        }
        finally { themeTransferBusy = false; }

        if (IsDestroyed || IsFinishing) return;
        string message = Localize(Resource.String.setup_apply_description);
        var packs = package.Theme.AppIcons.Select(icon => icon.IconPack).Append(package.Theme.IconPack)
            .Where(pack => pack.Length > 0 && !BuiltinIcons.IsBuiltin(pack)).ToHashSet(StringComparer.Ordinal);
        if (packs.Count > 0 && !packs.IsSubsetOf(IconPacks.Installed(this).Select(pack => pack.Package)))
            message += "\n\n" + Localize(Resource.String.setup_missing_packs);
        Confirm(Localize(Resource.String.setup_apply), message, Localize(Resource.String.setup_apply),
            () => ApplyThemePackage(package));
    }

    private async void ApplyThemePackage(LauncherThemePackage package)
    {
        if (themeTransferBusy) return;
        themeTransferBusy = true;
        var context = ApplicationContext!;
        string oldPhoto = state.BackgroundPhoto;
        string? newPhoto = null;
        Bitmap? wallpaper = null;
        try
        {
            if (package.Wallpaper is { } photo)
            {
                (newPhoto, wallpaper) = await Task.Run(() => LauncherBackgroundPhoto.ImportSetupPhoto(context, photo, oldPhoto));
            }
            if (IsDestroyed || IsFinishing) return;
            FlushNoteSaves();
            await noteWrites;
            if (IsDestroyed || IsFinishing) return;

            oldPhoto = state.BackgroundPhoto;
            var next = package.Theme.ApplyTo(state, apps, newPhoto);
            store.Save(next);
            state = next;
        }
        catch (Exception ex) when (IsThemeFileError(ex))
        {
            if (!IsDestroyed && !IsFinishing) Toast(Localize(Resource.String.setup_import_error));
            return;
        }
        finally
        {
            themeTransferBusy = false;
            if (newPhoto is not null && state.BackgroundPhoto != newPhoto)
            {
                wallpaper?.Dispose();
                RemoveUnusedPhoto(newPhoto);
            }
        }

        ++photoEdit;
        requestedPhoto = newPhoto;
        SetRenderedPhoto(wallpaper);
        systemWallpaperColours = null;
        systemStatusWallpaper = null;
        glassWallpaper = null;
        iconCache.Clear();
        iconGeometryCache.Clear();
        iconQualityCache.Clear();
        SyncSystemTheme();
        SyncAutomaticTheme();
        Render();
        if (state.Weather.Enabled) RefreshWeather();
        if (oldPhoto != newPhoto) RemoveUnusedPhoto(oldPhoto);
        Toast(Localize(Resource.String.setup_applied));
    }

    private static bool IsThemeFileError(Exception ex) =>
        ex is IOException or InvalidDataException or UnauthorizedAccessException or
            System.Text.Json.JsonException or Java.IO.IOException or Java.Lang.RuntimeException or
            Java.Lang.OutOfMemoryError or OutOfMemoryException;
}
