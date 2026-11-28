using System.Runtime.Versioning;
using Android.Graphics;
using Android.Graphics.Drawables;
using Android.Views;

namespace LauncherApp.UI;

[SupportedOSPlatform("android33.0")]
internal sealed class LiquidGlass : Drawable
{
    private const string BackdropInput = "uniform shader backdrop;";
    private const string DirectSample = "half4 sampleScene(float2 p) { return backdrop.eval(p); }";
    private const string WallpaperSample = """
        uniform shader wallpaper;
        half4 sampleScene(float2 p) {
            half4 home = backdrop.eval(p);
            return home + (1.0 - home.a) * wallpaper.eval(p);
        }
        """;
    private const string Optics = """
        uniform float4 panel;
        uniform float dp;
        uniform float tint;
        uniform float cornerRadius;
        uniform float2 lighting;
        layout(color) uniform half4 surface;

        half4 refractPanel(float2 pixel) {
            float2 halfSize = panel.zw * 0.5;
            float2 p = pixel - (panel.xy + halfSize);
            float shortSide = min(halfSize.x, halfSize.y);
            float radius = clamp(cornerRadius, 0.0, shortSide);
            float2 q = abs(p) - halfSize + radius;
            float2 corner = max(q, float2(0.0));
            float arc = length(corner);
            float edge = max(0.0, radius - arc - min(max(q.x, q.y), 0.0));
            float2 face = q.x > q.y ? float2(sign(p.x), 0.0) : float2(0.0, sign(p.y));
            float2 normal = arc > 0.001 ? sign(p) * corner / max(arc, 0.001) : face;

            // The convex face expands detail about its centre. Taper the
            // magnification towards the outline, where the shoulder takes over.
            float regular = smoothstep(0.045, 0.12, tint);
            float radial = length(p / max(halfSize, float2(0.01)));
            float facePower = mix(0.31, 0.16, smoothstep(0.18, 0.90, radial)) * (1.0 - 0.27 * regular);
            float bevel = clamp(shortSide * 0.34, 0.25 * dp, 22.0 * dp);
            float shoulder = 1.0 - smoothstep(0.0, bevel, edge);
            float2 bent = pixel - p * facePower - normal * (bevel * 0.78 * shoulder);
            half4 glass = sampleScene(bent);
            if (shoulder > 0.001) {
                float2 spread = normal * (0.15 + 2.3 * shoulder) * dp;
                float2 across = float2(-spread.y, spread.x) * 0.65;
                half4 scattered = sampleScene(bent - spread) + sampleScene(bent + spread)
                                + sampleScene(bent - across) + sampleScene(bent + across);
                glass = mix(glass, 0.25 * scattered, 0.56 * shoulder);
            }
            float luminance = dot(glass.rgb, half3(0.213, 0.715, 0.072)) / max(glass.a, 0.001);
            float opposing = surface.g < 0.5 ? luminance : 1.0 - luminance;
            float adaptive = smoothstep(0.35, 0.95, opposing) * glass.a
                           * mix(0.04, 0.40, regular);
            glass = mix(glass, half4(surface.rgb, 1.0), tint + (1.0 - tint) * adaptive);

            // Neutral reflections follow the curvature. The cool or warm
            // colour seen through the material comes from the sampled scene.
            float facing = dot(normal, lighting);
            float key = max(0.0, facing), bounce = max(0.0, -facing);
            float lip = 1.0 - smoothstep(0.18 * dp, 1.22 * dp, edge);
            float sheen = exp(-3.6 * edge / bevel);
            float innerShade = shoulder * (1.0 - sheen) * (0.08 + 0.18 * bounce);
            glass = mix(glass, half4(0.0, 0.0, 0.0, 1.0), innerShade);
            float reflection = lip * (0.09 + 0.34 * key + 0.22 * bounce)
                + sheen * (0.035 + 0.47 * key * key + 0.17 * bounce * bounce);
            glass = mix(glass, half4(1.0), clamp(reflection, 0.0, 1.0));
            return glass;
        }
        """;
    private const string Refraction = BackdropInput + DirectSample + Optics + "half4 main(float2 p) { return refractPanel(p); }";

    // A render effect receives the live launcher render node as its backdrop. Preserve
    // premultiplied alpha so the system's separate wallpaper layer shows through it.
    private const string MaskToCard = """
        half4 main(float2 p) {
            float2 halfSize = panel.zw * 0.5;
            float r = min(cornerRadius, min(halfSize.x, halfSize.y));
            float2 q = abs(p - panel.xy - halfSize) - halfSize + r;
            float edge = length(max(q, float2(0.0))) + min(max(q.x, q.y), 0.0) - r;
            if (edge >= 0.5) return backdrop.eval(p);
            return mix(refractPanel(p), backdrop.eval(p), smoothstep(-0.5, 0.5, edge));
        }
        """;

    private void SetOptics(RuntimeShader shader, float x, float y, float width, float height, float radius, Color surface, float tint)
    {
        shader.SetFloatUniform("panel", x, y, width, height);
        shader.SetFloatUniform("cornerRadius", radius);
        shader.SetFloatUniform("dp", density);
        shader.SetFloatUniform("tint", tint);
        shader.SetColorUniform("surface", surface);
        float dx = -.62f + lightX * .48f - .42f * ((x + width * .5f) / Math.Max(1, owner.Width) - .5f);
        float dy = -.78f + lightY * .48f - .42f * ((y + height * .5f) / Math.Max(1, owner.Height) - .5f);
        float length = MathF.Sqrt(dx * dx + dy * dy);
        shader.SetFloatUniform("lighting", dx / length, dy / length);
    }

    private void BindWallpaper(RuntimeShader shader)
    {
        if (wallpaper is not null)
        {
            using var paper = new BitmapShader(wallpaper, Shader.TileMode.Clamp!, Shader.TileMode.Clamp!)
            {
                FilterMode = (int)BitmapShaderFilterMode.Linear
            };
            int width = owner.Width, height = owner.Height;
            float scale = Math.Max(width / (float)wallpaper.Width, height / (float)wallpaper.Height);
            using var crop = new Matrix();
            crop.SetScale(scale, scale);
            crop.PostTranslate((width - wallpaper.Width * scale) / 2, (height - wallpaper.Height * scale) / 2);
            paper.SetLocalMatrix(crop);
            shader.SetInputShader("wallpaper", paper);
        }
    }

    private readonly View owner;
    private readonly Color baseColor;
    private readonly Drawable? backdrop;
    private readonly bool light;
    private readonly float density;
    private readonly List<Panel> panels = [];
    private readonly Rect visible = new();
    private readonly Point anchor = new(), location = new();
    private readonly Paint paint = new(PaintFlags.AntiAlias | PaintFlags.FilterBitmap);
    private readonly RuntimeShader? lens;
    private readonly FrameTracker tracker;
    private ViewTreeObserver? observer;
    private Bitmap? texture, wallpaper;
    private BitmapShader? sample;
    private int textureWidth, textureHeight;
    private int wallpaperDim;
    private bool wallpaperVisible;
    private int alpha;
    private float lightX, lightY;
    // Small controls transmit more of their backdrop. Give larger cards and
    // sheets enough neutral body to keep their foreground text readable.
    private float GlassTint(float height)
    {
        float weight = Math.Clamp((height / density - 60f) / 52f, 0f, 1f);
        return light ? .045f + .105f * weight : .035f + .085f * weight;
    }
    private int materialVersion;

    public void SetTilt(float x, float y)
    {
        if (lightX == x && lightY == y) return;
        lightX = x;
        lightY = y;
        materialVersion++;
        InvalidateSelf();
    }

    public LiquidGlass(View owner, Palette palette, Drawable? backdrop = null)
    {
        this.owner = owner;
        baseColor = palette.Base;
        this.backdrop = backdrop;
        light = palette.Light;
        alpha = 255;
        density = owner.Resources!.DisplayMetrics!.Density;
        tracker = new FrameTracker(this);
        try
        {
            lens = new RuntimeShader(Refraction);
            lens.SetFloatUniform("dp", density);
        }
        catch (Java.Lang.IllegalArgumentException e)
        {
            Android.Util.Log.Warn("LauncherGlass", e.Message ?? "Could not compile the glass shader.");
            lens?.Dispose();
            lens = null;
        }
        owner.ViewAttachedToWindow += (_, _) => StartTracking();
        owner.ViewDetachedFromWindow += (_, _) => StopTracking();
        if (owner.IsAttachedToWindow)
            StartTracking();
    }

    public void SetWallpaper(Bitmap? image, int dim, bool visible)
    {
        if (ReferenceEquals(wallpaper, image) && wallpaperDim == dim && wallpaperVisible == visible)
            return;
        wallpaper = image;
        wallpaperDim = dim;
        wallpaperVisible = visible;
        materialVersion++;
        textureWidth = 0;
        InvalidateSelf();
    }

    public void AddPanel(View view, float cornerDp = 22, Color? surface = null, NotificationGroup.StackDepth? stack = null,
        bool persistent = false) => panels.Add(new Panel(view, cornerDp * density, surface, stack, persistent));

    // A panel in a separate window still uses this scene's wallpaper, material
    // settings and optics. Its controls stay sharp above the filtered home scene.
    public IDisposable? AddFloatingPanel(View view, float cornerDp, Color? surface)
    {
        if (lens is null || !owner.IsHardwareAccelerated) return null;
        var floating = new FloatingPanel(this, view, cornerDp * density, surface ?? baseColor);
        view.ViewTreeObserver!.AddOnPreDrawListener(floating);
        if (owner.ViewTreeObserver is { IsAlive: true } sceneObserver && !sceneObserver.Equals(view.ViewTreeObserver))
            sceneObserver.AddOnPreDrawListener(floating);
        return floating;
    }

    public void AddRecycledPanel(View view, float cornerDp, Color? surface = null)
    {
        view.ViewAttachedToWindow += (_, _) => AddPanel(view, cornerDp, surface);
        view.ViewDetachedFromWindow += (_, _) =>
        {
            if (panels.RemoveAll(panel => ReferenceEquals(panel.View, view)) > 0)
                InvalidateSelf();
        };
    }

    public void ClearPanels(bool keepPersistent = false)
    {
        if (keepPersistent)
            panels.RemoveAll(panel => !panel.Persistent);
        else
            panels.Clear();
        InvalidateSelf();
    }

    private void StartTracking()
    {
        observer = owner.ViewTreeObserver;
        if (observer?.IsAlive == true)
            observer.AddOnPreDrawListener(tracker);
    }

    private void StopTracking()
    {
        if (observer?.IsAlive == true)
            observer.RemoveOnPreDrawListener(tracker);
        observer = null;
    }

    private void TrackPanels()
    {
        if (panels.Count == 0 || !owner.GetGlobalVisibleRect(visible, anchor))
            return;
        bool changed = false;
        foreach (var panel in panels)
        {
            if (!panel.View.IsShown || !panel.View.GetGlobalVisibleRect(visible, location))
            {
                changed |= panel.Shown;
                panel.Shown = false;
                continue;
            }
            visible.Offset(-anchor.X, -anchor.Y);
            int x = location.X - anchor.X, y = location.Y - anchor.Y;
            int width = panel.View.Width, height = panel.View.Height;
            float reveal = panel.Stack?.Reveal ?? 0;
            if (panel.Shown && panel.X == x && panel.Y == y && panel.Width == width
                && panel.Height == height && panel.Reveal == reveal && panel.Clip.Equals(visible))
                continue;
            panel.Shown = true;
            panel.X = x;
            panel.Y = y;
            panel.Width = width;
            panel.Height = height;
            panel.Reveal = reveal;
            panel.Clip.Set(visible);
            changed = true;
        }
        if (changed)
            InvalidateSelf();
    }

    public override void Draw(Canvas canvas)
    {
        int width = Bounds.Width(), height = Bounds.Height();
        if (width <= 0 || height <= 0 || !panels.Any(panel => panel.Shown))
            return;
        if (lens is not null && canvas.IsHardwareAccelerated && (texture is null || width != textureWidth || height != textureHeight))
            BuildTexture(width, height);
        foreach (var panel in panels)
        {
            if (!panel.Shown)
                continue;
            int save = canvas.Save();
            canvas.ClipRect(panel.Clip);
            float frontHeight = panel.Height;
            Color surface = panel.Surface ?? baseColor;
            float tint = panel.Surface.HasValue ? .40f : GlassTint(panel.Height);
            if (panel.Reveal > 0 && panel.Stack is { } stack)
            {
                frontHeight -= stack.Step * stack.Layers * panel.Reveal;
                Color backing = AccentGlowDrawable.Blend(surface, light ? Color.White : new Color(111, 134, 158), .19f);
                for (int layer = stack.Layers; layer >= 1; layer--)
                {
                    float inset = (2 + 4 * layer) * density;
                    float offset = stack.Step * layer * panel.Reveal;
                    DrawPanel(canvas, panel.X + inset, panel.Y + offset, panel.Width - 2 * inset, frontHeight,
                        panel.Radius, backing, tint);
                }
            }
            DrawPanel(canvas, panel.X, panel.Y, panel.Width, frontHeight, panel.Radius, surface, tint);
            canvas.RestoreToCount(save);
        }
    }

    private void DrawPanel(Canvas canvas, float x, float y, float width, float height, float radius, Color surface, float tint)
    {
        if (width <= 0 || height <= 0)
            return;
        if (canvas.IsHardwareAccelerated && lens is not null)
        {
            SetOptics(lens, x, y, width, height, radius, surface, tint);
            paint.SetShader(lens);
            paint.Color = Color.White;
            paint.Alpha = alpha;
        }
        else
        {
            paint.SetShader(null);
            paint.Color = surface;
            paint.Alpha = (int)(alpha * (.15f + tint));
        }
        canvas.DrawRoundRect(x, y, x + width, y + height, radius, radius, paint);
        if (!canvas.IsHardwareAccelerated || lens is null)
        {
            float line = Math.Min(density, Math.Min(width, height) * .5f);
            float inset = line * .5f;
            float r = Math.Max(0, radius - inset);
            paint.Color = light ? Color.DarkGray : Color.White;
            paint.Alpha = alpha / 4;
            paint.StrokeWidth = line;
            paint.SetStyle(Paint.Style.Stroke);
            canvas.DrawRoundRect(x + inset, y + inset, x + width - inset, y + height - inset, r, r, paint);
            paint.SetStyle(Paint.Style.Fill);
        }
    }

    private void BuildTexture(int width, int height)
    {
        // Share one lightly downsampled background across all groups on the page.
        float scale = Math.Min(1, 680f / Math.Max(width, height));
        bool resizeSampler = width != textureWidth || height != textureHeight || sample is null;
        textureWidth = width;
        textureHeight = height;
        int bitmapWidth = Math.Max(1, (int)(width * scale));
        int bitmapHeight = Math.Max(1, (int)(height * scale));
        if (texture is null || texture.Width != bitmapWidth || texture.Height != bitmapHeight)
            texture = Bitmap.CreateBitmap(bitmapWidth, bitmapHeight, Bitmap.Config.Argb8888!)!;
        using var canvas = new Canvas(texture);
        using var ink = new Paint(PaintFlags.AntiAlias | PaintFlags.FilterBitmap);
        canvas.Scale(texture.Width / (float)width, texture.Height / (float)height);
        if (wallpaperVisible && wallpaper is null)
            canvas.DrawColor(Color.Transparent, PorterDuff.Mode.Clear!);
        else
            canvas.DrawColor(baseColor);
        if (wallpaper is { } image)
        {
            float zoom = Math.Max(width / (float)image.Width, height / (float)image.Height);
            float dx = (image.Width * zoom - width) / 2, dy = (image.Height * zoom - height) / 2;
            using var crop = new RectF(-dx, -dy, width + dx, height + dy);
            canvas.DrawBitmap(image, null, crop, ink);
            canvas.DrawColor(new Color(baseColor.R, baseColor.G, baseColor.B, (byte)(255 * wallpaperDim / 100)));
        }
        backdrop?.Draw(canvas);
        if (lens is null || !resizeSampler)
            return;
        sample = new BitmapShader(texture, Shader.TileMode.Clamp!, Shader.TileMode.Clamp!)
        {
            FilterMode = (int)BitmapShaderFilterMode.Linear
        };
        using var map = new Matrix();
        map.SetScale(width / (float)texture.Width, height / (float)texture.Height);
        sample.SetLocalMatrix(map);
        lens.SetInputShader("backdrop", sample);

    }

    public override void SetAlpha(int value) { alpha = value; InvalidateSelf(); }
    public override void SetColorFilter(ColorFilter? filter) => paint.SetColorFilter(filter);
    public override int Opacity => (int)Format.Translucent;

    private sealed class FrameTracker(LiquidGlass glass) : Java.Lang.Object, ViewTreeObserver.IOnPreDrawListener
    {
        public bool OnPreDraw()
        {
            glass.TrackPanels();
            return true;
        }
    }

    private sealed class FloatingPanel(LiquidGlass glass, View card, float radius, Color surface)
        : Java.Lang.Object, ViewTreeObserver.IOnPreDrawListener
    {
        private readonly int[] sourceOrigin = new int[2], cardOrigin = new int[2];
        private readonly Rect bounds = new();
        private int lastWidth, lastHeight, version = -1;
        private bool failed, applied;
        private RuntimeShader? shader;
        private Bitmap? sampledWallpaper;
        private readonly Drawable? fallback = card.Background;

        public bool OnPreDraw()
        {
            var source = glass.owner;
            if (failed || !source.IsHardwareAccelerated || !card.IsAttachedToWindow || card.Width <= 0 || card.Height <= 0) return true;
            source.GetLocationOnScreen(sourceOrigin);
            card.GetLocationOnScreen(cardOrigin);
            int x = cardOrigin[0] - sourceOrigin[0], y = cardOrigin[1] - sourceOrigin[1];
            if (bounds.Left == x && bounds.Top == y && bounds.Width() == card.Width && bounds.Height() == card.Height &&
                lastWidth == source.Width && lastHeight == source.Height && version == glass.materialVersion) return true;
            bounds.Set(x, y, x + card.Width, y + card.Height);
            bool resized = lastWidth != source.Width || lastHeight != source.Height;
            lastWidth = source.Width;
            lastHeight = source.Height;
            version = glass.materialVersion;
            try
            {
                bool wallpaperChanged = !ReferenceEquals(sampledWallpaper, glass.wallpaper);
                if (shader is null || (sampledWallpaper is null) != (glass.wallpaper is null))
                {
                    shader?.Dispose();
                    string sampler = glass.wallpaper is null ? DirectSample : WallpaperSample;
                    shader = new RuntimeShader(BackdropInput + sampler + Optics + MaskToCard);
                }
                if (resized || wallpaperChanged) glass.BindWallpaper(shader);
                sampledWallpaper = glass.wallpaper;
                glass.SetOptics(shader, x, y, card.Width, card.Height, radius, surface, glass.GlassTint(card.Height));
                using var effect = RenderEffect.CreateRuntimeShaderEffect(shader, "backdrop");
                source.SetRenderEffect(effect);
                if (!applied)
                {
                    var clear = new GradientDrawable();
                    clear.SetColor(Color.Transparent);
                    clear.SetCornerRadius(radius);
                    card.Background = clear;
                    applied = true;
                }
            }
            catch (Java.Lang.IllegalArgumentException e)
            {
                failed = true;
                Restore();
                Android.Util.Log.Warn("LauncherGlass", e.Message ?? "Floating glass unavailable.");
            }
            return true;
        }

        protected override void Dispose(bool disposing)
        {
            if (disposing)
            {
                if (card.ViewTreeObserver is { IsAlive: true } observer) observer.RemoveOnPreDrawListener(this);
                if (glass.owner.ViewTreeObserver is { IsAlive: true } sceneObserver) sceneObserver.RemoveOnPreDrawListener(this);
                Restore();
                shader?.Dispose();
                bounds.Dispose();
            }
            base.Dispose(disposing);
        }

        private void Restore()
        {
            if (!applied) return;
            applied = false;
            glass.owner.SetRenderEffect(null);
            card.Background = fallback;
        }
    }

    private sealed class Panel(View view, float radius, Color? surface, NotificationGroup.StackDepth? stack, bool persistent)
    {
        public View View { get; } = view;
        public float Radius { get; } = radius;
        public Color? Surface { get; } = surface;
        public NotificationGroup.StackDepth? Stack { get; } = stack;
        public bool Persistent { get; } = persistent;
        public Rect Clip { get; } = new();
        public bool Shown { get; set; }
        public int X { get; set; }
        public int Y { get; set; }
        public int Width { get; set; }
        public int Height { get; set; }
        public float Reveal { get; set; }
    }
}
