using Android.App;
using Android.Content;
using Android.Graphics;
using Android.Graphics.Drawables;
using Android.Views;
using Android.Widget;
using Launcher.Core;
using LauncherApp.Services;
using Path = System.IO.Path;
using Uri = Android.Net.Uri;

namespace LauncherApp;

public partial class MainActivity
{
    private Dialog? studioDialog;
    private LinearLayout? studioList;
    private StudioLibrary? studioLibrary;
    private StudioLibrary Studio => studioLibrary ??= new(Path.Combine(NoBackupFilesDir!.AbsolutePath, "studio"));

    private void AddStudioSetting(LinearLayout parent) =>
        SettingRow(parent, Localize(Resource.String.studio_title), Localize(Resource.String.studio_summary),
            ShowStudio, "photo", Localize(Resource.String.ui_presets));

    private void ShowStudio()
    {
        if (studioDialog?.IsShowing == true || IsDestroyed || IsFinishing) return;
        var sheet = Sheet(Localize(Resource.String.studio_title), (panel, _) =>
        {
            studioList = panel;
            RefreshStudioList();
        }, (footer, _) => DialogActions(footer,
            (Localize(Resource.String.setup_import), PickThemePackage),
            (Localize(Resource.String.studio_export_current), ExportCurrentStudioSetup)));
        studioDialog = sheet;
        sheet.DismissEvent += (_, _) =>
        {
            if (!ReferenceEquals(studioDialog, sheet)) return;
            studioDialog = null;
            studioList = null;
        };
    }

    private void RefreshStudioList()
    {
        if (studioList is not { } panel) return;
        panel.RemoveAllViews();
        IReadOnlyList<StudioSetup> setups;
        try { setups = Studio.List(); }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
            Paragraph(Localize(Resource.String.studio_list_error), panel);
            return;
        }

        if (setups.Count == 0)
        {
            Paragraph(Localize(Resource.String.studio_empty), panel);
            return;
        }

        Paragraph(Localize(Resource.String.studio_switch_hint), panel);
        var library = Studio;
        var sample = StudioPreviewApps();
        int columns = FontScale >= 1.4f || Resources!.Configuration!.ScreenWidthDp < 330 ? 1 : 2;
        for (int i = 0; i < setups.Count; i += columns)
        {
            var row = Stack(true);
            for (int column = 0; column < columns; column++)
            {
                var layout = new LinearLayout.LayoutParams(0, -2, 1) { MarginEnd = column == columns - 1 ? 0 : Dp(10) };
                if (i + column >= setups.Count)
                {
                    row.AddView(new View(this), layout);
                    continue;
                }
                var setup = setups[i + column];
                string name = StudioName(setup.Name);
                string saved = setup.SavedAtUtc.ToLocalTime().ToString("g", UiCulture);
                var card = new FrameLayout(this)
                {
                    Background = Background(palette.Panel, 12),
                    OutlineProvider = ViewOutlineProvider.Background,
                    ClipToOutline = true,
                    ContentDescription = Localize(Resource.String.studio_apply_named, name + ", " + saved)
                };
                TouchFeedback(card);
                BindHoldHaptics(card);
                card.Click += (_, _) => SwitchStudioSetup(setup);
                card.LongClick += (_, _) => ShowStudioOptions(setup);
                int height = Dp(columns == 1 ? 234 : 205);
                card.SetMinimumHeight(height + Dp(38));
                var preview = CreateStudioPreview(() =>
                {
                    using var input = library.Open(setup);
                    return LauncherThemePackage.Read(input);
                }, sample, columns == 1 ? 234 : 205);
                card.AddView(preview, new FrameLayout.LayoutParams(-1, height));
                var haze = Stack();
                haze.ImportantForAccessibility = ImportantForAccessibility.NoHideDescendants;
                haze.AddView(new View(this)
                {
                    Background = new GradientDrawable(GradientDrawable.Orientation.TopBottom,
                        [Color.Transparent.ToArgb(), Color.Black.ToArgb()])
                }, Match(Dp(15)));
                var caption = Stack();
                caption.Background = new ColorDrawable(Color.Black);
                caption.SetPaddingRelative(Dp(10), Dp(2), Dp(10), Dp(7));
                var title = Text(name, 12, true, Color.White);
                title.SetSingleLine(true);
                title.Ellipsize = Android.Text.TextUtils.TruncateAt.End;
                caption.AddView(title, Match());
                caption.AddView(Text(setup.SavedAtUtc.ToLocalTime().ToString("d", UiCulture), 11, color: Color.White), Match());
                haze.AddView(caption, Match());
                card.AddView(haze, new FrameLayout.LayoutParams(-1, -2, GravityFlags.Bottom));
                row.AddView(card, layout);
            }
            panel.AddView(row, Match());
            Gap(panel, 10);
        }
    }

    private void ExportCurrentStudioSetup()
    {
        if (!themeTransferBusy)
            Prompt(Resource.String.studio_setup_name, Localize(Resource.String.studio_default_setup), ExportThemePackage);
    }

    private string StudioName(string? name)
    {
        if (name?.EndsWith(StudioLibrary.Extension, StringComparison.OrdinalIgnoreCase) == true)
            name = name[..^StudioLibrary.Extension.Length];
        if (name?.EndsWith(".bin", StringComparison.OrdinalIgnoreCase) == true)
            name = null;
        string clean = StudioLibrary.CleanName(name);
        return clean.Length == 0 ? Localize(Resource.String.studio_default_setup) : clean;
    }

    private void ShowStudioOptions(StudioSetup setup)
    {
        if (themeTransferBusy) return;
        string saved = setup.SavedAtUtc.ToLocalTime().ToString("g", UiCulture);
        string name = StudioName(setup.Name);
        Choose(name, [Localize(Resource.String.setup_share_file), Localize(Resource.String.setup_save_file), Localize(Resource.String.studio_remove)],
            index =>
            {
                if (index == 2)
                    Confirm(Localize(Resource.String.studio_remove), Localize(Resource.String.studio_remove_detail, name + " · " + saved),
                        Localize(Resource.String.ui_remove), () => RemoveStudioSetup(setup));
                else
                    ExportStudioFile(setup, share: index == 0);
            });
    }

    private void RemoveStudioSetup(StudioSetup setup)
    {
        if (themeTransferBusy) return;
        try
        {
            Studio.Remove(setup);
            RefreshStudioList();
            Toast(Localize(Resource.String.studio_removed));
        }
        catch (Exception ex) when (IsThemeFileError(ex))
        {
            Toast(Localize(Resource.String.studio_remove_error));
        }
    }

    private static string? StudioFileName(ContentResolver resolver, Uri uri)
    {
        try
        {
            using var cursor = resolver.Query(uri, ["_display_name"], null, null, null);
            return cursor?.MoveToFirst() == true ? cursor.GetString(0) : null;
        }
        catch (Java.Lang.RuntimeException) { return null; }
    }
}
