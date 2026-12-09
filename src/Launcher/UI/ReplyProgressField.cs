using Android.Graphics;
using Android.Views;
using Android.Widget;

namespace LauncherApp.UI;

internal sealed class ReplyProgressField : FrameLayout
{
    private readonly View indicator;

    internal bool ShowingSubmission => indicator.Alpha > 0;

    internal ReplyProgressField(EditText input, Color progressColor, int cornerRadius) : base(input.Context!)
    {
        AddView(input, new LayoutParams(-1, -2));
        indicator = new View(Context!) { Alpha = 0, ImportantForAccessibility = ImportantForAccessibility.No };
        indicator.SetBackgroundColor(progressColor);
        int height = Math.Max(1, (int)MathF.Round(2 * Resources!.DisplayMetrics!.Density));
        AddView(indicator, new LayoutParams(-1, height, GravityFlags.Top)
        {
            MarginStart = cornerRadius,
            MarginEnd = cornerRadius
        });
    }

    internal void ShowSubmission(Action? finished = null)
    {
        if (!IsAttachedToWindow || indicator.Width == 0)
        {
            finished?.Invoke();
            return;
        }

        var motion = indicator.Animate()!;
        motion.Cancel();
        indicator.PivotX = LayoutDirection == LayoutDirection.Rtl ? indicator.Width : 0;
        indicator.ScaleX = 0;
        indicator.Alpha = 1;
        motion.ScaleX(1).SetDuration(360).WithEndAction(new Java.Lang.Runnable(() =>
        {
            motion.Alpha(0).SetDuration(180)
                .WithEndAction(finished is null ? null : new Java.Lang.Runnable(finished)).Start();
        })).Start();
    }

    protected override void OnDetachedFromWindow()
    {
        indicator.Animate()?.Cancel();
        indicator.Alpha = 0;
        base.OnDetachedFromWindow();
    }
}
