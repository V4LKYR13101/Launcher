"""Render the production LiquidGlass SkSL on synthetic images. Test dependencies: skia-python, NumPy."""
from pathlib import Path
import re

import numpy as np
import skia


WIDTH, HEIGHT = 368, 232
LEFT, TOP, PANEL_WIDTH, PANEL_HEIGHT, RADIUS = 64, 32, 240, 176, 32
RGBA, PREMUL = skia.ColorType.kRGBA_8888_ColorType, skia.AlphaType.kPremul_AlphaType
X, Y = np.meshgrid(np.arange(WIDTH) + .5, np.arange(HEIGHT) + .5)
QX = abs(X - (LEFT + PANEL_WIDTH / 2)) - (PANEL_WIDTH / 2 - RADIUS)
QY = abs(Y - (TOP + PANEL_HEIGHT / 2)) - (PANEL_HEIGHT / 2 - RADIUS)
DISTANCE = np.hypot(np.maximum(QX, 0), np.maximum(QY, 0)) + np.minimum(np.maximum(QX, QY), 0) - RADIUS
INSIDE, OUTSIDE = DISTANCE < -1.5, DISTANCE > 1.5  # Exclude the independently anti-aliased boundary.
CENTRE = (slice(92, 149), slice(155, 214))
LIGHT = (-.62, -.78)


def effects():
    file = Path(__file__).resolve().parents[1] / "src/Launcher/UI/LiquidGlass.cs"
    code = file.read_text(encoding="utf-8-sig")

    def literal(name):
        match = re.search(r'private const string ' + name + r' = (?:"""(.*?)"""|"([^"]*)");', code, re.S)
        if not match:
            raise ValueError(f"Cannot find shader source {name}")
        return next(part for part in match.groups() if part is not None)

    def compile_shader(sampler, main):
        blur = literal("BlurLive") if sampler in ("LiveSample", "WallpaperSample") else ""
        return skia.RuntimeEffect.MakeForShader(literal("BackdropInput") + blur + literal(sampler) + literal("Optics") + main)

    return {
        "page": compile_shader("DirectSample", "half4 main(float2 p) { return refractPanel(p); }"),
        "floating": compile_shader("DirectSample", literal("MaskToCard")),
        "live": compile_shader("LiveSample", literal("MaskToCard")),
        "wallpaper": compile_shader("WallpaperSample", literal("MaskToCard")),
        "page_backdrop": skia.RuntimeEffect.MakeForShader(literal("PageBackdrop")),
        "wallpaper_backdrop": skia.RuntimeEffect.MakeForShader(literal("WallpaperBackdrop")),
    }


def solid(rgba):
    return np.full((HEIGHT, WIDTH, 4), rgba, dtype=np.uint8)


def shader_image(pixels):
    return skia.Image.fromarray(pixels, colorType=RGBA, alphaType=PREMUL)


def check_backdrops(shaders):
    def draw(builder):
        target = skia.Surface.MakeRaster(skia.ImageInfo.Make(WIDTH, HEIGHT, RGBA, PREMUL))
        target.getCanvas().drawPaint(skia.Paint(Shader=builder.makeShader()))
        return target.makeImageSnapshot().toarray(colorType=RGBA, alphaType=PREMUL)

    pixels = solid((180, 90, 60, 255))
    pixels[:, WIDTH // 2:, :3] = (96, 44, 200)
    wallpaper = skia.RuntimeShaderBuilder(shaders["wallpaper_backdrop"])
    wallpaper.setChild("image", shader_image(pixels).makeShader())
    wallpaper.setUniform("shade", [0., 0., 0., .5])
    wallpaper.setUniform("preview", [0., 0., float(WIDTH), float(HEIGHT // 2)])
    result = draw(wallpaper)
    assert np.array_equal(result[:HEIGHT // 2], pixels[:HEIGHT // 2])
    assert np.abs(result[HEIGHT // 2:, :, :3] - pixels[HEIGHT // 2:, :, :3] * .5).max() <= 1

    page = skia.RuntimeShaderBuilder(shaders["page_backdrop"])
    page.setUniform("size", [float(WIDTH), float(HEIGHT)])
    for base in (.03, .94):
        page.setUniform("base", [base, base, base, 1.])
        result = draw(page)
        assert np.ptp(result[:, :, 0]) >= 25
        assert (result[:, :, 0] == result[:, :, 2]).all()
        assert (result[:, :, 3] == 255).all()


def render(shaders, mode, pixels, tint, surface_color, light=LIGHT, wallpaper=None,
           geometry=(LEFT, TOP, PANEL_WIDTH, PANEL_HEIGHT, RADIUS), fill_opacity=0.):
    # A page draws translucent panels over its scene. A floating render effect replaces
    # each node pixel, leaving the Android compositor to put wallpaper underneath it.
    destination = skia.Surface.MakeRaster(skia.ImageInfo.Make(WIDTH, HEIGHT, RGBA, PREMUL))
    canvas = destination.getCanvas()
    image = shader_image(pixels)
    builder = skia.RuntimeShaderBuilder(shaders[mode])
    linear = skia.SamplingOptions(skia.FilterMode.kLinear)
    builder.setChild("backdrop", image.makeShader(linear))
    if wallpaper is not None:
        builder.setChild("wallpaper", shader_image(wallpaper).makeShader(linear))
    left, top, width, height, radius = geometry
    for name, value in {"panel": [float(left), float(top), float(width), float(height)],
                        "cornerRadius": float(radius), "dp": 1., "surface": [surface_color] * 3 + [1.],
                        "scenePosition": [(left + width / 2) / WIDTH, (top + height / 2) / HEIGHT],
                        "appearance": [1., 1., 1.], "fillColour": [1., 0., 0., 1.],
                        "fillOpacity": fill_opacity, "tint": tint, "lighting": list(light)}.items():
        builder.setUniform(name, value)
    paint = skia.Paint(Shader=builder.makeShader(), AntiAlias=True)
    if mode == "page":
        canvas.drawImage(image, 0, 0)
        canvas.drawRoundRect(skia.Rect.MakeXYWH(left, top, width, height), radius, radius, paint)
    else:
        canvas.drawPaint(paint)
    return destination.makeImageSnapshot().toarray(colorType=RGBA, alphaType=PREMUL).astype(float)


def agree(actual, expected, mask, description):
    difference = np.abs(actual[mask] - expected[mask]).max()
    assert difference <= 2, f"{description}: {difference:.1f}/255 pixel mismatch"


def line_y(x, shift):
    return 74 + .45 * (x - LEFT) + shift


def ridge(image, background, x, shift):
    y = Y[:, x]
    window = abs(y - line_y(x + .5, shift)) <= 30
    strength = np.maximum(0, image[:, x, :3].mean(axis=1) - background[:, x, :3].mean(axis=1))[window]
    assert strength.sum() > 120, "The diagonal disappeared"
    return np.average(y[window], weights=strength)


def check_material(shaders, name, tint, surface):
    def draw(mode, data, **kw):
        return render(shaders, mode, data, tint, surface, **kw)

    black, white, clear = solid((0, 0, 0, 255)), solid((255, 255, 255, 255)), solid((0, 0, 0, 0))
    for mode in ("page", "live", "wallpaper"):
        backdrop = {"wallpaper": black} if mode == "wallpaper" else {}
        levels = [draw(mode, black, fill_opacity=p, **backdrop) for p in (0., .3, 1.)]
        reds = [image[CENTRE][:, :, 0].mean() for image in levels]
        assert reds[2] > 225 and abs(reds[1] - (.7 * reds[0] + .3 * reds[2])) < 2, (mode, reds)
        agree(levels[0], levels[2], OUTSIDE, "Custom fill stays inside glass")
        rim = (DISTANCE < -1) & (DISTANCE > -4)
        assert levels[2][rim, 1].max() > levels[2][CENTRE][:, :, 1].mean() + 15, "Opaque fill lost highlights"
    dark, bright = draw("floating", black), draw("floating", white)
    if surface < .5:
        assert bright[CENTRE][:, :, 1].mean() > .65 * 255, f"{name}: bright wallpaper over-darkened"
    bars = black.copy()
    bars[:, :, :3] = (255 * ((X.astype(int) // 3) % 2))[:, :, None]
    response = (draw("floating", bars)[CENTRE][:, :, 1] - dark[CENTRE][:, :, 1]) / (
        bright[CENTRE][:, :, 1] - dark[CENTRE][:, :, 1])
    # Magnification shifts the bars' phase. Quantiles compare their actual troughs and
    # crests in each row, separating optical blur from a legitimate spatial shift.
    troughs, crests = np.percentile(response, (15, 85), axis=1)
    modulation = (crests - troughs).mean()
    assert modulation > .65, f"{name}: quiet-centre stripe contrast {modulation:.2f}"

    # The page sampler receives an already-filtered image. Live Android controls
    # behind a floating window are softened by the shader itself. Check the
    # entire face well away from the optical rim.
    live = draw("live", bars)
    live_contrast = np.std(live[CENTRE][:, :, 1]) / np.std(draw("floating", bars)[CENTRE][:, :, 1])
    assert live_contrast < .77, f"{name}: full-face live blur failed to soften fine detail ({live_contrast:.2f})"
    broad = black.copy()
    broad[:, :, :3] = (255 * ((X.astype(int) // 24) % 2))[:, :, None]
    broad_contrast = np.std(draw("live", broad)[CENTRE][:, :, 1]) / np.std(draw("floating", broad)[CENTRE][:, :, 1])
    assert broad_contrast > .84, f"{name}: broad shapes were washed out ({broad_contrast:.2f})"
    agree(live, bars, OUTSIDE, "Live blur clipped to the floating card")

    partial = solid((21, 12, 43, 78))
    positions, central_ridges = [], []
    # At shift -8 the diagonal passes through the optical centre (184, 120).
    for shift in (-8, 0, 13):
        diagonal = black.copy()
        diagonal[abs(Y - line_y(X, shift)) < 2.5, :3] = 255
        floating = draw("floating", diagonal)
        agree(draw("page", diagonal), floating, INSIDE, "Opaque page vs floating")
        agree(floating, diagonal, OUTSIDE, "Outside floating mask")
        for foreground in (clear, partial):
            merged = np.rint(foreground + (1 - foreground[:, :, 3:] / 255) * diagonal).astype(np.uint8)
            photo = draw("wallpaper", foreground, wallpaper=diagonal)
            agree(photo, draw("floating", merged), INSIDE, "Readable wallpaper and foreground order")
            agree(photo, foreground, OUTSIDE, "Outside readable wallpaper mask")
        positions.append(ridge(floating, dark, LEFT + 2, shift))
        middle = int(LEFT + PANEL_WIDTH / 2)
        central_ridges.append((ridge(diagonal, black, middle, shift), ridge(floating, dark, middle, shift)))
    bend = positions[1] - line_y(LEFT + 2.5, 0)
    assert bend >= 3, f"{name}: expected the left shoulder to sample inward; ridge shift {bend:.2f}px"
    centre_drift = central_ridges[0][1] - central_ridges[0][0]
    assert abs(centre_drift) < .8, f"{name}: feature at optical centre drifted {centre_drift:.2f}px"
    source_y, rendered_y = central_ridges[2]
    middle_y = TOP + PANEL_HEIGHT / 2
    apparent_scale = (rendered_y - middle_y) / (source_y - middle_y)
    assert 1.09 < apparent_scale < 1.36, f"{name}: apparent magnification {apparent_scale:.2f}x"
    # Track a wallpaper feature well inside a wide modal, away from the bevel.
    wide = (0, 0, 360, 232, 24)
    stripe = black.copy()
    stripe[:, 116:123, :3] = 255
    profile = (draw("floating", stripe, geometry=wide) - draw("floating", black, geometry=wide))[116, :, 1]
    offset = np.average(X[116], weights=np.maximum(profile, 0)) - 119.5
    assert -32 < offset < -16, f"{name}: modal displaced interior feature by {offset:.1f}px"
    movement = positions[2] - positions[1]
    assert 12.5 < movement < 19.8, f"{name}: refracted ridge moved {movement:.2f}px for a 13px source shift"

    # Refraction and scattering can sample both sides of an alpha edge.
    alpha_scene = partial.copy()
    alpha_scene[((X + Y) % 17) < 8] = (0, 0, 0, 0)
    alpha_scene[((X - Y) % 28) < 5] = (145, 0, 12, 145)
    node = draw("floating", alpha_scene)
    assert np.all(node[:, :, :3] <= node[:, :, 3:] + 1), f"{name}: invalid premultiplied output"
    over = node + alpha_scene * (1 - node[:, :, 3:] / 255)
    agree(draw("page", alpha_scene), over, INSIDE, "Page source-over")
    agree(node, alpha_scene, OUTSIDE, "Original translucent pixels")

    # The lens produces subtle colour separation inside and stronger dispersion at the bevel.
    contrast = draw("floating", bars)
    separation = np.abs(contrast[:, :, 2] - contrast[:, :, 1])
    shoulder_pixels = (DISTANCE < -1) & (DISTANCE > -7)
    assert np.percentile(separation[shoulder_pixels], 90) > 12, f"{name}: missing edge dispersion"
    centre_split = np.percentile(separation[CENTRE], 90)
    assert 2 < centre_split < np.percentile(separation[shoulder_pixels], 90), f"{name}: centre dispersion {centre_split:.1f}"

    unlit = draw("floating", clear)
    opacity = unlit[CENTRE][:, :, 3].mean() / 255
    assert tint < opacity < tint + .18, f"{name}: clear-scene centre opacity {opacity:.3f}"
    rim = (DISTANCE < -1.5) & (DISTANCE > -5)
    assert unlit[rim][:, 3].max() > opacity * 255 + 10, f"{name}: rim vanished on a transparent backdrop"
    wall = solid((86, 86, 86, 255))
    lit = draw("floating", wall)
    assert np.ptp(lit[rim][:, :3], axis=1).max() <= 12, f"{name}: excessive colour cast on a neutral wall"
    delta = lit[:, :, 1] - draw("floating", wall, light=(.62, .78))[:, :, 1]
    top = delta[TOP:TOP + 3, 124:242].mean()
    bottom = delta[TOP + PANEL_HEIGHT - 3:TOP + PANEL_HEIGHT, 124:242].mean()
    assert top * bottom < 0 and min(abs(top), abs(bottom)) > 2, f"{name}: edge lighting {top:.1f}/{bottom:.1f}"
    assert np.abs(delta[CENTRE]).max() <= 8, f"{name}: lighting flooded the centre"
    # A finite reflected source varies along the flat side.
    straight = slice(LEFT + RADIUS + 4, LEFT + PANEL_WIDTH - RADIUS - 4)
    top_span = np.ptp(np.percentile(lit[TOP:TOP + 3, straight, 1].mean(axis=0), (10, 90)))
    assert top_span > 40, f"{name}: straight upper edge is uniform ({top_span:.1f}/255)"
    # On a flat backdrop the shaded shoulder should not have a bright inner
    # stripe, including where the right and bottom edges meet.
    lower_right = (X > LEFT + PANEL_WIDTH / 2) & (Y > TOP + PANEL_HEIGHT / 2)
    shoulder = lower_right & (DISTANCE < -3) & (DISTANCE > -14)
    inner_peak = lit[shoulder, 1].max() - lit[CENTRE][:, :, 1].mean()
    assert inner_peak <= 2, f"{name}: bright stripe inside the shaded bevel ({inner_peak:.1f}/255)"

    # Evaluate the same surface at the size of a phone control. With a uniform,
    # theme-matched backdrop the centre should remain quiet in both themes.
    tone = round(surface * 255)
    compact = draw("floating", solid((tone, tone, tone, 255)), geometry=(100, 70, 124, 48, 24))
    profile = compact[70:73, 126:198, 1].mean(axis=0)
    compact_span = np.ptp(np.percentile(profile, (10, 90)))
    assert compact_span > 7, f"{name}: compact flat edge vanished ({compact_span:.1f}/255)"
    body_lift = compact[94, 162, 1] - tone
    if surface < .5:
        assert 6 <= body_lift <= 38, f"{name}: dark card face lift {body_lift:.0f}/255"
    else:
        assert abs(body_lift) <= 9, f"{name}: pale backdrop washed out"
    print(f"{name}: centre modulation {modulation:.2f}, opacity {opacity:.3f}, "
          f"off-axis magnification {apparent_scale:.2f}x, shoulder bend {bend:.1f}px, "
          f"moving ridge {movement:.1f}px, rim lighting delta {top:.0f}/{bottom:.0f}, "
          f"straight-edge range {top_span:.0f}, inner shoulder peak {inner_peak:.0f}, "
          f"compact edge range {compact_span:.0f}/255.")


if __name__ == "__main__":
    compiled = effects()
    check_backdrops(compiled)
    for material, tint, surface in (("dark clear", .025, .04), ("dark regular", .075, .04),
                                    ("light clear", .035, .94), ("light regular", .09, .94)):
        check_material(compiled, material, tint, surface)
