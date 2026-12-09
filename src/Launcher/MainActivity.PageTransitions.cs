using Android.Animation;
using Android.Content;
using Android.Graphics;
using Android.Views;
using Android.Views.Animations;
using Android.Widget;

namespace LauncherApp;

public partial class MainActivity
{
    private const string GoogleDiscover = "Google Discover";
    private const string GoogleAppPackage = "com.google.android.googlequicksearchbox";
    private readonly Dictionary<string, int> homeScrollPositions = [];
    private ScrollView? renderedHomeScroll;
    private string? renderedHomePage;
    private PageSlide? pageSlide;
    private ValueAnimator? pageSlideAnimation;
    private SwipeRoute? activeSwipe;
    private bool swipePending, pageSwipeActive, swipeInQuickPanelScroll, swipeInFilter, swipeInConversationAvatars;
    private bool swipeOnNotification;
    private bool swipeInFavoritesDock;
    private float swipeX, swipeY;
    private long swipeStarted;
    private View? trackingDrawerHome;
    private float trackingDrawerReveal;
    private int pageTouchSlop;

    private readonly record struct SwipeRoute(string Target, bool Horizontal, int IncomingFrom)
    {
        public float Distance(float dx, float dy) => -(Horizontal ? dx : dy) * IncomingFrom;
    }

    private sealed record PageSlide(string Origin, SwipeRoute Route, View Previous, View? HomeStatus, float Travel,
        bool OpenDrawerKeyboard, bool OriginKeyboardOpen, int PreviousTopInset)
    {
        public bool OpeningPanel => Origin == "Tiles";
        public bool UsesHomeBackdrop => Origin == "Tiles" || Route.Target == "Tiles";
        public float Progress { get; set; }
        public bool ReturnToOrigin { get; set; }
    }

    private void RememberHomeScroll()
    {
        if (renderedHomePage is { } name && renderedHomeScroll?.IsAttachedToWindow == true)
            homeScrollPositions[name] = renderedHomeScroll.ScrollY;
    }

    private void RestoreHomeScroll()
    {
        if (page == ConversationThreadPage || (!IsHomePage && page != "Quick panel" && !IsSettingsPage(page)) ||
            searching || !ReferenceEquals(ContentViewport, scroll))
        {
            renderedHomeScroll = null;
            renderedHomePage = null;
            return;
        }
        renderedHomeScroll = scroll;
        renderedHomePage = todayLayoutEditor is not null ? TodayEditScrollKey : FilteringSettings ? SettingsSearchScrollKey
            : page == "Quick panel" ? "Quick panel notifications" : page;
        var target = scroll;
        string name = page;
        string key = renderedHomePage;
        int position = homeScrollPositions.GetValueOrDefault(key);
        if (position > 0 || IsSettingsPage(name))
            target.Post(() => { if (ReferenceEquals(scroll, target) && page == name && renderedHomePage == key && !searching) target.ScrollTo(0, position); });
    }

    private static int HomePageIndex(string value) => value switch { "Root" => 0, "Tiles" => 1, "Conversations" => 2, _ => -1 };

    private SwipeRoute? RouteTo(string target)
    {
        if (page == "Tiles" && (IsDrawerPage(target) || target == "Quick panel"))
            return new(target, false, target == "Quick panel" ? -1 : 1);
        if ((IsDrawerPage(page) || page == "Quick panel") && target == "Tiles")
            return new(target, false, page == "Quick panel" ? 1 : -1);
        int from = HomePageIndex(page), to = HomePageIndex(target);
        return from >= 0 && to >= 0 && from != to ? new(target, true, Math.Sign(to - from)) : null;
    }

    private void Navigate(string target, bool returningFromSettings = false)
    {
        EndPageSlideForInterruption();
        RememberHomeScroll();
        if (page == ConversationThreadPage && target != ConversationThreadPage)
            ResetConversationThread();
        if (target != "Root" && todayLayoutEditor is { } editor)
        {
            editor.StopDrag();
            todayLayoutEditor = null;
        }
        if (!returningFromSettings)
            TrackSettingsNavigation(target);
        if (page == AllAppsDrawerPage && target != page)
            ResetDrawerSearch();
        if (RouteTo(target) is { } route && BeginPageSlide(route))
        {
            FinishPageSlide(true);
            return;
        }
        bool openDrawerKeyboard = !returningFromSettings && OpensWithDrawerKeyboard(target);
        HideKeyboard();
        searching = searchOpening = false;
        query = "";
        if (target == "Quick panel" && page != target)
            quickPanelControlsExpanded = false;
        page = target;
        Render(pageTransition: false, openDrawerKeyboard: openDrawerKeyboard);
        if (openDrawerKeyboard) launcherKeyboard?.Show(animate: false);
    }

    private bool BeginPageSlide(SwipeRoute route)
    {
        float travel = route.Horizontal ? scene.Width
            : route.Target == "Quick panel" && OperatingSystem.IsAndroidVersionAtLeast(30)
                ? root.Height - root.PaddingTop : scene.Height;
        if (!LayerMotionEnabled || !state.PageTransitions || !resumed || searching || travel <= 0)
            return false;
        bool openDrawerKeyboard = OpensWithDrawerKeyboard(route.Target);
        if (openDrawerKeyboard && !state.LauncherKeyboardEnabled)
            return false;

        string origin = page;
        bool originKeyboardOpen = launcherKeyboard?.IsOpen == true;
        var previous = scene;
        var previousStatus = launcherStatusRow;
        int previousTopInset = root.PaddingTop;
        (statusTime as UI.HomeClockDepthText)?.SetDepth(null, null);
        if (route.Target == "Quick panel" && origin != route.Target)
            quickPanelControlsExpanded = false;
        page = route.Target;
        bool homeBackdrop = origin == "Tiles" || page == "Tiles";
        Render(pageTransition: homeBackdrop, openDrawerKeyboard: openDrawerKeyboard);
        previous.ImportantForAccessibility = ImportantForAccessibility.NoHideDescendants;
        bool closingPanel = !route.Horizontal && origin != "Tiles";
        int index = closingPanel ? root.ChildCount : root.IndexOfChild(scene);
        root.AddView(previous, index, new FrameLayout.LayoutParams(-1, -1));
        pageSlide = new PageSlide(origin, route, previous, origin == "Tiles" ? previousStatus : launcherStatusRow, travel,
            openDrawerKeyboard, originKeyboardOpen, previousTopInset);
        if (route.Horizontal)
        {
            root.SetClipToPadding(false);
            UpdateOutgoingPageTopInset();
        }
        UpdateHomeClockDepth();
        PaintPageSlide(pageSlide, 0);
        return true;
    }

    private void UpdateOutgoingPageTopInset()
    {
        if (pageSlide is not { Route.Horizontal: true } slide ||
            slide.Previous.LayoutParameters is not FrameLayout.LayoutParams layout)
            return;

        // Each page keeps its own cutout spacing while both share the root container.
        int topMargin = slide.PreviousTopInset - root.PaddingTop;
        if (layout.TopMargin != topMargin)
        {
            layout.TopMargin = topMargin;
            slide.Previous.LayoutParameters = layout;
        }
    }

    private void PaintPageSlide(PageSlide slide, float progress)
    {
        slide.Progress = progress;
        float direction = slide.Route.IncomingFrom;
        if (slide.UsesHomeBackdrop)
        {
            float cover = slide.Origin == "Tiles" ? progress : 1 - progress;
            ApplyBackdrop(cover);
            homeAccentGlow?.SetAlpha(state.HomeAccentGlow ? 255 : (int)(255 * cover));
        }
        if (slide.Route.Horizontal)
        {
            float distance = direction * slide.Travel;
            slide.Previous.TranslationX = -distance * progress;
            slide.Previous.Alpha = 1 - progress;
            scene.TranslationX = slide.Previous.TranslationX + distance;
            return;
        }

        float reveal = slide.OpeningPanel ? progress : 1 - progress;
        float edge = slide.OpeningPanel ? direction : -direction;
        var home = slide.OpeningPanel ? slide.Previous : scene;
        var panel = slide.OpeningPanel ? scene : slide.Previous;
        PaintHomeReveal(home, slide.HomeStatus, edge, reveal, slide.Travel);
        panel.TranslationY = edge * slide.Travel * (1 - reveal);
        panel.Alpha = Math.Min(1, .55f + reveal);
    }

    private void PaintHomeReveal(View home, View? status, float edge, float reveal, float travel)
    {
        home.TranslationY = -edge * Dp(24) * reveal;
        home.Alpha = Math.Max(0, 1 - 1.45f * reveal);
        if (status is not null)
        {
            float clockProgress = 1 - MathF.Pow(1 - Math.Min(1, reveal * 1.7f), 1.4f);
            status.TranslationY = -edge * travel * .51f * clockProgress;
            status.ScaleX = status.ScaleY = 1 - .32f * clockProgress;
            status.Alpha = 1 - .35f * clockProgress;
        }
    }

    private void StartDrawerDrag(SwipeRoute route)
    {
        var home = scene;
        trackingDrawerHome = home;
        UpdateHomeClockDepth();
        trackingDrawerReveal = 0;
        // Submit the first finger-tracked home frame before constructing drawer
        // controls. The callback also covers a fast reversal or interrupted gesture.
        home.PostOnAnimation(new Java.Lang.Runnable(() => home.Post(() =>
        {
            if (!ReferenceEquals(trackingDrawerHome, home) || !pageSwipeActive || activeSwipe != route) return;
            float reveal = trackingDrawerReveal;
            ClearDrawerDrag();
            if (BeginPageSlide(route) && pageSlide is { } slide)
                PaintPageSlide(slide, reveal);
        })));
    }

    private void ClearDrawerDrag()
    {
        if (trackingDrawerHome is not { } home) return;
        trackingDrawerHome = null;
        PaintHomeReveal(home, launcherStatusRow, 1, 0, home.Height);
        UpdateHomeClockDepth();
    }

    private void FinishPageSlide(bool commit)
    {
        if (pageSlide is not { } slide)
            return;
        slide.ReturnToOrigin = !commit;
        float target = commit ? 1 : 0;
        void Complete()
        {
            if (commit)
            {
                StopPageSlide();
                if (slide.OpenDrawerKeyboard) launcherKeyboard?.Show(animate: false);
            }
            else
                Render();
        }

        float remaining = Math.Abs(target - slide.Progress);
        if (!LayerMotionEnabled || remaining < .001f)
        {
            Complete();
            return;
        }
        var animation = ValueAnimator.OfFloat(slide.Progress, target)!;
        pageSlideAnimation = animation;
        animation.SetDuration((long)(90 + 140 * remaining));
        animation.SetInterpolator(new DecelerateInterpolator(1.45f));
        animation.Update += (_, e) =>
        {
            if (ReferenceEquals(pageSlideAnimation, animation))
                PaintPageSlide(slide, ((Java.Lang.Float)e.Animation!.AnimatedValue!).FloatValue());
        };
        animation.AnimationEnd += (_, _) =>
        {
            if (ReferenceEquals(pageSlideAnimation, animation))
                Complete();
        };
        animation.Start();
    }

    private void StopPageSlide()
    {
        var animation = pageSlideAnimation;
        pageSlideAnimation = null;
        if (animation is not null)
        {
            // The listeners capture the outgoing scene. Release them on completion
            // and interruption instead of keeping that view tree alive with the animator.
            animation.RemoveAllUpdateListeners();
            animation.RemoveAllListeners();
            animation.Cancel();
            animation.Dispose();
        }
        if (pageSlide is not { } slide)
            return;
        pageSlide = null;
        ApplyBackdrop(PageDimming);
        ApplyWallpaperVisibility();
        homeAccentGlow?.SetAlpha(IsWallpaperHome && !state.HomeAccentGlow ? 0 : 255);
        scene.TranslationX = scene.TranslationY = 0;
        scene.Alpha = 1;
        if (launcherStatusRow is { } status)
        {
            status.TranslationY = 0;
            status.ScaleX = status.ScaleY = 1;
            status.Alpha = 1;
        }
        root.RemoveView(slide.Previous);
        if (slide.Route.Horizontal)
            root.SetClipToPadding(true);
    }

    private void EndPageSlideForInterruption()
    {
        ClearDrawerDrag();
        swipePending = false;
        swipeOnQuickPanelCaret = quickPanelCaretDragged = false;
        homeControlSwipeTarget = null;
        homeControlSwipeClaimed = false;
        activeSwipe = null;
        pageSwipeActive = false;
        if (pageSlide is { } slide && (slide.ReturnToOrigin || pageSlideAnimation is null))
        {
            slide.ReturnToOrigin = true;
            Render();
        }
        else
        {
            bool openDrawerKeyboard = pageSlide?.OpenDrawerKeyboard == true;
            StopPageSlide();
            if (openDrawerKeyboard) launcherKeyboard?.Show(animate: false);
        }
    }

    private SwipeRoute? SwipeTarget(float dx, float dy)
    {
        if (Math.Abs(dx) > Math.Abs(dy) * 1.3f)
        {
            if (swipeOnNotification || swipeInConversationAvatars || swipeInFavoritesDock) return null;
            int direction = dx < 0 ? 1 : -1;
            if (page == "Root" && direction < 0 && GoogleDiscoverEnabled)
                return new(GoogleDiscover, true, -1);
            if (page == "Tiles" && direction < 0 && state.SwipeRightOpensDiscover)
                return new(GoogleDiscover, true, -1);
            if (swipeInFilter && conversationFilterScroll?.CanScrollHorizontally(direction) == true)
                return null;
            string[] pages = ["Root", "Tiles", "Conversations"];
            int current = HomePageIndex(page);
            int next = current + direction;
            return current >= 0 && next >= 0 && next < pages.Length ? RouteTo(pages[next]) : null;
        }
        if (Math.Abs(dy) <= Math.Abs(dx) * 1.3f)
            return null;
        return page switch
        {
            "Tiles" when dy < 0 && !scroll.CanScrollVertically(1) => RouteTo(DrawerOpenPage),
            "Tiles" when dy > 0 && !scroll.CanScrollVertically(-1) && !drawerTouchActive => RouteTo("Quick panel"),
            "Quick panel" when dy < 0 && !swipeInQuickPanelScroll => RouteTo("Tiles"),
            _ when IsDrawerPage(page) && dy > 0 && !DrawerCanScrollUp() => RouteTo("Tiles"),
            _ => null
        };
    }

    private readonly int[] gestureWindowOrigin = new int[2];
    private readonly Rect gestureHitBounds = new();
    private bool TouchWithin(View? view, MotionEvent ev) => TouchWithin(view, ev.RawX, ev.RawY);
    private bool TouchWithin(View? view, float rawX, float rawY)
    {
        if (view is null || !view.IsShown || view.RootView is not { } windowRoot || !view.GetGlobalVisibleRect(gestureHitBounds))
            return false;
        // Global-visible bounds use root-view coordinates, while RawX/Y are on the display.
        windowRoot.GetLocationOnScreen(gestureWindowOrigin);
        return gestureHitBounds.Contains((int)MathF.Floor(rawX - gestureWindowOrigin[0]), (int)MathF.Floor(rawY - gestureWindowOrigin[1]));
    }

    private bool HandlePageSwipe(MotionEvent ev)
    {
        if (ev.ActionMasked == MotionEventActions.Down)
        {
            swipeOnNotification = false;
            EndPageSlideForInterruption();
            swipePending = !TouchWithin(launcherKeyboard, ev) && !TouchWithin(drawerAlphabetRail, ev) &&
                !TouchWithin(mediaProgress, ev) && !TouchWithinHomeEdgeControl(ev) && !TouchWithinHomeNotification(ev) &&
                todayLayoutEditor is null && !searching && !drawerSearchActive && openSheetCount == 0 && (IsHomePage || page == "Quick panel");
            if (swipePending)
            {
                homeControlSwipeTarget = FindHomeControlSwipeArea(ev);
                swipeX = ev.RawX;
                swipeY = ev.RawY;
                swipeStarted = ev.EventTime;
                swipeOnQuickPanelCaret = page == "Quick panel" && TouchWithin(quickPanelCaret, ev);
                swipeInQuickPanelScroll = page == "Quick panel" && QuickPanelShouldScroll(ev);
                swipeInFilter = page == "Conversations" && TouchWithin(conversationFilterScroll, ev);
                swipeInConversationAvatars = page == "Conversations" && TouchWithin(conversationAvatarStrip, ev);
                swipeInFavoritesDock = page == "Tiles" && homeFavoritesDock is { } dock &&
                    (dock.CanScrollHorizontally(-1) || dock.CanScrollHorizontally(1)) && TouchWithin(dock, ev);
            }
            return false;
        }
        if (!swipePending)
            return false;

        float dx = ev.RawX - swipeX, dy = ev.RawY - swipeY;
        if (swipeOnQuickPanelCaret)
            return HandleQuickPanelCaretSwipe(ev, dx, dy);

        if (ev.ActionMasked == MotionEventActions.Move)
        {
            if (homeControlSwipeClaimed) return true;
            if (!pageSwipeActive)
            {
                if (Math.Max(Math.Abs(dx), Math.Abs(dy)) <= pageTouchSlop)
                    return false;
                if (Math.Max(Math.Abs(dx), Math.Abs(dy)) <= Math.Min(Math.Abs(dx), Math.Abs(dy)) * 1.3f)
                    return false;
                if (homeControlSwipeTarget is { } shortcut && (shortcut.OnRightEdge ? -dx : dx) > Math.Abs(dy) * 1.3f)
                {
                    body.CancelLongPress();
                    CancelPageSwipeTouches(ev);
                    homeControlSwipeClaimed = true;
                    return true;
                }
                homeControlSwipeTarget = null;
                if (scroll is UI.TodayScrollView today && today.WidgetConsumesDrag(dx, dy))
                {
                    swipePending = false;
                    return false;
                }
                body.CancelLongPress();
                activeSwipe = SwipeTarget(dx, dy);
                if (activeSwipe is not { } route)
                {
                    swipePending = false;
                    return false;
                }
                CancelPageSwipeTouches(ev);
                pageSwipeActive = true;
                if (OpensWithDrawerKeyboard(route.Target) && !state.LauncherKeyboardEnabled)
                    return true;
                if (page == "Tiles" && IsDrawerPage(route.Target) && LayerMotionEnabled && state.PageTransitions)
                    StartDrawerDrag(route);
                else if (route.Target != GoogleDiscover)
                    BeginPageSlide(route);
            }
            if (trackingDrawerHome is { Height: > 0 } home)
            {
                trackingDrawerReveal = Math.Clamp(-dy / home.Height, 0, 1);
                PaintHomeReveal(home, launcherStatusRow, 1, trackingDrawerReveal, home.Height);
            }
            if (pageSlide is { } slide)
                PaintPageSlide(slide, Math.Clamp(slide.Route.Distance(dx, dy) / slide.Travel, 0, 1));
            return true;
        }
        if (ev.ActionMasked is MotionEventActions.Up or MotionEventActions.Cancel or MotionEventActions.PointerDown)
        {
            swipePending = false;
            if (homeControlSwipeTarget is { } shortcut)
            {
                bool claimed = homeControlSwipeClaimed;
                homeControlSwipeTarget = null;
                homeControlSwipeClaimed = false;
                float inward = shortcut.OnRightEdge ? -dx : dx;
                if (ev.ActionMasked == MotionEventActions.Up && inward >= Dp(32) && inward > Math.Abs(dy) * 1.3f)
                {
                    if (!claimed)
                    {
                        body.CancelLongPress();
                        CancelPageSwipeTouches(ev);
                    }
                    shortcut.PerformClick();
                    return true;
                }
                if (claimed) return true;
            }
            if (!pageSwipeActive || activeSwipe is not { } route)
                return false;
            pageSwipeActive = false;
            ClearDrawerDrag();
            activeSwipe = null;
            float distance = route.Distance(dx, dy);
            float speed = distance * 1000 / Math.Max(1, ev.EventTime - swipeStarted);
            bool commit = ev.ActionMasked == MotionEventActions.Up
                && (distance >= Dp(58) || distance >= Dp(22) && speed >= Dp(480));
            if (commit)
                Haptic(root, HapticCue.Commit);
            if (pageSlide is not null)
                FinishPageSlide(commit);
            else if (commit && route.Target == GoogleDiscover)
                OpenGoogleDiscover();
            else if (commit)
                Navigate(route.Target);
            return true;
        }
        return pageSwipeActive;
    }

    private void CancelPageSwipeTouches(MotionEvent ev)
    {
        using var cancel = MotionEvent.Obtain(ev)!;
        cancel.Action = MotionEventActions.Cancel;
        base.DispatchTouchEvent(cancel);
        cancel.Recycle();
    }

    private void OpenGoogleDiscover() => WithAppUnlock(GoogleAppPackage, () =>
    {
        if (page == "Root" && GoogleDiscoverEnabled)
            OpenNativeGoogleDiscover();
        else
            OpenGoogleApplicationFallback();
    });

    private void OpenGoogleApplicationFallback()
    {
        try
        {
            using var launch = PackageManager?.GetLaunchIntentForPackage(GoogleAppPackage);
            if (launch is not null)
            {
                StartActivity(launch);
                return;
            }
        }
        catch (Exception e) when (e is ActivityNotFoundException or Java.Lang.SecurityException) { }
        Toast(Localize(Resource.String.ui_the_google_app_is_unavailable_opening_today));
        Navigate("Root");
    }
}
