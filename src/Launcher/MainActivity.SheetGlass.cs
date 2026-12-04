using Android.App;
using Android.Graphics;
using Android.Graphics.Drawables;
using Android.Views;
using Android.Widget;
using LauncherApp.UI;

namespace LauncherApp;

public partial class MainActivity
{
    private sealed class GlassWindow(View content, MaxHeightStack? sheet)
    {
        public View Content { get; } = content;
        public MaxHeightStack? Sheet { get; } = sheet;
        public LiquidGlass? Material { get; set; }
    }

    private readonly List<GlassWindow> glassWindows = [];

    private bool BindDialogGlass(Dialog dialog, View content, View card, int radius, bool allowSceneGlass = false)
    {
        if (!OperatingSystem.IsAndroidVersionAtLeast(33) || !state.LiquidGlassCards)
            return false;

        var layer = new GlassWindow(content, (card as FrameLayout)?.GetChildAt(0) as MaxHeightStack);
        glassWindows.Add(layer);
        View? source = null;
        IDisposable? material = null;

        void Unbind()
        {
            if (source is not null) source.ViewDetachedFromWindow -= SourceDetached;
            source = null;
            if (material is null) return;
            material.Dispose();
            material = null;
            floatingGlassCount--;
        }

        void Bind()
        {
            if (!OperatingSystem.IsAndroidVersionAtLeast(33)) return;
            Unbind();
            int index = glassWindows.IndexOf(layer);
            if (index < 0 || !state.LiquidGlassCards) return;

            // Each Android dialog is its own window. For stacked sheets sample
            // the immediately visible controls, leaving the new text/IME sharp.
            var optics = liquidGlass;
            source = scene;
            if (index > 0)
            {
                var previous = glassWindows[index - 1];
                source = previous.Content;
                optics = previous.Material ??= new LiquidGlass(source, palette);
            }
            else if (optics is null && allowSceneGlass)
            {
                optics = new LiquidGlass(source, palette);
                LoadGlassWallpaper(optics);
            }
            source.ViewDetachedFromWindow += SourceDetached;
            material = optics?.AddFloatingPanel(card, radius, null);
            if (material is not null)
            {
                floatingGlassCount++;
                ResetDeviceDepth(resetLighting: false);
            }
        }

        // A theme/accent change rebuilds the activity scene. A dismissed lower
        // dialog can also change the backdrop while this sheet remains visible.
        void SourceDetached(object? sender, View.ViewDetachedFromWindowEventArgs args)
        {
            card.Post(() =>
            {
                if (glassWindows.Contains(layer) && dialog.IsShowing)
                {
                    Bind();
                    SyncDepthMotion();
                }
            });
        }

        Bind();
        dialog.DismissEvent += (_, _) =>
        {
            glassWindows.Remove(layer);
            Unbind();
        };
        return material is not null;
    }

    private void SetSheetLighting(float x, float y)
    {
        if (!OperatingSystem.IsAndroidVersionAtLeast(33)) return;
        foreach (var layer in glassWindows)
        {
            layer.Sheet?.ChildGlass?.SetTilt(x, y);
            if (layer.Material is not { } optics) continue;
            optics.SetTilt(x, y);
            layer.Content.Invalidate();
        }
    }

    private void StyleSheetPlate(View card, int radius)
    {
        if (!OperatingSystem.IsAndroidVersionAtLeast(33) || !state.LiquidGlassCards) return;
        card.ViewAttachedToWindow += Attach;
        void Attach(object? sender, View.ViewAttachedToWindowEventArgs e)
        {
            card.ViewAttachedToWindow -= Attach;
            if (!OperatingSystem.IsAndroidVersionAtLeast(33) || !state.LiquidGlassCards) return;
            for (var parent = card.Parent as View; parent is not null; parent = parent.Parent as View)
            {
                if (parent is not MaxHeightStack sheet) continue;
                if (sheet.ChildGlass is null)
                {
                    // Keep this material on the content layer. The sheet itself
                    // transmits the refracted launcher render node underneath.
                    sheet.ChildGlass = new LiquidGlass(sheet, palette);
                    sheet.ChildGlass.SetWallpaper(null, 0, true);
                    int start = sheet.PaddingStart, top = sheet.PaddingTop, end = sheet.PaddingEnd, bottom = sheet.PaddingBottom;
                    sheet.Background = sheet.ChildGlass;
                    sheet.SetPaddingRelative(start, top, end, bottom);
                }
                int left = card.PaddingStart, above = card.PaddingTop, right = card.PaddingEnd, below = card.PaddingBottom;
                if (card is EditText input) input.BackgroundTintList = null;
                if (card.Background is GradientDrawable existing)
                    existing.SetColor(Color.Transparent);
                else
                    card.Background = Background(Color.Transparent, radius);
                card.SetPaddingRelative(left, above, right, below);
                sheet.ChildGlass.AddRecycledPanel(card, radius);
                return;
            }
        }
    }
}
