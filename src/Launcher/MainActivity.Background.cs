using Android.Graphics;
using LauncherApp.Services;
using LauncherApp.UI;

namespace LauncherApp;

public partial class MainActivity
{
    private Bitmap? launcherWallpaperBitmap;
    private Bitmap? filterSource, filteredWallpaper;
    private LauncherWallpaperDrawable? launcherWallpaper;
    private string? requestedPhoto;
    private bool photoUnavailable;
    private int photoEdit;
    private bool HasLocalBackground => state.BackgroundSource == "Colour" || state.BackgroundSource == "Photo" && !photoUnavailable;
    private bool ShowPageBackground => HasLocalBackground || state.UseWallpaper;

    private void SetRenderedPhoto(Bitmap? bitmap)
    {
        photoUnavailable = false;
        launcherWallpaperBitmap = bitmap;
        photoColours = null;
        launcherWallpaper = bitmap is null ? null : new LauncherWallpaperDrawable(bitmap, state.BackgroundZoom,
            state.BackgroundPositionX, state.BackgroundPositionY);
        appliedBackdropColor = null;
    }

    private async void PrepareFilteredWallpaper()
    {
        if (!OperatingSystem.IsAndroidVersionAtLeast(33)) return;
        var source = state.LiquidGlassCards || state.ShowPinnedIconGlass ? launcherWallpaperBitmap : null;
        if (ReferenceEquals(filterSource, source)) return;
        filterSource = source;
        filteredWallpaper = null;
        if (source is null) return;
        // Remember the attempted source even on failure. Ordinary renders can
        // keep using the original without repeatedly allocating a new copy.
        var filtered = await Task.Run(() => GlassPhotoFilter.TryCreate(source));
        if (filtered is null) return;
        if (IsDestroyed || !ReferenceEquals(source, filterSource))
        {
            filtered.Dispose();
            return;
        }
        filteredWallpaper = filtered;
        if ((liquidGlass ?? dockGlass) is { } glass) LoadGlassWallpaper(glass);
    }

    private async void RefreshLauncherWallpaper()
    {
        string? key = state.BackgroundSource == "Photo" ? state.BackgroundPhoto : null;
        if (key == requestedPhoto) return;
        requestedPhoto = key;
        SetRenderedPhoto(null);
        if (key is null) return;
        var context = ApplicationContext!;
        Bitmap? photo = null;
        try { photo = await Task.Run(() => LauncherBackgroundPhoto.Read(context, key)); }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException or Java.Lang.RuntimeException or
            Java.Lang.OutOfMemoryError or OutOfMemoryException) { }
        if (IsDestroyed || IsFinishing || requestedPhoto != key)
        {
            photo?.Dispose();
            return;
        }
        if (photo is null)
        {
            // Temporary storage or memory pressure must not erase the chosen
            // photo or its framing. A fresh activity can retry the saved key.
            photoUnavailable = true;
            Render();
            Toast(Localize(Resource.String.wallpaper_photo_unreadable));
            return;
        }
        SetRenderedPhoto(photo);
        Render();
    }

    private void ChooseSystemBackground() => ApplyBackground("System", state.BackgroundColour, "", null);

    private void ChooseSolidBackground(string hex) => ApplyBackground("Colour", hex, "", null);

    private void EditBackgroundPhoto()
    {
        if (launcherWallpaperBitmap is not { } photo || state.BackgroundSource != "Photo") return;
        string key = state.BackgroundPhoto;
        ShowWallpaperPreview(photo, state.BackgroundZoom, state.BackgroundPositionX, state.BackgroundPositionY,
            (zoom, x, y) => ApplyBackground("Photo", state.BackgroundColour, key, photo, zoom, x, y), () => { });
    }

    private async void ImportBackgroundPhoto(Android.Net.Uri uri)
    {
        var context = ApplicationContext!;
        int edit = ++photoEdit;
        string oldPhoto = state.BackgroundPhoto;
        try
        {
            var chosen = await Task.Run(() => LauncherBackgroundPhoto.Import(context, uri, oldPhoto));
            void Discard()
            {
                chosen.Bitmap.Dispose();
                RemoveUnusedPhoto(chosen.Key);
            }
            if (IsFinishing || IsDestroyed || edit != photoEdit)
            {
                Discard();
                return;
            }
            ShowWallpaperPreview(chosen.Bitmap, 1, .5f, .5f, (zoom, x, y) =>
            {
                if (!ApplyBackground("Photo", state.BackgroundColour, chosen.Key, chosen.Bitmap, zoom, x, y))
                    Discard();
            }, Discard);
        }
        catch (Exception e) when (e is IOException or InvalidDataException or UnauthorizedAccessException or Java.Lang.RuntimeException)
        {
            if (!IsDestroyed && !IsFinishing) Toast(Localize(Resource.String.wallpaper_photo_unreadable));
        }
    }

    private bool ApplyBackground(string source, string colour, string key, Bitmap? bitmap,
        float zoom = 1, float x = .5f, float y = .5f)
    {
        ++photoEdit;
        var previous = (state.BackgroundSource, state.BackgroundColour, state.BackgroundPhoto, state.BackgroundZoom,
            state.BackgroundPositionX, state.BackgroundPositionY);
        try
        {
            FlushNoteSaves();
            (state.BackgroundSource, state.BackgroundColour, state.BackgroundPhoto, state.BackgroundZoom,
                state.BackgroundPositionX, state.BackgroundPositionY) = (source, colour, key, zoom, x, y);
            store.Save(state);
        }
        catch (Exception e) when (e is IOException or InvalidDataException or UnauthorizedAccessException)
        {
            (state.BackgroundSource, state.BackgroundColour, state.BackgroundPhoto, state.BackgroundZoom,
                state.BackgroundPositionX, state.BackgroundPositionY) = previous;
            Toast(Localize(Resource.String.ui_changes_are_kept_in_this_session_could_not_save));
            return false;
        }
        requestedPhoto = source == "Photo" ? key : null;
        SetRenderedPhoto(bitmap);
        glassWallpaper = null;
        Render();
        if (previous.BackgroundPhoto != key) RemoveUnusedPhoto(previous.BackgroundPhoto);
        return true;
    }

    private void RemoveUnusedPhoto(string key)
    {
        if (string.IsNullOrEmpty(key)) return;
        var context = ApplicationContext!;
        _ = Task.Run(() =>
        {
            try { LauncherBackgroundPhoto.Remove(context, key); }
            catch (Exception e) when (e is IOException or UnauthorizedAccessException)
            { Android.Util.Log.Warn("LauncherWallpaper", "Could not remove the previous local photo."); }
        });
    }
}
