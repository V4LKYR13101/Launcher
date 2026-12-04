using Android.Content;
using Android.Graphics;
using Android.Views;
using Android.Widget;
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

    private async void ExportThemePackage(string name)
    {
        if (themeTransferBusy) return;
        themeTransferBusy = true;
        var theme = LauncherTheme.Capture(state, apps);
        string photoKey = state.BackgroundPhoto;
        var context = ApplicationContext!;
        var library = Studio;
        StudioSetup setup;
        try
        {
            byte[]? preview = await CaptureStudioHome();
            if (IsDestroyed || IsFinishing) return;
            setup = await Task.Run(() =>
            {
                byte[]? photo = theme.BackgroundSource == "Photo"
                    ? LauncherBackgroundPhoto.ReadSetupPhoto(context, photoKey) : null;
                return library.Save(StudioName(name), new LauncherThemePackage(theme, photo, preview));
            });
        }
        catch (Exception ex) when (IsThemeFileError(ex))
        {
            if (!IsDestroyed && !IsFinishing) Toast(Localize(Resource.String.setup_export_error));
            return;
        }
        finally { themeTransferBusy = false; }

        if (IsDestroyed || IsFinishing) return;
        RefreshStudioList();
        Sheet(Localize(Resource.String.setup_export), (panel, _) =>
        {
            Paragraph(Localize(Resource.String.setup_ready), panel);
            Paragraph(Localize(Resource.String.setup_contents), panel);
        }, (footer, dialog) => DialogActions(footer,
            (Localize(Resource.String.setup_save_file), () => { dialog.Dismiss(); ExportStudioFile(setup, share: false); }),
            (Localize(Resource.String.setup_share_file), () => { dialog.Dismiss(); ExportStudioFile(setup, share: true); })));
    }

    private async void ExportStudioFile(StudioSetup setup, bool share)
    {
        if (themeTransferBusy) return;
        themeTransferBusy = true;
        var context = ApplicationContext!;
        var library = Studio;
        string id;
        try
        {
            id = await Task.Run(() =>
            {
                using var package = library.Open(setup);
                return ThemeExportFiles.Stage(context, package);
            });
        }
        catch (Exception ex) when (IsThemeFileError(ex))
        {
            if (!IsDestroyed && !IsFinishing) Toast(Localize(Resource.String.setup_export_error));
            return;
        }
        finally { themeTransferBusy = false; }

        if (IsDestroyed || IsFinishing) return;
        if (share) ShareThemePackage(id, setup.FileName);
        else ChooseThemeSaveLocation(id, setup.FileName);
    }

    private void ShareThemePackage(string id, string fileName)
    {
        using var uri = SharedFileProvider.ThemeUri(id, fileName);
        using var intent = new Intent(Intent.ActionSend);
        intent.SetType(LauncherThemePackage.MimeType);
        intent.PutExtra(Intent.ExtraStream, uri);
        intent.ClipData = ClipData.NewRawUri(fileName, uri);
        intent.AddFlags(ActivityFlags.GrantReadUriPermission);
        using var chooser = Intent.CreateChooser(intent, Localize(Resource.String.setup_share_file));
        try { StartActivity(chooser); }
        catch (Java.Lang.RuntimeException) { Toast(Localize(Resource.String.setup_share_error)); }
    }

    private void ChooseThemeSaveLocation(string id, string fileName)
    {
        using var intent = new Intent(Intent.ActionCreateDocument);
        intent.AddCategory(Intent.CategoryOpenable);
        intent.SetType(LauncherThemePackage.MimeType);
        intent.PutExtra(Intent.ExtraTitle, fileName);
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

    private bool HandleThemeFileIntent(Intent? intent)
    {
        if (intent?.Action != Intent.ActionView || intent.Data is not { Scheme: ContentResolver.SchemeContent } uri)
            return false;
        if (intent.Type != LauncherThemePackage.MimeType && uri.Path?.EndsWith(StudioLibrary.Extension, StringComparison.OrdinalIgnoreCase) != true)
            return false;
        intent.SetAction(Intent.ActionMain);
        handler.Post(() => ReadThemePackage(uri));
        return true;
    }

    private async void ReadThemePackage(Uri uri)
    {
        if (themeTransferBusy) return;
        themeTransferBusy = true;
        var context = ApplicationContext!;
        (string Name, LauncherThemePackage Package) incoming;
        try
        {
            incoming = await Task.Run(() =>
            {
                var resolver = context.ContentResolver!;
                using var input = resolver.OpenInputStream(uri) ?? throw new IOException("Setup file unavailable.");
                var package = LauncherThemePackage.Read(input);
                if (package.Wallpaper is { } photo) LauncherBackgroundPhoto.ValidateSetupPhoto(photo);
                return (StudioName(StudioFileName(resolver, uri)), package);
            });
        }
        catch (Exception ex) when (IsThemeFileError(ex))
        {
            if (!IsDestroyed && !IsFinishing) Toast(Localize(Resource.String.setup_import_error));
            return;
        }
        finally { themeTransferBusy = false; }

        if (IsDestroyed || IsFinishing) return;
        Sheet(Localize(Resource.String.studio_import_preview), (panel, _) =>
        {
            panel.AddView(CreateStudioPreview(() => incoming.Package, StudioPreviewApps(),
                Math.Clamp(Resources!.Configuration!.ScreenHeightDp / 2, 200, 420)));
            var caption = Text(incoming.Name, 13, true, palette.Muted);
            caption.Gravity = GravityFlags.Center;
            panel.AddView(caption, Match());
        }, (footer, dialog) => DialogActions(footer,
            (Localize(Resource.String.ui_cancel), dialog.Dismiss),
            (Localize(Resource.String.studio_save_import), () => { dialog.Dismiss(); SaveStudioImport(incoming.Name, incoming.Package); })),
            allowSceneGlass: true);
    }

    private async void SaveStudioImport(string name, LauncherThemePackage package)
    {
        if (themeTransferBusy) return;
        themeTransferBusy = true;
        var library = Studio;
        try { await Task.Run(() => library.Save(name, package)); }
        catch (Exception ex) when (IsThemeFileError(ex))
        {
            if (!IsDestroyed && !IsFinishing) Toast(Localize(Resource.String.setup_import_error));
            return;
        }
        finally { themeTransferBusy = false; }

        if (IsDestroyed || IsFinishing) return;
        if (studioDialog?.IsShowing == true) RefreshStudioList();
        else ShowStudio();
        Toast(Localize(Resource.String.studio_imported));
    }

    private async void SwitchStudioSetup(StudioSetup setup)
    {
        if (themeTransferBusy) return;
        themeTransferBusy = true;
        var library = Studio;
        LauncherThemePackage package;
        try
        {
            package = await Task.Run(() =>
            {
                using var input = library.Open(setup);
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
        var packs = package.Theme.AppIcons.Select(icon => icon.IconPack).Append(package.Theme.IconPack)
            .Where(pack => pack.Length > 0 && !BuiltinIcons.IsBuiltin(pack)).ToHashSet(StringComparer.Ordinal);
        if (packs.Count > 0 && !packs.IsSubsetOf(IconPacks.Installed(this).Select(pack => pack.Package)))
        {
            Confirm(Localize(Resource.String.setup_apply), Localize(Resource.String.setup_missing_packs),
                Localize(Resource.String.setup_apply), () => ApplyThemePackage(setup, package));
        }
        else
            ApplyThemePackage(setup, package);
    }

    private async void ApplyThemePackage(StudioSetup setup, LauncherThemePackage package)
    {
        if (themeTransferBusy) return;
        themeTransferBusy = true;
        var context = ApplicationContext!;
        string oldPhoto = state.BackgroundPhoto;
        string? newPhoto = null;
        Bitmap? wallpaper = null;
        try
        {
            if (package.Theme.WallpaperDepth && package.Wallpaper is not null &&
                !WallpaperDepth.HasModel(context) && !await DownloadStudioDepthModel())
                return;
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
        bool reopenStudio = studioDialog?.IsShowing == true;
        if (reopenStudio) studioDialog!.Dismiss();
        Render();
        if (state.Weather.Enabled) RefreshWeather();
        if (oldPhoto != newPhoto) RemoveUnusedPhoto(oldPhoto);
        Toast(Localize(Resource.String.setup_applied));
        if (package.Preview is null)
        {
            themeTransferBusy = true;
            try
            {
                if (await CaptureStudioHome() is { } preview && !IsDestroyed && !IsFinishing)
                {
                    var library = Studio;
                    await Task.Run(() => library.SavePreview(setup, package, preview));
                }
            }
            catch (Exception ex) when (IsThemeFileError(ex))
            {
                Android.Util.Log.Warn("LauncherStudio", "Could not save the Home preview.");
            }
            finally { themeTransferBusy = false; }
        }
        if (reopenStudio) ShowStudio();
    }

    private async Task<bool> DownloadStudioDepthModel()
    {
        using var dismissed = new CancellationTokenSource();
        var existingDownload = wallpaperDepthDownload;
        var download = EnsureWallpaperDepthModel();
        var ownedDownload = existingDownload is null ? wallpaperDepthDownload : null;
        ProgressBar bar = null!;
        TextView percentage = null!;
        var dialog = Sheet(Localize(Resource.String.studio_depth_downloading), (panel, _) =>
        {
            bar = ModelProgressBar(panel);
            bar.ContentDescription = Localize(Resource.String.wallpaper_depth);
            percentage = Text("", 13, color: palette.Muted);
            percentage.ImportantForAccessibility = ImportantForAccessibility.No;
            panel.AddView(percentage, Match());
        }, (footer, sheet) => footer.AddView(Button(Localize(Resource.String.ui_cancel), sheet.Dismiss), Match()));

        void Update()
        {
            if (!dialog.IsShowing) return;
            UpdateModelProgress(bar, wallpaperDepthPercent);
            percentage.Text = (wallpaperDepthPercent / 100d).ToString("P0", UiCulture);
        }

        void Cancel(object? sender, EventArgs args)
        {
            if (ownedDownload is not null && ReferenceEquals(wallpaperDepthDownload, ownedDownload))
                ownedDownload.Cancel();
            dismissed.Cancel();
        }

        dialog.DismissEvent += Cancel;
        WallpaperDepthSettingsChanged += Update;
        Update();
        try
        {
            bool ready = await download.WaitAsync(dismissed.Token);
            if (!dialog.IsShowing || IsDestroyed || IsFinishing) return false;
            if (!ready) Toast(Localize(Resource.String.studio_depth_download_failed));
            return ready;
        }
        catch (OperationCanceledException) when (dismissed.IsCancellationRequested)
        {
            if (ownedDownload is not null) await download;
            return false;
        }
        finally
        {
            WallpaperDepthSettingsChanged -= Update;
            dialog.DismissEvent -= Cancel;
            if (dialog.IsShowing) dialog.Dismiss();
        }
    }

    private static bool IsThemeFileError(Exception ex) =>
        ex is IOException or InvalidDataException or UnauthorizedAccessException or
            System.Text.Json.JsonException or Java.IO.IOException or Java.Lang.RuntimeException or
            Java.Lang.OutOfMemoryError or OutOfMemoryException;
}
