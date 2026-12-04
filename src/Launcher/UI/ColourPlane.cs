using Android.Content;
using Android.Graphics;
using Android.Graphics.Drawables;
using Android.OS;
using Android.Views;
using Android.Views.Accessibility;
using System.Runtime.Versioning;

namespace LauncherApp.UI;

[SupportedOSPlatform("android33.0")]
internal sealed class ColourPlane : View
{
    private readonly GradientDrawable spectrum = new();
    private readonly GradientDrawable shade = new(GradientDrawable.Orientation.TopBottom,
        [Color.Transparent.ToArgb(), Color.Black.ToArgb()]);
    private readonly Paint marker = new(PaintFlags.AntiAlias);
    private readonly float dp;
    private readonly float[] hsv = [0, 1, 1];
    public event System.Action? Picked;

    public ColourPlane(Context context) : base(context)
    {
        dp = Resources!.DisplayMetrics!.Density;
        Focusable = true;
        ContentDescription = Localize(Resource.String.glass_plane);
        spectrum.SetOrientation(GradientDrawable.Orientation.LeftRight);
        spectrum.SetCornerRadius(10 * dp);
        shade.SetCornerRadius(10 * dp);
        marker.SetStyle(Paint.Style.Stroke);
        SetColour(0, 1, 1);
    }

    public float Hue => hsv[0];
    public Color Colour => Color.HSVToColor(hsv);

    public void SetColour(float hue, float saturation, float brightness)
    {
        hsv[0] = hue;
        hsv[1] = saturation;
        hsv[2] = brightness;
        spectrum.SetColors([Color.White.ToArgb(), Color.HSVToColor([hue, 1, 1]).ToArgb()]);
        StateDescription = Localize(Resource.String.glass_plane_state, saturation, brightness);
        Invalidate();
    }

    public void PickHue(int hue)
    {
        SetColour(hue, hsv[1], hsv[2]);
        Picked?.Invoke();
    }

    private void PickPoint(float saturation, float brightness)
    {
        hsv[1] = Math.Clamp(saturation, 0, 1);
        hsv[2] = Math.Clamp(brightness, 0, 1);
        StateDescription = Localize(Resource.String.glass_plane_state, hsv[1], hsv[2]);
        Invalidate();
        Picked?.Invoke();
    }

    protected override void OnDraw(Canvas canvas)
    {
        base.OnDraw(canvas);
        spectrum.SetBounds(0, 0, Width, Height);
        shade.SetBounds(0, 0, Width, Height);
        spectrum.Draw(canvas);
        shade.Draw(canvas);
        float inset = 9 * dp;
        float x = Math.Clamp(Width * hsv[1], inset, Math.Max(inset, Width - inset));
        float y = Math.Clamp(Height * (1 - hsv[2]), inset, Math.Max(inset, Height - inset));
        marker.Color = Color.Black;
        marker.StrokeWidth = 4 * dp;
        canvas.DrawCircle(x, y, 7 * dp, marker);
        marker.Color = Color.White;
        marker.StrokeWidth = 2 * dp;
        canvas.DrawCircle(x, y, 7 * dp, marker);
    }

    public override bool OnTouchEvent(MotionEvent? e)
    {
        if (e is null || !Enabled) return false;
        switch (e.ActionMasked)
        {
            case MotionEventActions.Down:
                Parent?.RequestDisallowInterceptTouchEvent(true);
                goto case MotionEventActions.Move;
            case MotionEventActions.Move:
            case MotionEventActions.Up:
                PickPoint(e.GetX() / Math.Max(1, Width), 1 - e.GetY() / Math.Max(1, Height));
                if (e.ActionMasked == MotionEventActions.Up) Parent?.RequestDisallowInterceptTouchEvent(false);
                return true;
            case MotionEventActions.Cancel:
                Parent?.RequestDisallowInterceptTouchEvent(false);
                return true;
            default:
                return base.OnTouchEvent(e);
        }
    }

    // The same four adjustments are available to directional keys and TalkBack's actions menu.
    private static readonly (Keycode Key, int Label, float Saturation, float Brightness)[] Steps =
    [
        (Keycode.DpadRight, Resource.String.glass_more_saturation, .05f, 0),
        (Keycode.DpadLeft, Resource.String.glass_less_saturation, -.05f, 0),
        (Keycode.DpadUp, Resource.String.glass_more_brightness, 0, .05f),
        (Keycode.DpadDown, Resource.String.glass_less_brightness, 0, -.05f)
    ];

    public override void OnInitializeAccessibilityNodeInfo(AccessibilityNodeInfo? info)
    {
        base.OnInitializeAccessibilityNodeInfo(info);
        if (info is null || !Enabled) return;
        foreach (var step in Steps)
        {
            using var action = new AccessibilityNodeInfo.AccessibilityAction(step.Label, Localize(step.Label));
            info.AddAction(action);
        }
    }

    public override bool PerformAccessibilityAction(Android.Views.Accessibility.Action action, Bundle? args)
    {
        foreach (var step in Steps)
            if (step.Label == (int)action) return OnKeyDown(step.Key, null);
        return base.PerformAccessibilityAction(action, args);
    }

    public override bool OnKeyDown(Keycode keyCode, KeyEvent? e)
    {
        if (!Enabled) return false;
        foreach (var step in Steps)
        {
            if (keyCode != step.Key) continue;
            PickPoint(hsv[1] + step.Saturation, hsv[2] + step.Brightness);
            return true;
        }
        return base.OnKeyDown(keyCode, e);
    }
}
