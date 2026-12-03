using Android.App;
using Android.Views;
using Android.Widget;
using LauncherApp.Services;
using LauncherApp.UI;
using Microsoft.ML.OnnxRuntime;

namespace LauncherApp;

public partial class MainActivity
{
    private CancellationTokenSource? wallpaperDepthDownload, wallpaperDepthWork;
    private Task<bool>? wallpaperDepthDownloadTask;
    private event Action? WallpaperDepthSettingsChanged;
    private int wallpaperDepthPercent;
    private bool wallpaperDepthDownloadFailed, wallpaperDepthFailed;
    private string? wallpaperDepthPhoto;
    private WallpaperDepthMap? wallpaperDepthMap;

    private void AddWallpaperDepthSetting(LinearLayout panel, Dialog dialog)
    {
        var context = ApplicationContext!;
        bool updating = false;
        var toggle = ToggleRow(panel, Localize(Resource.String.wallpaper_depth), false, enabled =>
        {
            if (updating) return;
            if (!enabled || WallpaperDepth.HasModel(context))
            {
                SetWallpaperDepth(enabled);
                return;
            }
            dialog.DismissEvent += (_, _) =>
            {
                if (!IsDestroyed && !IsFinishing) ShowWallpaperDepthDownloadPrompt();
            };
            dialog.Dismiss();
        })!;
        var status = Text("", 13, color: palette.Muted);
        panel.AddView(status, Match());
        var bar = ModelProgressBar(panel);
        var cancel = Button(Localize(Resource.String.ui_cancel_download), () =>
        {
            wallpaperDepthDownload?.Cancel();
            WallpaperDepthSettingsChanged?.Invoke();
        });
        panel.AddView(cancel, Match());

        void Update()
        {
            var download = wallpaperDepthDownload;
            bool gallery = state.BackgroundSource == "Photo";
            bool enabled = state.WallpaperDepth && WallpaperDepth.HasModel(context);
            updating = true;
            toggle.Checked = enabled;
            toggle.Enabled = download is null && (gallery || enabled);
            updating = false;
            status.Text = download is not null
                ? Localize(Resource.String.wallpaper_depth_downloading, wallpaperDepthPercent)
                : !gallery ? Localize(Resource.String.wallpaper_depth_gallery_required)
                : wallpaperDepthDownloadFailed ? Localize(Resource.String.wallpaper_depth_download_failed)
                : wallpaperDepthFailed ? Localize(Resource.String.wallpaper_depth_analysis_failed)
                : enabled && HasMediaWallpaper ? Localize(Resource.String.wallpaper_depth_media_paused)
                : enabled && wallpaperDepthMap is null ? Localize(Resource.String.wallpaper_depth_analyzing)
                : enabled ? Localize(DepthStatus(statusTime as HomeClockDepthText))
                : "";
            status.Visibility = string.IsNullOrEmpty(status.Text) ? ViewStates.Gone : ViewStates.Visible;
            bar.Visibility = download is null ? ViewStates.Gone : ViewStates.Visible;
            if (download is not null) UpdateModelProgress(bar, wallpaperDepthPercent);
            cancel.Visibility = download is null ? ViewStates.Gone : ViewStates.Visible;
            cancel.Enabled = download?.IsCancellationRequested == false;
        }

        WallpaperDepthSettingsChanged += Update;
        dialog.DismissEvent += (_, _) => WallpaperDepthSettingsChanged -= Update;
        Update();
    }

    private static int DepthStatus(HomeClockDepthText? clock) => clock?.HasOcclusion switch
    {
        true => Resource.String.wallpaper_depth_applied,
        false => Resource.String.wallpaper_depth_no_overlap,
        _ => Resource.String.wallpaper_depth_ready
    };

    private void ShowWallpaperDepthDownloadPrompt()
    {
        bool accepted = false;
        var prompt = Sheet(Localize(Resource.String.wallpaper_depth_download_title),
            (panel, _) => Paragraph(Localize(Resource.String.wallpaper_depth_download_prompt), panel),
            (footer, dialog) => DialogActions(footer, (Localize(Resource.String.ui_cancel), dialog.Dismiss),
                (Localize(Resource.String.ui_download), () =>
                {
                    accepted = true;
                    dialog.Dismiss();
                })), floating: true);
        prompt.DismissEvent += (_, _) =>
        {
            if (IsDestroyed || IsFinishing) return;
            if (accepted) DownloadWallpaperDepth();
            ShowWallpaperChoice();
        };
    }

    private void SetWallpaperDepth(bool enabled)
    {
        bool changed = state.WallpaperDepth != enabled;
        state.WallpaperDepth = enabled;
        wallpaperDepthDownloadFailed = false;
        if (!enabled) wallpaperDepthFailed = false;
        if (changed) Save();
        SyncWallpaperDepth();
        UpdateHomeClockDepth();
        WallpaperDepthSettingsChanged?.Invoke();
    }

    private async void DownloadWallpaperDepth()
    {
        if (wallpaperDepthDownload is not null) return;
        if (await EnsureWallpaperDepthModel() && !IsDestroyed && !IsFinishing)
            SetWallpaperDepth(true);
    }

    private Task<bool> EnsureWallpaperDepthModel()
    {
        if (wallpaperDepthDownloadTask is { IsCompleted: false } pending) return pending;
        return wallpaperDepthDownloadTask = DownloadWallpaperDepthModel();
    }

    private async Task<bool> DownloadWallpaperDepthModel()
    {
        using var lifetime = new CancellationTokenSource();
        wallpaperDepthDownload = lifetime;
        wallpaperDepthPercent = 0;
        wallpaperDepthDownloadFailed = false;
        WallpaperDepthSettingsChanged?.Invoke();
        IProgress<int> progress = new Progress<int>(percent =>
        {
            if (IsDestroyed || IsFinishing || !ReferenceEquals(wallpaperDepthDownload, lifetime)) return;
            wallpaperDepthPercent = percent;
            WallpaperDepthSettingsChanged?.Invoke();
        });
        try
        {
            var context = ApplicationContext!;
            string label = Localize(Resource.String.wallpaper_depth);
            await Task.Run(() => WallpaperDepth.Download(context, progress.Report, label, lifetime.Token));
            return !lifetime.IsCancellationRequested;
        }
        catch (OperationCanceledException) when (lifetime.IsCancellationRequested) { return false; }
        catch (Exception e) when (e is IOException or InvalidDataException or UnauthorizedAccessException or
            HttpRequestException or OperationCanceledException or Java.Lang.RuntimeException)
        {
            if (!lifetime.IsCancellationRequested)
            {
                wallpaperDepthDownloadFailed = true;
                Android.Util.Log.Warn("WallpaperDepth", e.Message);
            }
            return false;
        }
        finally
        {
            wallpaperDepthDownload = null;
            if (!IsDestroyed && !IsFinishing) WallpaperDepthSettingsChanged?.Invoke();
        }
    }

    private void SyncWallpaperDepth()
    {
        string? key = state.WallpaperDepth && state.BackgroundSource == "Photo" && launcherWallpaperBitmap is not null &&
            requestedPhoto == state.BackgroundPhoto ? state.BackgroundPhoto : null;
        if (key == wallpaperDepthPhoto) return;
        wallpaperDepthWork?.Cancel();
        wallpaperDepthWork = null;
        wallpaperDepthPhoto = null;
        wallpaperDepthMap = null;
        wallpaperDepthFailed = false;
        UpdateHomeClockDepth();
        if (key is not null && WallpaperDepth.HasModel(ApplicationContext!))
        {
            wallpaperDepthPhoto = key;
            PrepareWallpaperDepth(key);
        }
        WallpaperDepthSettingsChanged?.Invoke();
    }

    private async void PrepareWallpaperDepth(string key)
    {
        using var lifetime = new CancellationTokenSource();
        wallpaperDepthWork = lifetime;
        try
        {
            var context = ApplicationContext!;
            var map = await Task.Run(() => WallpaperDepth.Prepare(context, key, lifetime.Token));
            if (ReferenceEquals(wallpaperDepthWork, lifetime) && !IsDestroyed && !IsFinishing)
            {
                wallpaperDepthMap = map;
                UpdateHomeClockDepth();
            }
        }
        catch (Exception e) when (e is OperationCanceledException or IOException or InvalidDataException or UnauthorizedAccessException or
            OnnxRuntimeException or TypeInitializationException or DllNotFoundException or EntryPointNotFoundException or
            Java.Lang.RuntimeException or Java.Lang.OutOfMemoryError or OutOfMemoryException)
        {
            if (!lifetime.IsCancellationRequested && ReferenceEquals(wallpaperDepthWork, lifetime) && !IsDestroyed && !IsFinishing)
            {
                wallpaperDepthFailed = true;
                if (!WallpaperDepth.HasModel(ApplicationContext!)) wallpaperDepthPhoto = null;
                Android.Util.Log.Warn("WallpaperDepth", e.Message);
            }
        }
        finally
        {
            if (ReferenceEquals(wallpaperDepthWork, lifetime))
            {
                wallpaperDepthWork = null;
                if (!IsDestroyed && !IsFinishing) WallpaperDepthSettingsChanged?.Invoke();
            }
        }
    }

    private void UpdateHomeClockDepth()
    {
        if (statusTime is not HomeClockDepthText clock) return;
        bool visible = wallpaperDepthMap is not null && state.WallpaperDepth && state.ShowHomeClock &&
            IsWallpaperHome && !HasMediaWallpaper && pageSlide is null && trackingDrawerHome is null;
        clock.SetDepth(visible ? wallpaperDepthMap : null, visible ? launcherWallpaper : null);
    }
}
