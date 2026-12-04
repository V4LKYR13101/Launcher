using System.Runtime.Versioning;
using Com.Kevlog.Launcher.Glass;
using Android.Graphics;
using Android.Graphics.Drawables;
using Android.Views;
using Launcher.Core;

namespace LauncherApp.UI;

[SupportedOSPlatform("android33.0")]
internal sealed class LiquidGlass : Drawable
{
    private const string BackdropInput = "uniform shader backdrop; uniform float extraBlur;";
    // Page cards share the gallery's prefiltered texture. A dialog can also
    // refract live text and icons, which have to be softened at composition time.
    private const string DirectSample = """
        half4 sampleScene(float2 p, float spread) {
            half4 centre = backdrop.eval(p);
            if (extraBlur <= 0.0) return centre;
            float2 offset = float2(extraBlur, 0.0);
            return centre * 0.4 + (backdrop.eval(p + offset) + backdrop.eval(p - offset)
                + backdrop.eval(p + offset.yx) + backdrop.eval(p - offset.yx)) * 0.15;
        }
        """;
    private const string BlurLive = """
        half4 softScene(float2 p, float spread) {
            float2 u = float2(spread, 0.0), v = u.yx;
            return backdrop.eval(p) * 0.25
                + (backdrop.eval(p + u) + backdrop.eval(p - u)
                + backdrop.eval(p + v) + backdrop.eval(p - v)) * 0.125
                + (backdrop.eval(p + u + v) + backdrop.eval(p + u - v)
                + backdrop.eval(p - u + v) + backdrop.eval(p - u - v)) * 0.0625;
        }
        """;
    private const string LiveSample = "half4 sampleScene(float2 p, float spread) { return softScene(p, spread); }";
    private const string WallpaperSample = """
        uniform shader wallpaper;
        half4 sampleScene(float2 p, float spread) {
            half4 home = softScene(p, spread);
            half4 paper = wallpaper.eval(p);
            if (extraBlur > 0.0) {
                float2 offset = float2(extraBlur, 0.0);
                paper = paper * 0.4 + (wallpaper.eval(p + offset) + wallpaper.eval(p - offset)
                    + wallpaper.eval(p + offset.yx) + wallpaper.eval(p - offset.yx)) * 0.15;
            }
            return home + (1.0 - home.a) * paper;
        }
        """;
    private const string Optics = """
        uniform float4 panel;
        uniform float dp;
        uniform float tint;
        uniform float cornerRadius;
        uniform float appIcon;
        uniform float3 appearance;
        uniform float2 lighting;
        uniform float2 scenePosition;
        layout(color) uniform half4 surface;
        layout(color) uniform half4 fillColour;
        uniform float fillOpacity;

        half4 refractPanel(float2 pixel) {
            float2 halfSize = panel.zw * 0.5;
            float2 p = pixel - (panel.xy + halfSize);
            float shortSide = min(halfSize.x, halfSize.y);
            float radius = clamp(cornerRadius, 0.0, shortSide);
            float regular = smoothstep(0.035, 0.09, tint);
            float2 uv = p / max(halfSize, float2(0.01));
            float cardScale = smoothstep(220.0 * dp, 370.0 * dp, max(panel.z, panel.w))
                            * smoothstep(48.0 * dp, 112.0 * dp, 2.0 * shortSide);
            float bevel = appIcon > 0.5
                ? min(shortSide * 0.64, 32.0 * dp)
                : clamp(shortSide * mix(0.34, 0.68, cardScale), 0.25 * dp, mix(22.0, 80.0, cardScale) * dp);
            float bevelDepth = max(0.001, bevel * appearance.x);

            // Blend both depth and direction through the inner corner so a wide
            // bevel never jumps between its straight and rounded parts.
            float seam = min(shortSide, max(dp, 0.60 * bevelDepth));
            float2 q = abs(p) - halfSize + radius;
            float2 corner = max(q, float2(0.0));
            float arc = length(corner);
            float faceBlend = clamp(0.5 + 0.5 * (q.x - q.y) / seam, 0.0, 1.0);
            float flatDistance = mix(q.y, q.x, faceBlend) + seam * faceBlend * (1.0 - faceBlend);
            float cornerBlend = smoothstep(0.0, seam, arc);
            float edge = max(0.0, radius - mix(flatDistance, arc, cornerBlend));
            float faceX = smoothstep(0.0, 1.0, faceBlend);
            float2 face = float2(faceX, 1.0 - faceX);
            float2 direction = 2.0 * smoothstep(float2(-seam), float2(seam), p) - 1.0;
            float2 normal = direction * mix(face, corner / max(arc, 0.001), cornerBlend);
            normal /= max(length(normal), 0.65);

            // Give the longer axis more room to taper without bending the modal interior.
            float2 extraReach = clamp(halfSize / shortSide - 1.0, float2(0.0), float2(0.25));
            float bevelWidth = bevelDepth * (1.0 + dot(normal * normal, extraReach));
            float shoulder = 1.0 - smoothstep(0.0, bevelWidth, edge);
            float2 bend = normal * min(bevelDepth, mix(34.0, 44.0, cardScale) * dp * appearance.x)
                * shoulder * 0.95;
            float dome = 1.0 / (1.0 + 1.35 * dot(uv, uv));
            float faceDepth = min(shortSide * 0.25, 20.0 * dp);
            // Give each axis its own curvature so a long sheet still magnifies
            // detail along its length. An off-axis ray also moves the image at the centre.
            float2 axisDepth = mix(float2(faceDepth), min(halfSize * 0.36, float2(68.0 * dp)), cardScale);
            float2 faceBend = (uv * axisDepth + lighting * (3.5 * dp * cardScale)) * dome;
            float2 bent = pixel - faceBend - bend;
            float spread = extraBlur + dp * (1.05 + 0.40 * regular);
            // Split red and blue around the green midpoint. Reusing the two
            // transmitted samples bounds the cost when the live backdrop is blurred.
            float2 dispersion = 0.085 * faceBend + 0.095 * bend;
            dispersion *= min(1.0, (1.8 * dp) / max(length(dispersion), 0.001));
            dispersion *= appearance.y;
            half4 redRay = sampleScene(bent + 0.5 * dispersion, spread);
            half4 blueRay = sampleScene(bent - 0.5 * dispersion, spread);
            half4 glass = (redRay + blueRay) * 0.5;
            float coverage = min(redRay.a, blueRay.a);
            glass.r = mix(glass.r, redRay.r * glass.a / max(redRay.a, 0.001), coverage);
            glass.b = mix(glass.b, blueRay.b * glass.a / max(blueRay.a, 0.001), coverage);
            float luminance = dot(glass.rgb, half3(0.213, 0.715, 0.072)) / max(glass.a, 0.001);
            glass.rgb = clamp(mix(half3(luminance * glass.a), glass.rgb, 1.20), half3(0.0), half3(glass.a));
            float opposing = surface.g < 0.5 ? luminance : 1.0 - luminance;
            float adaptive = smoothstep(0.35, 0.95, opposing) * glass.a
                           * mix(0.035, 0.13, regular);
            float bodyTint = tint + (1.0 - tint) * 0.085 * cardScale * dome;
            glass = mix(glass, half4(surface.rgb, 1.0), clamp((bodyTint + (1.0 - bodyTint) * adaptive) * appearance.z, 0.0, 1.0));
            glass = mix(glass, half4(fillColour.rgb, 1.0), fillOpacity);
            // Diffuse light reaches the whole face. Lift deep shadows more than
            // midtones, and leave headroom for the specular highlight at the rim.
            float incidence = clamp(0.5 + 0.35 * dot(uv, lighting), 0.0, 1.0);
            float shadow = 1.0 - smoothstep(0.02, 0.65, luminance);
            float scatter = mix(0.037, 0.067, regular) * (0.38 + incidence) * shadow;
            // Broad reflected light and a subtle cool transmission are visible
            // even on an Android wallpaper the app cannot sample directly.
            float sweep = dot(uv, lighting) * 0.46 + dot(scenePosition, float2(0.72, 0.91));
            float reflectionBand = 1.0 - smoothstep(0.03, 0.64, abs(sweep - 0.78));
            glass.rgb *= mix(half3(1.0), half3(0.94, 0.98, 1.0), dome);
            float faceLight = (0.014 + 0.070 * reflectionBand) * dome;
            faceLight += cardScale * dome * (0.022 + 0.055 * reflectionBand);
            glass = mix(glass, half4(0.84, 0.93, 1.0, 1.0), scatter + faceLight);
            if (appearance.x <= 0.0 || edge >= max(max(bevelWidth, 0.42 * shortSide), 1.35 * dp)) return glass;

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
            float depth = edge / bevelWidth;
            float lip = 1.0 - smoothstep(0.18 * dp, 1.45 * dp, edge);
            float shoulderLight = 1.0 - smoothstep(0.0, 0.52, depth);
            float faceCurve = 1.0 - smoothstep(0.0, 0.42 * shortSide, edge);
            float roll = smoothstep(0.035, 0.24, depth) * (1.0 - smoothstep(0.29, 1.0, depth));

            // Keep the reflected light on the outer lip of the shaded bevel.
            float shade = roll * (0.045 + 0.10 * opposite + 0.05 * key * (1.0 - window))
                        + faceCurve * faceCurve * 0.055 * opposite * (1.0 - returnWindow);
            float edgeStrength = min(1.0, appearance.x);
            glass = mix(glass, half4(0.0, 0.0, 0.0, 1.0), shade * edgeStrength);
            float reflection = lip * (0.12 + 0.54 * key * window + 0.36 * opposite * returnWindow)
                + shoulderLight * shoulderLight * (0.008 + key * (0.025 + 0.23 * window))
                + faceCurve * faceCurve * 0.04 * key * window;
            glass = mix(glass, half4(1.0), clamp(reflection * edgeStrength, 0.0, 1.0));
            return glass;
        }
        """;
    private const string Refraction = BackdropInput + DirectSample + Optics + "half4 main(float2 p) { return refractPanel(p); }";

    // On solid-colour pages the environment belongs to the page. A scrolling
    // card refracts the same stationary light field visible in the page gutters.
    private const string PageBackdrop = """
        uniform float2 size;
        uniform float2 hostOffset;
        layout(color) uniform half4 base;
        half4 main(float2 p) {
            float2 uv = (p + hostOffset) / max(size, float2(1.0));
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

    private void SetOptics(RuntimeShader shader, float x, float y, float width, float height, float radius, Color surface, float tint, bool appIcon = false)
    {
        shader.SetFloatUniform("panel", x, y, width, height);
        // A run of app tiles normally shares the same material and shape.
        bool pageShader = ReferenceEquals(shader, lens);
        if (!pageShader || appIcon != lastAppIcon) shader.SetFloatUniform("appIcon", appIcon ? 1f : 0f);
        if (pageShader) lastAppIcon = appIcon;
        if (!pageShader || radius != lastRadius) shader.SetFloatUniform("cornerRadius", radius);
        if (!pageShader || tint != lastTint) shader.SetFloatUniform("tint", tint);
        if (!pageShader || surface != lastSurface) shader.SetColorUniform("surface", surface);
        if (pageShader) (lastRadius, lastTint, lastSurface) = (radius, tint, surface);
        float screenX = (hostLeft + x + width * .5f) / Math.Max(1, hostWidth);
        float screenY = (hostTop + y + height * .5f) / Math.Max(1, hostHeight);
        shader.SetFloatUniform("scenePosition", screenX, screenY);
        float dx = -.62f + lightX * .48f - .42f * (screenX - .5f);
        float dy = -.78f + lightY * .48f - .42f * (screenY - .5f);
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
    private readonly Point anchor = new();
    private readonly Paint paint = new(PaintFlags.AntiAlias | PaintFlags.FilterBitmap);
    private readonly RuntimeShader? lens;
    private GlassAppearance appearance;
    private Color? fillColour;
    private float lastRadius = -1, lastTint = -1;
    private Color? lastSurface;
    private bool? lastAppIcon;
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
        return light ? .035f + .055f * weight : .025f + .05f * weight;
    }
    private int materialVersion;

    private void SetAppearanceUniforms(RuntimeShader shader)
    {
        shader.SetColorUniform("fillColour", fillColour ?? Color.Black);
        shader.SetFloatUniform("fillOpacity", fillColour.HasValue ? appearance.BackgroundOpacity / 100f : 0f);
        shader.SetFloatUniform("appearance", appearance.EdgeDepth / 100f, appearance.ColourDistortion / 100f, appearance.BackgroundTint / 100f);
        shader.SetFloatUniform("extraBlur", density * 8f * appearance.InteriorBlur / GlassAppearance.MaxBlur);
    }

    public void SetAppearance(GlassAppearance value)
    {
        if (appearance == value) return;
        if (appearance.BackgroundColour != value.BackgroundColour)
            fillColour = value.BackgroundColour is { } hex ? Color.ParseColor(hex) : null;
        appearance = value;
        if (lens is not null) SetAppearanceUniforms(lens);
        materialVersion++;
        InvalidateSelf();
    }

    public void SetTilt(float x, float y)
    {
        if (lightX == x && lightY == y) return;
        lightX = x;
        lightY = y;
        materialVersion++;
        InvalidateSelf();
    }

    private readonly int[] windowPositions = new int[2];
    public LiquidGlass(View owner, Palette palette, bool pageLighting = false)
    {
        this.owner = owner;
        baseColor = palette.Base;
        light = palette.Light;
        alpha = 255;
        density = owner.Resources!.DisplayMetrics!.Density;
        appearance = palette.GlassAppearance;
        fillColour = appearance.BackgroundColour is { } hex ? Color.ParseColor(hex) : null;
        try
        {
            lens = new RuntimeShader(Refraction);
            lens.SetFloatUniform("dp", density);
            SetAppearanceUniforms(lens);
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
        bool persistent = false, bool appIcon = false)
    {
        tracker ??= new GlassObserver(owner, new Java.Lang.Runnable(TrackPanels));
        GlassInk.SetSurface(view, true);
        panels.Add(new Panel(view, cornerDp * density, surface, stack, persistent, appIcon));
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

    public void AddRecycledPanel(View view, float cornerDp, Color? surface = null, NotificationGroup.StackDepth? stack = null, bool appIcon = false)
    {
        if (view.IsAttachedToWindow) AddPanel(view, cornerDp, surface, stack, appIcon: appIcon);
        view.ViewAttachedToWindow += (_, _) => AddPanel(view, cornerDp, surface, stack, appIcon: appIcon);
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
        // A translated drawer can move against the wallpaper while every tile
        // retains its local bounds. Re-record the drawable on those frames too.
        bool changed = BackdropOrigin() != (hostLeft, hostTop);
        owner.GetLocationOnScreen(windowPositions);
        int ownerX = windowPositions[0], ownerY = windowPositions[1];
        foreach (var panel in panels)
        {
            if (!panel.View.IsShown || !panel.View.GetGlobalVisibleRect(visible))
            {
                changed |= panel.Shown;
                panel.Shown = false;
                continue;
            }
            visible.Offset(-anchor.X, -anchor.Y);
            panel.View.GetLocationOnScreen(windowPositions);
            int x = windowPositions[0] - ownerX, y = windowPositions[1] - ownerY;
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
            DrawPanel(canvas, panel.X, panel.Y, panel.Width, frontHeight, panel.Radius, surface, tint, panel.AppIcon);
            if (panel.Clipped) canvas.RestoreToCount(save);
        }
    }

    private void DrawPanel(Canvas canvas, float x, float y, float width, float height, float radius, Color surface, float tint, bool appIcon = false)
    {
        if (width <= 0 || height <= 0)
            return;
        if (canvas.IsHardwareAccelerated && lens is not null)
        {
            SetOptics(lens, x, y, width, height, radius, surface, tint, appIcon);
            paint.SetShader(lens);
            paint.Color = Color.White;
            paint.Alpha = alpha;
        }
        else
        {
            paint.SetShader(null);
            paint.Color = surface;
            paint.Alpha = (int)(alpha * Math.Min(1f, (.15f + tint) * appearance.BackgroundTint / 100f));
        }
        canvas.DrawRoundRect(x, y, x + width, y + height, radius, radius, paint);
        if (!canvas.IsHardwareAccelerated || lens is null)
        {
            if (fillColour is { } colour && appearance.BackgroundOpacity > 0)
            {
                paint.Color = colour;
                paint.Alpha = alpha * appearance.BackgroundOpacity / 100;
                canvas.DrawRoundRect(x, y, x + width, y + height, radius, radius, paint);
            }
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
        uniform float2 hostOffset;
        half4 main(float2 p) {
            half4 paper = image.eval(p + hostOffset);
            if (p.x >= preview.x && p.y >= preview.y && p.x < preview.z && p.y < preview.w) return paper;
            return mix(paper, half4(shade.rgb, 1.0), shade.a);
        }
        """;

    public void SetPreview(View view) => preview = view;

    private (int X, int Y) BackdropOrigin()
    {
        var host = wallpaperHost ?? owner.RootView;
        if (host is null || ReferenceEquals(owner, host)) return (0, 0);
        owner.GetLocationOnScreen(windowPositions);
        int x = windowPositions[0], y = windowPositions[1];
        host.GetLocationOnScreen(windowPositions);
        return (x - windowPositions[0], y - windowPositions[1]);
    }

    // Each page and all its cards reference the activity's one decoded bitmap.
    // Only the crop and shade change as the viewport or wallpaper mode changes.
    private void PrepareScene(int width, int height)
    {
        var host = wallpaperHost ?? owner.RootView;
        int w = host?.Width ?? width, h = host?.Height ?? height;
        var (x, y) = BackdropOrigin();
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
            w == hostWidth && h == hostHeight && !regionChanged)
        {
            if (x != hostLeft || y != hostTop)
            {
                hostLeft = x;
                hostTop = y;
                if (HasOwnedBackdrop && sceneSample is RuntimeShader photo)
                    photo.SetFloatUniform("hostOffset", x, y);
                else if (ReferenceEquals(sceneSample, pageLight))
                    pageLight?.SetFloatUniform("hostOffset", x, y);
                // RuntimeShader captures its child shader when it is bound.
                lens!.SetInputShader("backdrop", sceneSample);
                materialVersion++;
            }
            return;
        }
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
                LauncherWallpaperDrawable.Crop(crop, photoGeometry ?? image, Math.Max(1, w), Math.Max(1, h), 0, 0, zoom, positionX, positionY);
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
            sampler.SetFloatUniform("hostOffset", x, y);
            sampler.SetFloatUniform("preview", previewBounds.Left, previewBounds.Top, previewBounds.Right, previewBounds.Bottom);
            sceneSample = sampler;
        }
        else if (!wallpaperVisible && pageLight is not null)
        {
            pageLight.SetFloatUniform("size", w, h);
            pageLight.SetFloatUniform("hostOffset", x, y);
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
                glass.SetAppearanceUniforms(shader);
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

    private sealed class Panel(View view, float radius, Color? surface, NotificationGroup.StackDepth? stack, bool persistent, bool appIcon)
    {
        public View View { get; } = view;
        public float Radius { get; } = radius;
        public Color? Surface { get; } = surface;
        public NotificationGroup.StackDepth? Stack { get; } = stack;
        public bool Persistent { get; } = persistent;
        public bool AppIcon { get; } = appIcon;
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
