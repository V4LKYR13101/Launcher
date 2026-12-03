using Android.Content;
using Android.Graphics;
using LauncherApp.Services.ImageSearch;
using Microsoft.ML.OnnxRuntime;
using System.Runtime.InteropServices;
using System.Security.Cryptography;
using Path = System.IO.Path;

namespace LauncherApp.Services;

internal static class WallpaperDepth
{
    private const int PatchSize = 14;
    private const int MaxSide = 518;
    private const string ModelName = "depth-anything-v2-small-int8.onnx";
    private const string ModelHash = "fcf51f1b230362b28690bb9d1809bf0431f29cad20534e3f589bd7285547f20d";
    private const long ModelBytes = 27_258_801;
    // Depth Anything V2 Small is licensed under Apache 2.0.
    private static readonly ImageSearchModels.ModelFile[] Model =
    [
        new(ModelName, ModelBytes, ModelHash,
            "https://huggingface.co/onnx-community/depth-anything-v2-small/resolve/f7421df0cc30f121782ab050d42f0a423291dcde/onnx/model_quantized.onnx")
    ];
    private const string CacheName = "depth-anything-v2-map-v2.bin";
    private static readonly SemaphoreSlim worker = new(1);
    private static DateTime? verifiedModelTime;

    private static string Folder(Context context) => Path.Combine(context.NoBackupFilesDir!.AbsolutePath, "wallpaper-depth");

    internal static bool HasModel(Context context) =>
        new FileInfo(Path.Combine(Folder(context), ModelName)) is { Exists: true, Length: ModelBytes };

    internal static async Task Download(Context context, Action<int> progress, string label, CancellationToken token)
    {
        await worker.WaitAsync(token);
        try
        {
            string directory = Folder(context);
            int lastPercent = -1;
            if (HasModel(context) && VerifyModel(directory))
            {
                progress(100);
                return;
            }

            await ImageSearchModels.Download(directory, bytes =>
            {
                int percent = (int)(bytes * 100 / ModelBytes);
                if (percent == lastPercent) return;
                lastPercent = percent;
                progress(percent);
            }, token, Model, label);
            verifiedModelTime = File.GetLastWriteTimeUtc(Path.Combine(directory, ModelName));
        }
        finally { worker.Release(); }
    }

    internal static async Task<WallpaperDepthMap> Prepare(Context context, string key, CancellationToken token)
    {
        await worker.WaitAsync(token);
        try
        {
            string directory = Folder(context);
            if (!VerifyModel(directory)) throw new FileNotFoundException("The wallpaper depth model is unavailable.");
            token.ThrowIfCancellationRequested();
            var id = Guid.ParseExact(key, "N");
            string path = Path.Combine(directory, CacheName);
            var cached = ReadMap(path, id);
            if (cached is not null) return cached;

            Android.Util.Log.Info("WallpaperDepth", "Analyzing the selected gallery wallpaper.");
            using var photo = LauncherBackgroundPhoto.Read(context, key, MaxSide) ??
                throw new IOException("The wallpaper photo is unavailable.");
            var map = Estimate(photo, directory, token);
            token.ThrowIfCancellationRequested();
            SaveMap(path, id, map);
            Android.Util.Log.Info("WallpaperDepth", "Gallery wallpaper depth is ready.");
            return map;
        }
        finally { worker.Release(); }
    }

    private static bool VerifyModel(string directory)
    {
        var file = new FileInfo(Path.Combine(directory, ModelName));
        if (!file.Exists || file.Length != ModelBytes) return false;
        if (verifiedModelTime == file.LastWriteTimeUtc) return true;
        string hash;
        using (var input = file.OpenRead())
            hash = Convert.ToHexString(SHA256.HashData(input));
        if (hash.Equals(ModelHash, StringComparison.OrdinalIgnoreCase))
        {
            verifiedModelTime = file.LastWriteTimeUtc;
            return true;
        }
        file.Delete();
        verifiedModelTime = null;
        return false;
    }

    private static WallpaperDepthMap Estimate(Bitmap photo, string directory, CancellationToken token)
    {
        int longest = Math.Max(photo.Width, photo.Height);
        int InputSide(int size) => Math.Max(PatchSize, (int)Math.Round(size * (MaxSide / (double)longest) / PatchSize) * PatchSize);
        int width = InputSide(photo.Width), height = InputSide(photo.Height);
        var resized = Bitmap.CreateScaledBitmap(photo, width, height, true);
        int area = width * height;
        var argb = new int[area];
        try { resized.GetPixels(argb, 0, width, 0, 0, width, height); }
        finally { if (!ReferenceEquals(resized, photo)) resized.Dispose(); }

        // A uniform gallery image can still produce spatial variation in the model output.
        int? reference = null;
        bool hasContrast = false;
        foreach (int pixel in argb)
        {
            if ((uint)pixel >> 24 < 128) continue;
            int first = reference ??= pixel;
            if (Math.Abs(((pixel >> 16) & 255) - ((first >> 16) & 255)) >= 8 ||
                Math.Abs(((pixel >> 8) & 255) - ((first >> 8) & 255)) >= 8 ||
                Math.Abs((pixel & 255) - (first & 255)) >= 8)
            {
                hasContrast = true;
                break;
            }
        }
        if (!hasContrast) return new(width, height, new ushort[area]);

        var rgb = new float[3 * area];
        for (int i = 0; i < area; i++)
        {
            int pixel = argb[i];
            rgb[i] = (((pixel >> 16) & 255) / 255f - .485f) / .229f;
            rgb[i + area] = (((pixel >> 8) & 255) / 255f - .456f) / .224f;
            rgb[i + 2 * area] = ((pixel & 255) / 255f - .406f) / .225f;
        }
        token.ThrowIfCancellationRequested();
        using var session = ClipEncoder.Open(directory, ModelName);
        using var input = OrtValue.CreateTensorValueFromMemory(rgb, [1, 3, height, width]);
        using var options = new RunOptions();
        using var cancellation = token.Register(() => options.Terminate = true);
        token.ThrowIfCancellationRequested();
        using var output = session.Run(options, new Dictionary<string, OrtValue> { ["pixel_values"] = input }, ["predicted_depth"]);
        var depth = output[0].GetTensorDataAsSpan<float>();
        if (depth.Length != area)
            throw new InvalidDataException("Unexpected wallpaper depth dimensions.");

        // Preserve small depth differences in distant parts of the photo, while
        // clipping isolated peaks from very near objects.
        var sorted = new float[area];
        int count = 0;
        for (int i = 0; i < area; i++)
        {
            if (!float.IsFinite(depth[i])) throw new InvalidDataException("Non-finite wallpaper depth.");
            if ((uint)argb[i] >> 24 >= 128) sorted[count++] = depth[i];
        }
        Array.Sort(sorted, 0, count);
        var normalized = new ushort[area];
        if (count > 0)
        {
            float far = sorted[0];
            float near = sorted[(count - 1) * 199 / 200];
            if (near - far > 1e-5f)
            {
                for (int i = 0; i < area; i++)
                {
                    if ((uint)argb[i] >> 24 >= 128)
                        normalized[i] = (ushort)(ushort.MaxValue * Math.Clamp((depth[i] - far) / (near - far), 0f, 1f));
                }
            }
        }
        return new(width, height, normalized);
    }

    private static WallpaperDepthMap? ReadMap(string path, Guid photo)
    {
        try
        {
            using var input = new BinaryReader(File.OpenRead(path));
            if (!input.ReadBytes(16).AsSpan().SequenceEqual(photo.ToByteArray())) return null;
            int width = input.ReadInt32(), height = input.ReadInt32();
            if (width is < PatchSize or > MaxSide || height is < PatchSize or > MaxSide ||
                input.BaseStream.Length != 24 + sizeof(ushort) * width * height) return null;
            var depths = new ushort[width * height];
            input.BaseStream.ReadExactly(MemoryMarshal.AsBytes(depths.AsSpan()));
            return new(width, height, depths);
        }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException) { return null; }
    }

    private static void SaveMap(string path, Guid photo, WallpaperDepthMap map)
    {
        string partial = path + ".partial";
        try
        {
            using (var output = new BinaryWriter(File.Create(partial)))
            {
                output.Write(photo.ToByteArray());
                output.Write(map.Width);
                output.Write(map.Height);
                output.Write(MemoryMarshal.AsBytes(map.Depths.AsSpan()));
            }
            File.Move(partial, path, overwrite: true);
            File.Delete(Path.Combine(Path.GetDirectoryName(path)!, "depth-anything-v2-map-v1.bin"));
        }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException)
        {
            try { File.Delete(partial); }
            catch (Exception cleanup) when (cleanup is IOException or UnauthorizedAccessException) { }
        }
    }
}

internal sealed record WallpaperDepthMap(int Width, int Height, ushort[] Depths)
{
    internal ushort Sample(float x, float y)
    {
        x = Math.Clamp(x * Width - .5f, 0, Width - 1);
        y = Math.Clamp(y * Height - .5f, 0, Height - 1);
        int left = (int)x, top = (int)y;
        int right = Math.Min(left + 1, Width - 1), bottom = Math.Min(top + 1, Height - 1);
        float across = x - left, down = y - top;
        float upper = Depths[top * Width + left] * (1 - across) + Depths[top * Width + right] * across;
        float lower = Depths[bottom * Width + left] * (1 - across) + Depths[bottom * Width + right] * across;
        return (ushort)(upper * (1 - down) + lower * down + .5f);
    }
}
