using System.Runtime.Versioning;
using Com.Kevlog.Launcher.Glass;
using Android.Graphics;
using Android.Graphics.Drawables;
using Android.Views;

namespace LauncherApp.UI;

[SupportedOSPlatform("android33.0")]
internal sealed class LiquidGlass : Drawable
{
    private const string BackdropInput = "uniform shader backdrop;";
    // Page cards share the gallery's prefiltered texture. A dialog can also
    // refract live text and icons, which have to be softened at composition time.
    private const string DirectSample = "half4 sampleScene(float2 p, float spread) { return backdrop.eval(p); }";
    private const string BlurLive = """
        half4 softScene(float2 p, float spread) {
            float2 u = float2(0.87, 0.5) * spread;
            float2 v = float2(-u.y, u.x);
            return backdrop.eval(p) * 0.28 + 0.18 * (backdrop.eval(p + u) + backdrop.eval(p - u)
                + backdrop.eval(p + v) + backdrop.eval(p - v));
        }
        """;
    private const string LiveSample = "half4 sampleScene(float2 p, float spread) { return softScene(p, spread); }";
    private const string WallpaperSample = """
        uniform shader wallpaper;
        half4 sampleScene(float2 p, float spread) {
            half4 home = softScene(p, spread);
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
            float2 uv = p / max(halfSize, float2(0.01));
            float radial = length(uv);
            float facePower = mix(0.31, 0.16, smoothstep(0.18, 0.90, radial)) * (1.0 - 0.27 * regular);
            float bevel = clamp(shortSide * 0.34, 0.25 * dp, 22.0 * dp);
            float shoulder = 1.0 - smoothstep(0.0, bevel, edge);
            // A large sheet should still line up with the surrounding photo.
            // Limit how far its face can pull a feature away from its position.
            float2 displacement = p * facePower;
            displacement *= min(1.0, (12.0 * dp) / max(length(displacement), 0.001));
            float2 bent = pixel - displacement - normal * (bevel * 0.78 * shoulder);
            half4 glass = sampleScene(bent, dp * (1.8 + regular + 0.7 * shoulder));
            float luminance = dot(glass.rgb, half3(0.213, 0.715, 0.072)) / max(glass.a, 0.001);
            float opposing = surface.g < 0.5 ? luminance : 1.0 - luminance;
            float adaptive = smoothstep(0.35, 0.95, opposing) * glass.a
                           * mix(0.04, 0.22, regular);
            glass = mix(glass, half4(surface.rgb, 1.0), tint + (1.0 - tint) * adaptive);
            // Diffuse light reaches the whole face. Lift deep shadows more than
            // midtones, and leave headroom for the specular highlight at the rim.
            float incidence = clamp(0.5 + 0.35 * dot(uv, lighting), 0.0, 1.0);
            float shadow = 1.0 - smoothstep(0.02, 0.65, luminance);
            float scatter = mix(0.055, 0.13, regular) * (0.38 + incidence) * shadow;
            glass = mix(glass, half4(1.0), scatter);
            if (edge >= max(max(bevel, 0.42 * shortSide), 1.35 * dp)) return glass;

            // Reflect a finite strip of light in the curved surface. Position
            // along the tangent matters even on a card's straight sides.
            float2 tangent = float2(-normal.y, normal.x);
            float along = dot(uv, tangent);
            float lightAlong = dot(lighting, tangent);
            float facing = dot(normal, lighting);
            float key = smoothstep(-0.12, 0.96, facing);
            float opposite = smoothstep(-0.12, 0.96, -facing);
            float window = 1.0 - smoothstep(0.04, 0.81, abs(along - 0.66 * lightAlong));
            float returnWindow = 1.0 - smoothstep(0.02, 0.72, abs(along + 0.64 * lightAlong));
            float depth = edge / bevel;
            float lip = 1.0 - smoothstep(0.12 * dp, 1.35 * dp, edge);
            float shoulderLight = 1.0 - smoothstep(0.0, 0.52, depth);
            float faceCurve = 1.0 - smoothstep(0.0, 0.42 * shortSide, edge);
            float roll = smoothstep(0.035, 0.24, depth) * (1.0 - smoothstep(0.29, 1.0, depth));

            // Keep the reflected light on the outer lip of the shaded bevel.
            float shade = roll * (0.045 + 0.10 * opposite + 0.05 * key * (1.0 - window))
                        + faceCurve * faceCurve * 0.055 * opposite * (1.0 - returnWindow);
            glass = mix(glass, half4(0.0, 0.0, 0.0, 1.0), shade);
            float reflection = lip * (0.025 + 0.22 * key * window + 0.16 * opposite * returnWindow)
                + shoulderLight * shoulderLight * (0.012 + key * (0.04 + 0.30 * window))
                + faceCurve * faceCurve * 0.095 * key * window;
            glass = mix(glass, half4(1.0), clamp(reflection, 0.0, 1.0));
            return glass;
        }
        """;
    private const string Refraction = BackdropInput + DirectSample + Optics + "half4 main(float2 p) { return refractPanel(p); }";

    // On solid-colour pages the environment belongs to the page. A scrolling
    // card refracts the same stationary light field visible in the page gutters.
    private const string PageBackdrop = """
        uniform float2 size;
        layout(color) uniform half4 base;
        half4 main(float2 p) {
            float2 uv = p / max(size, float2(1.0));
            float sweep = uv.x * 0.70 + uv.y - 0.22 * uv.x * uv.x;
            float band = smoothstep(0.15, 0.48, sweep) * (1.0 - smoothstep(0.48, 0.57, sweep));
            float second = smoothstep(0.80, 1.15, sweep) * (1.0 - smoothstep(1.15, 1.27, sweep));
            float mid = 1.0 - smoothstep(0.0, 0.9, length(uv - float2(0.08, 0.24)));
            float strength = 0.14 * band + 0.095 * second + 0.044 * mid;
            return half4(mix(base.rgb, half3(base.g < 0.5 ? 1.0 : 0.0), strength), 1.0);
        }
        """;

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
        // A run of app tiles normally shares the same material and shape.
        bool pageShader = ReferenceEquals(shader, lens);
        if (!pageShader || radius != lastRadius) shader.SetFloatUniform("cornerRadius", radius);
        if (!pageShader || tint != lastTint) shader.SetFloatUniform("tint", tint);
        if (!pageShader || surface != lastSurface) shader.SetColorUniform("surface", surface);
        if (pageShader) (lastRadius, lastTint, lastSurface) = (radius, tint, surface);
        float dx = -.62f + lightX * .48f - .42f * ((x + width * .5f) / Math.Max(1, textureWidth) - .5f);
        float dy = -.78f + lightY * .48f - .42f * ((y + height * .5f) / Math.Max(1, textureHeight) - .5f);
        float length = MathF.Sqrt(dx * dx + dy * dy);
        shader.SetFloatUniform("lighting", dx / length, dy / length);
    }

    private void BindWallpaper(RuntimeShader shader) =>
        shader.SetInputShader("wallpaper", sceneSample!);

    private readonly View owner;
    private readonly Color baseColor;
    private readonly RectF crop = new();
    private readonly Rect previewBounds = new();
    private View? preview;
    private readonly bool light;
    private readonly float density;
    private readonly List<Panel> panels = [];
    private readonly Rect visible = new();
    private readonly Point anchor = new(), location = new();
    private readonly Paint paint = new(PaintFlags.AntiAlias | PaintFlags.FilterBitmap);
    private readonly RuntimeShader? lens;
    private float lastRadius = -1, lastTint = -1;
    private Color? lastSurface;
    private readonly RuntimeShader? pageLight;
    private readonly List<FloatingPanel> floatingPanels = [];
    private GlassObserver? tracker;
    private Bitmap? wallpaper;
    private Bitmap? photoGeometry;
    private Color? backgroundColour;
    private float zoom = 1, positionX = .5f, positionY = .5f;
    private bool HasOwnedBackdrop => wallpaper is not null || backgroundColour.HasValue;
    private Shader? sceneSample;
    private View? wallpaperHost;
    private int textureWidth, textureHeight;
    private int hostWidth, hostHeight, hostLeft, hostTop;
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

    private readonly int[]? windowPositions;
    public LiquidGlass(View owner, Palette palette, bool pageLighting = false, bool separateWindow = false)
    {
        this.owner = owner;
        windowPositions = separateWindow ? new int[2] : null;
        baseColor = palette.Base;
        light = palette.Light;
        alpha = 255;
        density = owner.Resources!.DisplayMetrics!.Density;
        try
        {
            lens = new RuntimeShader(Refraction);
            lens.SetFloatUniform("dp", density);
            if (pageLighting)
            {
                pageLight = new RuntimeShader(PageBackdrop);
                pageLight.SetColorUniform("base", baseColor);
            }
        }
        catch (Java.Lang.IllegalArgumentException e)
        {
            Android.Util.Log.Warn("LauncherGlass", e.Message ?? "Could not compile the glass shader.");
            lens?.Dispose();
            lens = null;
        }
    }

    public void SetWallpaper(Bitmap? image, int dim, bool visible, View? host = null,
        float zoom = 1, float positionX = .5f, float positionY = .5f, Color? colour = null, Bitmap? original = null)
    {
        if (ReferenceEquals(wallpaper, image) && ReferenceEquals(host, wallpaperHost) && wallpaperDim == dim && wallpaperVisible == visible
            && this.zoom == zoom && this.positionX == positionX && this.positionY == positionY && backgroundColour == colour
            && ReferenceEquals(photoGeometry, original))
            return;
        wallpaper = image;
        photoGeometry = original;
        backgroundColour = colour;
        this.zoom = zoom;
        this.positionX = positionX;
        this.positionY = positionY;
        wallpaperHost = host;
        wallpaperDim = dim;
        wallpaperVisible = visible;
        materialVersion++;
        textureWidth = 0;
        InvalidateSelf();
    }

    public void AddPanel(View view, float cornerDp = 22, Color? surface = null, NotificationGroup.StackDepth? stack = null,
        bool persistent = false)
    {
        tracker ??= new GlassObserver(owner, new Java.Lang.Runnable(TrackPanels));
        GlassInk.SetSurface(view, true);
        panels.Add(new Panel(view, cornerDp * density, surface, stack, persistent));
    }

    // A panel in a separate window still uses this scene's wallpaper, material
    // settings and optics. Its controls stay sharp above the filtered home scene.
    public IDisposable? AddFloatingPanel(View view, float cornerDp, Color? surface)
    {
        if (lens is null || !owner.IsHardwareAccelerated) return null;
        var floating = new FloatingPanel(this, view, cornerDp * density, surface ?? baseColor);
        floatingPanels.Add(floating);
        floating.Observe();
        return floating;
    }

    public void AddRecycledPanel(View view, float cornerDp, Color? surface = null, NotificationGroup.StackDepth? stack = null)
    {
        if (view.IsAttachedToWindow) AddPanel(view, cornerDp, surface, stack);
        view.ViewAttachedToWindow += (_, _) => AddPanel(view, cornerDp, surface, stack);
        view.ViewDetachedFromWindow += (_, _) =>
        {
            if (panels.RemoveAll(panel => ReferenceEquals(panel.View, view)) > 0)
            {
                GlassInk.SetSurface(view, false);
                InvalidateSelf();
            }
        };
    }

    public void ClearPanels(bool keepPersistent = false)
    {
        foreach (var panel in panels)
            if (!keepPersistent || !panel.Persistent) GlassInk.SetSurface(panel.View, false);
        if (keepPersistent)
            panels.RemoveAll(panel => !panel.Persistent);
        else
            panels.Clear();
        InvalidateSelf();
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
            panel.Clipped = visible.Left > x || visible.Top > y || visible.Right < x + width || visible.Bottom < y + height;
            changed = true;
        }
        if (changed)
            InvalidateSelf();
    }

    public override void Draw(Canvas canvas)
    {
        int width = Bounds.Width(), height = Bounds.Height();
        if (width <= 0 || height <= 0)
            return;
        if (canvas.IsHardwareAccelerated && lens is not null)
        {
            PrepareScene(width, height);
            if (pageLight is not null && ReferenceEquals(sceneSample, pageLight))
            {
                paint.Color = Color.White;
                paint.Alpha = alpha;
                paint.SetShader(pageLight);
                canvas.DrawRect(Bounds, paint);
            }
        }
        foreach (var panel in panels)
        {
            if (!panel.Shown)
                continue;
            int save = 0;
            if (panel.Clipped)
            {
                save = canvas.Save();
                canvas.ClipRect(panel.Clip);
            }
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
            if (panel.Clipped) canvas.RestoreToCount(save);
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

    private const string WallpaperBackdrop = """
        uniform shader image;
        layout(color) uniform half4 shade;
        uniform float4 preview;
        half4 main(float2 p) {
            half4 paper = image.eval(p);
            if (p.x >= preview.x && p.y >= preview.y && p.x < preview.z && p.y < preview.w) return paper;
            return mix(paper, half4(shade.rgb, 1.0), shade.a);
        }
        """;

    public void SetPreview(View view) => preview = view;

    // Each page and all its cards reference the activity's one decoded bitmap.
    // Only the crop and shade change as the viewport or wallpaper mode changes.
    private void PrepareScene(int width, int height)
    {
        int w = wallpaperHost?.Width ?? width, h = wallpaperHost?.Height ?? height;
        int x = wallpaperHost is null ? 0 : owner.Left, y = wallpaperHost is null ? 0 : owner.Top;
        if (windowPositions is not null && wallpaperHost is not null)
        {
            owner.GetLocationOnScreen(windowPositions);
            x = windowPositions[0];
            y = windowPositions[1];
            wallpaperHost.GetLocationOnScreen(windowPositions);
            x -= windowPositions[0];
            y -= windowPositions[1];
        }
        bool regionChanged = false;
        if (preview is { IsLaidOut: true } area && owner is ViewGroup group)
        {
            visible.Set(0, 0, area.Width, area.Height);
            group.OffsetDescendantRectToMyCoords(area, visible);
            if (!visible.Equals(previewBounds))
            {
                previewBounds.Set(visible);
                regionChanged = true;
            }
        }
        if (sceneSample is not null && width == textureWidth && height == textureHeight &&
            w == hostWidth && h == hostHeight && x == hostLeft && y == hostTop && !regionChanged) return;
        textureWidth = width;
        textureHeight = height;
        hostWidth = w;
        hostHeight = h;
        hostLeft = x;
        hostTop = y;
        if (!ReferenceEquals(sceneSample, pageLight)) sceneSample?.Dispose();
        if (HasOwnedBackdrop)
        {
            var sampler = new RuntimeShader(WallpaperBackdrop);
            if (wallpaper is { } image)
            {
                using var paper = new BitmapShader(image, Shader.TileMode.Clamp!, Shader.TileMode.Clamp!)
                    { FilterMode = (int)BitmapShaderFilterMode.Linear };
                LauncherWallpaperDrawable.Crop(crop, photoGeometry ?? image, Math.Max(1, w), Math.Max(1, h), -x, -y, zoom, positionX, positionY);
                using var map = new Matrix();
                map.SetScale(crop.Width() / image.Width, crop.Height() / image.Height);
                map.PostTranslate(crop.Left, crop.Top);
                paper.SetLocalMatrix(map);
                sampler.SetInputShader("image", paper);
            }
            else
            {
                var color = backgroundColour!.Value;
                using var solid = new LinearGradient(0, 0, 1, 0, color, color, Shader.TileMode.Clamp!);
                sampler.SetInputShader("image", solid);
            }
            sampler.SetColorUniform("shade", new Color(baseColor.R, baseColor.G, baseColor.B, (byte)(255 * wallpaperDim / 100)));
            sampler.SetFloatUniform("preview", previewBounds.Left, previewBounds.Top, previewBounds.Right, previewBounds.Bottom);
            sceneSample = sampler;
        }
        else if (!wallpaperVisible && pageLight is not null)
        {
            pageLight.SetFloatUniform("size", width, height);
            sceneSample = pageLight;
        }
        else
        {
            var color = wallpaperVisible ? Color.Transparent : baseColor;
            sceneSample = new LinearGradient(0, 0, 1, 0, color, color, Shader.TileMode.Clamp!);
        }
        lens!.SetInputShader("backdrop", sceneSample);
        materialVersion++;
    }

    public override void SetAlpha(int value) { alpha = value; InvalidateSelf(); }
    public override void SetColorFilter(ColorFilter? filter) => paint.SetColorFilter(filter);
    public override int Opacity => (int)Format.Translucent;

    private sealed class FloatingPanel(LiquidGlass glass, View card, float radius, Color surface) : IDisposable
    {
        private GlassObserver? cardObserver, sourceObserver;
        internal void Observe()
        {
            var update = new Java.Lang.Runnable(Update);
            cardObserver = new GlassObserver(card, update);
            if (!Equals(card.ViewTreeObserver, glass.owner.ViewTreeObserver))
                sourceObserver = new GlassObserver(glass.owner, update);
        }

        private readonly int[] sourceOrigin = new int[2], cardOrigin = new int[2];
        private readonly Rect bounds = new();
        private int lastWidth, lastHeight, version = -1;
        private bool failed, applied;
        private RuntimeShader? shader;
        private bool sampledBackdrop;
        private readonly Drawable? fallback = card.Background;

        private void Update()
        {
            var source = glass.owner;
            if (failed || glass.floatingPanels.LastOrDefault() != this || !source.IsHardwareAccelerated || !card.IsAttachedToWindow || card.Width <= 0 || card.Height <= 0) return;
            glass.PrepareScene(source.Width, source.Height);
            source.GetLocationOnScreen(sourceOrigin);
            card.GetLocationOnScreen(cardOrigin);
            int x = cardOrigin[0] - sourceOrigin[0], y = cardOrigin[1] - sourceOrigin[1];
            if (bounds.Left == x && bounds.Top == y && bounds.Width() == card.Width && bounds.Height() == card.Height &&
                lastWidth == source.Width && lastHeight == source.Height && version == glass.materialVersion) return;
            bounds.Set(x, y, x + card.Width, y + card.Height);
            lastWidth = source.Width;
            lastHeight = source.Height;
            version = glass.materialVersion;
            try
            {
                if (shader is null || sampledBackdrop != glass.HasOwnedBackdrop)
                {
                    shader?.Dispose();
                    string sampler = glass.HasOwnedBackdrop ? WallpaperSample : LiveSample;
                    shader = new RuntimeShader(BackdropInput + BlurLive + sampler + Optics + MaskToCard);
                    shader.SetFloatUniform("dp", glass.density);
                }
                if (glass.HasOwnedBackdrop) glass.BindWallpaper(shader);
                sampledBackdrop = glass.HasOwnedBackdrop;
                glass.SetOptics(shader, x, y, card.Width, card.Height, radius, surface, glass.GlassTint(card.Height));
                using var effect = RenderEffect.CreateRuntimeShaderEffect(shader, "backdrop");
                source.SetRenderEffect(effect);
                if (!applied)
                {
                    var clear = new GradientDrawable();
                    clear.SetColor(Color.Transparent);
                    clear.SetCornerRadius(radius);
                    card.Background = clear;
                    GlassInk.SetSurface(card, true);
                    applied = true;
                }
            }
            catch (Java.Lang.IllegalArgumentException e)
            {
                failed = true;
                Restore();
                glass.floatingPanels.Remove(this);
                Android.Util.Log.Warn("LauncherGlass", e.Message ?? "Floating glass unavailable.");
            }
            return;
        }

        public void Dispose()
        {
            cardObserver?.Release();
            sourceObserver?.Release();
            cardObserver?.Dispose();
            sourceObserver?.Dispose();
            Restore();
            glass.floatingPanels.Remove(this);
            shader?.Dispose();
            bounds.Dispose();
        }

        private void Restore()
        {
            if (!applied) return;
            GlassInk.SetSurface(card, false);
            applied = false;
            if (glass.floatingPanels.LastOrDefault() == this)
            {
                glass.owner.SetRenderEffect(null);
                glass.materialVersion++;
                glass.owner.Invalidate();
            }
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
        public bool Clipped { get; set; }
        public int X { get; set; }
        public int Y { get; set; }
        public int Width { get; set; }
        public int Height { get; set; }
        public float Reveal { get; set; }
    }
}
