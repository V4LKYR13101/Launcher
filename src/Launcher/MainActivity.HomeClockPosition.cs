using Android.App;
using Android.Content;
using Android.Graphics;
using Android.OS;
using Android.Views;
using Android.Views.Accessibility;
using Android.Widget;
using Launcher.Core;
using LauncherApp.Services;
using LauncherApp.UI;

namespace LauncherApp;

public partial class MainActivity
{
    private (int Left, int Top, int Width, int Height) ClockDragBounds(int width, int height, int clockWidth,
        int clockHeight, float scale = 1, int companionWidth = 0, int weatherHeight = 0) =>
        HomeClockBounds(width, height, clockWidth, clockHeight, Resources!.DisplayMetrics!.Density * scale, companionWidth, weatherHeight);

    private static (int Left, int Top, int Width, int Height) HomeClockBounds(int width, int height, int clockWidth,
        int clockHeight, float density, int companionWidth, int weatherHeight)
    {
        int horizontal = Math.Max(0, width - clockWidth);
        int vertical = Math.Max(0, height - clockHeight);
        int side = Math.Min(Pixels(16) + Math.Max(0, (companionWidth - clockWidth + 1) / 2), horizontal / 2);
        int top = Math.Min(Math.Max(Pixels(72), weatherHeight + Pixels(8)), vertical / 3);
        int bottom = Math.Min(Pixels(144), vertical / 2);
        return (side, top, horizontal - side * 2, vertical - top - bottom);

        int Pixels(int dp) => (int)(dp * density + .5f);
    }

    private void ShowHomeClockEditor()
    {
        SyncWallpaperDepth();
        var dialog = new Dialog(this, Android.Resource.Style.ThemeMaterialNoActionBar);
        var screen = new FrameLayout(this);
        LauncherWallpaperDrawable? photo = launcherWallpaperBitmap is { } original && state.BackgroundSource == "Photo"
            ? new(original, state.BackgroundZoom, state.BackgroundPositionX, state.BackgroundPositionY)
            : null;
        bool solidColour = state.BackgroundSource == "Colour";
        var wallpaper = new View(this);
        if (photo is not null) wallpaper.Background = photo;
        else if (solidColour) wallpaper.SetBackgroundColor(Color.ParseColor(state.BackgroundColour));
        screen.AddView(wallpaper, new FrameLayout.LayoutParams(-1, -1));

        var stage = new FrameLayout(this);
        stage.SetOnApplyWindowInsetsListener(new InsetListener(() => state.MinimalStatusBar && state.StatusPlacement == "Top"));
        screen.AddView(stage, new FrameLayout.LayoutParams(-1, -1));
        var draftPosition = state.HomeClockPosition;
        string draftStyle = state.HomeClockStyle;
        int draftOpacity = state.HomeClockOpacity;
        bool depthUpdateQueued = false;
        var ink = AccentGlowDrawable.Blend(palette.Text, palette.Accent, palette.Light ? .17f : .3f);
        var dateInk = palette.Muted;
        var depthStatus = Text("", 13, color: palette.Muted);
        var labels = new List<(TextView View, Color Ink)>();
        var screenLocation = new int[2];
        var labelLocation = new int[2];
        HomeClockDepthText? editingClock = null;
        editingClock = CreateHomeClock(screen, ink, RefreshDepthStatus);
        editingClock.DetailWallpaper = photo;
        labels.Add((editingClock, ink));
        var timeSlot = Stack(true);
        timeSlot.SetGravity(GravityFlags.Center);
        timeSlot.SetPadding(Dp(12), 0, Dp(12), 0);
        timeSlot.AddView(editingClock, new LinearLayout.LayoutParams(-2, -2));
        var date = Text(HomeStatusDateText(DateTime.Now), 11, color: dateInk);
        date.Alpha = state.HomeClockOpacity / 100f;
        if (state.HomeClockStyle != "Classic")
            date.Visibility = ViewStates.Gone;
        date.SetSingleLine(true);
        date.Gravity = GravityFlags.Center;
        MatchDateToClock(editingClock, date);
        labels.Add((date, dateInk));
        var badge = Text("", 10, true, palette.Accent);
        badge.SetSingleLine(true);
        badge.Gravity = GravityFlags.Center;
        PopulateHomeNotificationBadge(badge);
        labels.Add((badge, palette.Accent));

        var details = Stack();
        details.SetGravity(GravityFlags.Center);
        details.AddView(date, new LinearLayout.LayoutParams(-2, -2));
        details.AddView(badge, new LinearLayout.LayoutParams(-2, -2));
        var detailSlot = new HomeClockDepthAttachment(this, screen, editingClock);
        detailSlot.AddView(details, new FrameLayout.LayoutParams(-2, -2));
        var weatherSlot = new HomeClockDepthAttachment(this, screen, editingClock);
        if (CreateHomeWeatherIndicator((label, color) => labels.Add((label, color))) is { } weather)
            weatherSlot.AddView(weather, new FrameLayout.LayoutParams(-2, -2));

        var drag = new ClockDragTarget(this) { ContentDescription = Localize(Resource.String.home_clock_reposition) };
        drag.SetGravity(GravityFlags.CenterHorizontal);
        drag.AddView(weatherSlot, new LinearLayout.LayoutParams(-2, -2));
        drag.AddView(timeSlot, new LinearLayout.LayoutParams(-2, -2));
        drag.AddView(detailSlot, new LinearLayout.LayoutParams(-2, -2) { TopMargin = -Dp(4) });
        stage.AddView(drag, new FrameLayout.LayoutParams(-2, -2, GravityFlags.Top | GravityFlags.Left));

        var panel = Stack();
        var panelPosition = new FrameLayout.LayoutParams(Dp(340), -2, GravityFlags.Bottom | GravityFlags.CenterHorizontal)
            { TopMargin = Dp(10), BottomMargin = Dp(10) };
        const int panelRadius = 24;
        var card = palette.Card;
        panel.Background = state.LiquidGlassCards
            ? Background(new Color(card.R, card.G, card.B, (byte)110), panelRadius, palette.Divider)
            : Surface(palette.Sheet, panelRadius);
        panel.ClipToOutline = true;
        panel.SetPadding(Dp(16), Dp(8), Dp(16), Dp(12));
        var heading = Stack(true);
        heading.SetGravity(GravityFlags.CenterVertical);
        var title = Text(Localize(Resource.String.ui_home_settings_clock), 19, true);
        if (OperatingSystem.IsAndroidVersionAtLeast(28)) title.AccessibilityHeading = true;
        heading.AddView(title, new LinearLayout.LayoutParams(0, -2, 1));
        heading.AddView(IconButton("close", Localize(Resource.String.ui_cancel), dialog.Cancel),
            new LinearLayout.LayoutParams(Dp(48), Dp(48)));
        panel.AddView(heading, Match());
        Paragraph(Localize(Resource.String.home_clock_drag_hint), panel);
        var styleRow = Stack();
        panel.AddView(styleRow, Match());
        void AddStyleRow()
        {
            styleRow.RemoveAllViews();
            SettingRow(styleRow, Localize(Resource.String.home_clock_style), ClockStyleLabel(draftStyle),
                () => ShowHomeClockStylePicker(draftStyle, style =>
                {
                    if (style == draftStyle) return;
                    draftStyle = style;
                    RefreshFace();
                    AddStyleRow();
                }), "clock");
        }
        AddStyleRow();
        Gap(panel, 12);
        AddPercentSlider(panel, Resource.String.home_clock_opacity, 100, draftOpacity, value =>
        {
            draftOpacity = value;
            editingClock.Alpha = date.Alpha = draftOpacity / 100f;
            UpdatePreviewDepth();
        });
        panel.AddView(depthStatus, Match());
        Gap(panel, 8);
        DialogActions(panel, (Localize(Resource.String.home_clock_position_reset), () =>
        {
            draftPosition = null;
            Place();
        }), (Localize(Resource.String.wallpaper_apply), () =>
        {
            dialog.Dismiss();
            if (state.HomeClockPosition != draftPosition || state.HomeClockStyle != draftStyle || state.HomeClockOpacity != draftOpacity)
            {
                state.HomeClockPosition = draftPosition;
                state.HomeClockStyle = draftStyle;
                state.HomeClockOpacity = draftOpacity;
                Save();
                RefreshHomeClockSurface();
                if (state.UseHomeClockWeather) RefreshWeather();
            }
        }));
        stage.AddView(panel, panelPosition);

        void RefreshFace()
        {
            var now = DateTime.Now;
            if (HomeClockFace.Create(draftStyle, now, UiCulture, HomeClockGreeting(now), temperature: ClockTemperature()) is { } face)
                editingClock.ShowFace(face);
            else
                editingClock.ShowClassic(now.ToString("HH:mm", UiCulture));
            date.Visibility = draftStyle == "Classic" ? ViewStates.Visible : ViewStates.Gone;
            MatchDateToClock(editingClock, date);
            editingClock.Post(Place);
        }

        (int Left, int Top, int Width, int Height) Bounds()
        {
            int width = Math.Max(0, stage.Width - stage.PaddingLeft - stage.PaddingRight);
            int height = Math.Max(0, stage.Height - stage.PaddingTop - stage.PaddingBottom);
            var bounds = ClockDragBounds(width, height, timeSlot.Width, timeSlot.Height,
                companionWidth: Math.Max(weatherSlot.Width, detailSlot.Width), weatherHeight: weatherSlot.Height);
            return (bounds.Left + stage.PaddingLeft, bounds.Top + stage.PaddingTop, bounds.Width, bounds.Height);
        }

        void Place()
        {
            if (stage.Width <= 0 || timeSlot.Width <= 0) return;
            var bounds = Bounds();
            int x, y;
            if (draftPosition is { } position)
            {
                x = bounds.Left + (int)MathF.Round(bounds.Width * position.X);
                y = bounds.Top + (int)MathF.Round(bounds.Height * position.Y);
            }
            else
            {
                x = state.HomeClockAlignment switch
                {
                    "Left" => bounds.Left,
                    "Right" => bounds.Left + bounds.Width,
                    _ => bounds.Left + bounds.Width / 2
                };
                y = stage.PaddingTop + Math.Max(0, stage.Height - stage.PaddingTop - stage.PaddingBottom - timeSlot.Height) / 2;
            }
            drag.TranslationX = x - drag.Left - timeSlot.Left;
            drag.TranslationY = y - drag.Top - timeSlot.Top;
            float clockBottom = y + timeSlot.Height + detailSlot.Height;
            var edge = clockBottom > stage.Height - stage.PaddingBottom - panel.Height - Dp(16)
                ? GravityFlags.Top : GravityFlags.Bottom;
            var gravity = edge | GravityFlags.CenterHorizontal;
            if (panelPosition.Gravity != gravity)
            {
                panelPosition.Gravity = gravity;
                panel.LayoutParameters = panelPosition;
            }
            using var inkArea = new Rect();
            screen.GetLocationInWindow(screenLocation);
            foreach (var (label, originalInk) in labels)
            {
                if (label.Visibility != ViewStates.Visible || label.Width <= 0 || label.Height <= 0) continue;
                label.GetLocationInWindow(labelLocation);
                int left = labelLocation[0] - screenLocation[0], top = labelLocation[1] - screenLocation[1];
                inkArea.Set(left, top, left + label.Width, top + label.Height);
                var backdrop = photo?.SampleBehind(inkArea, screen.Width, screen.Height) ?? WallpaperColours()?.Dominant ?? palette.Base;
                var color = Palette.ReadableOn(originalInk, backdrop);
                if (label.CurrentTextColor != color.ToArgb()) label.SetTextColor(color);
            }
            UpdatePreviewDepth();
        }

        void UpdatePreviewDepth()
        {
            editingClock.PostInvalidateOnAnimation();
            weatherSlot.PostInvalidateOnAnimation();
            detailSlot.PostInvalidateOnAnimation();
            if (photo is null || !state.WallpaperDepth || depthUpdateQueued) return;
            depthUpdateQueued = true;
            editingClock.PostOnAnimation(new Java.Lang.Runnable(() =>
            {
                depthUpdateQueued = false;
                if (!editingClock.IsAttachedToWindow) return;
                editingClock.GetForeground();
                RefreshDepthStatus();
            }));
        }

        drag.Move = (dx, dy) =>
        {
            var bounds = Bounds();
            float x = drag.Left + drag.TranslationX + timeSlot.Left + dx;
            float y = drag.Top + drag.TranslationY + timeSlot.Top + dy;
            var next = new HomeClockPosition(bounds.Width == 0 ? .5f : Math.Clamp((x - bounds.Left) / bounds.Width, 0, 1),
                bounds.Height == 0 ? .5f : Math.Clamp((y - bounds.Top) / bounds.Height, 0, 1));
            if (draftPosition == next) return false;
            draftPosition = next;
            Place();
            return true;
        };
        stage.LayoutChange += (_, _) =>
        {
            int panelWidth = Math.Min(Dp(374), Math.Max(1, stage.Width - stage.PaddingLeft - stage.PaddingRight - Dp(24)));
            if (panelPosition.Width != panelWidth)
            {
                panelPosition.Width = panelWidth;
                panel.LayoutParameters = panelPosition;
            }
            Place();
        };
        drag.LayoutChange += (_, _) => Place();
        panel.LayoutChange += (_, _) => Place();
        wallpaper.LayoutChange += (_, _) =>
        {
            photo?.SetBounds(0, 0, wallpaper.Width, wallpaper.Height);
            UpdatePreviewDepth();
        };

        void RefreshDepthStatus()
        {
            bool useDepth = state.WallpaperDepth && photo is not null;
            editingClock?.SetDepth(useDepth ? wallpaperDepthMap : null, useDepth ? photo : null);
            depthStatus.Visibility = useDepth ? ViewStates.Visible : ViewStates.Gone;
            if (!useDepth) return;
            string description = Localize(wallpaperDepthFailed ? Resource.String.wallpaper_depth_analysis_failed
                : !WallpaperDepth.HasModel(ApplicationContext!) ? Resource.String.home_clock_depth_download_needed
                : wallpaperDepthMap is null ? Resource.String.wallpaper_depth_analyzing
                : DepthStatus(editingClock));
            if (depthStatus.Text != description) depthStatus.Text = description;
        }

        WallpaperDepthSettingsChanged += RefreshDepthStatus;
        RefreshDepthStatus();
        ShowWallpaperEditorWindow(dialog, screen, stage, showSystemWallpaper: photo is null && !solidColour,
            hideStatusBar: state.MinimalStatusBar);
        if (photo is not null || solidColour)
            BindWallpaperEditorGlass(dialog, wallpaper, panel, panelRadius);
        dialog.DismissEvent += (_, _) =>
        {
            WallpaperDepthSettingsChanged -= RefreshDepthStatus;
        };
    }

    private sealed class ClockDragTarget : LinearLayout
    {
        private float lastX, lastY;
        private int pointer = -1;
        internal Func<float, float, bool>? Move { get; set; }

        internal ClockDragTarget(Context context) : base(context)
        {
            Orientation = Orientation.Vertical;
            Focusable = true;
            ImportantForAccessibility = ImportantForAccessibility.Yes;
        }

        public override bool OnTouchEvent(MotionEvent? motion)
        {
            if (motion is null) return false;
            switch (motion.ActionMasked)
            {
                case MotionEventActions.Down:
                    pointer = motion.GetPointerId(0);
                    (lastX, lastY) = (motion.RawX, motion.RawY);
                    Parent?.RequestDisallowInterceptTouchEvent(true);
                    return true;
                case MotionEventActions.Move when pointer >= 0 && motion.GetPointerId(0) == pointer:
                    Move?.Invoke(motion.RawX - lastX, motion.RawY - lastY);
                    (lastX, lastY) = (motion.RawX, motion.RawY);
                    return true;
                case MotionEventActions.Up:
                case MotionEventActions.Cancel:
                    pointer = -1;
                    Parent?.RequestDisallowInterceptTouchEvent(false);
                    return true;
            }
            return pointer >= 0;
        }

        private bool Step(int x, int y)
        {
            float step = 24 * Resources!.DisplayMetrics!.Density;
            return Move?.Invoke(x * step, y * step) == true;
        }

        public override bool OnKeyDown(Keycode keyCode, KeyEvent? e) => keyCode switch
        {
            Keycode.DpadLeft => Step(-1, 0),
            Keycode.DpadRight => Step(1, 0),
            Keycode.DpadUp => Step(0, -1),
            Keycode.DpadDown => Step(0, 1),
            _ => base.OnKeyDown(keyCode, e)
        };

        public override void OnInitializeAccessibilityNodeInfo(AccessibilityNodeInfo? info)
        {
            base.OnInitializeAccessibilityNodeInfo(info);
            if (info is null) return;
            foreach (var (id, label) in new[]
            {
                (Resource.Id.crop_left, Resource.String.home_clock_move_left), (Resource.Id.crop_right, Resource.String.home_clock_move_right),
                (Resource.Id.crop_up, Resource.String.home_clock_move_up), (Resource.Id.crop_down, Resource.String.home_clock_move_down)
            })
            {
                using var action = new AccessibilityNodeInfo.AccessibilityAction(id, Localize(label));
                info.AddAction(action);
            }
        }

        public override bool PerformAccessibilityAction(Android.Views.Accessibility.Action action, Bundle? args) => (int)action switch
        {
            Resource.Id.crop_left => Step(-1, 0),
            Resource.Id.crop_right => Step(1, 0),
            Resource.Id.crop_up => Step(0, -1),
            Resource.Id.crop_down => Step(0, 1),
            _ => base.PerformAccessibilityAction(action, args)
        };
    }
}
