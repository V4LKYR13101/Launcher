using Android.Graphics;
using Android.Graphics.Drawables;
using Android.OS;
using Android.Views;
using Android.Widget;
using Launcher.Core;
using Path = Android.Graphics.Path;

namespace LauncherApp;

public partial class MainActivity
{
    private HomeChargingPeel? homeChargingPeel;
    private bool homeBatteryPluggedIn;
    private int HomePeelTrackTop => Dp(5);
    private int HomePeelTrackHeight => Dp(Math.Max(22, 15 * FontScale + 6));
    private int HomePeelRim => Dp(4);
    private int HomePeelShoulder => Dp(12);
    private int HomePeelWidth => Dp(Math.Max(74, 45 + 23 * FontScale)) + 2 * (HomePeelShoulder + HomePeelRim);

    private void UpdateHomeChargingPeel(int percent, BatteryStatus status, bool pluggedIn, bool animate)
    {
        homeBatteryPluggedIn = pluggedIn;
        if (!IsWallpaperHome || capturingStudioHome) return;

        if (pluggedIn && homeChargingPeel is null)
        {
            int plateHeight = HomePeelTrackHeight;
            int shoulder = HomePeelShoulder, rim = HomePeelRim, plateTop = HomePeelTrackTop;
            int height = plateTop + plateHeight + rim;
            var peel = new HomeChargingPeel(this, shoulder, rim, plateTop, plateHeight, height);
            homeChargingPeel = peel;
            scene.AddView(peel, new FrameLayout.LayoutParams(HomePeelWidth, height,
                GravityFlags.Top | GravityFlags.Right));
        }

        homeChargingPeel?.SetBattery(percent, status);
        homeChargingPeel?.SetRevealed(pluggedIn, animate);
        UpdateHomeBatteryVisibility(homeDownloadRegion?.Visibility == ViewStates.Visible);
    }

    private void UpdateHomeBatteryVisibility(bool downloadsVisible)
    {
        if (homeBattery is not { } battery) return;
        var visibility = downloadsVisible || homeChargingPeel is not null && homeBatteryPluggedIn
            ? ViewStates.Gone : ViewStates.Visible;
        if (battery.Visibility == visibility) return;
        battery.Visibility = visibility;
        if (visibility == ViewStates.Visible)
            battery.Post(PositionHomeBattery);
    }

    private sealed class HomeChargingPeel : TopPeel
    {
        private readonly int shoulder, rim, plateTop, plateHeight, fullHeight;
        private readonly TextView label, chargedLabel;
        private readonly FrameLayout chargedTrack;
        private readonly BrightnessFillOutline chargedOutline = new(0);
        private readonly Path silhouette = new();
        private readonly Path plate = new();
        private readonly RectF corner = new();
        private readonly Paint ink = new(PaintFlags.AntiAlias) { Color = Color.Black };
        private bool revealed;

        public HomeChargingPeel(MainActivity host, int shoulder, int rim, int plateTop, int plateHeight, int fullHeight) : base(host, .75f)
        {
            this.shoulder = shoulder;
            this.rim = rim;
            this.plateTop = plateTop;
            this.plateHeight = plateHeight;
            this.fullHeight = fullHeight;
            Visibility = ViewStates.Invisible;
            ImportantForAccessibility = ImportantForAccessibility.NoHideDescendants;
            SetWillNotDraw(false);

            string accent = host.palette.SourceAccent;
            var track = new FrameLayout(host)
            {
                Background = new ColorDrawable(Color.Rgb(162, 165, 163)),
                LayoutDirection = LayoutDirection.Ltr,
                ImportantForAccessibility = ImportantForAccessibility.NoHideDescendants
            };
            AddView(track, new FrameLayout.LayoutParams(-1, plateHeight, GravityFlags.Top)
            {
                TopMargin = plateTop, LeftMargin = shoulder + rim, RightMargin = shoulder + rim
            });
            label = AddLabel(track, Color.Rgb(30, 48, 38));
            chargedTrack = new FrameLayout(host)
            {
                Background = new ColorDrawable(Color.ParseColor(accent)),
                OutlineProvider = chargedOutline,
                ClipToOutline = true,
                Visibility = ViewStates.Invisible
            };
            track.AddView(chargedTrack, new FrameLayout.LayoutParams(-1, -1));
            chargedLabel = AddLabel(chargedTrack, ColorContrast.UseDarkText(accent) ? Color.Black : Color.White);

            TextView AddLabel(FrameLayout layer, Color textInk)
            {
                var content = host.Stack(true);
                content.SetGravity(GravityFlags.Center);
                layer.AddView(content, new FrameLayout.LayoutParams(-2, -1, GravityFlags.Center));
                int iconSize = host.Dp(12 * host.FontScale);
                content.AddView(host.VolumeIcon("lightning", textInk), new LinearLayout.LayoutParams(iconSize, iconSize));
                var text = host.Text("", 13, true, textInk);
                text.SetIncludeFontPadding(false);
                text.SetSingleLine(true);
                content.AddView(text, new LinearLayout.LayoutParams(-2, -2) { MarginStart = host.Dp(1) });
                return text;
            }
        }

        public void SetRevealed(bool visible, bool animate)
        {
            if (revealed == visible) return;
            revealed = visible;
            if (visible) Visibility = ViewStates.Visible;
            ImportantForAccessibility = visible ? ImportantForAccessibility.Yes : ImportantForAccessibility.NoHideDescendants;
            AnimateHeight(visible ? fullHeight : 0, visible ? RevealDuration : RetractDuration,
                visible ? null : () => Visibility = ViewStates.Invisible, animate);
        }

        public void SetBattery(int percent, BatteryStatus status)
        {
            float fraction = percent / 100f;
            if (chargedOutline.Fraction != fraction)
            {
                chargedTrack.Visibility = percent > 0 ? ViewStates.Visible : ViewStates.Invisible;
                chargedOutline.Fraction = fraction;
                chargedTrack.InvalidateOutline();
            }
            string value = percent.ToString(UiCulture);
            if (label.Text != value) label.Text = chargedLabel.Text = value;
            string chargingState = status switch
            {
                BatteryStatus.Charging => Localize(Resource.String.interface_battery_charging),
                BatteryStatus.Full => Localize(Resource.String.interface_battery_full),
                _ => Localize(Resource.String.interface_battery_not_charging)
            };
            string description = $"{Localize(Resource.String.ui_battery_value_percent, percent)}, {chargingState}";
            if (ContentDescription != description) ContentDescription = description;
        }

        protected override void TraceSilhouette()
        {
            silhouette.Rewind();
            plate.Rewind();
            if (Width <= 0 || VisibleHeight <= 0) return;
            float plateBottom = VisibleHeight - rim;
            float visiblePlate = Math.Clamp(plateBottom - plateTop, 0, plateHeight);
            float radius = Math.Min(VisibleHeight / 2f, visiblePlate / 2f + rim);
            TraceTopPeel(silhouette, corner, Width, VisibleHeight, shoulder, radius);
            if (visiblePlate <= 0) return;
            // Keep the bottom corner centres shared so the coloured plate leaves an even rim.
            float plateRadius = Math.Max(0, radius - rim);
            corner.Set(shoulder + rim, plateTop, Width - shoulder - rim, plateBottom);
            plate.AddRoundRect(corner, plateRadius, plateRadius, Path.Direction.Cw!);
        }

        protected override void OnDraw(Canvas canvas)
        {
            base.OnDraw(canvas);
            canvas.DrawPath(silhouette, ink);
        }

        protected override void DispatchDraw(Canvas canvas)
        {
            if (VisibleHeight <= plateTop + rim) return;
            canvas.Save();
            canvas.ClipPath(silhouette);
            canvas.ClipPath(plate);
            base.DispatchDraw(canvas);
            canvas.Restore();
        }

        protected override void Dispose(bool disposing)
        {
            if (disposing)
            {
                silhouette.Dispose();
                plate.Dispose();
                corner.Dispose();
                ink.Dispose();
            }
            base.Dispose(disposing);
        }
    }
}
