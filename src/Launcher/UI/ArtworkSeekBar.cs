using Android.Content;
using Android.Graphics;
using Android.OS;
using Android.Provider;
using Android.Views;
using Android.Widget;

namespace LauncherApp.UI;

internal sealed class ArtworkSeekBar : SeekBar
{
    private readonly Paint paint = new(PaintFlags.AntiAlias);
    private readonly Android.Graphics.Path wave = new();
    private readonly Color rail, remaining, gold, highlight, blush;
    private readonly float density;
    private float motionScale;
    private bool playing, visible;
    private long phaseStarted, heldTime;

    public long FlowTime => heldTime + (motionScale > 0 ? (long)((SystemClock.UptimeMillis() - phaseStarted) / motionScale) : 0);

    public ArtworkSeekBar(Context context, Color accent, Color ink, long flowTime) : base(context)
    {
        heldTime = flowTime;
        density = Resources!.DisplayMetrics!.Density;
        var hsv = new float[3];
        rail = accent;
        Color.ColorToHSV(accent, hsv);
        float saturation = hsv[1], hue = hsv[0];
        Color Tone(float shift, float s, float v) => Color.HSVToColor([(hue + shift + 360) % 360, s, v]);
        gold = Tone(8, saturation * .91f, saturation < .1f ? .72f : 1);
        highlight = Tone(22, saturation * .82f, 1);
        blush = Tone(-8, saturation * .43f, saturation < .1f ? .88f : 1);
        var tint = AccentGlowDrawable.Blend(ink, rail, .47f);
        remaining = new Color(tint.R, tint.G, tint.B, (byte)128);
    }

    public void SetPlaying(bool value)
    {
        playing = value;
        SyncMotion();
    }

    public override void OnVisibilityAggregated(bool isVisible)
    {
        base.OnVisibilityAggregated(isVisible);
        visible = isVisible;
        SyncMotion();
    }

    public override void OnWindowFocusChanged(bool hasWindowFocus)
    {
        base.OnWindowFocusChanged(hasWindowFocus);
        SyncMotion();
    }

    private void SyncMotion()
    {
        float scale = playing && visible && IsAttachedToWindow && HasWindowFocus
            ? Settings.Global.GetFloat(Context!.ContentResolver, Settings.Global.AnimatorDurationScale, 1f) : 0;
        if (scale == motionScale) return;
        long now = SystemClock.UptimeMillis();
        if (motionScale > 0) heldTime += (long)((now - phaseStarted) / motionScale);
        phaseStarted = now;
        motionScale = scale;
        Invalidate();
    }

    protected override void OnDraw(Canvas canvas)
    {
        float dp = density;
        float width = Width - PaddingLeft - PaddingRight;
        if (width <= 0) return;
        int save = canvas.Save();
        bool rtl = LayoutDirection == LayoutDirection.Rtl;
        canvas.Translate(rtl ? Width - PaddingRight : PaddingLeft, Height / 2f);
        if (rtl) canvas.Scale(-1, 1);
        float played = width * Progress / Math.Max(1, Max);
        float radius = 2.2f * dp;
        paint.Color = remaining;
        canvas.DrawRoundRect(0, -radius, width, radius, radius, radius, paint);
        if (played > 0)
        {
            float crest = .8f * Math.Min(19 * dp, played * .48f);
            long elapsed = FlowTime;
            float drift = MathF.Tau * (elapsed % 7800) / 7800f;
            DrawSwell(canvas, played, radius, crest, .52f, drift, Lift(2310, 0), gold);
            DrawSwell(canvas, played, radius, crest * .91f, .36f, drift + 2.1f, Lift(2090, 2.1f), highlight);
            DrawSwell(canvas, played, radius, crest * .82f, .67f, drift + 4.3f, Lift(2220, 4.3f), blush);
            paint.Color = rail;
            canvas.DrawRoundRect(0, -radius, played, radius, radius, radius, paint);
            if (motionScale > 0) PostInvalidateOnAnimation();

            float Lift(int periodMs, float offset) =>
                .5f + .5f * MathF.Sin(MathF.Tau * (elapsed % periodMs) / periodMs + offset);
        }
        if (Enabled)
        {
            paint.Color = new Color(rail.R, rail.G, rail.B, (byte)100);
            canvas.DrawCircle(played, 0, (Pressed ? 13 : 9) * dp, paint);
            paint.Color = Color.White;
            canvas.DrawCircle(played, 0, 6.8f * dp, paint);
            paint.Color = rail;
            canvas.DrawCircle(played, 0, 5.1f * dp, paint);
        }
        canvas.RestoreToCount(save);
    }

    private void DrawSwell(Canvas canvas, float width, float railRadius, float height, float centre, float phase, float lift, Color colour)
    {
        // The crest drifts while both ends stay pinned to the played rail.
        float shift = .13f * MathF.Sin(2 * phase) + .045f * MathF.Sin(3 * phase + .8f);
        float upperX = width * (centre + shift);
        // Measure visible height from the top edge of the rail painted over these layers.
        float top = -railRadius - height * (.35f + .65f * lift);
        float shoulder = .25f + .08f * MathF.Cos(2 * phase);
        wave.Rewind();
        wave.MoveTo(0, 0);
        wave.CubicTo(upperX * .46f, 0, upperX * (1 - shoulder), top, upperX, top);
        wave.CubicTo(upperX + (width - upperX) * shoulder, top, width - (width - upperX) * .48f, 0, width, 0);
        wave.Close();
        paint.Color = colour;
        paint.Alpha = 190;
        canvas.DrawPath(wave, paint);
    }
}
