using Android.Graphics;
using Android.Views;
using Android.Widget;
using Launcher.Core;
using LauncherApp.UI;

namespace LauncherApp;

public partial class MainActivity
{
    private readonly Rect pageTextBounds = new();

    private Action TrackPageText(TextView label, Color preferred, Color? glassTint = null, Func<bool>? updateInk = null)
    {
        var owner = scene;
        ViewTreeObserver? observer = null;
        Color? lastEdge = null;

        void Update()
        {
            if (!ReferenceEquals(owner, scene) || !label.IsAttachedToWindow || !label.IsShown ||
                !label.GetGlobalVisibleRect(pageTextBounds) || updateInk?.Invoke() == false)
                return;
            var surface = SamplePageSurface(label, glassTint);
            Color ink = preferred.A == 255 ? preferred
                : AccentGlowDrawable.Blend(surface, new Color(preferred.R, preferred.G, preferred.B), preferred.A / 255f);
            ink = Palette.ReadableOn(ink, surface);
            if (label.CurrentTextColor != ink.ToArgb()) label.SetTextColor(ink);
            if (!ShowPageBackground && !HasMediaWallpaper && glassTint is null) return;
            bool darkInk = !ColorContrast.UseDarkText($"#{ink.R:X2}{ink.G:X2}{ink.B:X2}");
            var edge = darkInk ? new Color(255, 255, 255, 120) : new Color(0, 0, 0, 180);
            if (lastEdge != edge)
            {
                lastEdge = edge;
                label.SetShadowLayer(Dp(1.25f), 0, Dp(.4f), edge);
            }
        }

        void Scrolled(object? sender, EventArgs args) => Update();
        label.ViewAttachedToWindow += (_, _) =>
        {
            observer = label.ViewTreeObserver;
            if (observer?.IsAlive == true) observer.ScrollChanged += Scrolled;
            HomeBackdropChanged += Update;
            label.Post(Update);
        };
        label.ViewDetachedFromWindow += (_, _) =>
        {
            if (observer?.IsAlive == true) observer.ScrollChanged -= Scrolled;
            observer = null;
            HomeBackdropChanged -= Update;
        };
        label.LayoutChange += (_, _) => Update();
        return Update;
    }

    private Color SamplePageSurface(View view, Color? tint)
    {
        var image = root.Background as LauncherWallpaperDrawable;
        bool system = image is null && appliedWallpaper == true;
        if (system) image = systemStatusWallpaper;
        if (image is null) return GlassAppSurface(tint);
        pageTextBounds.Set(0, 0, view.Width, view.Height);
        root.OffsetDescendantRectToMyCoords(view, pageTextBounds);
        if (image.SampleBehind(pageTextBounds, root.Width, root.Height) is not { } backdrop) return GlassAppSurface(tint);
        if (system)
            backdrop = AccentGlowDrawable.Blend(backdrop, palette.Base, state.WallpaperDim / 100f * PageDimming);
        return tint is { } color ? AccentGlowDrawable.Blend(backdrop, color, .4f) : backdrop;
    }
}
