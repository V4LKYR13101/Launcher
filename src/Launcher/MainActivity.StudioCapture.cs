using System.Runtime.Versioning;
using Android.Graphics;
using Android.Views;
using Launcher.Core;
using LauncherApp.Services;

namespace LauncherApp;

public partial class MainActivity
{
    private bool capturingStudioHome;

    private async Task<byte[]?> CaptureStudioHome()
    {
        if (!OperatingSystem.IsAndroidVersionAtLeast(26) || IsDestroyed || IsFinishing ||
            (state.BackgroundSource != "Colour" && (state.BackgroundSource != "Photo" || launcherWallpaperBitmap is null)))
            return null;
        if (!await WaitForStudioHomeDepth() || IsDestroyed || IsFinishing) return null;

        string previousPage = page;
        bool previousSearch = searching;
        bool reopenStudio = studioDialog?.IsShowing == true;
        int previousScroll = scroll.ScrollY;
        studioDialog?.Dismiss();
        capturingStudioHome = true;
        try
        {
            page = "Tiles";
            searching = false;
            Render();
            return await CopyStudioHomeWindow();
        }
        catch (Exception ex) when (IsThemeFileError(ex) || ex is TimeoutException)
        {
            Android.Util.Log.Warn("LauncherStudio", "Could not capture the Home preview.");
            return null;
        }
        finally
        {
            capturingStudioHome = false;
            page = previousPage;
            searching = previousSearch;
            if (!IsDestroyed && !IsFinishing)
            {
                Render();
                var restoredScroll = scroll;
                restoredScroll.Post(() => restoredScroll.ScrollTo(0, previousScroll));
                if (reopenStudio) ShowStudio();
            }
        }
    }

    private async Task<bool> WaitForStudioHomeDepth()
    {
        if (!state.WallpaperDepth || !state.ShowHomeClock || wallpaperDepthWork is null) return true;
        var finished = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        void Check()
        {
            if (wallpaperDepthWork is null) finished.TrySetResult();
        }
        WallpaperDepthSettingsChanged += Check;
        try
        {
            Check();
            await finished.Task.WaitAsync(TimeSpan.FromSeconds(12));
            return true;
        }
        catch (TimeoutException) { return false; }
        finally { WallpaperDepthSettingsChanged -= Check; }
    }

    [SupportedOSPlatform("android26.0")]
    private async Task<byte[]?> CopyStudioHomeWindow()
    {
        var drawn = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        var observer = root.ViewTreeObserver;
        if (observer?.IsAlive != true) return null;
        void AfterDraw(object? sender, EventArgs args) => handler.Post(() => drawn.TrySetResult());
        observer.Draw += AfterDraw;
        try
        {
            root.Invalidate();
            await drawn.Task.WaitAsync(TimeSpan.FromSeconds(2));
        }
        finally { if (observer.IsAlive) observer.Draw -= AfterDraw; }

        if (IsDestroyed || IsFinishing || Window is not { } window || root.Width <= 0 || root.Height <= 0) return null;
        float scale = Math.Min(1f, 560f / Math.Max(root.Width, root.Height));
        using var bitmap = Bitmap.CreateBitmap(Math.Max(1, (int)Math.Round(root.Width * scale)),
            Math.Max(1, (int)Math.Round(root.Height * scale)), Bitmap.Config.Argb8888!);
        if (bitmap is null) return null;
        var origin = new int[2];
        root.GetLocationInWindow(origin);
        using var area = new Rect(origin[0], origin[1], origin[0] + root.Width, origin[1] + root.Height);
        using var copy = new StudioPixelCopy();
        PixelCopy.Request(window, area, bitmap, copy, handler);
        if (await copy.Result.Task != (int)PixelCopyResult.Success) return null;

        return await Task.Run(() =>
        {
            using var jpeg = new MemoryStream();
            return bitmap.Compress(Bitmap.CompressFormat.Jpeg!, 88, jpeg) && jpeg.Length <= LauncherThemePackage.MaxPreviewBytes
                ? jpeg.ToArray() : null;
        });
    }

    [SupportedOSPlatform("android26.0")]
    private sealed class StudioPixelCopy : Java.Lang.Object, PixelCopy.IOnPixelCopyFinishedListener
    {
        internal TaskCompletionSource<int> Result { get; } = new(TaskCreationOptions.RunContinuationsAsynchronously);
        public void OnPixelCopyFinished(int copyResult) => Result.TrySetResult(copyResult);
    }
}
