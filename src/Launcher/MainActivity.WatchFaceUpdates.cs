using Android.Gms.Extensions;
using Android.Gms.Wearable;
using Android.Runtime;
using Android.Util;
using Android.Widget;
using Launcher.Core;
using LauncherApp.Services;
using LauncherWear;
using System.Buffers.Binary;
using System.Globalization;
using System.Text;
#if LAUNCHER_PLAY
using Android.Content;
using AndroidX.Core.Content;
using AndroidX.Wear.Remote.Interactions;
#endif

namespace LauncherApp;

public partial class MainActivity
{
    private const string WearSettingsPage = "Wear OS";
    private const string WatchFaceRpc = "/launcher/watchface/v1/";
    private static readonly HashSet<(string Node, long Build)> OfferedWatchUpdates = [];
    private bool watchUpdateBusy;
    private long nextWatchUpdateCheck;
    private TextView? wearStatusView;
    private string wearStatus = "";

    private enum WatchFaceAction { AutomaticUpdate, CheckUpdates, FirstInstall }

    private void RenderWearSettings()
    {
        Title(WearSettingsPage);
#if LAUNCHER_PLAY
        if (LauncherDistribution.IsPlay)
        {
            var store = SettingsRowGroup(body);
            Paragraph(Localize(Resource.String.ui_play_wear_setup), store);
            store.AddView(Button(Localize(Resource.String.ui_play_wear_open_companion),
                () => _ = ChooseWatchPlayStoreAsync("com.kevlog.launcher")), Match());
            Gap(store, 8);
            store.AddView(Button(Localize(Resource.String.ui_play_wear_open_roll),
                () => _ = ChooseWatchPlayStoreAsync("com.kevlog.launcher.roll")), Match());
            Gap(body, 16);
            RenderRollControls();
            return;
        }
#endif
        Paragraph(Localize(Resource.String.ui_pair_a_wear_os_6_or_later_watch_with));
        var updates = SettingsRowGroup(body);
        updates.AddView(Button(Localize(Resource.String.ui_install_launcher_roll), () => _ = CheckWatchFaceUpdateAsync(WatchFaceAction.FirstInstall), true), Match());
        Gap(updates, 12);
        updates.AddView(Button(Localize(Resource.String.ui_check_for_watch_face_updates), () => _ = CheckWatchFaceUpdateAsync(WatchFaceAction.CheckUpdates)), Match());
        Gap(updates, 12);
        updates.AddView(Button(Localize(Resource.String.ui_get_launcher_for_wear_os),
            () => OpenUrl("https://kevlog.co.za/projects/launcher/")), Match());
        Gap(updates, 12);
        updates.AddView(Button(Localize(Resource.String.ui_roll_release_notes), () => _ = OpenWearReleaseNotesAsync(false)), Match());
        updates.AddView(Button(Localize(Resource.String.ui_companion_release_notes), () => _ = OpenWearReleaseNotesAsync(true)), Match());
        wearStatusView = Text(wearStatus, 15);
        wearStatusView.AccessibilityLiveRegion = Android.Views.AccessibilityLiveRegion.Polite;
        updates.AddView(wearStatusView, Match());
        Gap(body, 16);
        RenderRollControls();
    }

#if LAUNCHER_PLAY
    private async Task ChooseWatchPlayStoreAsync(string packageName)
    {
        var token = updateLifetime.Token;
        try
        {
            using var client = WearableClass.GetNodeClient(this);
            var connected = await client.GetConnectedNodesAsync().WaitAsync(TimeSpan.FromSeconds(8), token);
            if (IsDestroyed || IsFinishing || page != WearSettingsPage) return;

            var watches = connected.Where(node => !string.IsNullOrEmpty(node.Id))
                .OrderByDescending(node => node.IsNearby).ToArray();
            if (watches.Length == 0)
            {
                Toast(Localize(Resource.String.ui_no_connected_watch_found_pair_your_watch_with_this));
                return;
            }
            if (watches.Length == 1)
            {
                await OpenWatchPlayStoreAsync(packageName, watches[0].Id!, token);
                return;
            }

            Choose(Resource.String.ui_play_wear_choose_watch, watches.Select(watch => watch.DisplayName!).ToArray(),
                index => _ = OpenWatchPlayStoreAsync(packageName, watches[index].Id!, token));
        }
        catch (OperationCanceledException) when (token.IsCancellationRequested) { }
        catch (Exception error) when (error is TimeoutException or Java.Lang.Exception)
        {
            if (!IsDestroyed && !IsFinishing) Toast(Localize(Resource.String.ui_play_wear_open_failed));
        }
    }

    private async Task OpenWatchPlayStoreAsync(string packageName, string nodeId, CancellationToken token)
    {
        try
        {
            token.ThrowIfCancellationRequested();
            using var uri = Android.Net.Uri.Parse($"market://details?id={packageName}");
            using var intent = new Intent(Intent.ActionView, uri);
            intent.AddCategory(Intent.CategoryBrowsable);
            using var executor = ContextCompat.GetMainExecutor(this)!;
            using var remote = new RemoteActivityHelper(this, executor);
            using var request = remote.StartRemoteActivity(intent, nodeId);
            await Task.Run(() => request.Get(10, Java.Util.Concurrent.TimeUnit.Seconds), token);
            if (!IsDestroyed && !IsFinishing) Toast(Localize(Resource.String.ui_play_wear_check_watch));
        }
        catch (OperationCanceledException) when (token.IsCancellationRequested) { }
        catch (Java.Lang.Exception)
        {
            if (!IsDestroyed && !IsFinishing) Toast(Localize(Resource.String.ui_play_wear_open_failed));
        }
    }
#endif

    private async Task OpenWearReleaseNotesAsync(bool companion)
    {
        try
        {
            var release = companion
                ? await AppUpdates.CheckWearCompanionAsync(updateLifetime.Token)
                : (await AppUpdates.CheckWatchFaceAsync(updateLifetime.Token))?.Release;
            if (IsDestroyed)
                return;
            if (AppUpdates.NotesUri(release) is { } notes)
                OpenUrl(notes.AbsoluteUri);
            else
                Toast(Localize(Resource.String.ui_release_notes_unavailable));
        }
        catch (OperationCanceledException) { }
        catch (Exception e) when (e is HttpRequestException or IOException or System.Text.Json.JsonException)
        {
            if (!IsDestroyed)
                Toast(Localize(Resource.String.ui_release_notes_unavailable));
        }
    }

    private void SyncRollAccent(bool force = false)
    {
        if (!resumed) return;

        bool matchAccent = WearRollPublisher.Settings(this).GetBoolean(RollSync.Accent, true);
        WearAccentPublisher.Publish(this, palette.SourceAccent, matchAccent, capturingStudioHome, force);
    }

    private void SyncRollAppearance()
    {
        if (!LauncherDistribution.IsPlay || !resumed || capturingStudioHome)
            return;

        var prefs = WearRollPublisher.Settings(this);
        var glass = state.GlassAppearance;
        bool wash = prefs.GetBoolean(RollAppearance.MatchWallpaper, false);
        int? wallpaper = wash ? WallpaperColours()?.Dominant.ToArgb() : null;
        int tint = glass.BackgroundColour is { } hex ? Android.Graphics.Color.ParseColor(hex).ToArgb() : palette.Panel.ToArgb();
        WearRollPublisher.AppearanceChanged(RollAppearance.FromLauncher(
            prefs.GetBoolean(RollAppearance.MatchGlass, false), state.LiquidGlassCards, palette.Light,
            tint, glass.BackgroundOpacity, wash, wallpaper,
            prefs.GetBoolean(RollAppearance.MatchClock, false), state.HomeClockFont, state.HomeClockWeight));
    }

    private void RenderRollControls()
    {
        SectionCaption(body, Localize(Resource.String.ui_roll_settings));
        Paragraph(Localize(LauncherDistribution.IsPlay
            ? Resource.String.ui_play_roll_sync_description
            : Resource.String.ui_roll_sync_description));
        var prefs = WearRollPublisher.Settings(this);
        void Changed()
        {
            WearRollPublisher.Start(this, state.Timers);
            RenderBody();
        }
        void Choice(string key, string title, params (string Value, string Label)[] options)
        {
            string? current = prefs.GetString(key, "watch");
            string label = options.FirstOrDefault(o => o.Value == current).Label ?? options[0].Label;
            SettingRow(body, title, label, () => Sheet(title, (panel, dialog) =>
            {
                foreach (var option in options)
                    SettingRow(panel, option.Label, option.Value == current ? Localize(Resource.String.ui_roll_selected) : "", () =>
                    {
                        prefs.Edit()!.PutString(key, option.Value)!.Apply();
                        dialog.Dismiss();
                        Changed();
                    });
            }));
        }
        if (!LauncherDistribution.IsPlay)
        {
            Choice(RollSync.Clock, Localize(Resource.String.ui_roll_time_format), ("watch", Localize(Resource.String.ui_roll_follow_watch)), ("12", Localize(Resource.String.ui_roll_12_hour)), ("24", Localize(Resource.String.ui_roll_24_hour)));
            Choice(RollSync.Layout, Localize(Resource.String.ui_layout), ("watch", Localize(Resource.String.ui_roll_follow_watch)), ("daily", Localize(Resource.String.ui_roll_daily_layout)), ("pure", Localize(Resource.String.ui_roll_pure_layout)));
            Choice(RollSync.Date, Localize(Resource.String.ui_roll_show_date), ("watch", Localize(Resource.String.ui_roll_follow_watch)), ("on", Localize(Resource.String.ui_on)), ("off", Localize(Resource.String.ui_off)));
            Choice(RollSync.AmbientDate, Localize(Resource.String.ui_roll_show_ambient_date), ("watch", Localize(Resource.String.ui_roll_follow_watch)), ("on", Localize(Resource.String.ui_on)), ("off", Localize(Resource.String.ui_off)));
        }
        ToggleRow(body, Localize(Resource.String.ui_roll_match_accent), prefs.GetBoolean(RollSync.Accent, true), enabled =>
        {
            prefs.Edit()!.PutBoolean(RollSync.Accent, enabled)!.Apply();
            SyncRollAccent();
            Changed();
        });
        if (LauncherDistribution.IsPlay)
        {
            AppearanceToggle(RollAppearance.MatchGlass, Resource.String.ui_roll_match_glass);
            AppearanceToggle(RollAppearance.MatchClock, Resource.String.ui_roll_match_clock_style);
            AppearanceToggle(RollAppearance.MatchWallpaper, Resource.String.ui_roll_match_wallpaper_colour);
        }
        ToggleRow(body, Localize(Resource.String.ui_roll_show_phone_activity), prefs.GetBoolean(RollSync.Activity, false), enabled =>
        {
            prefs.Edit()!.PutBoolean(RollSync.Activity, enabled)!.Apply();
            Changed();
        });
        body.AddView(Button(Localize(Resource.String.ui_roll_sync_settings), () =>
        {
            SyncRollAppearance();
            WearRollPublisher.SyncNow(this, state.Timers);
            SyncRollAccent(force: true);
            Toast(Localize(Resource.String.ui_roll_sync_queued));
        }), Match());
        Paragraph(Localize(Resource.String.ui_roll_complication_help));

        void AppearanceToggle(string key, int label) =>
            ToggleRow(body, Localize(label), prefs.GetBoolean(key, false), enabled =>
            {
                prefs.Edit()!.PutBoolean(key, enabled)!.Apply();
                SyncRollAppearance();
            });
    }

    private void WearMessage(string message)
    {
        wearStatus = message;
        if (page == WearSettingsPage && wearStatusView is not null)
            wearStatusView.Text = message;
        else
            Toast(message);
    }

    private async Task CheckWatchFaceUpdateAsync(WatchFaceAction action = WatchFaceAction.AutomaticUpdate)
    {
        if (LauncherDistribution.IsPlay) return;
        bool manual = action != WatchFaceAction.AutomaticUpdate;
        bool firstInstall = action == WatchFaceAction.FirstInstall;
        if (watchUpdateBusy)
        {
            if (manual) WearMessage(Localize(Resource.String.ui_checking_your_watch_try_again_in_a_moment));
            return;
        }
        if (!manual && Android.OS.SystemClock.ElapsedRealtime() < nextWatchUpdateCheck)
            return;

        watchUpdateBusy = true;
        if (manual) WearMessage(Localize(Resource.String.ui_connecting_to_your_watch));
        try
        {
            using var nodes = WearableClass.GetNodeClient(this);
            var connected = await nodes.GetConnectedNodesAsync()
                .WaitAsync(TimeSpan.FromSeconds(8), updateLifetime.Token);
            using var messages = WearableClass.GetMessageClient(this);
            bool unsupported = false;
            bool foundInstalledFace = false;
            bool foundEmptyWatch = false;
            foreach (var node in connected.OrderByDescending(node => node.IsNearby))
            {
                string? result;
                try { result = await RequestWatchAsync(messages, node.Id!, "version", [], 8); }
                catch (Exception e) when (e is TimeoutException or Android.Gms.Common.Apis.ApiException) { continue; }
                if (result == "unsupported")
                {
                    unsupported = true;
                    continue;
                }
                if (!long.TryParse(result, NumberStyles.None, CultureInfo.InvariantCulture, out long installedBuild))
                    continue;
                foundInstalledFace |= installedBuild > 0;
                foundEmptyWatch |= installedBuild == 0;
                if (firstInstall != (installedBuild == 0))
                    continue;

                if (!manual)
                    nextWatchUpdateCheck = Android.OS.SystemClock.ElapsedRealtime() + (long)TimeSpan.FromHours(1).TotalMilliseconds;
                if (manual) WearMessage(Localize(Resource.String.ui_checking_kevlog_for_launcher_roll));
                var update = await AppUpdates.CheckWatchFaceAsync(updateLifetime.Token);
                if (IsDestroyed || !resumed)
                    return;
                if (update is null || update.Release.Build <= installedBuild)
                {
                    if (manual) WearMessage(update is null ? Localize(Resource.String.ui_no_launcher_roll_release_is_available_yet) : Localize(Resource.String.ui_launcher_roll_is_up_to_date));
                    return;
                }
                string nodeId = node.Id!;
                if (!manual && !OfferedWatchUpdates.Add((nodeId, update.Release.Build)))
                    continue;

                if (manual) WearMessage(Localize(Resource.String.ui_launcher_roll_value_is_available_for_value, update.Release.Version, node.DisplayName));
                Confirm(firstInstall ? Localize(Resource.String.ui_install_launcher_roll) : Localize(Resource.String.ui_update_launcher_roll),
                    Localize(Resource.String.ui_value_version_value_on_value, Localize(firstInstall ? Resource.String.ui_watch_install : Resource.String.ui_watch_update_to), update.Release.Version, node.DisplayName),
                    firstInstall ? Localize(Resource.String.ui_download_and_install) : Localize(Resource.String.ui_download_and_update),
                    () => _ = InstallWatchFaceAsync(nodeId, update), AppUpdates.NotesUri(update.Release));
                return;
            }
            if (manual) WearMessage((firstInstall, foundInstalledFace, foundEmptyWatch, unsupported) switch
            {
                (true, true, _, _) => Localize(Resource.String.ui_launcher_roll_is_already_installed_select_it_in_your),
                (false, _, true, _) => Localize(Resource.String.ui_launcher_roll_is_available_for_first_time_setup_tap),
                (_, _, _, true) => Localize(Resource.String.ui_installing_from_launcher_requires_wear_os_6_or_later),
                _ when connected.Count == 0 => Localize(Resource.String.ui_no_connected_watch_found_pair_your_watch_with_this),
                _ => Localize(Resource.String.ui_launcher_couldn_t_reach_its_watch_companion_install_or)
            });
        }
        catch (OperationCanceledException) { }
        catch (Exception error)
        {
            Log.Debug("LauncherWear", $"Watch face check failed: {error.Message}");
            if (manual && !IsDestroyed) WearMessage(Localize(Resource.String.ui_could_not_connect_to_the_watch_or_check_kevlog));
        }
        finally
        {
            watchUpdateBusy = false;
            if (!manual && nextWatchUpdateCheck <= Android.OS.SystemClock.ElapsedRealtime())
                nextWatchUpdateCheck = Android.OS.SystemClock.ElapsedRealtime() + (long)TimeSpan.FromMinutes(2).TotalMilliseconds;
        }
    }

    private async Task<string> RequestWatchAsync(MessageClient client, string node, string path, byte[] data, int seconds = 60)
    {
        using var reply = await client.SendRequest(node, WatchFaceRpc + path, data)!
            .AsAsync<Java.Lang.Object>().WaitAsync(TimeSpan.FromSeconds(seconds), updateLifetime.Token);
        var bytes = JNIEnv.GetArray<byte>(reply.Handle)
            ?? throw new InvalidDataException("The watch returned an empty response.");
        return Encoding.UTF8.GetString(bytes);
    }

    private async Task InstallWatchFaceAsync(string nodeId, WatchFaceRelease update)
    {
        if (watchUpdateBusy)
            return;
        watchUpdateBusy = true;
        if (page == WearSettingsPage) WearMessage(Localize(Resource.String.ui_downloading_launcher_roll));
        string apkPath = Path.Combine(CacheDir!.AbsolutePath, "launcher-roll-" + Guid.NewGuid().ToString("N") + ".apk");
        try
        {
            await AppUpdates.DownloadAsync(update.Release, apkPath, _ => { }, updateLifetime.Token);
            byte[] apk = await File.ReadAllBytesAsync(apkPath, updateLifetime.Token);
            byte[] token = Encoding.UTF8.GetBytes(update.ValidationToken);
            byte[] request = new byte[10 + token.Length + apk.Length];
            BinaryPrimitives.WriteInt64BigEndian(request, update.Release.Build);
            BinaryPrimitives.WriteUInt16BigEndian(request.AsSpan(8), (ushort)token.Length);
            token.CopyTo(request, 10);
            apk.CopyTo(request, 10 + token.Length);
            if (page == WearSettingsPage) WearMessage(Localize(Resource.String.ui_sending_launcher_roll_to_your_watch));
            using var messages = WearableClass.GetMessageClient(this);
            string result = await RequestWatchAsync(messages, nodeId, "install", request);
            if (!IsDestroyed) WearMessage(result switch
            {
                "added" => Localize(Resource.String.ui_launcher_roll_installed_select_it_in_your_watch_face),
                "updated" => Localize(Resource.String.ui_launcher_roll_updated_on_your_watch),
                "current" => Localize(Resource.String.ui_launcher_roll_is_already_up_to_date),
                "no-slot" => Localize(Resource.String.ui_your_watch_has_no_available_launcher_watch_face_slot),
                _ => Localize(Resource.String.ui_your_watch_could_not_install_launcher_roll)
            });
        }
        catch (OperationCanceledException) { }
        catch (Exception error)
        {
            Log.Debug("LauncherWear", $"Watch face install failed: {error.Message}");
            if (!IsDestroyed) WearMessage(Localize(Resource.String.ui_launcher_couldn_t_send_the_watch_face_reconnect_your));
        }
        finally
        {
            File.Delete(apkPath);
            watchUpdateBusy = false;
        }
    }
}
