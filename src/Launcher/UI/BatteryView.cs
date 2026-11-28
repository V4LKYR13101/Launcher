using Android.Animation;
using Android.Content;
using Android.Graphics;
using Android.Graphics.Drawables;
using Android.OS;
using Android.Provider;
using Android.Views;
using Android.Widget;

namespace LauncherApp.UI;

public sealed class BatteryView : FrameLayout
{
    private readonly View fill;
    private readonly Face face;
    private readonly GradientDrawable fillShape = new();
    private readonly Java.Lang.Runnable pulseFrame;
    private int level = -1;
    private bool charging, visible, pulsing;
    private long pulseStart;
    private float cycleMs;

    public BatteryView(Context context, Color accent, Color outline) : base(context)
    {
        fillShape.SetColor(accent);
        fill = new View(context) { Background = fillShape, PivotX = 0, ImportantForAccessibility = ImportantForAccessibility.No };
        face = new Face(context, outline) { ImportantForAccessibility = ImportantForAccessibility.No };
        AddView(fill);
        AddView(face);
        pulseFrame = new Java.Lang.Runnable(Pulse);
    }

    public void SetState(int percent, bool isCharging)
    {
        percent = Math.Clamp(percent, 0, 100);
        if (level == percent && charging == isCharging)
            return;
        if (level != percent)
        {
            if (level >= 0 && visible)
                fill.Animate()!.ScaleX(percent / 100f)!.SetDuration(350)!.Start();
            else
                fill.ScaleX = percent / 100f;
            level = percent;
        }
        ContentDescription = Localize(Resource.String.ui_battery_value_percent, percent) + (isCharging ? Localize(Resource.String.ui_charging) : "");
        if (charging != isCharging)
        {
            charging = isCharging;
            face.Charging = isCharging;
            face.Invalidate();
            SyncPulse();
        }
    }
    private void SyncPulse()
    {
        bool run = charging && visible && HasWindowFocus && IsAttachedToWindow;
        if (run == pulsing) return;
        if (run)
        {
            float scale = Settings.Global.GetFloat(Context!.ContentResolver, Settings.Global.AnimatorDurationScale, 1f);
            if (scale <= 0 || OperatingSystem.IsAndroidVersionAtLeast(26) && !ValueAnimator.AreAnimatorsEnabled())
                return;
            cycleMs = 2000f * scale;
            pulseStart = SystemClock.UptimeMillis();
            pulsing = true;
            Pulse();
            return;
        }
        pulsing = false;
        RemoveCallbacks(pulseFrame);
        fill.Alpha = 1;
    }
    private void Pulse()
    {
        if (!pulsing) return;
        // The tiny charging indicator needs only a few opacity samples per
        // breath. Android retains the fill and outline in separate render nodes.
        float phase = (SystemClock.UptimeMillis() - pulseStart) % cycleMs / cycleMs;
        fill.Alpha = .725f + .275f * MathF.Cos(2 * MathF.PI * phase);
        PostDelayed(pulseFrame, 80);
    }
    public override void OnVisibilityAggregated(bool isVisible)
    {
        base.OnVisibilityAggregated(isVisible);
        visible = isVisible;
        SyncPulse();
    }
    public override void OnWindowFocusChanged(bool hasWindowFocus)
    {
        base.OnWindowFocusChanged(hasWindowFocus);
        SyncPulse();
    }
    protected override void OnDetachedFromWindow()
    {
        visible = false;
        SyncPulse();
        fill.Animate()?.Cancel();
        base.OnDetachedFromWindow();
    }
    protected override void OnLayout(bool changed, int left, int top, int right, int bottom)
    {
        int w = right - left, h = bottom - top;
        if (changed)
            fillShape.SetCornerRadius(Math.Min(w / 28f, h / 16f));
        fill.Layout(3 * w / 28, h / 4, 22 * w / 28, 3 * h / 4);
        face.Layout(0, 0, w, h);
    }

    private sealed class Face(Context context, Color outline) : View(context)
    {
        public bool Charging { get; set; }

        protected override void OnDraw(Canvas canvas)
        {
            base.OnDraw(canvas);
            canvas.Save();
            canvas.Scale(Width / 28f, Height / 16f);
            using var paint = new Paint(PaintFlags.AntiAlias) { Color = outline, StrokeWidth = 1.2f };
            paint.SetStyle(Paint.Style.Stroke);
            canvas.DrawRoundRect(1, 2, 24, 14, 2, 2, paint);
            paint.SetStyle(Paint.Style.Fill);
            canvas.DrawRoundRect(25, 6, 27, 10, 1, 1, paint);
            if (Charging)
            {
                using var bolt = new Android.Graphics.Path();
                bolt.MoveTo(14, 1);
                bolt.LineTo(9, 8);
                bolt.LineTo(13, 8);
                bolt.LineTo(10, 15);
                bolt.LineTo(18, 6);
                bolt.LineTo(14, 6);
                bolt.Close();
                canvas.DrawPath(bolt, paint);
            }
            canvas.Restore();
        }
    }
}
