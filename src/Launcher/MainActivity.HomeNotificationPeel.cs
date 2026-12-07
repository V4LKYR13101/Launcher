using Android.Animation;
using Android.Graphics;
using Android.Views;
using Android.Views.Animations;
using Android.Widget;
using Launcher.Core;
using LauncherApp.Services;
using AccessibilityAction = Android.Views.Accessibility.Action;
using AccessibilityNodeInfo = Android.Views.Accessibility.AccessibilityNodeInfo;
using Path = Android.Graphics.Path;

namespace LauncherApp;

public partial class MainActivity
{
    private static void TraceTopPeel(Path shape, RectF bounds, float width, float height, float shoulder, float radius)
    {
        float right = width - shoulder;
        float tangent = height - radius;
        float neck = shoulder * .62f;
        float turn = tangent * .4f;
        shape.MoveTo(0, 0);
        // Run the shoulders down into the rounded corners, as on the side controls.
        shape.CubicTo(neck, 0, shoulder, turn, shoulder, tangent);
        bounds.Set(shoulder, tangent - radius, shoulder + 2 * radius, height);
        shape.ArcTo(bounds, 180, -90);
        shape.LineTo(right - radius, height);
        bounds.Set(right - 2 * radius, tangent - radius, right, height);
        shape.ArcTo(bounds, 90, -90);
        shape.CubicTo(right, turn, width - neck, 0, width, 0);
        shape.Close();
    }

    private abstract class TopPeel(MainActivity host, float horizontalCenter) : FrameLayout(host)
    {
        protected const int RevealDuration = 240, RetractDuration = 180;
        private ValueAnimator? animation;
        protected float VisibleHeight { get; private set; }
        protected bool IsAnimating => animation is not null;

        protected void AnimateHeight(int target, int duration, Action? complete = null, bool animate = true)
        {
            StopAnimation();
            if (!animate || !host.SystemMotionEnabled || VisibleHeight == target)
            {
                PaintHeight(target);
                complete?.Invoke();
                return;
            }

            var move = ValueAnimator.OfFloat(VisibleHeight, target)!;
            animation = move;
            move.SetDuration(duration);
            move.SetInterpolator(new DecelerateInterpolator(1.5f));
            move.Update += (_, frame) => PaintHeight(((Java.Lang.Float)frame.Animation!.AnimatedValue!).FloatValue());
            move.AnimationEnd += (_, _) =>
            {
                if (!ReferenceEquals(animation, move)) return;
                animation = null;
                move.RemoveAllUpdateListeners();
                move.RemoveAllListeners();
                move.Dispose();
                complete?.Invoke();
            };
            move.Start();
        }

        protected void StopAnimation()
        {
            if (animation is not { } active) return;
            animation = null;
            active.RemoveAllUpdateListeners();
            active.RemoveAllListeners();
            active.Cancel();
            active.Dispose();
        }

        protected void PaintHeight(float height)
        {
            VisibleHeight = height;
            TraceSilhouette();
            Invalidate();
        }

        protected abstract void TraceSilhouette();

        protected override void OnLayout(bool changed, int left, int top, int right, int bottom)
        {
            base.OnLayout(changed, left, top, right, bottom);
            if (Parent is not View parent) return;
            int available = parent.Width - parent.PaddingLeft - parent.PaddingRight;
            float center = parent.PaddingLeft + available * horizontalCenter;
            TranslationX = center - (left + right) / 2f;
        }

        protected override void OnSizeChanged(int w, int h, int oldw, int oldh)
        {
            base.OnSizeChanged(w, h, oldw, oldh);
            TraceSilhouette();
        }

        protected override void OnDetachedFromWindow()
        {
            StopAnimation();
            base.OnDetachedFromWindow();
        }
    }

    private sealed class HomeNotificationPeel : TopPeel
    {
        private readonly MainActivity host;
        private readonly int contentWidth, heightLimit, contentTop, bottomPadding, shoulder, rim, plateTop, corner, dragThreshold;
        private readonly bool appOnly;
        private readonly LinearLayout content;
        private readonly FrameLayout header, icon;
        private readonly TextView heading, preview, more;
        private readonly Paint black = new(PaintFlags.AntiAlias) { Color = Color.Black };
        private readonly Paint accentPaint;
        private readonly Color accentInk;
        private readonly Path silhouette = new();
        private readonly Path accentPlate = new();
        private readonly RectF cornerBounds = new();
        private readonly int[] screenOrigin = new int[2];
        private int compactHeight, expandedHeight;
        private float downX, downY, dragStart;
        private bool touching, dragging, expanded, closing;
        private string? iconPackage;
        private string appDescription = "", expandedDescription = "", countDescription = "";

        public event Action<bool>? IdleChanged;
        public event Action? DismissRequested;

        public HomeNotificationPeel(MainActivity host, HomeNotificationLayout layout, string style) : base(host, .25f)
        {
            this.host = host;
            heightLimit = layout.HeightLimit;
            rim = host.HomePeelRim;
            int padding = host.Dp(2);
            plateTop = host.HomePeelTrackTop;
            contentTop = plateTop + padding;
            bottomPadding = rim + padding;
            appOnly = style == "AppOnly";
            shoulder = host.HomePeelShoulder;
            corner = host.Dp(24);
            dragThreshold = host.Dp(26);
            string accentHex = host.palette.SourceAccent;
            var accent = Color.ParseColor(accentHex);
            accentInk = ColorContrast.UseDarkText(accentHex) ? Color.Black : Color.White;
            accentPaint = new Paint(PaintFlags.AntiAlias) { Color = accent };
            Clickable = Focusable = true;
            AccessibilityLiveRegion = AccessibilityLiveRegion.Polite;
            SetWillNotDraw(false);

            content = host.Stack();
            content.ImportantForAccessibility = ImportantForAccessibility.NoHideDescendants;
            int inset = shoulder + rim + host.Dp(5);
            contentWidth = layout.Width - 2 * inset;
            AddView(content, new FrameLayout.LayoutParams(-1, -2, GravityFlags.Top)
            {
                TopMargin = contentTop, LeftMargin = inset, RightMargin = inset
            });
            header = new FrameLayout(host);
            header.SetMinimumHeight(host.HomePeelTrackHeight - 2 * padding);
            content.AddView(header, new LinearLayout.LayoutParams(-1, -2));
            int iconSize = host.Dp(18);
            icon = new FrameLayout(host);
            header.AddView(icon, new FrameLayout.LayoutParams(iconSize, iconSize, GravityFlags.Center));

            var body = host.Stack();
            content.AddView(body, new LinearLayout.LayoutParams(-1, -2) { TopMargin = host.Dp(3) });
            heading = host.Text("", 12, true, accentInk);
            heading.SetIncludeFontPadding(false);
            heading.SetMaxLines(2);
            heading.Ellipsize = Android.Text.TextUtils.TruncateAt.End;
            body.AddView(heading, new LinearLayout.LayoutParams(-1, -2));
            preview = host.Text("", 11, color: accentInk);
            preview.SetIncludeFontPadding(false);
            preview.SetMaxLines(style == "Detailed" ? 5 : 4);
            preview.Ellipsize = Android.Text.TextUtils.TruncateAt.End;
            body.AddView(preview, new LinearLayout.LayoutParams(-1, -2) { TopMargin = host.Dp(2) });
            more = host.Text("", 10, true, accent);
            more.SetIncludeFontPadding(false);
            more.SetMaxLines(1);
            more.SetPadding(host.Dp(4), host.Dp(1), host.Dp(4), host.Dp(1));
            more.Background = host.Background(accentInk, 8);
            body.AddView(more, new LinearLayout.LayoutParams(-2, -2) { Gravity = GravityFlags.End, TopMargin = host.Dp(2) });
        }

        public void ShowItem(Conversation item, int additional)
        {
            string app = host.PackageLabel(item.Package);
            if (iconPackage != item.Package)
            {
                iconPackage = item.Package;
                icon.RemoveAllViews();
                icon.AddView(host.NotificationIcon(item.Package, accentInk), new FrameLayout.LayoutParams(-1, -1));
            }
            bool concealed = host.ConcealPreview(item.Package);
            string title = concealed ? Localize(Resource.String.ui_protected_notification) : item.Title.ReplaceLineEndings(" ");
            string text = concealed ? "" : item.Text.ReplaceLineEndings(" ");
            SetContent(app, title, text, additional);
        }

        public void ShowSample()
        {
            if (icon.ChildCount == 0)
                icon.AddView(host.VolumeIcon("chat-circle", accentInk), new FrameLayout.LayoutParams(-1, -1));
            SetContent(Localize(Resource.String.home_notification_sample_app), Localize(Resource.String.home_notification_sample_title),
                Localize(Resource.String.home_notification_sample_text), 0);
        }

        private void SetContent(string app, string title, string text, int additional)
        {
            heading.Text = appOnly || string.IsNullOrWhiteSpace(title) ? app : title;
            bool hasText = !appOnly && !string.IsNullOrWhiteSpace(text);
            preview.Visibility = hasText ? ViewStates.Visible : ViewStates.Gone;
            preview.Text = text;
            more.Text = "+" + additional.ToString(UiCulture);
            more.Visibility = additional > 0 ? ViewStates.Visible : ViewStates.Gone;
            appDescription = app;
            expandedDescription = heading.Text == app ? "" : ". " + heading.Text;
            if (hasText) expandedDescription += ". " + text[..Math.Min(text.Length, 320)];
            countDescription = additional > 0 ? ". " + Counted(additional, Resource.Plurals.home_more_notifications) : "";
            FitContent();
            UpdateDescription();
        }

        private void FitContent()
        {
            int previousHeight = expanded ? expandedHeight : compactHeight;
            content.Measure(MeasureSpec.MakeMeasureSpec(contentWidth, MeasureSpecMode.Exactly),
                MeasureSpec.MakeMeasureSpec(0, MeasureSpecMode.Unspecified));
            compactHeight = Math.Min(heightLimit, contentTop + header.MeasuredHeight + bottomPadding);
            expandedHeight = Math.Min(heightLimit, contentTop + content.MeasuredHeight + bottomPadding);
            expanded &= expandedHeight > compactHeight;

            int target = expanded ? expandedHeight : compactHeight;
            if (previousHeight == 0 || previousHeight == target || closing || touching) return;
            if (!IsAnimating) PaintHeight(target);
            else AnimateHeight(target, 150, FinishReveal);
        }

        private void UpdateDescription()
        {
            string description = appDescription + (expanded ? expandedDescription + countDescription : "");
            if (ContentDescription != description) ContentDescription = description;
        }

        private void FinishReveal()
        {
            UpdateDescription();
            IdleChanged?.Invoke(!touching);
        }

        public bool ContainsVisiblePoint(float screenX, float screenY)
        {
            GetLocationOnScreen(screenOrigin);
            float x = screenX - screenOrigin[0];
            float y = screenY - screenOrigin[1];
            return !closing && x >= shoulder && x < Width - shoulder && y >= plateTop && y < VisibleHeight;
        }

        public void Reveal()
        {
            closing = false;
            ImportantForAccessibility = ImportantForAccessibility.Auto;
            AnimateHeight(compactHeight, RevealDuration, FinishReveal);
        }

        public void Retract(Action complete)
        {
            closing = true;
            ImportantForAccessibility = ImportantForAccessibility.NoHideDescendants;
            AnimateHeight(0, RetractDuration, complete);
        }

        public override bool DispatchTouchEvent(MotionEvent? ev)
        {
            if (ev is null || closing) return false;
            switch (ev.ActionMasked)
            {
                case MotionEventActions.Down:
                    if (!ContainsVisiblePoint(ev.RawX, ev.RawY)) return false;
                    Parent?.RequestDisallowInterceptTouchEvent(true);
                    touching = true;
                    dragging = false;
                    downX = ev.GetX();
                    downY = ev.GetY();
                    dragStart = VisibleHeight;
                    IdleChanged?.Invoke(false);
                    break;
                case MotionEventActions.Move when touching:
                    float dy = ev.GetY() - downY;
                    if (!dragging && Math.Abs(dy) > Math.Max(host.pageTouchSlop, Math.Abs(ev.GetX() - downX)))
                    {
                        StopAnimation();
                        dragStart = VisibleHeight;
                        dragging = true;
                    }
                    if (dragging) PaintHeight(Math.Clamp(dragStart + dy, 0, expandedHeight));
                    break;
                case MotionEventActions.Up when touching:
                    touching = false;
                    Parent?.RequestDisallowInterceptTouchEvent(false);
                    float distance = ev.GetY() - downY;
                    float cross = Math.Abs(ev.GetX() - downX);
                    bool vertical = dragging || Math.Abs(distance) > cross;
                    if (vertical && distance <= -dragThreshold) DismissRequested?.Invoke();
                    else if (dragging) SetExpanded(dragStart + distance >= (compactHeight + expandedHeight) / 2f);
                    else if (Math.Max(Math.Abs(distance), cross) <= host.pageTouchSlop)
                        PerformClick();
                    else IdleChanged?.Invoke(true);
                    break;
                case MotionEventActions.Cancel or MotionEventActions.PointerDown when touching:
                    touching = false;
                    Parent?.RequestDisallowInterceptTouchEvent(false);
                    if (dragging) SetExpanded(expanded);
                    else IdleChanged?.Invoke(true);
                    break;
            }
            return true;
        }

        public override void OnInitializeAccessibilityNodeInfo(AccessibilityNodeInfo? info)
        {
            base.OnInitializeAccessibilityNodeInfo(info);
            if (info is null || closing) return;
            if (expandedHeight > compactHeight)
                info.AddAction(expanded ? AccessibilityNodeInfo.AccessibilityAction.ActionCollapse : AccessibilityNodeInfo.AccessibilityAction.ActionExpand);
            info.AddAction(AccessibilityNodeInfo.AccessibilityAction.ActionDismiss);
        }

        public override bool PerformAccessibilityAction(AccessibilityAction action, Android.OS.Bundle? arguments)
        {
            if (closing) return false;
            if ((int)action == (int)AccessibilityNodeInfo.AccessibilityAction.ActionDismiss!.Id)
            {
                DismissRequested?.Invoke();
                return true;
            }
            if (expandedHeight > compactHeight && (int)action == (int)AccessibilityNodeInfo.AccessibilityAction.ActionExpand!.Id)
            {
                SetExpanded(true);
                return true;
            }
            if (expanded && (int)action == (int)AccessibilityNodeInfo.AccessibilityAction.ActionCollapse!.Id)
            {
                SetExpanded(false);
                return true;
            }
            return base.PerformAccessibilityAction(action, arguments);
        }

        private void SetExpanded(bool show)
        {
            dragging = false;
            expanded = show && expandedHeight > compactHeight;
            IdleChanged?.Invoke(false);
            AnimateHeight(expanded ? expandedHeight : compactHeight, 175, FinishReveal);
        }

        protected override void TraceSilhouette()
        {
            silhouette.Rewind();
            accentPlate.Rewind();
            if (Width <= 0 || VisibleHeight <= 0) return;
            float inset = shoulder;
            float right = Width - inset;
            float plateBottom = VisibleHeight - rim;
            float plateHeight = Math.Max(0, plateBottom - plateTop);
            float round = Math.Min(Math.Min(corner, VisibleHeight / 2f), rim + plateHeight / 2);
            TraceTopPeel(silhouette, cornerBounds, Width, VisibleHeight, inset, round);

            if (plateHeight == 0) return;
            float radius = Math.Max(0, round - rim);
            cornerBounds.Set(inset + rim, plateTop, right - rim, plateBottom);
            accentPlate.AddRoundRect(cornerBounds, radius, radius, Path.Direction.Cw!);
        }

        protected override void OnDraw(Canvas canvas)
        {
            canvas.DrawPath(silhouette, black);
            canvas.Save();
            canvas.ClipPath(silhouette);
            canvas.DrawPath(accentPlate, accentPaint);
            canvas.Restore();
        }

        protected override void DispatchDraw(Canvas canvas)
        {
            float revealBottom = VisibleHeight - bottomPadding;
            if (revealBottom <= contentTop) return;
            canvas.Save();
            canvas.ClipPath(silhouette);
            canvas.ClipPath(accentPlate);
            // Keep the contents stationary below the cutout while the black edge reveals them.
            canvas.ClipRect(0, contentTop, Width, revealBottom);
            base.DispatchDraw(canvas);
            canvas.Restore();
        }

        protected override void Dispose(bool disposing)
        {
            if (disposing)
            {
                silhouette.Dispose();
                accentPlate.Dispose();
                cornerBounds.Dispose();
                black.Dispose();
                accentPaint.Dispose();
            }
            base.Dispose(disposing);
        }
    }
}
