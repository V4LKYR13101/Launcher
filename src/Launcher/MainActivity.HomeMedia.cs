using Android.App;
using Android.Graphics;
using Android.Media;
using Android.Views;
using Android.Widget;
using System.Runtime.Versioning;
using LauncherApp.UI;
using LauncherApp.Services;

namespace LauncherApp;

public partial class MainActivity
{
    private Bitmap? homeMediaArtwork;
    private LauncherWallpaperDrawable? homeArtworkWallpaper;
    private ArtworkPalette? mediaColours, photoColours;
    private ArtworkPalette? systemWallpaperColours;
    private WallpaperAccentListener? wallpaperAccentListener;
    private (string? Package, string? Title, string Uri)? pendingCover;
    private LinearLayout? homeMediaTimeline;
    private View? homeMediaTransport;
    private bool MediaWallpaperPage => IsHomePage || page == "Quick panel";
    private bool HasMediaWallpaper => !capturingStudioHome && state.UseMediaArtworkWallpaper && MediaWallpaperPage && homeMediaArtwork is not null;
    private int MediaArtworkShade(float pageDimming) =>
        Math.Max(palette.Light ? 164 : 120, (int)(255 * state.WallpaperDim * pageDimming / 100));
    private float PageDimming => IsWallpaperHome || page == HomeSettingsPage ? 0 : 1;

    private static ArtworkPalette? SampleArtwork(Bitmap? bitmap)
    {
        if (bitmap is null || bitmap.IsRecycled) return null;
        try { return ArtworkPalette.FromBitmap(bitmap); }
        catch (Exception e) when (e is Java.Lang.RuntimeException or Java.Lang.OutOfMemoryError or OutOfMemoryException)
        { return null; }
    }

    private ArtworkPalette? WallpaperColours()
    {
        if (state.BackgroundSource == "Colour")
            return ArtworkPalette.FromSwatches(Color.ParseColor(state.BackgroundColour));
        if (launcherWallpaperBitmap is { } photo) return photoColours ??= SampleArtwork(photo);
        if (systemWallpaperColours is null && OperatingSystem.IsAndroidVersionAtLeast(27))
        {
            try
            {
                if (WallpaperManager.GetInstance(this)?.GetWallpaperColors((int)WallpaperManagerFlags.System) is { } colours)
                    systemWallpaperColours = ArtworkPalette.FromSwatches(new Color(colours.PrimaryColor.ToArgb()),
                        colours.SecondaryColor is { } second ? new Color(second.ToArgb()) : null,
                        colours.TertiaryColor is { } third ? new Color(third.ToArgb()) : null);
            }
            catch (Java.Lang.SecurityException) { }
        }
        return systemWallpaperColours;
    }

    private void StartWallpaperAccentUpdates()
    {
        if (!OperatingSystem.IsAndroidVersionAtLeast(27) || WallpaperManager.GetInstance(this) is not { } manager)
            return;

        wallpaperAccentListener = new WallpaperAccentListener(() =>
        {
            systemWallpaperColours = null;
            if (state.UseArtworkPalette && state.BackgroundSource == "System")
                RefreshMediaAppearance();
            if (state.BackgroundSource == "System")
            {
                if (launcherKeyboard is { Visibility: ViewStates.Visible } keyboard) keyboard.RefreshInk();
                HomeBackdropChanged?.Invoke();
                SyncRollAppearance();
            }
        });
        manager.AddOnColorsChangedListener(wallpaperAccentListener, handler);
    }

    private void StopWallpaperAccentUpdates()
    {
        if (!OperatingSystem.IsAndroidVersionAtLeast(27) || wallpaperAccentListener is not { } listener)
            return;

        WallpaperManager.GetInstance(this)?.RemoveOnColorsChangedListener(listener);
        wallpaperAccentListener = null;
        listener.Dispose();
    }

    [SupportedOSPlatform("android27.0")]
    private sealed class WallpaperAccentListener(Action changed) : Java.Lang.Object, WallpaperManager.IOnColorsChangedListener
    {
        public void OnColorsChanged(WallpaperColors? colors, int which)
        {
            if ((which & (int)WallpaperManagerFlags.System) != 0)
                changed();
        }
    }

    private string? ArtworkPaletteHex()
    {
        if (!state.UseArtworkPalette) return null;
        var colour = ((capturingStudioHome ? null : mediaColours) ?? WallpaperColours())?.Accent;
        return colour is { } c ? $"#{c.R:X2}{c.G:X2}{c.B:X2}" : null;
    }

    private Color GlassAppSurface(Color? tint = null)
    {
        Color backdrop = palette.Base;
        if (HasMediaWallpaper && mediaColours is { } cover)
            backdrop = AccentGlowDrawable.Blend(cover.Dominant, palette.Base, MediaArtworkShade(PageDimming) / 255f);
        else if ((IsWallpaperHome || ShowPageBackground) && WallpaperColours() is { } paper)
            backdrop = AccentGlowDrawable.Blend(paper.Dominant, palette.Base, IsWallpaperHome ? 0 : state.WallpaperDim / 100f);
        return tint is { } t ? AccentGlowDrawable.Blend(backdrop, t, .4f) : backdrop;
    }

    private void UpdateArtwork(Bitmap? artwork)
    {
        if (ReferenceEquals(homeMediaArtwork, artwork)) return;
        homeMediaArtwork = artwork;
        homeArtworkWallpaper = artwork is null ? null : new LauncherWallpaperDrawable(artwork);
        mediaColours = SampleArtwork(artwork);
        if (!state.UseMediaArtworkWallpaper || !MediaWallpaperPage) return;
        ApplyBackdrop(PageDimming);
        if (launcherKeyboard is { Visibility: ViewStates.Visible } keyboard) keyboard.RefreshInk();
        HomeBackdropChanged?.Invoke();
        if (OperatingSystem.IsAndroidVersionAtLeast(33) && (liquidGlass ?? dockGlass) is { } glass)
            LoadGlassWallpaper(glass);
    }

    private static Bitmap? MediaArtwork(MediaMetadata? metadata) =>
        metadata?.GetBitmap(MediaMetadata.MetadataKeyAlbumArt) ?? metadata?.GetBitmap(MediaMetadata.MetadataKeyArt) ??
        metadata?.GetBitmap(MediaMetadata.MetadataKeyDisplayIcon);

    private async void RefreshMediaArtwork()
    {
        var metadata = media.Controller?.Metadata;
        var bitmap = MediaArtwork(metadata);
        string? path = metadata?.GetString(MediaMetadata.MetadataKeyAlbumArtUri) ?? metadata?.GetString(MediaMetadata.MetadataKeyArtUri) ??
            metadata?.GetString(MediaMetadata.MetadataKeyDisplayIconUri);
        if (bitmap is null && path?.StartsWith("content://", StringComparison.OrdinalIgnoreCase) == true)
        {
            var key = (media.Controller?.PackageName, metadata?.GetString(MediaMetadata.MetadataKeyTitle), path);
            if (pendingCover == key)
            {
                RefreshMediaAppearance();
                return;
            }
            pendingCover = key;
            UpdateArtwork(null);
            RefreshMediaAppearance();
            var resolver = ContentResolver!;
            try
            {
                bitmap = await Task.Run(() =>
                {
                    using var uri = Android.Net.Uri.Parse(path);
                    return uri is null ? null : LauncherBackgroundPhoto.Decode(resolver, uri);
                });
            }
            catch (Exception e) when (e is Java.Lang.RuntimeException or Java.IO.IOException or IOException or InvalidDataException or
                UnauthorizedAccessException or Java.Lang.OutOfMemoryError or OutOfMemoryException) { }
            if (pendingCover != key || IsDestroyed)
            {
                bitmap?.Dispose();
                return;
            }
        }
        else pendingCover = null;
        UpdateArtwork(bitmap);
        RefreshMediaAppearance();
    }

    private void AddHomeMediaTimeline(LinearLayout timeline)
    {
        homeMediaTimeline = timeline;
        if (homeWeatherSlot is null && state.Weather.Enabled && !string.IsNullOrEmpty(state.Weather.City))
        {
            timeline.SetPadding(0, Dp(20), 0, 0);
            var inline = Match();
            inline.BottomMargin = body.PaddingTop;
            body.AddView(timeline, 0, inline);
            return;
        }
        scene.AddView(timeline, new FrameLayout.LayoutParams(-1, -2, GravityFlags.Top)
        { LeftMargin = body.PaddingLeft, RightMargin = body.PaddingRight });
        timeline.LayoutChange += (_, _) => PositionHomeMediaTimeline();
        timeline.Post(PositionHomeMediaTimeline);
    }

    private void PositionHomeMediaTimeline()
    {
        if (homeMediaTimeline is not { Height: > 0 } row || row.Parent != scene ||
            mediaProgress is not { Height: > 0 } bar || scene.Height <= 0) return;
        var anchor = homeWeatherSlot is { ChildCount: > 0, Height: > 0 } weather ? (View)weather :
            state.ShowHomeClock ? statusTime : null;
        int bottom = scene.Height / 2;
        if (anchor is { IsAttachedToWindow: true, Height: > 0 })
        {
            using var bounds = new Rect(0, 0, anchor.Width, anchor.Height);
            scene.OffsetDescendantRectToMyCoords(anchor, bounds);
            bottom = bounds.Top;
        }
        row.TranslationY = Math.Clamp((bottom - bar.Height) / 2f, 0, Math.Max(0, bottom - row.Height));
    }
}
