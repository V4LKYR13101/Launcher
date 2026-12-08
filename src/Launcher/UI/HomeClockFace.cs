using System.Globalization;
using Android.Graphics;
using Humanizer;

namespace LauncherApp.UI;

internal sealed class HomeClockFace
{
    internal readonly record struct Line(string Text, float Scale, bool Bold = false, bool Script = false,
        string? Second = null, string[]? Band = null)
    {
        internal bool IsDetail => Scale < .4f;
    }
    internal sealed record SplitRow(string[] Letters, string[] Details, float BandHeight);
    internal readonly record struct Row(Line Line, float Width, float Height, float Baseline, float PanelWidth, float Gap,
        SplitRow? Split);
    internal sealed record Layout(Row[] Rows, float Width, float Height, float Scale);

    private static readonly Lazy<Typeface?> Cursive = new(() => Typeface.Create("cursive", TypefaceStyle.Normal));
    private readonly Line[] lines;

    private HomeClockFace(params Line[] lines) => this.lines = lines;

    internal static HomeClockFace? Create(string style, DateTime now, CultureInfo culture, string greeting,
        bool previewClassic = false, string? temperature = null)
    {
        string time = now.ToString("HH:mm", culture);
        string weekday = now.ToString("dddd", culture).ToUpper(culture);
        string shortDate = now.ToString("d MMM", culture);
        return style switch
        {
            "Classic" when previewClassic => new(new Line(time, 1f), new Line(now.ToString("dddd, dd MMMM", culture), .24f)),
            "Stacked" => new(new Line(weekday, .20f), new Line(time[..2], .83f, Bold: true),
                new Line(time[3..], .83f, Bold: true), new Line(shortDate.ToUpper(culture), .20f)),
            "Greeting" => new(new Line(greeting, .35f, Script: true), new Line(time, 1f),
                new Line(now.ToString("dddd, d MMMM", culture), .22f)),
            "Weekday" => new(new Line(weekday, .72f, Bold: true), new Line(time + "  ·  " + shortDate, .24f)),
            "SplitWeekday" => new(new Line(now.ToString("ddd", culture).TrimEnd('.').ToUpper(culture), 1.22f,
                Band: [time, shortDate.ToUpper(culture), string.IsNullOrEmpty(temperature) ? "—" : temperature])),
            "Words" => new(new Line(now.Hour.ToWords(culture), .80f, Bold: true),
                new Line(now.Minute.ToWords(culture), .76f), new Line(shortDate, .22f)),
            "Calendar" => new(new Line(weekday, .20f), new Line(now.ToString("dd", culture), 1f),
                new Line(now.ToString("MMMM yyyy", culture).ToUpper(culture), .22f), new Line(time, .30f)),
            "Flip" => new(new Line(time[..2], .74f, Bold: true, Second: time[3..]),
                new Line(weekday + "  ·  " + shortDate.ToUpper(culture), .20f)),
            _ => null
        };
    }

    internal string AccessibleText => string.Join("\n", lines.Select(line => line.Band is { } band
        ? line.Text + "\n" + string.Join("   ", band) : line.Second is { } second ? line.Text + ":" + second : line.Text));

    internal Layout Measure(Paint ink, float maxWidth, float maxHeight)
    {
        using var brush = new Paint(ink);
        var rows = new Row[lines.Length];
        float width = 0, height = 0;
        for (int i = 0; i < lines.Length; i++)
        {
            var line = lines[i];
            ConfigureLine(brush, ink, line);
            float inset = line.Second is null ? 0 : brush.TextSize * .12f;
            float rowHeight = brush.Descent() - brush.Ascent() + inset * 2;
            float textWidth = brush.MeasureText(line.Text);
            float panelWidth = line.Second is { } second
                ? Math.Max(textWidth, Math.Max(brush.MeasureText(second), brush.MeasureText("00"))) + brush.TextSize * .42f
                : 0;
            float gap = panelWidth > 0 ? brush.TextSize * .15f : 0;
            float rowWidth = panelWidth > 0 ? panelWidth * 2 + gap : textWidth + 2;
            float baseline = inset - brush.Ascent();
            SplitRow? split = null;
            if (line.Band is { } band)
            {
                var letters = line.Text.EnumerateRunes().Select(letter => letter.ToString()).ToArray();
                float letterWidth = letters.Max(letter => brush.MeasureText(letter)) + ink.TextSize * .14f;
                var details = band.Select(detail => string.Join("\u200A", detail.EnumerateRunes())).ToArray();
                ConfigureBand(brush, ink);
                float detailWidth = details.Max(detail => brush.MeasureText(detail)) + ink.TextSize * .23f;
                rowWidth = Math.Max(letterWidth, detailWidth) * band.Length;
                split = new(letters, details, brush.Descent() - brush.Ascent() + ink.TextSize * .07f);
            }
            rows[i] = new(line, rowWidth, rowHeight, baseline, panelWidth, gap, split);
            width = Math.Max(width, rowWidth);
            height += rowHeight;
        }
        float scale = Math.Min(1f, Math.Min(maxWidth / width, maxHeight / height));
        return new(rows, width * scale, height * scale, scale);
    }

    internal static void Draw(Canvas canvas, Paint ink, Layout layout, float left, float top, Color? color = null,
        bool drawMain = true, bool drawDetails = true, Func<float, float, Color?>? detailBackdrop = null)
    {
        using var brush = new Paint(ink);
        if (color is { } currentColor)
            brush.Color = currentColor;
        int alpha = brush.Alpha;
        Color mainInk = brush.Color;
        int saved = canvas.Save();
        canvas.Translate(left + layout.Width / 2, top);
        canvas.Scale(layout.Scale, layout.Scale);
        brush.TextAlign = Paint.Align.Center;
        float y = 0;
        foreach (var row in layout.Rows)
        {
            ConfigureLine(brush, ink, row.Line);
            brush.Color = mainInk;
            brush.ClearShadowLayer();
            if (row.Split is { } split)
            {
                float middle = y + row.Height / 2;
                float edge = row.Width / 2;
                if (drawMain)
                {
                    int clip = canvas.Save();
                    canvas.ClipRect(-edge, y, edge, middle - split.BandHeight / 2);
                    DrawColumns(split.Letters, y + row.Baseline);
                    canvas.RestoreToCount(clip);
                    clip = canvas.Save();
                    canvas.ClipRect(-edge, middle + split.BandHeight / 2, edge, y + row.Height);
                    DrawColumns(split.Letters, y + row.Baseline);
                    canvas.RestoreToCount(clip);
                }
                if (drawDetails)
                {
                    ConfigureBand(brush, ink);
                    StyleDetail(middle - split.BandHeight / 2, split.BandHeight);
                    DrawColumns(split.Details, middle - (brush.Ascent() + brush.Descent()) / 2);
                }
            }
            else if (drawMain && row.Line.Second is { } second)
            {
                float offset = (row.PanelWidth + row.Gap) / 2;
                DrawPanel(-offset);
                DrawPanel(offset);
                canvas.DrawText(row.Line.Text, -offset, y + row.Baseline, brush);
                canvas.DrawText(second, offset, y + row.Baseline, brush);
            }
            else if (drawDetails && row.Line.IsDetail)
            {
                StyleDetail(y, row.Height);
                canvas.DrawText(row.Line.Text, 0, y + row.Baseline, brush);
            }
            else if (drawMain && !row.Line.IsDetail)
                canvas.DrawText(row.Line.Text, 0, y + row.Baseline, brush);
            y += row.Height;

            void DrawColumns(string[] values, float baseline)
            {
                float width = row.Width / values.Length;
                for (int column = 0; column < values.Length; column++)
                    canvas.DrawText(values[column], (column + .5f) * width - row.Width / 2, baseline, brush);
            }

            void DrawPanel(float center)
            {
                float radius = brush.TextSize * .16f;
                float stroke = Math.Max(1, brush.TextSize * .014f);
                float start = center - row.PanelWidth / 2 + stroke;
                float end = center + row.PanelWidth / 2 - stroke;
                brush.SetStyle(Paint.Style.Stroke);
                brush.StrokeWidth = stroke;
                brush.Alpha = alpha * 62 / 100;
                canvas.DrawRoundRect(start, y + stroke, end, y + row.Height - stroke, radius, radius, brush);
                brush.Alpha = alpha * 32 / 100;
                canvas.DrawLine(start, y + row.Height / 2, end, y + row.Height / 2, brush);
                brush.Alpha = alpha;
                brush.SetStyle(Paint.Style.Fill);
            }
        }
        canvas.RestoreToCount(saved);

        void StyleDetail(float rowTop, float rowHeight)
        {
            brush.FakeBoldText = true;
            if (detailBackdrop?.Invoke(top + rowTop * layout.Scale, rowHeight * layout.Scale) is not { } surface) return;
            var detail = Palette.ReadableOn(mainInk, surface);
            brush.Color = detail;
            brush.Alpha = alpha;
            bool dark = detail.R * .2126f + detail.G * .7152f + detail.B * .0722f < 120;
            var edge = dark ? new Color(255, 255, 255, 150) : new Color(0, 0, 0, 190);
            brush.SetShadowLayer(Math.Max(1, brush.TextSize * .065f), 0, 0, edge);
        }
    }

    private static void ConfigureLine(Paint brush, Paint ink, Line line)
    {
        brush.SetTypeface(line.Script ? Cursive.Value : ink.Typeface);
        brush.FakeBoldText = line.Bold;
        brush.TextSize = ink.TextSize * line.Scale;
        brush.TextScaleX = line.IsDetail ? 1 : ink.TextScaleX;
    }

    private static void ConfigureBand(Paint brush, Paint ink)
    {
        brush.SetTypeface(Typeface.Default);
        brush.FakeBoldText = false;
        brush.TextSize = ink.TextSize * .22f;
        brush.TextScaleX = 1;
    }
}
