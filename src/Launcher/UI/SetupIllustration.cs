using Android.Content;
using Android.Graphics;
using Android.Views;
using LauncherApp.Services;

namespace LauncherApp.UI;

// A miniature Launcher home and a foreground tile for the feature being introduced.
internal sealed class SetupIllustration : View
{
    private readonly Palette palette;
    private readonly Typeface font;
    private readonly FontIconDrawable? feature;
    private readonly bool welcome;

    internal SetupIllustration(Context context, Palette palette, Typeface font, string? symbol) : base(context)
    {
        this.palette = palette;
        this.font = font;
        welcome = symbol is null;
        if (symbol is not null)
            feature = BuiltinIcons.Get(context, "builtin:phosphor-regular", symbol);
        ImportantForAccessibility = ImportantForAccessibility.No;
    }

    protected override void OnDraw(Canvas canvas)
    {
        base.OnDraw(canvas);
        float scale = Math.Min(Width / 330f, Height / 195f);
        if (scale <= 0)
            return;
        canvas.Save();
        canvas.Translate(Width / 2f, Height / 2f);
        canvas.Scale(scale, scale);
        using var paint = new Paint(PaintFlags.AntiAlias);
        var accent = palette.Accent;
        var outline = AccentGlowDrawable.Blend(palette.Card, accent, .20f);
        void Box(float x, float y, float w, float h, float radius, Color ink)
        {
            paint.Color = ink;
            canvas.DrawRoundRect(x, y, x + w, y + h, radius, radius, paint);
        }

        paint.Color = palette.Divider;
        for (int x = -224; x <= 224; x += 14)
            for (int y = -112; y <= 112; y += 14)
                canvas.DrawCircle(x, y, .75f, paint);
        paint.SetStyle(Paint.Style.Stroke);
        paint.StrokeWidth = .8f;
        paint.Color = outline;
        canvas.DrawOval(-145, -46, 142, 48, paint);
        canvas.Rotate(-22);
        canvas.DrawOval(-145, -46, 142, 48, paint);
        canvas.Rotate(22);
        paint.SetStyle(Paint.Style.Fill);

        canvas.Save();
        canvas.Rotate(-10, -22, 0);
        Box(-86, -79, 119, 166, 17, outline);
        Box(-84.5f, -77.5f, 116, 163, 16, palette.Base);
        Box(-39, -68, 25, 3, 2, palette.Panel);
        paint.SetTypeface(font);
        paint.TextAlign = Paint.Align.Center;
        paint.TextSize = 28;
        paint.Color = palette.Text;
        canvas.DrawText("09:41", -26, -7, paint);
        Box(-44, 1, 36, 2.5f, 1, palette.Muted);
        for (int i = 0; i < 4; i++)
        {
            Box(-69 + 23 * i, 48, 18, 18, 6, palette.Panel);
            Box(-63 + 23 * i, 54, 6, 6, i % 2 == 0 ? 3 : 1, i == 0 ? accent : palette.Muted);
        }
        Box(-41, 74, 30, 2, 1, palette.Muted);
        canvas.Restore();

        canvas.Rotate(7, 53, 13);
        Box(4, -35, 97, 97, 22, outline);
        Box(4, -39, 97, 97, 22, accent);
        if (welcome || feature is null)
        {
            Box(32, -12, 14, 45, 2, palette.OnAccent);
            Box(56, -12, 14, 45, 2, palette.OnAccent);
        }
        else
        {
            feature.SetInk(palette.OnAccent);
            feature.SetBounds(25, -18, 80, 37);
            feature.Draw(canvas);
        }
        canvas.Restore();
    }
}
