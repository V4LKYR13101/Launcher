using LauncherApp.Services;
using Android.App;
using Android.Content.Res;
using Android.Graphics;
using Android.Graphics.Drawables;
using Android.Media;
using Android.Media.Session;
using Android.OS;
using Android.Views;
using Android.Widget;
using LauncherApp.UI;

namespace LauncherApp;

public partial class MainActivity
{
    private SeekBar? mediaProgress;
    private TextView? mediaTime;
    private long mediaDuration;
    private bool mediaSeeking;
    private bool mediaCanSeek;
    private long homeWaveTime;
    private void MediaChanged() => RunOnUiThread(() =>
    {
        if (!resumed) return;
        RefreshMediaArtwork();
    });
    private void RefreshMediaAppearance()
    {
        if (!resumed) return;
        bool editing = page == "Root" && WorkspaceEditing.NoteId is not null;
        if (state.UseArtworkPalette && palette.SourceAccent != (ArtworkPaletteHex() ?? state.Accent) &&
            !editing && !searching && CurrentFocus is not EditText && openSheetCount == 0)
            Render();
        else if (!editing && !searching && page is "Tiles" or "Root")
            RefreshBodyInPlace();
    }
    private static string TrackTime(long milliseconds)
    {
        var span = TimeSpan.FromMilliseconds(Math.Max(0, milliseconds));
        return $"{(int)span.TotalMinutes:00}:{span.Seconds:00}";
    }
    private void AddMediaPlayer(bool home = false)
    {
        var controller = media.Controller;
        if (!state.ShowMediaCard || controller is null || controller.PlaybackState?.State is not (PlaybackStateCode.Playing or PlaybackStateCode.Paused or PlaybackStateCode.Buffering or PlaybackStateCode.Connecting))
            return;
        var metadata = controller.Metadata;
        string app = apps.FirstOrDefault(a => a.PackageName == controller.PackageName)?.Label ?? controller.PackageName ?? "Media";
        string title = metadata?.GetString(MediaMetadata.MetadataKeyTitle) ?? app;
        string artist = metadata?.GetString(MediaMetadata.MetadataKeyArtist) ?? metadata?.GetString(MediaMetadata.MetadataKeyAlbumArtist) ?? "";
        var card = new FrameLayout(this) { ClipToOutline = true };
        // Today already mounts the player inside its Now Playing glass card.
        bool glass = !home && liquidGlass is not null;
        card.Background = Background(home || glass ? Color.Transparent : palette.Card, 24);
        var ink = home || glass ? palette.Text : Color.White;
        var mutedInk = home || glass ? palette.Muted : new Color(190, 190, 190);
        void OpenPlayer() => WithAppUnlock(controller.PackageName!, OpenPlayerUnlocked);
        void OpenPlayerUnlocked()
        {
            try
            {
                var intent = PackageManager?.GetLaunchIntentForPackage(controller.PackageName!);
                if (intent is not null)
                {
                    intent.AddFlags(Android.Content.ActivityFlags.NewTask | Android.Content.ActivityFlags.ResetTaskIfNeeded);
                    OpenIntent(intent);
                    return;
                }
                var appEntry = apps.FirstOrDefault(a => a.PackageName == controller.PackageName);
                if (appEntry is not null)
                {
                    StartAppDirect(appEntry);
                    return;
                }
                if (controller.SessionActivity is { } activity)
                {
                    activity.Send();
                    return;
                }
                Toast(Localize(Resource.String.ui_this_player_does_not_expose_an_app_screen));
            }
            catch (PendingIntent.CanceledException)
            {
                var intent = PackageManager?.GetLaunchIntentForPackage(controller.PackageName!);
                if (intent is not null)
                    OpenIntent(intent);
            }
        }
        if (!home)
        {
            BindTapHaptics(card);
            card.Click += (_, _) => OpenPlayer();
            card.ContentDescription = Localize(Resource.String.ui_now_playing_open) + app;
        }
        var art = homeMediaArtwork ?? MediaArtwork(metadata);
        if (!home && art is not null)
        {
            var cover = new ImageView(this) { Alpha = glass ? .20f : .55f };
            cover.SetScaleType(ImageView.ScaleType.CenterCrop);
            cover.SetImageBitmap(art);
            card.AddView(cover, new FrameLayout.LayoutParams(-1, -1));
        }
        if (!home && !glass)
        {
            var shade = new View(this) { Background = new GradientDrawable(GradientDrawable.Orientation.TlBr, [new Color(0, 0, 0, 180).ToArgb(), new Color(0, 0, 0, 190).ToArgb()]) };
            card.AddView(shade, new FrameLayout.LayoutParams(-1, -1));
        }
        var content = Stack();
        bool compactLandscape = home && Resources!.Configuration is { ScreenWidthDp: >= 540, ScreenHeightDp: < 480 };
        if (compactLandscape)
        {
            content.Orientation = Android.Widget.Orientation.Horizontal;
            content.SetGravity(GravityFlags.CenterVertical);
        }
        content.SetPadding(Dp(14), Dp(8), Dp(14), Dp(7));
        card.AddView(content, new FrameLayout.LayoutParams(-1, home ? -2 : -1));
        var transport = controller.GetTransportControls();
        long supported = controller.PlaybackState?.Actions ?? 0;
        mediaCanSeek = (supported & PlaybackState.ActionSeekTo) != 0;
        void SelectPlayer()
        {
            var players = media.Candidates.DistinctBy(c => c.PackageName).ToArray();
            Choose(Resource.String.ui_media_player, players.Select(c => PackageLabel(c.PackageName!)).ToArray(), i => media.SelectPackage(players[i].PackageName!), Array.FindIndex(players, c => c.PackageName == controller.PackageName));
        }
        var actions = controller.PlaybackState?.CustomActions ?? [];
        PlaybackState.CustomAction? Custom(params string[] names) => actions.FirstOrDefault(a => names.Any(n => ((a.Name?.ToString() ?? "") + " " + a.Action).Contains(n, StringComparison.OrdinalIgnoreCase)));
        View Control(string glyph, string label, Action? action, bool circle = false, int size = 48)
        {
            var button = new FrameLayout(this) { ContentDescription = action is null ? label + Localize(Resource.String.ui_unavailable_for_this_player) : label, Alpha = action is null ? .32f : 1, Clickable = true, Enabled = action is not null };
            if (circle)
                button.Background = Background(new Color(ink.R, ink.G, ink.B, (byte)24), 30);
            button.AddView(new GlyphView(this, glyph, ink), new FrameLayout.LayoutParams(Dp(23), Dp(23), GravityFlags.Center));
            button.LayoutParameters = new LinearLayout.LayoutParams(Dp(size), Dp(size));
            TouchFeedback(button, 24, action is null ? HapticCue.None : HapticCue.Tap);
            button.Click += (_, _) => { if (action is null) return; try { action(); } catch (Java.Lang.SecurityException) { Toast(Localize(Resource.String.ui_playback_control_is_unavailable)); } };
            return button;
        }
        int routeHeight = (int)Math.Max(48, 11 * FontScale * 1.3f), trackHeight = (int)Math.Max(30, 13 * FontScale * 1.3f), timeHeight = (int)Math.Max(20, 10 * FontScale * 1.3f);
        var route = Stack(true);
        route.SetGravity(GravityFlags.CenterVertical);
        var output = Text(connections.AudioDeviceName() ?? app, 10, true, home || glass ? ink : new Color(230, 230, 230));
        output.SetSingleLine(true);
        output.Ellipsize = Android.Text.TextUtils.TruncateAt.End;
        output.ContentDescription = Localize(Resource.String.ui_choose_media_player);
        TouchFeedback(output);
        output.Click += (_, _) => SelectPlayer();
        route.AddView(output, new LinearLayout.LayoutParams(0, Dp(routeHeight), 1));
        var repeat = Custom("repeat");
        if (repeat is not null)
            route.AddView(Control("repeat", Localize(Resource.String.ui_repeat), () => transport?.SendCustomAction(repeat, null)));
        if (!home) content.AddView(route, Match(Dp(routeHeight)));
        var track = Text(title + (string.IsNullOrEmpty(artist) ? "" : "  ·  " + artist), 13, true, ink);
        track.SetSingleLine(true);
        track.Ellipsize = Android.Text.TextUtils.TruncateAt.Marquee;
        track.Selected = true;
        if (home)
        {
            route.AddView(track, 0, new LinearLayout.LayoutParams(0, Dp(routeHeight), 2));
            track.Gravity = GravityFlags.CenterVertical;
            output.Gravity = GravityFlags.End | GravityFlags.CenterVertical;
            content.AddView(route, compactLandscape ? new LinearLayout.LayoutParams(0, Dp(routeHeight), 1) : Match(Dp(routeHeight)));
        }
        else
            content.AddView(track, Match(Dp(trackHeight)));
        BindTapHaptics(track);
        track.Click += (_, _) => OpenPlayer();
        mediaDuration = metadata?.GetLong(MediaMetadata.MetadataKeyDuration) ?? 0;
        var seekAccent = glass ? palette.Action : Color.ParseColor(Launcher.Core.ColorContrast.ForDarkSurface(palette.SourceAccent));
        mediaProgress = home ? new ArtworkSeekBar(this, mediaColours?.Accent ?? Color.ParseColor(palette.SourceAccent), ink, homeWaveTime) : new SeekBar(this);
        mediaProgress.Max = 1000;
        mediaProgress.ProgressTintList = ColorStateList.ValueOf(seekAccent);
        mediaProgress.SplitTrack = false;
        mediaProgress.ProgressBackgroundTintList = ColorStateList.ValueOf(new Color(ink.R, ink.G, ink.B, (byte)80));
        mediaProgress.SetPadding(Dp(8), 0, Dp(8), 0);
        var thumb = Background(seekAccent, 12, ink);
        thumb.SetSize(Dp(12), Dp(12));
        mediaProgress.SetThumb(thumb);
        mediaProgress.HapticFeedbackEnabled = false;
        var seek = mediaProgress;
        long duration = mediaDuration;
        void Seek(int progress)
        {
            if (duration <= 0 || !seek.Enabled) return;
            try { transport?.SeekTo((long)(duration * (progress / 1000d))); }
            catch (Java.Lang.SecurityException) { Toast(Localize(Resource.String.ui_playback_control_is_unavailable)); }
        }
        seek.StartTrackingTouch += (_, _) => mediaSeeking = true;
        seek.StopTrackingTouch += (_, _) => { Seek(seek.Progress); mediaSeeking = false; Haptic(seek, HapticCue.Selection); };
        seek.ProgressChanged += (_, e) =>
        {
            if (!e.FromUser) return;
            if (!mediaSeeking) Seek(e.Progress); // Keyboard and accessibility actions have no touch-stop event.
            if (mediaTime is not null) mediaTime.Text = TrackTime((long)(duration * (e.Progress / 1000d)));
        };
        seek.ContentDescription = Localize(Resource.String.ui_playback_position);
        var timeline = home ? Stack() : content;
        timeline.AddView(seek, Match(Dp(48)));
        var times = Stack(true);
        mediaTime = Text("00:00", 9, color: mutedInk);
        times.AddView(mediaTime, new LinearLayout.LayoutParams(0, -2, 1));
        times.AddView(Text(mediaDuration > 0 ? TrackTime(mediaDuration) : Localize(Resource.String.ui_live), 9, color: mutedInk));
        timeline.AddView(times, Match(Dp(timeHeight)));
        if (home) AddHomeMediaTimeline(timeline);
        var controls = Stack(true);
        controls.SetGravity(GravityFlags.Center);
        var previous = new LinearLayout.LayoutParams(Dp(48), Dp(48));
        previous.SetMargins(Dp(9), 0, Dp(9), 0);
        controls.AddView(Control("previous", Localize(Resource.String.ui_previous_track), (supported & PlaybackState.ActionSkipToPrevious) != 0 ? () => transport?.SkipToPrevious() : null, true), previous);
        bool canPlay = (supported & (media.Playing ? PlaybackState.ActionPause : PlaybackState.ActionPlay) | supported & PlaybackState.ActionPlayPause) != 0;
        controls.AddView(Control(media.Playing ? "pause" : "play", media.Playing ? Localize(Resource.String.ui_pause_playback) : Localize(Resource.String.ui_resume_playback), canPlay ? () => { if (media.Playing) transport?.Pause(); else transport?.Play(); }
        : null, true), new LinearLayout.LayoutParams(Dp(48), Dp(48)));
        var next = new LinearLayout.LayoutParams(Dp(48), Dp(48));
        next.SetMargins(Dp(9), 0, Dp(9), 0);
        controls.AddView(Control("next", Localize(Resource.String.ui_next_track), (supported & PlaybackState.ActionSkipToNext) != 0 ? () => transport?.SkipToNext() : null, true), next);
        content.AddView(controls, compactLandscape ? new LinearLayout.LayoutParams(-2, Dp(52)) : Match(Dp(52)));
        UpdateMediaProgress();
        if (home)
        {
            homeMediaTransport = card;
            card.LayoutChange += (_, _) => { PositionHomeBattery(); PositionHomeDownloads(); };
        }
        var lp = home ? Match() : Match(Dp(routeHeight + trackHeight + timeHeight + 115));
        lp.SetMargins(0, 0, 0, Dp(16));
        body.AddView(card, lp);
    }
    private void UpdateMediaProgress()
    {
        if (mediaProgress is null || mediaSeeking)
            return;
        var playback = media.Controller?.PlaybackState;
        if (mediaProgress is ArtworkSeekBar wave)
            wave.SetPlaying(playback?.State == PlaybackStateCode.Playing && playback.PlaybackSpeed != 0);
        double position = playback?.Position ?? 0;
        if (media.Playing && playback is not null)
            position += Math.Max(0, SystemClock.ElapsedRealtime() - playback.LastPositionUpdateTime) * playback.PlaybackSpeed;
        if (mediaDuration > 0)
            position = Math.Min(position, mediaDuration);
        mediaProgress.Enabled = mediaDuration > 0 && mediaCanSeek;
        mediaProgress.Progress = mediaDuration > 0 ? (int)Math.Clamp(position / mediaDuration * 1000, 0, 1000) : 0;
        string elapsed = mediaDuration > 0 ? TrackTime((long)position) : "";
        if (mediaTime is not null && mediaTime.Text != elapsed)
            mediaTime.Text = elapsed;
    }
}
