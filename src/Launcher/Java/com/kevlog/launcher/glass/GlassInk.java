package com.kevlog.launcher.glass;

import android.appwidget.AppWidgetHostView;
import android.content.res.ColorStateList;
import android.graphics.Color;
import android.graphics.Paint;
import android.graphics.drawable.Drawable;
import android.graphics.drawable.GradientDrawable;
import android.view.View;
import android.view.ViewGroup;
import android.view.ViewParent;
import android.widget.TextView;
import java.util.Collections;
import java.util.Set;
import java.util.WeakHashMap;

/** Text contrast belongs to the glass surface. All registration runs on the UI thread. */
public final class GlassInk {
    private GlassInk() {}

    private static final Set<View> surfaces = Collections.newSetFromMap(new WeakHashMap<>());
    private static final int DARK = 0xb0000000;
    private static final int LIGHT = 0x68ffffff;
    private static final WeakHashMap<TextView, int[]> captions = new WeakHashMap<>();
    private static final Set<TextView> accentedLabels = Collections.newSetFromMap(new WeakHashMap<>());

    public static void accented(TextView label, boolean enabled) {
        if (enabled) accentedLabels.add(label);
        else if (!accentedLabels.remove(label)) return;
        apply(label, onGlass(label));
    }

    public static void caption(TextView label, int glassColor) {
        captions.put(label, new int[]{label.getCurrentTextColor(), glassColor});
    }

    // Labels can be appended after an attached sheet has been populated.
    private static final View.OnAttachStateChangeListener labelListener = new View.OnAttachStateChangeListener() {
        @Override public void onViewAttachedToWindow(View view) {
            apply((TextView) view, onGlass(view));
        }
        @Override public void onViewDetachedFromWindow(View view) {}
    };
    private static final View.OnAttachStateChangeListener surfaceListener = new View.OnAttachStateChangeListener() {
        @Override public void onViewAttachedToWindow(View view) {
            view.removeOnAttachStateChangeListener(this);
            if (surfaces.contains(view)) visit(view, true);
        }
        @Override public void onViewDetachedFromWindow(View view) {}
    };

    public static void watch(TextView label) {
        label.addOnAttachStateChangeListener(labelListener);
    }

    public static void stylePaint(Paint paint, View view, float canvasScale) {
        if (canvasScale <= 0 || !onGlass(view)) {
            paint.clearShadowLayer();
            return;
        }
        float dp = view.getResources().getDisplayMetrics().density / canvasScale;
        paint.setShadowLayer(1.1f * dp, 0, .35f * dp, shadowFor(paint.getColor()));
    }

    public static void setSurface(View view, boolean enabled) {
        if (enabled) {
            if (!surfaces.add(view)) return;
            if (view.isAttachedToWindow()) visit(view, true);
            else view.addOnAttachStateChangeListener(surfaceListener);
        } else if (surfaces.remove(view)) {
            view.removeOnAttachStateChangeListener(surfaceListener);
            if (view.isAttachedToWindow()) visit(view, onGlass(view));
        }
    }

    private static boolean onGlass(View view) {
        while (view != null) {
            if (surfaces.contains(view)) return true;
            ViewParent parent = view.getParent();
            view = parent instanceof View ? (View) parent : null;
        }
        return false;
    }

    private static void visit(View view, boolean glass) {
        if (view instanceof AppWidgetHostView) return;
        glass |= surfaces.contains(view);
        if (view instanceof TextView) {
            apply((TextView) view, glass);
        } else if (view instanceof ViewGroup) {
            ViewGroup group = (ViewGroup) view;
            for (int i = 0, n = group.getChildCount(); i < n; i++) visit(group.getChildAt(i), glass);
        }
    }

    private static void apply(TextView label, boolean glass) {
        int[] tones = captions.get(label);
        if (tones != null) {
            int tone = tones[glass ? 1 : 0];
            if (tone != label.getCurrentTextColor()) label.setTextColor(tone);
        }
        int previous = label.getShadowColor();
        if (glass && accentedLabels.contains(label)) {
            float dp = label.getResources().getDisplayMetrics().density;
            label.setShadowLayer(1.35f * dp, 0, 0, Color.luminance(label.getCurrentTextColor()) > .179f ? Color.BLACK : Color.WHITE);
            return;
        }
        if (previous == Color.BLACK || previous == Color.WHITE) label.setShadowLayer(0, 0, 0, Color.TRANSPARENT);
        if (!glass || hasSolidFill(label)) {
            if (previous == DARK || previous == LIGHT) label.setShadowLayer(0, 0, 0, Color.TRANSPARENT);
            return;
        }
        // A sub-letter-width edge stays close to the strokes even over a busy photo.
        int ink = shadowFor(label.getCurrentTextColor());
        if (previous == ink) return;
        float dp = label.getResources().getDisplayMetrics().density;
        label.setShadowLayer(1.1f * dp, 0, .35f * dp, ink);
    }

    private static int shadowFor(int foreground) {
        return Color.luminance(foreground) > 0.18f ? DARK : LIGHT;
    }

    private static boolean hasSolidFill(TextView label) {
        Drawable background = label.getBackground();
        if (background == null) return false;
        ColorStateList fill = label.getBackgroundTintList();
        if (fill == null && background instanceof GradientDrawable) fill = ((GradientDrawable) background).getColor();
        return fill != null && Color.alpha(fill.getColorForState(label.getDrawableState(), fill.getDefaultColor())) >= 224;
    }
}
