using Android.Content;
using Android.Graphics;
using Android.OS;
using Android.Views;
using Android.Views.Accessibility;

namespace LauncherApp.UI;

internal sealed class WallpaperCropView : View
{
    private readonly Bitmap image;
    private readonly Paint paint = new(PaintFlags.AntiAlias | PaintFlags.FilterBitmap | PaintFlags.Dither);
    private readonly RectF destination = new();
    private float previousX, previousY, previousSpan;
    private int points;
    internal float Zoom { get; private set; }
    internal float PositionX { get; private set; }
    internal float PositionY { get; private set; }
    internal event System.Action? FramingChanged;

    internal WallpaperCropView(Context context, Bitmap image, float zoom, float x, float y) : base(context)
    {
        this.image = image;
        Zoom = Math.Clamp(zoom, 1f, 5f);
        PositionX = Math.Clamp(x, 0f, 1f);
        PositionY = Math.Clamp(y, 0f, 1f);
        Focusable = true;
        ImportantForAccessibility = ImportantForAccessibility.Yes;
        DescribeFraming();
    }

    private void Project() => LauncherWallpaperDrawable.Crop(destination, image, Width, Height,
        zoom: Zoom, positionX: PositionX, positionY: PositionY);

    protected override void OnDraw(Canvas canvas)
    {
        base.OnDraw(canvas);
        Project();
        canvas.DrawBitmap(image, null, destination, paint);
    }

    // Keep the same point of the original image under the moving fingers.
    // Fractions of overflow also map back to the same framing after reopening.
    private bool Transform(float fromX, float fromY, float toX, float toY, float newZoom)
    {
        if (Width == 0 || Height == 0) return false;
        Project();
        float imageX = (fromX - destination.Left) / destination.Width();
        float imageY = (fromY - destination.Top) / destination.Height();
        float oldZoom = Zoom, oldX = PositionX, oldY = PositionY;
        Zoom = Math.Clamp(newZoom, 1f, 5f);
        Project();
        float excessX = destination.Width() - Width, excessY = destination.Height() - Height;
        if (excessX > .01f)
            PositionX = Math.Clamp((imageX * destination.Width() - toX) / excessX, 0f, 1f);
        if (excessY > .01f)
            PositionY = Math.Clamp((imageY * destination.Height() - toY) / excessY, 0f, 1f);
        if (Zoom == oldZoom && PositionX == oldX && PositionY == oldY) return false;
        Invalidate();
        FramingChanged?.Invoke();
        return true;
    }

    internal void ResetFraming()
    {
        Zoom = 1;
        PositionX = PositionY = .5f;
        Invalidate();
        FramingChanged?.Invoke();
        DescribeFraming();
    }

    internal bool StepZoom(float factor)
    {
        bool changed = Transform(Width * .5f, Height * .5f, Width * .5f, Height * .5f, Zoom * factor);
        DescribeFraming();
        return changed;
    }

    private bool StepPan(float dx, float dy)
    {
        bool changed = Transform(0, 0, Width * dx * .12f, Height * dy * .12f, Zoom);
        DescribeFraming();
        return changed;
    }

    public override bool OnTouchEvent(MotionEvent? e)
    {
        if (e is null) return false;
        var action = e.ActionMasked;
        if (action is MotionEventActions.Up or MotionEventActions.Cancel)
        {
            points = 0;
            Parent?.RequestDisallowInterceptTouchEvent(false);
            DescribeFraming();
            return true;
        }
        if (action is not (MotionEventActions.Down or MotionEventActions.PointerDown or MotionEventActions.PointerUp or MotionEventActions.Move))
            return base.OnTouchEvent(e);
        Parent?.RequestDisallowInterceptTouchEvent(true);
        int lifted = action == MotionEventActions.PointerUp ? e.ActionIndex : -1;
        int first = lifted == 0 ? 1 : 0, second = first + 1;
        if (second == lifted) second++;
        int count = second < e.PointerCount ? 2 : 1;
        float x = e.GetX(first), y = e.GetY(first), span = 0;
        if (count == 2)
        {
            float dx = e.GetX(second) - x, dy = e.GetY(second) - y;
            x += dx * .5f;
            y += dy * .5f;
            span = MathF.Sqrt(dx * dx + dy * dy);
        }
        if (action == MotionEventActions.Move && points == count)
        {
            float factor = count == 2 && previousSpan > 1f && span > 1f ? span / previousSpan : 1f;
            Transform(previousX, previousY, x, y, Zoom * factor);
        }
        points = count;
        previousX = x;
        previousY = y;
        previousSpan = span;
        return true;
    }

    private void DescribeFraming()
    {
        string name = Localize(Resource.String.wallpaper_preview_photo);
        string state = Localize(Resource.String.wallpaper_preview_position, (int)Math.Round(Zoom * 100),
            (int)Math.Round(PositionX * 100), (int)Math.Round(PositionY * 100));
        if (OperatingSystem.IsAndroidVersionAtLeast(30))
        {
            ContentDescription = name;
            StateDescription = state;
        }
        else
            ContentDescription = name + ". " + state;
    }

    public override void OnInitializeAccessibilityNodeInfo(AccessibilityNodeInfo? info)
    {
        base.OnInitializeAccessibilityNodeInfo(info);
        if (info is null || Width == 0 || Height == 0) return;
        if (OperatingSystem.IsAndroidVersionAtLeast(26))
            info.HintText = Localize(Resource.String.wallpaper_preview_hint);
        Project();
        void Add(int id, int label)
        {
            using var action = new AccessibilityNodeInfo.AccessibilityAction(id, Localize(label));
            info.AddAction(action);
        }
        if (Zoom < 5) Add(Resource.Id.crop_zoom_in, Resource.String.wallpaper_preview_zoom_in);
        if (Zoom > 1) Add(Resource.Id.crop_zoom_out, Resource.String.wallpaper_preview_zoom_out);
        if (destination.Right > Width + .5f) Add(Resource.Id.crop_left, Resource.String.wallpaper_preview_left);
        if (destination.Left < -.5f) Add(Resource.Id.crop_right, Resource.String.wallpaper_preview_right);
        if (destination.Bottom > Height + .5f) Add(Resource.Id.crop_up, Resource.String.wallpaper_preview_up);
        if (destination.Top < -.5f) Add(Resource.Id.crop_down, Resource.String.wallpaper_preview_down);
    }

    public override bool PerformAccessibilityAction(Android.Views.Accessibility.Action action, Bundle? args)
    {
        int id = (int)action;
        if (id == Resource.Id.crop_zoom_in) return StepZoom(1.25f);
        if (id == Resource.Id.crop_zoom_out) return StepZoom(.8f);
        if (id == Resource.Id.crop_left) return StepPan(-1, 0);
        if (id == Resource.Id.crop_right) return StepPan(1, 0);
        if (id == Resource.Id.crop_up) return StepPan(0, -1);
        if (id == Resource.Id.crop_down) return StepPan(0, 1);
        return base.PerformAccessibilityAction(action, args);
    }

    public override bool OnKeyDown(Keycode keyCode, KeyEvent? e) => keyCode switch
    {
        Keycode.DpadLeft when StepPan(-1, 0) => true,
        Keycode.DpadRight when StepPan(1, 0) => true,
        Keycode.DpadUp when StepPan(0, -1) => true,
        Keycode.DpadDown when StepPan(0, 1) => true,
        Keycode.Plus or Keycode.Equals or Keycode.NumpadAdd => StepZoom(1.25f),
        Keycode.Minus or Keycode.NumpadSubtract => StepZoom(.8f),
        _ => base.OnKeyDown(keyCode, e)
    };
}
