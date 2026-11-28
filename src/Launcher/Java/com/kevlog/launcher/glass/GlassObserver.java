package com.kevlog.launcher.glass;

import android.view.View;
import android.view.ViewTreeObserver;

/** Keeps registration and removal on the exact native tree that dispatches the frame. */
public final class GlassObserver implements ViewTreeObserver.OnPreDrawListener, View.OnAttachStateChangeListener {
    private final View view;
    private Runnable update;
    private ViewTreeObserver tree;

    public GlassObserver(View view, Runnable update) {
        this.view = view;
        this.update = update;
        view.addOnAttachStateChangeListener(this);
        if (view.isAttachedToWindow()) onViewAttachedToWindow(view);
    }

    @Override public void onViewAttachedToWindow(View view) {
        if (tree != null || update == null) return;
        tree = view.getViewTreeObserver();
        tree.addOnPreDrawListener(this);
    }

    @Override public void onViewDetachedFromWindow(View view) {
        if (tree != null && tree.isAlive()) tree.removeOnPreDrawListener(this);
        tree = null;
    }

    @Override public boolean onPreDraw() {
        if (tree != null && update != null) update.run();
        return true;
    }

    public void release() {
        // A traversal may already hold a copy of the old observer list.
        update = null;
        onViewDetachedFromWindow(view);
        view.removeOnAttachStateChangeListener(this);
    }
}
