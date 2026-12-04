using Android.Animation;
using Android.Content;
using Android.Graphics;
using Android.Graphics.Drawables;
using Android.Media;
using Android.OS;
using Android.Views;
using Android.Views.Animations;
using Android.Widget;
using Launcher.Core;
using AccessibilityAction = Android.Views.Accessibility.Action;
using AccessibilityManager = Android.Views.Accessibility.AccessibilityManager;
using AccessibilityNodeInfo = Android.Views.Accessibility.AccessibilityNodeInfo;
using ContentMode = Android.Views.Accessibility.ContentMode;
using Path = Android.Graphics.Path;
using Stream = Android.Media.Stream;

namespace LauncherApp;

public partial class MainActivity
{
    private static readonly (Stream Stream, int Title, string Glyph)[] HomeVolumeChannels =
    [
        (Stream.Music, Resource.String.ui_home_volume_media, "speaker-high"),
        (Stream.VoiceCall, Resource.String.ui_home_volume_call, "phone"),
        (Stream.Ring, Resource.String.ui_home_volume_ring, "bell-ringing"),
        (Stream.Notification, Resource.String.ui_notifications, "bell"),
        (Stream.Alarm, Resource.String.ui_home_volume_alarm, "alarm")
    ];
    private EdgeControlPanel? homeEdgeControl;
    private Action? hideHomeEdgeControl;

    private sealed record EdgeLevel(string Glyph, string Label, int Min, int Max, bool Adjustable, Func<int> Read, Action<int> Write);
    private sealed record EdgeExpansionDrag(Func<bool> CanStart, Action Begin, Action<bool> Finish);

    private void ShowEdgeVolume()
    {
        if (GetSystemService(AudioService) is not AudioManager audio) return;
        bool adjustable = !audio.IsVolumeFixed;
        bool restrictionShown = false;
        var levels = new List<EdgeLevel>(HomeVolumeChannels.Length);
        foreach (var (stream, title, glyph) in HomeVolumeChannels)
        {
            int min = OperatingSystem.IsAndroidVersionAtLeast(28) ? audio.GetStreamMinVolume(stream) : 0;
            int max = audio.GetStreamMaxVolume(stream);
            if (stream != Stream.Music && max <= min) continue;
            levels.Add(new EdgeLevel(glyph, Localize(title), min, max, adjustable && max > min,
                () => audio.GetStreamVolume(stream), level =>
                {
                    try { audio.SetStreamVolume(stream, level, VolumeNotificationFlags.RemoveSoundAndVibrate); }
                    catch (Java.Lang.SecurityException)
                    {
                        if (!restrictionShown) Toast(Localize(Resource.String.ui_home_volume_restricted));
                        restrictionShown = true;
                    }
                }));
        }
        ShowHomeEdgeControl(true, levels, Localize(Resource.String.ui_home_volume_channels));
    }

    private void ShowEdgeBrightness()
    {
        bool local = UsesLauncherBrightness;
        ShowHomeEdgeControl(false, [new EdgeLevel("sun", HomeBrightnessLabel(local), 1, 255, true,
            ReadHomeBrightness, level => SetHomeBrightness(level, local))],
            Localize(Resource.String.home_display_connections), ShowHomeConnections);
    }

    private void ShowHomeEdgeControl(bool right, IReadOnlyList<EdgeLevel> levels, string moreLabel, Action? openFull = null)
    {
        if (!resumed || !IsWallpaperHome || root.Height <= 0 || root.Width <= 0) return;
        HideHomeEdgeControl(animate: false);

        var accent = Color.ParseColor(palette.SourceAccent);
        Color accentInk = ColorContrast.UseDarkText(palette.SourceAccent) ? Color.Black : Color.White;
        int rim = Dp(8);
        int gap = Dp(6);
        int usableWidth = root.Width - root.PaddingLeft - root.PaddingRight;
        int trackWidth = Math.Clamp((usableWidth - 2 * rim - (levels.Count - 1) * gap) / levels.Count, 1, Dp(48));
        int trackCorner = Math.Min(Dp(16), trackWidth / 2);
        int compactWidth = trackWidth + 2 * rim;
        int panelWidth = compactWidth + (levels.Count - 1) * (trackWidth + gap);
        int availableHeight = root.Height - root.PaddingTop - root.PaddingBottom;
        int shoulder = Math.Clamp(availableHeight / 8, Dp(18), Dp(40));
        int trackHeight = Math.Clamp(availableHeight - 2 * shoulder - Dp(12), Dp(82), Dp(211.2f));
        int panelHeight = trackHeight + 2 * shoulder;
        int panelTop = HomeControlTop(availableHeight, panelHeight, Dp(60) - shoulder);
        var accessibility = GetSystemService(AccessibilityService) as AccessibilityManager;
        int IdleTimeout(int timeout)
        {
            if (accessibility?.IsTouchExplorationEnabled == true) timeout = Math.Max(8000, timeout);
            return OperatingSystem.IsAndroidVersionAtLeast(29) && accessibility is not null
                ? accessibility.GetRecommendedTimeoutMillis(timeout, ContentMode.Controls | ContentMode.Icons) : timeout;
        }

        int compactTimeout = IdleTimeout(2000);
        int expandedTimeout = IdleTimeout(4000);
        bool touching = false, expanded = false, expanding = false;
        var refreshLevels = new List<Action>(levels.Count);
        var bank = new FrameLayout(this);
        Action dismiss = () => HideHomeEdgeControl();
        void Rearm()
        {
            handler.RemoveCallbacks(dismiss);
            if (!touching && !expanding && ReferenceEquals(hideHomeEdgeControl, dismiss))
                handler.PostDelayed(dismiss, expanded ? expandedTimeout : compactTimeout);
        }

        bool CanExpand() => !expanded && !expanding && (openFull is not null || levels.Count > 1);
        EdgeControlPanel panel = null!;
        void Expand()
        {
            if (!CanExpand() || !ReferenceEquals(homeEdgeControl, panel) || hideHomeEdgeControl is null) return;
            if (openFull is not null)
            {
                HideHomeEdgeControl();
                openFull();
                return;
            }
            PrepareExpansion();
            SettleExpansion(true);
        }

        void PrepareExpansion()
        {
            expanding = true;
            Rearm();
            for (int i = 1; i < levels.Count; i++) AddTrack(i);
            foreach (var refresh in refreshLevels) refresh();
        }

        void SettleExpansion(bool open)
        {
            panel.SettleExtension(open, SystemMotionEnabled, () =>
            {
                expanded = open;
                expanding = false;
                if (open)
                {
                    for (int i = 1; i < bank.ChildCount; i++)
                        bank.GetChildAt(i)!.ImportantForAccessibility = ImportantForAccessibility.Auto;
                }
                else
                {
                    bank.RemoveViews(1, bank.ChildCount - 1);
                    refreshLevels.RemoveRange(1, refreshLevels.Count - 1);
                }
                Rearm();
            });
        }

        var expansionDrag = openFull is null && levels.Count > 1
            ? new EdgeExpansionDrag(CanExpand, PrepareExpansion, SettleExpansion) : null;
        panel = new EdgeControlPanel(this, right, shoulder, rim, trackCorner, compactWidth, pageTouchSlop, Dp(32),
            down => { touching = down; Rearm(); }, Expand, expansionDrag)
        {
            Clickable = true,
            ImportantForAccessibility = ImportantForAccessibility.No,
            LayoutDirection = LayoutDirection.Ltr
        };
        panel.AddView(bank, new FrameLayout.LayoutParams(-1, -1));
        var primary = AddTrack(0);

        homeEdgeControl = panel;
        hideHomeEdgeControl = dismiss;
        root.AddView(panel, new FrameLayout.LayoutParams(panelWidth, panelHeight,
            GravityFlags.Top | (right ? GravityFlags.Right : GravityFlags.Left)) { TopMargin = panelTop });
        panel.Reveal(SystemMotionEnabled, Rearm);
        if (!panel.IsInTouchMode) primary.RequestFocus();

        EdgeSeekBar AddTrack(int index)
        {
            var level = levels[index];
            var background = new GradientDrawable();
            background.SetColor(Color.Rgb(44, 44, 44));
            background.SetCornerRadius(trackCorner);
            var track = new FrameLayout(this) { Background = background, ClipToOutline = true };
            if (index > 0) track.ImportantForAccessibility = ImportantForAccessibility.NoHideDescendants;
            track.SetClipChildren(false);
            int inset = rim + index * (trackWidth + gap);
            bank.AddView(track, new FrameLayout.LayoutParams(trackWidth, trackHeight,
                GravityFlags.Top | (right ? GravityFlags.Right : GravityFlags.Left))
            {
                TopMargin = shoulder,
                LeftMargin = right ? 0 : inset,
                RightMargin = right ? inset : 0
            });
            var fill = new ClipDrawable(new ColorDrawable(accent), GravityFlags.Bottom, ClipDrawableOrientation.Vertical);
            track.AddView(new View(this) { Background = fill, ImportantForAccessibility = ImportantForAccessibility.No },
                new FrameLayout.LayoutParams(-1, -1));

            int iconCenter = Dp(19);
            var iconLayout = new FrameLayout.LayoutParams(Dp(20), Dp(20), GravityFlags.Bottom | GravityFlags.CenterHorizontal)
            {
                BottomMargin = iconCenter - Dp(10)
            };
            var emptyIcon = VolumeIcon(level.Glyph, Color.White);
            var fullIcon = VolumeIcon(level.Glyph, accentInk);
            track.AddView(emptyIcon, iconLayout);
            track.AddView(fullIcon, new FrameLayout.LayoutParams(iconLayout));

            // Keep the native range actions and key repeat behavior on each slider.
            var slider = new EdgeSeekBar(this, moreLabel, index == 0 ? Expand : null, CanExpand, () => expanded)
            {
                Rotation = -90,
                Max = Math.Max(0, level.Max - level.Min),
                Enabled = level.Adjustable,
                ContentDescription = level.Label,
                Background = null,
                ProgressDrawable = null
            };
            slider.SetThumb(null);
            slider.SetPadding(0, 0, 0, 0);
            track.AddView(slider, new FrameLayout.LayoutParams(trackHeight, trackWidth, GravityFlags.Center));
            slider.ProgressChanged += (_, e) =>
            {
                if (e.FromUser)
                {
                    level.Write(level.Min + e.Progress);
                    // Some devices link ring and notification levels or clamp a stream.
                    foreach (var refresh in refreshLevels) refresh();
                    Rearm();
                }
                DrawLevel();
            };
            slider.FocusChange += (_, _) => Rearm();
            refreshLevels.Add(ReadBack);
            ReadBack();
            return slider;

            void ReadBack()
            {
                slider.Progress = Math.Clamp(level.Read() - level.Min, 0, slider.Max);
                DrawLevel();
            }

            void DrawLevel()
            {
                float fraction = slider.Max > 0 ? slider.Progress / (float)slider.Max : 0;
                fill.SetLevel((int)Math.Round(fraction * 10000));
                bool onAccent = fraction * trackHeight >= iconCenter;
                emptyIcon.Visibility = onAccent ? ViewStates.Invisible : ViewStates.Visible;
                fullIcon.Visibility = onAccent ? ViewStates.Visible : ViewStates.Invisible;
            }
        }
    }

    private bool TouchWithinHomeEdgeControl(MotionEvent touch) => hideHomeEdgeControl is not null &&
        homeEdgeControl is { } panel && TouchWithin(panel, touch) && panel.ContainsVisibleX(touch.RawX);

    private void HideHomeEdgeControl(bool animate = true)
    {
        var dismiss = hideHomeEdgeControl;
        hideHomeEdgeControl = null;
        if (dismiss is not null) handler.RemoveCallbacks(dismiss);
        if (homeEdgeControl is not { } panel) return;

        if (!animate || !SystemMotionEnabled) RemovePanel();
        else if (dismiss is not null) panel.Retract(RemovePanel);

        void RemovePanel()
        {
            homeEdgeControl = null;
            root.RemoveView(panel);
        }
    }

    private sealed class EdgeSeekBar(Context context, string moreLabel, Action? expand, Func<bool> canExpand,
        Func<bool> isExpanded) : SeekBar(context)
    {
        public override void OnInitializeAccessibilityNodeInfo(AccessibilityNodeInfo? info)
        {
            base.OnInitializeAccessibilityNodeInfo(info);
            if (info is null || expand is null || !canExpand()) return;
            using var label = new Java.Lang.String(moreLabel);
            using var action = new AccessibilityNodeInfo.AccessibilityAction(AccessibilityNodeInfo.AccessibilityAction.ActionExpand!.Id, label);
            info.AddAction(action);
        }

        public override bool PerformAccessibilityAction(AccessibilityAction action, Bundle? arguments)
        {
            if (expand is null || !canExpand() || (int)action != (int)AccessibilityNodeInfo.AccessibilityAction.ActionExpand!.Id)
                return base.PerformAccessibilityAction(action, arguments);
            expand();
            return true;
        }

        public override bool OnKeyDown(Keycode keyCode, KeyEvent? e)
        {
            if (isExpanded() && keyCode is Keycode.DpadLeft or Keycode.DpadRight) return false;
            return base.OnKeyDown(keyCode switch
            {
                Keycode.DpadUp => Keycode.DpadRight,
                Keycode.DpadDown => Keycode.DpadLeft,
                _ => keyCode
            }, e);
        }

        public override bool OnKeyUp(Keycode keyCode, KeyEvent? e)
        {
            if (expand is null || !canExpand() || keyCode is not (Keycode.Enter or Keycode.DpadCenter))
                return base.OnKeyUp(keyCode, e);
            expand();
            return true;
        }
    }

    private sealed class EdgeControlPanel : FrameLayout
    {
        private readonly bool right;
        private readonly int shoulder;
        private readonly int rim;
        private readonly int outerCorner;
        private readonly int compactWidth;
        private readonly int touchSlop;
        private readonly int expandDistance;
        private readonly Action<bool> touch;
        private readonly Action expand;
        private readonly EdgeExpansionDrag? expansionDrag;
        private readonly Path silhouette = new();
        private readonly RectF corner = new();
        private readonly Matrix mirrorAndScale = new();
        private readonly Paint ink = new(PaintFlags.AntiAlias) { Color = Color.Black };
        private readonly int[] screenOrigin = new int[2];
        private ValueAnimator? revealAnimation;
        private float visibleWidth;
        private bool closing;
        private MotionEvent? pendingDown;
        private bool adjusting, draggingExpansion;

        public EdgeControlPanel(Context context, bool right, int shoulder, int rim, int trackCorner, int compactWidth,
            int touchSlop, int expandDistance, Action<bool> touch, Action expand, EdgeExpansionDrag? expansionDrag) : base(context)
        {
            this.right = right;
            this.shoulder = shoulder;
            this.rim = rim;
            outerCorner = trackCorner + rim;
            this.compactWidth = compactWidth;
            this.touchSlop = touchSlop;
            this.expandDistance = expandDistance;
            this.touch = touch;
            this.expand = expand;
            this.expansionDrag = expansionDrag;
            SetWillNotDraw(false);
        }

        protected override void OnSizeChanged(int w, int h, int oldw, int oldh)
        {
            base.OnSizeChanged(w, h, oldw, oldh);
            TraceSilhouette(w, h);
        }

        private void TraceSilhouette(int layoutWidth, int height)
        {
            silhouette.Rewind();
            float shapeWidth = Math.Max(compactWidth, visibleWidth);
            float reveal = visibleWidth / shapeWidth;
            float top = shoulder - rim;
            float bottom = height - top;
            float tangent = shapeWidth - outerCorner;
            float expansion = Math.Clamp((visibleWidth - compactWidth) / Math.Max(1, layoutWidth - compactWidth), 0, 1);
            float edge = top * (.65f * (1 - reveal) + .5f * expansion);
            float neck = edge + (top - edge) * (.68f - .46f * expansion);
            float turn = tangent * .4f * (1 - expansion);
            corner.Set(shapeWidth - 2 * outerCorner, top, shapeWidth, top + 2 * outerCorner);
            silhouette.MoveTo(0, edge);
            // In the mixer, both handles sit on the screen edge for a gentler start to the curve.
            silhouette.CubicTo(0, neck, turn, top, tangent, top);
            silhouette.ArcTo(corner, -90, 90);
            silhouette.LineTo(shapeWidth, bottom - outerCorner);
            corner.Set(shapeWidth - 2 * outerCorner, bottom - 2 * outerCorner, shapeWidth, bottom);
            silhouette.ArcTo(corner, 0, 90);
            silhouette.CubicTo(turn, bottom, 0, height - neck, 0, height - edge);
            silhouette.Close();
            mirrorAndScale.SetScale(right ? -reveal : reveal, 1);
            mirrorAndScale.PostTranslate(right ? layoutWidth : 0, 0);
            silhouette.Transform(mirrorAndScale);
        }

        protected override void OnDraw(Canvas canvas)
        {
            base.OnDraw(canvas);
            if (visibleWidth > 0) canvas.DrawPath(silhouette, ink);
        }

        protected override void DispatchDraw(Canvas canvas)
        {
            if (visibleWidth <= 0) return;
            canvas.Save();
            canvas.ClipPath(silhouette);
            base.DispatchDraw(canvas);
            canvas.Restore();
        }

        public bool ContainsVisibleX(float screenX)
        {
            GetLocationOnScreen(screenOrigin);
            float distance = right ? screenOrigin[0] + Width - screenX : screenX - screenOrigin[0];
            return distance >= 0 && distance < visibleWidth;
        }

        public void Reveal(bool animate, Action complete) => AnimateWidth(compactWidth, animate, 260, complete);

        public void SettleExtension(bool open, bool animate, Action complete)
        {
            int target = open ? Width : compactWidth;
            float remaining = Math.Abs(target - visibleWidth) / Math.Max(1, Width - compactWidth);
            AnimateWidth(target, animate, (int)(150 + 150 * Math.Min(1, remaining)), complete);
        }

        public void Retract(Action complete)
        {
            closing = true;
            ClearFocus();
            ImportantForAccessibility = ImportantForAccessibility.NoHideDescendants;
            AnimateWidth(0, true, visibleWidth > compactWidth ? 240 : 190, complete);
        }

        private void AnimateWidth(float target, bool animate, int duration, Action complete)
        {
            StopRevealAnimation();
            if (!animate || target == visibleWidth)
            {
                DrawWidth(target);
                complete();
                return;
            }

            DrawWidth(visibleWidth);
            var animation = ValueAnimator.OfFloat(visibleWidth, target)!;
            revealAnimation = animation;
            animation.SetDuration(duration);
            animation.SetInterpolator(closing ? new AccelerateInterpolator(1.2f) : new DecelerateInterpolator(1.55f));
            animation.Update += (_, e) => DrawWidth(((Java.Lang.Float)e.Animation!.AnimatedValue!).FloatValue());
            animation.AnimationEnd += (_, _) =>
            {
                if (!ReferenceEquals(revealAnimation, animation)) return;
                revealAnimation = null;
                complete();
                animation.Dispose();
            };
            animation.Start();
        }

        private void DrawWidth(float width)
        {
            visibleWidth = width;
            if (GetChildAt(0) is { } bank)
                bank.TranslationX = (right ? 1 : -1) * Math.Max(0, compactWidth - visibleWidth);
            if (Width > 0 && Height > 0) TraceSilhouette(Width, Height);
            Invalidate();
        }

        private void StopRevealAnimation()
        {
            var animation = revealAnimation;
            revealAnimation = null;
            animation?.Cancel();
            animation?.Dispose();
        }

        protected override void OnDetachedFromWindow()
        {
            StopRevealAnimation();
            ClearPendingTouch();
            base.OnDetachedFromWindow();
        }

        public override bool DispatchTouchEvent(MotionEvent? ev)
        {
            if (ev is null || closing) return false;
            switch (ev.ActionMasked)
            {
                case MotionEventActions.Down:
                    if (!ContainsVisibleX(ev.RawX)) return false;
                    ClearPendingTouch();
                    adjusting = false;
                    touch(true);
                    pendingDown = MotionEvent.Obtain(ev);
                    return true;
                case MotionEventActions.Move when pendingDown is { } down:
                    float pull = InwardDistance(ev, down);
                    float vertical = Math.Abs(ev.GetY() - down.GetY());
                    if (draggingExpansion)
                        FollowExpansionDrag(pull);
                    else if (pull > Math.Max(touchSlop, vertical) && expansionDrag?.CanStart() == true)
                    {
                        StopRevealAnimation();
                        draggingExpansion = true;
                        expansionDrag.Begin();
                        FollowExpansionDrag(pull);
                    }
                    else if (vertical > Math.Max(touchSlop, Math.Abs(pull))) StartAdjustment();
                    break;
                case MotionEventActions.Up:
                    bool open = false;
                    if (pendingDown is { } start)
                    {
                        float inward = InwardDistance(ev, start);
                        float cross = Math.Abs(ev.GetY() - start.GetY());
                        open = inward >= expandDistance && (draggingExpansion || inward > cross);
                        if (draggingExpansion) FollowExpansionDrag(inward);
                        else if (Math.Max(Math.Abs(inward), cross) <= touchSlop) StartAdjustment();
                    }
                    if (adjusting) base.DispatchTouchEvent(ev);
                    adjusting = false;
                    ClearPendingTouch();
                    touch(false);
                    if (draggingExpansion) FinishExpansionDrag(open);
                    else if (open) expand();
                    return true;
                case MotionEventActions.Cancel:
                    if (adjusting) base.DispatchTouchEvent(ev);
                    adjusting = false;
                    ClearPendingTouch();
                    touch(false);
                    FinishExpansionDrag(false);
                    return true;
                case MotionEventActions.PointerDown when !adjusting:
                    ClearPendingTouch();
                    FinishExpansionDrag(false);
                    break;
            }

            if (adjusting) base.DispatchTouchEvent(ev);
            return true;
        }

        private float InwardDistance(MotionEvent current, MotionEvent start) =>
            (right ? -1 : 1) * (current.GetX() - start.GetX());

        private void FollowExpansionDrag(float distance) =>
            DrawWidth(Math.Clamp(compactWidth + distance, compactWidth, Width));

        private void FinishExpansionDrag(bool open)
        {
            if (!draggingExpansion) return;
            draggingExpansion = false;
            expansionDrag?.Finish(open);
        }

        private void StartAdjustment()
        {
            adjusting = true;
            base.DispatchTouchEvent(pendingDown);
            ClearPendingTouch();
        }

        private void ClearPendingTouch()
        {
            if (pendingDown is not { } down) return;
            pendingDown = null;
            down.Recycle();
            down.Dispose();
        }

        protected override void Dispose(bool disposing)
        {
            if (disposing)
            {
                ClearPendingTouch();
                silhouette.Dispose();
                corner.Dispose();
                mirrorAndScale.Dispose();
                ink.Dispose();
            }
            base.Dispose(disposing);
        }
    }
}
