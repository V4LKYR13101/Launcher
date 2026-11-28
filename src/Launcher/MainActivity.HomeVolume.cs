using Android.App;
using Android.Content;
using Android.Content.Res;
using Android.Media;
using Android.OS;
using Android.Provider;
using Android.Views;
using Android.Widget;
using LauncherApp.UI;
using Stream = Android.Media.Stream;

namespace LauncherApp;

public partial class MainActivity
{
    private const string SoundAssistantPackage = "com.samsung.android.soundassistant";
    private Dialog? homeVolumeSheet;

    private void AddHomeVolumeShortcut()
    {
        var button = new FrameLayout(this)
        {
            ContentDescription = Localize(Resource.String.ui_media_volume),
            Focusable = true
        };
        button.AddView(new GlyphView(this, "sound", palette.Text)
            { ImportantForAccessibility = ImportantForAccessibility.No },
            new FrameLayout.LayoutParams(Dp(19), Dp(19), GravityFlags.Center));
        TouchFeedback(button, 24);
        button.Click += (_, _) => ShowHomeVolume();
        scene.AddView(button, new FrameLayout.LayoutParams(Dp(48), Dp(48),
            GravityFlags.Top | GravityFlags.Right) { RightMargin = Dp(8) });
    }

    private void ShowHomeVolume()
    {
        if (!IsWallpaperHome || homeVolumeSheet?.IsShowing == true ||
            GetSystemService(AudioService) is not AudioManager audio)
            return;

        // The lifetime of the refresh loop is the lifetime of the visible sheet.
        var rows = new List<Action>();
        bool restrictionShown = false;
        var sheet = Sheet(Localize(Resource.String.ui_sound), (content, dialog) =>
        {
            Paragraph(Localize(Resource.String.ui_home_volume_shared), content);
            var card = Stack();
            card.SetPadding(Dp(14), Dp(10), Dp(14), Dp(4));
            card.Background = Surface(palette.Card, 18);
            content.AddView(card, Match());

            bool fixedVolume = audio.IsVolumeFixed;
            if (fixedVolume)
                Paragraph(Localize(Resource.String.ui_home_volume_fixed), card);

            AddRow(Stream.Music, Resource.String.ui_media_volume);
            AddRow(Stream.Alarm, Resource.String.ui_home_volume_alarm);
            // Ringer and notification streams can be linked or restricted by the device.
            AddRow(Stream.Ring, Resource.String.ui_home_volume_ring);
            Gap(content, 10);

            if (string.Equals(Build.Manufacturer, "samsung", StringComparison.OrdinalIgnoreCase) &&
                PackageManager?.GetLaunchIntentForPackage(SoundAssistantPackage) is { } assistant)
            {
                SettingRow(content, Localize(Resource.String.ui_home_volume_per_app), "Samsung Sound Assistant",
                    () => OpenVolumeDestination(dialog, assistant), "sound");
            }

            content.AddView(Button(Localize(Resource.String.ui_home_volume_system),
                () => OpenVolumeDestination(dialog, new Intent(OperatingSystem.IsAndroidVersionAtLeast(29)
                    ? Settings.Panel.ActionVolume : Settings.ActionSoundSettings))), Match());

            void AddRow(Stream stream, int titleResource)
            {
                var label = Localize(titleResource);
                int min = OperatingSystem.IsAndroidVersionAtLeast(28) ? audio.GetStreamMinVolume(stream) : 0;
                int max = audio.GetStreamMaxVolume(stream);
                if (max <= min)
                    return;

                var row = Stack(true);
                row.SetGravity(GravityFlags.CenterVertical);
                var title = Text(label, 13, true);
                var value = Text("", 12, true, palette.Muted);
                value.ImportantForAccessibility = ImportantForAccessibility.No;
                row.AddView(title, new LinearLayout.LayoutParams(0, -2, 1));
                row.AddView(value);
                card.AddView(row, Match());

                var slider = new SeekBar(this)
                {
                    Max = max - min,
                    Enabled = !fixedVolume,
                    ContentDescription = label,
                    ProgressTintList = ColorStateList.ValueOf(palette.Accent),
                    ThumbTintList = ColorStateList.ValueOf(palette.Accent),
                    ProgressBackgroundTintList = ColorStateList.ValueOf(palette.Divider)
                };
                card.AddView(slider, Match(Dp(48)));
                void ReadBack()
                {
                    int reported = Math.Clamp(audio.GetStreamVolume(stream), min, max);
                    slider.Progress = reported - min;
                    value.Text = $"{reported}/{max}";
                }
                rows.Add(ReadBack);
                ReadBack();

                slider.ProgressChanged += (_, e) =>
                {
                    if (!e.FromUser || !dialog.IsShowing || !resumed || !IsWallpaperHome)
                        return;
                    try
                    {
                        audio.SetStreamVolume(stream, e.Progress + min, VolumeNotificationFlags.RemoveSoundAndVibrate);
                    }
                    catch (Java.Lang.SecurityException)
                    {
                        // Android can block ringer changes that toggle Do Not Disturb.
                        if (!restrictionShown)
                        {
                            restrictionShown = true;
                            Toast(Localize(Resource.String.ui_home_volume_restricted));
                        }
                    }
                    foreach (var read in rows)
                        read();
                };
            }
        });
        homeVolumeSheet = sheet;
        // Each delayed callback posts the next one only while the sheet is still visible.
        var refreshHandler = new Handler(Looper.MainLooper!);
        void Refresh()
        {
            if (!sheet.IsShowing || !resumed || !IsWallpaperHome)
            {
                if (sheet.IsShowing)
                    sheet.Dismiss();
                return;
            }
            foreach (var read in rows)
                read();
            refreshHandler.PostDelayed(Refresh, 300);
        }
        sheet.DismissEvent += (_, _) =>
        {
            refreshHandler.RemoveCallbacksAndMessages(null);
            refreshHandler.Dispose();
            if (ReferenceEquals(homeVolumeSheet, sheet))
                homeVolumeSheet = null;
        };
        refreshHandler.PostDelayed(Refresh, 300);
    }

    private void OpenVolumeDestination(Dialog dialog, Intent intent)
    {
        dialog.Dismiss();
        try { StartActivity(intent); }
        catch (ActivityNotFoundException)
        {
            OpenIntent(new Intent(Settings.ActionSoundSettings));
        }
        catch (Java.Lang.SecurityException)
        {
            OpenIntent(new Intent(Settings.ActionSoundSettings));
        }
    }
}
