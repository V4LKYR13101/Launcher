using Android.Content;
using Android.Gms.Extensions;
using Android.Gms.Wearable;
using Android.Util;
using LauncherWear;

namespace LauncherApp.Services;

internal static class WearAccentPublisher
{
    private static readonly WearAccentSync sync = new();
    private static bool publishing;

    // All callers run on the main thread. Keep at most one Data Layer write in flight.
    public static async void Publish(Context context, string sourceAccent, bool matchAccent, bool preview, bool force)
    {
        if (!sync.Update(sourceAccent, matchAccent, preview, force) || publishing || sync.Take() is not { } update)
            return;

        publishing = true;
        try
        {
            using var client = WearableClass.GetDataClient(context.ApplicationContext!);
            while (true)
            {
                using var mapRequest = PutDataMapRequest.Create(AccentData.Path)!;
                var map = mapRequest.DataMap!;
                map.PutInt(AccentData.ColorKey, update.Color);
                // An identical data item does not trigger a change event on the watch.
                if (update.Resend)
                    map.PutString("syncRequest", Guid.NewGuid().ToString("N"));
                using var request = mapRequest.AsPutDataRequest()!;
                request.SetUrgent();
                using var item = await client.PutDataItem(request)!.AsAsync<IDataItem>();
                sync.Published(update.Color);
                if (sync.Take() is not { } next)
                    break;
                update = next;
            }
        }
        catch (Exception error)
        {
            sync.Retry(update.Resend);
            Log.Debug("LauncherWear", $"Wear accent sync unavailable: {error.Message}");
        }
        finally
        {
            publishing = false;
        }
    }
}
