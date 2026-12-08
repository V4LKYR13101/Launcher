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
    private TextView? studioHint;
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
            (Localize(Resource.String.studio_export_current), ExportCurrentStudioSetup)),
            fixedHeader: (header, _) =>
            {
                SettingRow(header, Localize(Resource.String.studio_preview_current), "", PreviewCurrentStudioLook, "photo");
                studioHint = Text(Localize(Resource.String.studio_switch_hint), 13, color: palette.Muted);
                header.AddView(studioHint, Match());
            },
            allowSceneGlass: true,
            createScroller: () => new StudioScrollView(this, Dp(10)));
        studioDialog = sheet;
        sheet.DismissEvent += (_, _) =>
        {
            if (!ReferenceEquals(studioDialog, sheet)) return;
            studioDialog = null;
            studioList = null;
            studioHint = null;
        };
    }

    private void RefreshStudioList()
    {
        if (studioList is not { } panel) return;
        panel.RemoveAllViews();
        if (studioHint is not null) studioHint.Visibility = ViewStates.Gone;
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

        if (studioHint is not null) studioHint.Visibility = ViewStates.Visible;
        var library = Studio;
        var sample = StudioPreviewApps();
        int gap = Dp(10);
        var gallery = new StudioGrid(this) { Orientation = Orientation.Vertical };
        panel.AddView(gallery, Match());
        for (int i = 0; i < setups.Count; i += 2)
        {
            var row = Stack(true);
            row.SetGravity(GravityFlags.CenterHorizontal);
            for (int column = 0; column < 2; column++)
            {
                var layout = new LinearLayout.LayoutParams(1, 1) { MarginEnd = column == 0 ? gap : 0 };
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
                var preview = CreateStudioPreview(() =>
                {
                    using var input = library.Open(setup);
                    return LauncherThemePackage.Read(input);
                }, sample, 0, square: true);
                card.AddView(preview, new FrameLayout.LayoutParams(-1, -1));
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
                var date = Text(setup.SavedAtUtc.ToLocalTime().ToString("d", UiCulture), 11, color: Color.White);
                date.SetSingleLine(true);
                caption.AddView(date, Match());
                haze.AddView(caption, Match());
                card.AddView(haze, new FrameLayout.LayoutParams(-1, -2, GravityFlags.Bottom));
                var inspect = IconButton("photo", Localize(Resource.String.studio_preview_look) + " " + name,
                    () => PreviewSavedStudioLook(setup), Color.White);
                inspect.Background = Background(Color.Argb(176, 0, 0, 0), 18);
                card.AddView(inspect, new FrameLayout.LayoutParams(Dp(48), Dp(48), GravityFlags.Top | GravityFlags.End)
                {
                    TopMargin = Dp(5),
                    MarginEnd = Dp(5)
                });
                row.AddView(card, layout);
            }
            gallery.AddView(row, new LinearLayout.LayoutParams(-1, -2) { BottomMargin = i + 2 < setups.Count ? gap : 0 });
        }
    }

    private void PreviewCurrentStudioLook()
    {
        var theme = LauncherTheme.Capture(state, apps);
        string photoKey = state.BackgroundPhoto;
        var context = ApplicationContext!;
        var look = new Lazy<LauncherThemePackage>(() => new(theme, theme.BackgroundSource == "Photo"
            ? LauncherBackgroundPhoto.ReadSetupPhoto(context, photoKey) : null));
        Sheet(Localize(Resource.String.studio_preview_current), (panel, _) => AddStudioLookPreview(panel, look),
            allowSceneGlass: true);
    }

    private void PreviewSavedStudioLook(StudioSetup setup)
    {
        var library = Studio;
        var look = new Lazy<LauncherThemePackage>(() =>
        {
            using var input = library.Open(setup);
            return LauncherThemePackage.Read(input);
        });
        Sheet(StudioName(setup.Name), (panel, _) => AddStudioLookPreview(panel, look),
            (footer, dialog) => DialogActions(footer,
                (Localize(Resource.String.ui_cancel), dialog.Dismiss),
                (Localize(Resource.String.setup_apply), () => { dialog.Dismiss(); SwitchStudioSetup(setup); })),
            allowSceneGlass: true);
    }

    private sealed class StudioGrid(Context context) : LinearLayout(context)
    {
        private int tileSize;

        internal bool SizeTiles(int size)
        {
            if (tileSize == size) return false;
            tileSize = size;
            for (int i = 0; i < ChildCount; i++)
            {
                if (GetChildAt(i) is not LinearLayout row) continue;
                for (int j = 0; j < row.ChildCount; j++)
                {
                    if (row.GetChildAt(j)?.LayoutParameters is not { } layout) continue;
                    layout.Width = layout.Height = size;
                }
                row.ForceLayout();
            }
            ForceLayout();
            return true;
        }
    }

    private sealed class StudioScrollView(Context context, int gap) : ScrollView(context)
    {
        protected override void OnMeasure(int widthMeasureSpec, int heightMeasureSpec)
        {
            if (GetChildAt(0) is LinearLayout panel && panel.GetChildAt(0) is StudioGrid grid)
            {
                int width = MeasureSpec.GetSize(widthMeasureSpec);
                int available = MeasureSpec.GetSize(heightMeasureSpec);
                int rows = grid.ChildCount;
                int tile = Math.Max(1, (width - gap) / 2);
                if (available > 0)
                {
                    int gaps = Math.Min(2, rows - 1) * gap;
                    float visibleRows = Math.Min(rows, 2.5f);
                    tile = Math.Max(1, Math.Min(tile, (int)((available - gaps) / visibleRows)));
                    int viewport = Math.Min(available, (int)Math.Ceiling(visibleRows * tile) + gaps);
                    heightMeasureSpec = MeasureSpec.MakeMeasureSpec(viewport, MeasureSpecMode.Exactly);
                }
                if (grid.SizeTiles(tile)) panel.ForceLayout();
            }
            base.OnMeasure(widthMeasureSpec, heightMeasureSpec);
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
