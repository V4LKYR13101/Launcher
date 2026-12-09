using Android.Widget;
using Android.Views;
using Android.Content.Res;
using Launcher.Core;
namespace LauncherApp;

public partial class MainActivity
{
    private void ShowTileIconSize()
    {
        int selected = state.TileIconScale;
        TextView? value = null;
        SeekBar? slider = null;
        bool showUsage = state.ShowUsage && LauncherApp.Services.AppCatalog.HasUsageAccess(this);
        var previewApps = apps.Where(a => !state.Apps[a.Id].Hidden).Take(3).ToArray();
        var previewSizes = new List<Action<int>>();
        void Preview()
        {
            if (value is null)
                return;
            value.Text = selected + "%" + (selected == 100 ? Localize(Resource.String.ui_default) : "");
            foreach (var resize in previewSizes)
                resize(RequestedTileIconSize(selected));
        }
        Sheet(Localize(Resource.String.ui_tile_icon_size), (panel, dialog) =>
        {
            Paragraph(Localize(Resource.String.ui_resize_tile_icons), panel);
            value = Text("", 22, true, palette.Accent);
            value.Gravity = GravityFlags.Center;
            panel.AddView(value, Match());
            var preview = Stack(true);
            preview.SetPadding(0, Dp(14), 0, Dp(14));
            panel.AddView(preview, Match());
            foreach (var app in previewApps)
            {
                var card = Stack();
                card.SetPadding(Dp(6), Dp(6), Dp(6), Dp(10));
                card.Background = Background(palette.Card, state.CornerRadius);
                StyleSheetPlate(card, state.CornerRadius);
                card.SetGravity(GravityFlags.Center);
                var slot = new FrameLayout(this);
                var ink = AppInk(palette.Text, palette.Card);
                previewSizes.Add(FitTileIcon(slot, AppIcon(app, state.IconStyle == "Monochrome" ? ink : palette.Text), RequestedTileIconSize(selected)));
                card.AddView(slot, new LinearLayout.LayoutParams(-1, 0, 1));
                if (state.ShowLabels)
                {
                    var label = Text(Launcher.Core.AppOrganization.DisplayName(state, app), 11);
                    StyleAppLabel(label, ink, state.AccentAppLabelsAndIcons);
                    label.Gravity = GravityFlags.Center;
                    label.SetSingleLine(true);
                    label.Ellipsize = Android.Text.TextUtils.TruncateAt.End;
                    card.AddView(label, Match());
                }
                if (showUsage)
                {
                    var time = Text(Launcher.Core.AppOrganization.FormatDuration(usage.GetValueOrDefault(app.PackageName)), 9, color: palette.Muted);
                    time.Gravity = GravityFlags.Center;
                    card.AddView(time, Match());
                }
                var lp = new LinearLayout.LayoutParams(0, Dp(state.TileHeight), 1);
                lp.SetMargins(Dp(4), 0, Dp(4), 0);
                preview.AddView(card, lp);
            }
            slider = new SeekBar(this) { Max = 90, Progress = selected - 60, ContentDescription = Localize(Resource.String.ui_tile_icon_size) };
            slider.ProgressTintList = ColorStateList.ValueOf(palette.Accent);
            slider.ThumbTintList = ColorStateList.ValueOf(palette.Accent);
            slider.HapticFeedbackEnabled = false;
            slider.ProgressChanged += (_, e) => { selected = e.Progress + 60; Preview(); };
            slider.StopTrackingTouch += (_, _) => Haptic(slider, HapticCue.Selection);
            panel.AddView(slider, Match(Dp(48)));
            var limits = Stack(true);
            limits.AddView(Text("60%", 11, color: palette.Muted), new LinearLayout.LayoutParams(0, -2, 1));
            limits.AddView(Text("150%", 11, color: palette.Muted));
            panel.AddView(limits, Match());
            var reset = Text(Localize(Resource.String.ui_reset_to_default), 13, true, palette.Accent);
            reset.Gravity = GravityFlags.Center;
            reset.SetMinimumHeight(Dp(48));
            TouchFeedback(reset);
            reset.Click += (_, _) => { slider.Progress = 40; };
            panel.AddView(reset, Match());
            Preview();
        }, (footer, dialog) => DialogActions(footer, (Localize(Resource.String.ui_cancel), dialog.Dismiss), (Localize(Resource.String.ui_save), () => { state.TileIconScale = selected; Save(); dialog.Dismiss(); Render(); })));
    }

    private string FavoritesIconSizeLabel(int? scale) =>
        (scale ?? state.TileIconScale).ToString(UiCulture) + "%" + (scale.HasValue ? "" : Localize(Resource.String.ui_default));

    private void ShowFavoritesIconSize()
    {
        int? draft = state.FavoritesIconScale;
        int minimum = HomeDockLayout.MinimumIconScale, maximum = HomeDockLayout.MaximumIconScale;
        var visible = AppOrganization.Visible(state, apps).Where(app => !app.PrivateProfile).ToArray();
        var samples = AppOrganization.QuickAccessEntries(state, visible).Concat(visible).DistinctBy(app => app.Id).Take(3).ToArray();

        Sheet(Localize(Resource.String.ui_favorites_icon_size), (panel, _) =>
        {
            var value = Text("", 22, true, palette.Accent);
            value.Gravity = GravityFlags.Center;
            panel.AddView(value, Match());

            var preview = Stack(true);
            preview.SetGravity(GravityFlags.Center);
            preview.SetPadding(0, Dp(8), 0, Dp(8));
            var slots = new List<(FrameLayout Cell, FrameLayout Plate, View Icon)>();
            foreach (var app in samples)
            {
                var cell = new FrameLayout(this);
                var plate = new FrameLayout(this);
                if (state.ShowPinnedIconGlass)
                    StyleSheetPlate(plate, 12);
                var icon = FavoriteAppIcon(app, FavoriteIconInk);
                plate.AddView(icon);
                cell.AddView(plate);
                preview.AddView(cell);
                slots.Add((cell, plate, icon));
            }
            if (slots.Count > 0)
                panel.AddView(preview, Match());

            var slider = new SeekBar(this)
            {
                Max = maximum - minimum,
                Progress = (draft ?? state.TileIconScale) - minimum,
                ContentDescription = Localize(Resource.String.ui_favorites_icon_size),
                ProgressTintList = ColorStateList.ValueOf(palette.Accent),
                ThumbTintList = ColorStateList.ValueOf(palette.Accent),
                HapticFeedbackEnabled = false
            };
            slider.ProgressChanged += (_, e) =>
            {
                if (!e.FromUser) return;
                draft = e.Progress + minimum;
                UpdatePreview();
            };
            slider.StopTrackingTouch += (_, _) => Haptic(slider, HapticCue.Selection);
            panel.AddView(slider, Match(Dp(48)));

            panel.AddView(Button(Localize(Resource.String.ui_reset_to_default), () =>
            {
                draft = null;
                slider.Progress = state.TileIconScale - minimum;
                UpdatePreview();
            }), Match());
            UpdatePreview();

            void UpdatePreview()
            {
                value.Text = FavoritesIconSizeLabel(draft);
                var layout = HomeDockLayout.ForIconScale(draft ?? state.TileIconScale);
                foreach (var (cell, plate, icon) in slots)
                {
                    cell.LayoutParameters = new LinearLayout.LayoutParams(Dp(layout.CellWidth), Dp(48));
                    plate.LayoutParameters = new FrameLayout.LayoutParams(Dp(layout.PlateSize), Dp(layout.PlateSize), GravityFlags.Center);
                    icon.LayoutParameters = new FrameLayout.LayoutParams(Dp(layout.IconSize), Dp(layout.IconSize), GravityFlags.Center);
                }
            }
        }, (footer, dialog) => DialogActions(footer,
            (Localize(Resource.String.ui_cancel), dialog.Dismiss),
            (Localize(Resource.String.ui_save), () =>
            {
                dialog.Dismiss();
                if (state.FavoritesIconScale == draft) return;
                state.FavoritesIconScale = draft;
                Save();
                Render();
            })));
    }
}
