using Android.Content;
using Android.Graphics;
using Android.Provider;
using Android.Text;
using Android.Views;
using Android.Views.InputMethods;
using Android.Widget;
using Launcher.Core;

namespace LauncherApp;

public partial class MainActivity
{
    private const int WallpaperPhotoRequest = 943;

    private string WallpaperSummary() => state.BackgroundSource switch
    {
        "Photo" => Localize(Resource.String.wallpaper_gallery_photo),
        "Colour" => Localize(Resource.String.wallpaper_colour_value, state.BackgroundColour),
        _ => Localize(state.UseWallpaper ? Resource.String.wallpaper_system_all_pages : Resource.String.wallpaper_system_home)
    };

    private void ShowWallpaperChoice()
    {
        string[] choices = [Localize(Resource.String.wallpaper_system), Localize(Resource.String.wallpaper_solid_colour),
            Localize(Resource.String.wallpaper_choose_gallery)];
        if (state.BackgroundSource == "Photo")
            choices = [.. choices, Localize(Resource.String.wallpaper_adjust)];
        Choose(Localize(Resource.String.wallpaper_title), choices, index =>
        {
            switch (index)
            {
                case 0: ChooseSystemBackground(); break;
                case 1: ShowSolidBackgroundChoice(); break;
                case 2: PickBackgroundPhoto(); break;
                case 3: EditBackgroundPhoto(); break;
            }
        }, state.BackgroundSource switch { "Colour" => 1, "Photo" => 2, _ => 0 }, floating: true, footer: (panel, dialog) =>
        {
            ToggleRow(panel, Localize(Resource.String.wallpaper_use_media_artwork), state.UseMediaArtworkWallpaper, enabled =>
            {
                state.UseMediaArtworkWallpaper = enabled;
                Save();
                ApplyBackdrop(PageDimming);
                RefreshLiquidGlassWallpaper();
            });
            AddWallpaperDepthSetting(panel, dialog);
        });
    }

    private void PickBackgroundPhoto()
    {
        if (OperatingSystem.IsAndroidVersionAtLeast(33))
        {
            using var picker = new Intent(MediaStore.ActionPickImages);
            picker.SetType("image/*");
            try
            {
                StartActivityForResult(picker, WallpaperPhotoRequest);
                return;
            }
            catch (ActivityNotFoundException) { }
        }
        using var document = new Intent(Intent.ActionOpenDocument);
        document.AddCategory(Intent.CategoryOpenable);
        document.SetType("image/*");
        document.AddFlags(ActivityFlags.GrantReadUriPermission);
        try { StartActivityForResult(document, WallpaperPhotoRequest); }
        catch (ActivityNotFoundException) { Toast(Localize(Resource.String.wallpaper_picker_unavailable)); }
    }

    private static string? ParseWallpaperColour(string? value)
    {
        string digits = value?.Trim() ?? "";
        if (digits.StartsWith('#')) digits = digits[1..];
        return digits.Length == 6 && digits.All(char.IsAsciiHexDigit) ? "#" + digits.ToUpperInvariant() : null;
    }

    private void ShowSolidBackgroundChoice()
    {
        (int Label, string Hex)[] colours =
        [
            (Resource.String.wallpaper_black, "#000000"), (Resource.String.wallpaper_charcoal, "#292929"),
            (Resource.String.wallpaper_slate, "#586373"), (Resource.String.wallpaper_pearl, "#E5E5E1"),
            (Resource.String.wallpaper_white, "#FFFFFF"), .. AccentPresets
        ];
        string initial = ParseWallpaperColour(state.BackgroundColour) ?? colours[0].Hex;
        EditText input = null!;
        Action apply = null!;
        Sheet(Localize(Resource.String.wallpaper_solid_colour), (panel, dialog) =>
        {
            var choices = colours.Select(c => (Name: Localize(c.Label), c.Hex)).ToList();
            int index = choices.FindIndex(c => c.Hex == initial);
            var updateSelection = AddColourStrip(panel, dialog, choices, Math.Max(0, index), hex =>
            {
                input.Text = hex;
                input.SetSelection(hex.Length);
                return null;
            });
            input = FormField(panel, Localize(Resource.String.wallpaper_colour_code), initial, initial);
            input.ContentDescription = Localize(Resource.String.wallpaper_colour_code);
            input.InputType = InputTypes.ClassText | InputTypes.TextFlagCapCharacters | InputTypes.TextFlagNoSuggestions;
            input.ImeOptions = ImeAction.Done;
            input.Typeface = regular;

            void PreviewColour()
            {
                input.Error = null;
                if (ParseWallpaperColour(input.Text) is not { } hex) return;
                updateSelection(hex);
            }
            apply = () =>
            {
                if (ParseWallpaperColour(input.Text) is not { } hex)
                {
                    input.Error = Localize(Resource.String.ui_use_six_hex_digits_such_as_e4ff00);
                    input.RequestFocus();
                    return;
                }
                dialog.Dismiss();
                ChooseSolidBackground(hex);
            };
            input.TextChanged += (_, _) => PreviewColour();
            input.EditorAction += (_, e) =>
            {
                if (e.ActionId != ImeAction.Done) return;
                e.Handled = true;
                apply();
            };
            PreviewColour();
        }, (footer, dialog) => DialogActions(footer, (Localize(Resource.String.ui_cancel), dialog.Dismiss),
            (Localize(Resource.String.wallpaper_apply), () => apply())), floating: true);
    }
}
