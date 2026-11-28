
using Android.App;
using Android.Widget;

namespace LauncherApp.Services.Speech;

public static class KokoroReaderDialog
{
    private static readonly (int Id, string Name, int Description)[] Voices =
    [
        (3, "Heart", Resource.String.interface_us_female_voice),
        (2, "Bella", Resource.String.interface_us_female_voice),
        (6, "Nicole", Resource.String.interface_us_female_voice),
        (10, "Skye", Resource.String.interface_us_female_voice),
        (11, "Adam", Resource.String.interface_us_male_voice),
        (14, "Fenrir", Resource.String.interface_us_male_voice),
        (16, "Michael", Resource.String.interface_us_male_voice),
        (21, "Emma", Resource.String.interface_uk_female_voice),
        (24, "Daniel", Resource.String.interface_uk_male_voice),
        (26, "George", Resource.String.interface_uk_male_voice),
        (27, "Lewis", Resource.String.interface_uk_male_voice)
    ];

    public static void Show(
        Activity activity,
        string? initialText = null)
    {
        // If required model files are missing, offer installation.
        if (!KokoroModelInstaller.IsInstalled(activity))
        {
            if (activity is MainActivity launcher)
                launcher.OpenSpeechSettings(() => Show(activity, initialText));

            return;
        }

        var speech = LauncherSpeech.Instance;
        var saved = SpeechPreferences.Load(activity);

        var layout = new LinearLayout(activity)
        {
            Orientation = Orientation.Vertical
        };

        layout.SetPadding(32, 12, 32, 12);

        // -----------------------------------------
        // TEXT INPUT
        // -----------------------------------------

        var textInput = new EditText(activity)
        {
            Hint = Localize(Resource.String.ui_enter_text_to_speak),
            Text = initialText ?? ""
        };

        textInput.SetSingleLine(false);
        textInput.SetMinLines(3);
        textInput.SetMaxLines(6);

        layout.AddView(textInput);

        // -----------------------------------------
        // VOICE SELECTION
        // -----------------------------------------

        layout.AddView(new TextView(activity)
        {
            Text = Localize(Resource.String.ui_voice)
        });

        var voiceSpinner = new Spinner(activity);

        var adapter = new ArrayAdapter<string>(
            activity,
            Android.Resource.Layout.SimpleSpinnerItem,
            Voices.Select(v => Localize(v.Description, v.Name)).ToArray());

        adapter.SetDropDownViewResource(
            Android.Resource.Layout.SimpleSpinnerDropDownItem);

        voiceSpinner.Adapter = adapter;

        // Restore previously selected voice.
        int voiceIndex = Array.FindIndex(
            Voices,
            voice => voice.Id == saved.VoiceId);

        voiceSpinner.SetSelection(
            voiceIndex >= 0 ? voiceIndex : 0);

        layout.AddView(voiceSpinner);

        // -----------------------------------------
        // SPEAKING SPEED
        // -----------------------------------------

        layout.AddView(new TextView(activity)
        {
            Text = Localize(Resource.String.ui_speaking_speed_0_5x_to_2_0x)
        });

        var speedBar = new SeekBar(activity)
        {
            Max = 150
        };

        // Restore previously selected speed.
        speedBar.Progress = Math.Clamp(
            (int)Math.Round(
                (saved.Speed - 0.5f) * 100),
            0,
            150);

        layout.AddView(speedBar);

        // -----------------------------------------
        // VOLUME
        // -----------------------------------------

        layout.AddView(new TextView(activity)
        {
            Text = Localize(Resource.String.ui_volume)
        });

        var volumeBar = new SeekBar(activity)
        {
            Max = 100
        };

        // Restore previously selected volume.
        volumeBar.Progress = Math.Clamp(
            (int)Math.Round(saved.Volume * 100),
            0,
            100);

        layout.AddView(volumeBar);

        // -----------------------------------------
        // QUEUE SPEECH
        // -----------------------------------------

        var queueButton = new Button(activity)
        {
            Text = Localize(Resource.String.ui_queue_speech)
        };

        queueButton.Click += (_, _) =>
        {
            string text = textInput.Text ?? "";

            if (string.IsNullOrWhiteSpace(text))
            {
                Toast.MakeText(
                    activity,
                    Localize(Resource.String.ui_enter_some_text_to_speak),
                    ToastLength.Short)?.Show();

                return;
            }

            int index = voiceSpinner.SelectedItemPosition;

            if (index < 0 || index >= Voices.Length)
                index = 0;

            var options = new SpeechOptions
            {
                VoiceId = Voices[index].Id,
                Speed = 0.5f + speedBar.Progress / 100f,
                Volume = volumeBar.Progress / 100f,
                SilenceScale = 0.2f
            };

            // IMPORTANT:
            // Save the selected voice, speed and volume
            // so they persist after Launcher restarts.
            SpeechPreferences.Save(activity, options);

            // Add speech to the existing background queue.
            speech.Enqueue(
                text,
                options,
                Localize(Resource.String.interface_launcher_reader));

            Toast.MakeText(
                activity,
                Localize(Resource.String.ui_added_to_speech_queue),
                ToastLength.Short)?.Show();
        };

        layout.AddView(queueButton);

        // -----------------------------------------
        // PLAYBACK CONTROLS
        // -----------------------------------------

        var pauseButton = new Button(activity)
        {
            Text = Localize(Resource.String.ui_pause)
        };

        pauseButton.Click += (_, _) =>
            speech.Pause();

        var resumeButton = new Button(activity)
        {
            Text = Localize(Resource.String.ui_resume)
        };

        resumeButton.Click += (_, _) =>
            speech.Resume();

        var skipButton = new Button(activity)
        {
            Text = Localize(Resource.String.ui_skip_chunk)
        };

        skipButton.Click += (_, _) =>
            speech.Skip();

        var stopButton = new Button(activity)
        {
            Text = Localize(Resource.String.ui_stop_and_clear_queue)
        };

        stopButton.Click += (_, _) =>
            speech.Stop();

        layout.AddView(pauseButton);
        layout.AddView(resumeButton);
        layout.AddView(skipButton);
        layout.AddView(stopButton);

        // -----------------------------------------
        // DISPLAY DIALOG
        // -----------------------------------------

        var scroll = new ScrollView(activity);

        scroll.AddView(layout);

        using var builder = new AlertDialog.Builder(activity);
        builder.SetTitle(Localize(Resource.String.ui_kokoro_speech));
        builder.SetView(scroll);
        builder.SetNegativeButton(Localize(Resource.String.ui_close), (_, _) => { });
        builder.Show();
    }
}
