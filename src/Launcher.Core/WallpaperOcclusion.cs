namespace Launcher.Core;

public static class WallpaperOcclusion
{
    private const int DigitCount = 4;
    private const int BinWidth = 64;

    public readonly record struct DepthCutoff(int Value, int Feather)
    {
        public int Opacity(ushort depth) => Math.Clamp((depth - Value + Feather) * 255 / (2 * Feather), 0, 255);
    }

    public static DepthCutoff? FindCutoff(ReadOnlySpan<ushort> depth, ReadOnlySpan<int> ink, ReadOnlySpan<int> digitAtColumn)
        => FindCutoff(depth, ink, digitAtColumn, DigitCount, groupsByRow: false);

    public static DepthCutoff? FindCutoff(ReadOnlySpan<ushort> depth, ReadOnlySpan<int> ink,
        ReadOnlySpan<int> groups, int groupCount, bool groupsByRow)
    {
        if (groups.IsEmpty || depth.IsEmpty || depth.Length != ink.Length || depth.Length % groups.Length != 0 ||
            groupCount is < 1 or > DigitCount) return null;
        int width = groupsByRow ? depth.Length / groups.Length : groups.Length;
        Span<int> histogram = stackalloc int[1024];
        Span<long> inkByDigit = stackalloc long[groupCount];
        histogram.Clear();
        inkByDigit.Clear();
        int totalInk = 0;
        int closest = 0;
        for (int i = 0; i < depth.Length; i++)
        {
            int digit = groups[groupsByRow ? i / width : i % width];
            if ((uint)digit >= groupCount) continue;
            int alpha = (int)((uint)ink[i] >> 24);
            if (alpha == 0) continue;
            histogram[depth[i] / BinWidth] += alpha;
            inkByDigit[digit] += alpha;
            totalInk += alpha;
            closest = Math.Max(closest, depth[i]);
        }
        foreach (long weight in inkByDigit)
            if (weight == 0) return null;

        int far = Percentile(histogram, totalInk * 15L / 100);
        int near = Percentile(histogram, totalInk * 93L / 100);
        int spread = near - far;
        if (spread < 512) return null;
        int feather = Math.Clamp(spread * 12 / 100, BinWidth, 1600);
        int low = far + spread * 54 / 100;
        int high = closest + feather;
        Span<long> hidden = stackalloc long[groupCount];
        while (low < high)
        {
            int middle = (low + high) / 2;
            MeasureHiddenInk(depth, ink, groups, width, groupsByRow, new(middle, feather), hidden);
            bool readable = true;
            for (int digit = 0; digit < groupCount; digit++)
                readable &= hidden[digit] * 2 <= inkByDigit[digit] * 255;
            if (readable) high = middle;
            else low = middle + 1;
        }
        var cutoff = new DepthCutoff(low, feather);
        MeasureHiddenInk(depth, ink, groups, width, groupsByRow, cutoff, hidden);
        long hiddenInk = 0;
        foreach (long weight in hidden) hiddenInk += weight;
        return hiddenInk * 100 >= totalInk * 255L * 3 ? cutoff : null;
    }

    private static void MeasureHiddenInk(ReadOnlySpan<ushort> depth, ReadOnlySpan<int> ink, ReadOnlySpan<int> groups,
        int width, bool groupsByRow, DepthCutoff cutoff, Span<long> hidden)
    {
        hidden.Clear();
        for (int i = 0; i < depth.Length; i++)
        {
            int alpha = (int)((uint)ink[i] >> 24);
            if (alpha == 0) continue;
            int digit = groups[groupsByRow ? i / width : i % width];
            if ((uint)digit < hidden.Length) hidden[digit] += alpha * cutoff.Opacity(depth[i]);
        }
    }

    private static int Percentile(ReadOnlySpan<int> histogram, long target)
    {
        for (int i = 0; i < histogram.Length; i++)
        {
            target -= histogram[i];
            if (target < 0) return i * BinWidth;
        }
        return (histogram.Length - 1) * BinWidth;
    }
}
