#if LAUNCHER_PLAY
using Android.App;
using Android.Content;
using Android.Gms.Wearable;
using Android.Graphics;
using Android.Graphics.Drawables;
using AndroidX.Wear.WatchFace.Complications.Data;
using AndroidX.Wear.WatchFace.Complications.Datasource;
using WatchResource = Launcher.Wear.Resource;

namespace LauncherWear;

internal static class RollTheme
{
    internal static RollAppearance Read(ISharedPreferences settings) => RollAppearance.FromWire(
        settings.GetInt(RollAppearance.GlassKey, 0),
        settings.GetInt(RollAppearance.WashKey, 0),
        settings.GetString(RollAppearance.ClockKey, null));

    internal static RollAppearance Read(DataMap map) => RollAppearance.FromWire(
        map.GetInt(RollAppearance.GlassKey), map.GetInt(RollAppearance.WashKey), map.GetString(RollAppearance.ClockKey));

    internal static void Write(ISharedPreferencesEditor editor, RollAppearance appearance)
    {
        editor.PutInt(RollAppearance.GlassKey, appearance.Glass);
        editor.PutInt(RollAppearance.WashKey, appearance.Wash);
        editor.PutString(RollAppearance.ClockKey, appearance.Clock);
    }

    internal static void Refresh(Context context, RollAppearance previous, RollAppearance appearance)
    {
        if (previous.Glass != appearance.Glass) RollData.Refresh(context, RollGlassService.ComponentName);
        if (previous.Wash != appearance.Wash) RollData.Refresh(context, RollWallpaperWashService.ComponentName);
        if (previous.Clock != appearance.Clock) RollData.Refresh(context, RollClockStyleService.ComponentName);
    }
}

[Service(Name = ComponentName, Exported = true, Label = "@string/roll_appearance",
    Permission = "com.google.android.wearable.permission.BIND_COMPLICATION_PROVIDER")]
[IntentFilter(["android.support.wearable.complications.ACTION_COMPLICATION_UPDATE_REQUEST"])]
[MetaData("android.support.wearable.complications.SUPPORTED_TYPES", Value = "SMALL_IMAGE")]
[MetaData("android.support.wearable.complications.UPDATE_PERIOD_SECONDS", Value = "0")]
public sealed class RollGlassService : RollLayerService
{
    internal const string ComponentName = "com.launcher.wear.RollGlassService";

    protected override void Draw(Canvas canvas, Paint paint, ISharedPreferences settings)
    {
        int glass = RollTheme.Read(settings).Glass;
        if (glass == 0) return;

        int rgb = glass & 0xFFFFFF;
        bool clear = (glass >>> 24) == RollAppearance.Clear;
        using var card = new RectF(146, 127, 304, 306);
        using var tint = new LinearGradient(146, 127, 304, 306,
            [rgb | (clear ? 0x1E000000 : 0x12000000), 0x13000000, rgb | 0x09000000],
            [0f, .56f, 1f], Shader.TileMode.Clamp!);
        paint.SetShader(tint);
        canvas.DrawRoundRect(card, 27, 27, paint);
        paint.SetShader(null);
        paint.Color = new Color(205, 224, 255, clear ? 50 : 32);
        paint.SetStyle(Paint.Style.Stroke);
        paint.StrokeWidth = 1.7f;
        canvas.DrawRoundRect(card, 27, 27, paint);
    }
}

[Service(Name = ComponentName, Exported = true, Label = "@string/roll_appearance",
    Permission = "com.google.android.wearable.permission.BIND_COMPLICATION_PROVIDER")]
[IntentFilter(["android.support.wearable.complications.ACTION_COMPLICATION_UPDATE_REQUEST"])]
[MetaData("android.support.wearable.complications.SUPPORTED_TYPES", Value = "SMALL_IMAGE")]
[MetaData("android.support.wearable.complications.UPDATE_PERIOD_SECONDS", Value = "0")]
public sealed class RollWallpaperWashService : RollLayerService
{
    internal const string ComponentName = "com.launcher.wear.RollWallpaperWashService";

    protected override void Draw(Canvas canvas, Paint paint, ISharedPreferences settings)
    {
        int wash = RollTheme.Read(settings).Wash;
        if (wash == 0) return;

        int rgb = wash & 0xFFFFFF;
        using var fade = new RadialGradient(225, 188, 259,
            [rgb | 0x20000000, rgb | 0x13000000, rgb], [0f, .65f, 1f], Shader.TileMode.Clamp!);
        paint.SetShader(fade);
        canvas.DrawRect(0, 0, 450, 450, paint);
    }
}

public abstract class RollLayerService : ComplicationDataSourceService
{
    protected abstract void Draw(Canvas canvas, Paint paint, ISharedPreferences settings);

    public override void OnComplicationRequest(ComplicationRequest request, IComplicationRequestListener listener) =>
        listener.OnComplicationData(Build(preview: false));

    public override ComplicationData? GetPreviewData(ComplicationType type) => Build(preview: true);

    private ComplicationData Build(bool preview)
    {
        var bitmap = Bitmap.CreateBitmap(225, 225, Bitmap.Config.Argb8888!)!;
        using var canvas = new Canvas(bitmap);
        using var paint = new Paint(PaintFlags.AntiAlias);
        canvas.Scale(.5f, .5f);
        if (!preview)
        {
            using var settings = RollData.Settings(this);
            Draw(canvas, paint, settings);
        }
        var image = new SmallImage.Builder(Icon.CreateWithBitmap(bitmap)!, SmallImageType.Photo!).Build();
        return new SmallImageComplicationData.Builder(image, ComplicationText.Empty!).Build();
    }
}

[Service(Name = ComponentName, Exported = true, Label = "@string/roll_appearance",
    Permission = "com.google.android.wearable.permission.BIND_COMPLICATION_PROVIDER")]
[IntentFilter(["android.support.wearable.complications.ACTION_COMPLICATION_UPDATE_REQUEST"])]
[MetaData("android.support.wearable.complications.SUPPORTED_TYPES", Value = "SHORT_TEXT")]
[MetaData("android.support.wearable.complications.UPDATE_PERIOD_SECONDS", Value = "0")]
public sealed class RollClockStyleService : ComplicationDataSourceService
{
    internal const string ComponentName = "com.launcher.wear.RollClockStyleService";

    public override void OnComplicationRequest(ComplicationRequest request, IComplicationRequestListener listener)
    {
        using var settings = RollData.Settings(this);
        listener.OnComplicationData(Build(RollTheme.Read(settings).Clock ?? "-"));
    }

    public override ComplicationData? GetPreviewData(ComplicationType type) => Build("-");

    private static ComplicationData Build(string code) => new ShortTextComplicationData.Builder(
        new PlainComplicationText.Builder(code).Build(), ComplicationText.Empty!).Build();
}
#endif
