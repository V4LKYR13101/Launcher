using Android.Graphics;
using Android.Views;
using Android.Views.InputMethods;
using Android.Widget;
using LauncherApp.UI;

namespace LauncherApp;

public partial class MainActivity
{
    private const string KeyboardSettingsPage = "Keyboard";

    private void AddKeyboardSetting(LinearLayout parent) =>
        SettingRow(parent, PageLabel(KeyboardSettingsPage),
            Localize(state.LauncherKeyboardEnabled ? Resource.String.keyboard_settings_summary : Resource.String.keyboard_system_active),
            () => Navigate(KeyboardSettingsPage), "typeface", Localize(Resource.String.keyboard_settings_summary));

    private void RenderKeyboardSettings()
    {
        AddKeyboardOptions(AddSettingsCard());
        if (!state.LauncherKeyboardEnabled)
            return;

        AddKeyboardPreview();
    }

    private void AddKeyboardOptions(LinearLayout options)
    {
        ToggleRow(options, Localize(Resource.String.keyboard_enabled), state.LauncherKeyboardEnabled, enabled =>
        {
            state.LauncherKeyboardEnabled = enabled;
            HideKeyboard();
            Save();
            Render();
        }, Localize(Resource.String.keyboard_enabled_detail));
        ToggleRow(options, Localize(Resource.String.keyboard_open_in_all_apps), state.AutoKeyboardInAllApps, enabled =>
        {
            state.AutoKeyboardInAllApps = enabled;
            Save();
        }, Localize(Resource.String.keyboard_open_in_all_apps_detail));
        if (!state.LauncherKeyboardEnabled)
            return;

        string[] backgrounds = [Localize(Resource.String.drawer_background_transparent), Localize(Resource.String.keyboard_solid)];
        int currentBackground = state.TransparentKeyboardBackground ? 0 : 1;
        SettingRow(options, Localize(Resource.String.keyboard_background), backgrounds[currentBackground],
            () => Choose(Resource.String.keyboard_background, backgrounds, index =>
            {
                state.TransparentKeyboardBackground = index == 0;
                Save();
                Render();
            }, currentBackground), "photo");

        string[] colours = ["Automatic", "Black", "White"];
        string[] labels = [Localize(Resource.String.keyboard_automatic), Localize(Resource.String.keyboard_black), Localize(Resource.String.keyboard_white)];
        int currentColour = Math.Max(0, Array.IndexOf(colours, state.KeyboardTextColour));
        SettingRow(options, Localize(Resource.String.keyboard_text_colour), labels[currentColour],
            () => Choose(Resource.String.keyboard_text_colour, labels, index =>
            {
                state.KeyboardTextColour = colours[index];
                Save();
                Render();
            }, currentColour), "typeface");

    }

    private void AddKeyboardPreview()
    {
        var input = new EditText(this)
        {
            Hint = Localize(Resource.String.keyboard_preview),
            Typeface = regular,
            TextSize = 16,
            ImeOptions = ImeAction.Done
        };
        input.SetSingleLine(true);
        input.SetMinimumHeight(Dp(48));
        input.Background = Background(palette.Card, 16);
        input.SetPadding(Dp(16), 0, Dp(16), 0);
        StyleSearchEntry(input, 16);
        input.EditorAction += (_, e) =>
        {
            HideKeyboard();
            e.Handled = true;
        };
        launcherKeyboard = new LauncherKeyboard(input, state, palette, regular, SampleKeyboardBackdrop,
            Localize(Resource.String.ui_done), HideKeyboard);
        body.AddView(input, new LinearLayout.LayoutParams(-1, -2) { TopMargin = Dp(12) });
    }

    private Color SampleKeyboardBackdrop(View keyboard)
    {
        if (keyboard.IsAttachedToWindow && keyboard.IsShown && keyboard.Width > 0 && keyboard.Height > 0 &&
            root.Background is LauncherWallpaperDrawable wallpaper)
        {
            using var bounds = new Rect(0, 0, keyboard.Width, keyboard.Height);
            root.OffsetDescendantRectToMyCoords(keyboard, bounds);
            if (wallpaper.SampleBehind(bounds, root.Width, root.Height) is { } sampled)
                return sampled;
        }
        return GlassAppSurface();
    }
}
