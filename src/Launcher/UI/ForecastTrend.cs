using Android.Content;
using Android.Graphics;
using Android.Views;

namespace LauncherApp.UI;

public sealed class ForecastTrend : View
{
    private readonly float[] temperatures;
    private readonly Color ink;

    public ForecastTrend(Context context, float[] temperatures, Color ink) : base(context)
    {
        this.temperatures = temperatures;
        this.ink = ink;
        ImportantForAccessibility = ImportantForAccessibility.No;
    }

    protected override void OnDraw(Canvas canvas)
    {
        base.OnDraw(canvas);
        if (temperatures.Length < 2)
            return;
        float inset = 3 * Resources!.DisplayMetrics!.Density;
        float low = temperatures.Min(), range = temperatures.Max() - low;
        using var paint = new Paint(PaintFlags.AntiAlias) { Color = ink, StrokeWidth = inset * .65f, StrokeJoin = Paint.Join.Round };
        using var path = new Android.Graphics.Path();
        for (int i = 0; i < temperatures.Length; i++)
        {
            float x = inset + i * (Width - 2 * inset) / (temperatures.Length - 1);
            float y = range == 0 ? Height / 2f : Height - inset - (temperatures[i] - low) / range * (Height - 2 * inset);
            if (i == 0)
            {
                canvas.DrawCircle(x, y, inset, paint);
                path.MoveTo(x, y);
            }
            else
                path.LineTo(x, y);
        }
        paint.SetStyle(Paint.Style.Stroke);
        canvas.DrawPath(path, paint);
    }
}
