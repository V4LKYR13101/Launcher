using Android.Content;
using Android.Graphics;
using Android.Views;
using Android.Widget;

namespace LauncherApp;

public partial class MainActivity
{
    private const int HomeControlSwipeWidthDp = 52;
    private const int HomeControlSystemExclusionWidthDp = 40;
    private HomeControlSwipeArea? homeBrightnessSwipeArea, homeVolumeSwipeArea, homeControlSwipeTarget;
    private bool homeControlSwipeClaimed;

    private void AddHomeControlShortcutSetting(LinearLayout parent) =>
        SettingRow(parent, Localize(Resource.String.home_control_shortcuts), Localize(state.HomeControlEdgeSwipes
                ? Resource.String.home_control_swipe_hint : Resource.String.home_control_icons),
            () => Choose(Resource.String.home_control_shortcuts,
                [Localize(Resource.String.home_control_icons), Localize(Resource.String.home_control_swipes)],
                index => { state.HomeControlEdgeSwipes = index == 1; Save(); RenderBody(); },
                selected: state.HomeControlEdgeSwipes ? 1 : 0), "sliders-horizontal", Localize(Resource.String.home_control_swipe_hint));

    private void AddHomeControlSwipeAreas()
    {
        var owner = scene;
        var brightness = AddArea(Resource.String.ui_screen_brightness, right: false, ShowEdgeBrightness);
        var volume = AddArea(Resource.String.ui_volume, right: true, ShowEdgeVolume);
        homeBrightnessSwipeArea = brightness;
        homeVolumeSwipeArea = volume;
        owner.LayoutChange += (_, _) => PositionAreas();
        PositionAreas();

        HomeControlSwipeArea AddArea(int label, bool right, Action open)
        {
            var area = new HomeControlSwipeArea(this, right, Dp(HomeControlSystemExclusionWidthDp))
            {
                ContentDescription = Localize(label),
                Focusable = true,
                ImportantForAccessibility = ImportantForAccessibility.Yes
            };
            area.Click += (_, _) => open();
            owner.AddView(area, new FrameLayout.LayoutParams(Dp(HomeControlSwipeWidthDp), 0,
                GravityFlags.Top | (right ? GravityFlags.Right : GravityFlags.Left)));
            return area;
        }

        void PositionAreas()
        {
            int height = Math.Min(Dp(112), owner.Height);
            int top = HomeControlTop(owner.Height, height);
            PositionArea(brightness);
            PositionArea(volume);

            void PositionArea(HomeControlSwipeArea area)
            {
                if (area.LayoutParameters is not FrameLayout.LayoutParams layout ||
                    layout.Height == height && layout.TopMargin == top) return;
                layout.Height = height;
                layout.TopMargin = top;
                area.LayoutParameters = layout;
            }
        }
    }

    private static int HomeControlTop(int availableHeight, int controlHeight, int clearance = 0)
    {
        int maxTop = Math.Max(0, availableHeight - controlHeight);
        return Math.Clamp((int)Math.Round(availableHeight * .4f) - controlHeight / 2,
            Math.Min(clearance, maxTop / 2), maxTop);
    }

    private HomeControlSwipeArea? FindHomeControlSwipeArea(MotionEvent ev)
    {
        if (!IsWallpaperHome || hideHomeEdgeControl is not null) return null;
        if (TouchWithin(homeBrightnessSwipeArea, ev)) return homeBrightnessSwipeArea;
        return TouchWithin(homeVolumeSwipeArea, ev) ? homeVolumeSwipeArea : null;
    }

    private sealed class HomeControlSwipeArea(Context context, bool right, int systemExclusionWidth) : View(context)
    {
        internal bool OnRightEdge { get; } = right;

        protected override void OnSizeChanged(int w, int h, int oldw, int oldh)
        {
            base.OnSizeChanged(w, h, oldw, oldh);
            if (OperatingSystem.IsAndroidVersionAtLeast(29))
            {
                // Keep the Android Back-gesture exclusion at its original width.
                int edge = Math.Min(w, systemExclusionWidth);
                SystemGestureExclusionRects = w > 0 && h > 0
                    ? [new Rect(OnRightEdge ? w - edge : 0, 0, OnRightEdge ? w : edge, h)] : [];
            }
        }

        // Ordinary touches still reach Home. Keyboard and TalkBack can activate the shortcut by name.
        public override bool OnTouchEvent(MotionEvent? e) => false;
    }
}
