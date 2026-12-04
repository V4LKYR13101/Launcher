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
    private sealed class HomeNotificationPeel : FrameLayout
    {
        private readonly MainActivity host;
        private readonly int contentWidth, heightLimit, contentTop, bottomPadding, compactLines, shoulder, rim, plateTop, corner, dragThreshold;
        private readonly LinearLayout row;
        private readonly FrameLayout icon;
        private readonly TextView heading, preview, more;
        private readonly Paint black = new(PaintFlags.AntiAlias) { Color = Color.Black };
        private readonly Paint accentPaint;
        private readonly Color accentInk;
        private readonly Path silhouette = new();
        private readonly Path accentPlate = new();
        private readonly RectF cornerBounds = new();
        private readonly int[] screenOrigin = new int[2];
        private ValueAnimator? animation;
        private int compactHeight, expandedHeight;
        private float visibleHeight, downX, downY, dragStart;
        private bool touching, dragging, opening, closing;
        private string? iconPackage;

        public event Action<bool>? IdleChanged;
        public event Action? DismissRequested;
        public event Action? OpenSourceRequested;
        public bool IsOpening => opening;

        public HomeNotificationPeel(MainActivity host, HomeNotificationLayout layout, string style) : base(host)
        {
            this.host = host;
            heightLimit = layout.HeightLimit;
            contentTop = layout.ContentTop;
            rim = host.Dp(8);
            int padding = host.Dp(6);
            plateTop = contentTop - padding;
            bottomPadding = rim + padding;
            compactLines = style == "AppOnly" ? 0 : style == "Detailed" ? 3 : 1;
            shoulder = Math.Min(host.Dp(32), layout.Width / 8);
            corner = host.Dp(32);
            dragThreshold = host.Dp(26);
            string accentHex = host.palette.SourceAccent;
            var accent = Color.ParseColor(accentHex);
            accentInk = ColorContrast.UseDarkText(accentHex) ? Color.Black : Color.White;
            accentPaint = new Paint(PaintFlags.AntiAlias) { Color = accent };
            Clickable = Focusable = true;
            AccessibilityLiveRegion = AccessibilityLiveRegion.Polite;
            SetWillNotDraw(false);

            row = host.Stack(true);
            row.SetGravity(GravityFlags.Top);
            row.ImportantForAccessibility = ImportantForAccessibility.NoHideDescendants;
            int inset = shoulder + rim + host.Dp(8);
            contentWidth = layout.Width - 2 * inset;
            AddView(row, new FrameLayout.LayoutParams(-1, -2, GravityFlags.Top)
            {
                TopMargin = contentTop, LeftMargin = inset, RightMargin = inset
            });
            icon = new FrameLayout(host);
            row.AddView(icon, new LinearLayout.LayoutParams(host.Dp(25), host.Dp(25)) { TopMargin = host.Dp(2) });
            var text = host.Stack();
            row.AddView(text, new LinearLayout.LayoutParams(0, -2, 1) { MarginStart = host.Dp(9) });
            heading = host.Text("", 14, true, accentInk);
            heading.SetIncludeFontPadding(false);
            heading.SetMaxLines(1);
            heading.Ellipsize = Android.Text.TextUtils.TruncateAt.End;
            text.AddView(heading);
            preview = host.Text("", 13, color: accentInk);
            preview.SetIncludeFontPadding(false);
            preview.SetMaxLines(Math.Max(1, compactLines));
            preview.Ellipsize = Android.Text.TextUtils.TruncateAt.End;
            text.AddView(preview);
            more = host.Text("", 11, true, accent);
            more.SetIncludeFontPadding(false);
            more.SetMaxLines(1);
            more.SetPadding(host.Dp(5), host.Dp(2), host.Dp(5), host.Dp(2));
            more.Background = host.Background(accentInk, 8);
            row.AddView(more, new LinearLayout.LayoutParams(-2, -2) { MarginStart = host.Dp(6) });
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
            string text = concealed || string.IsNullOrWhiteSpace(item.Text) ? app : item.Text.ReplaceLineEndings(" ");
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
            heading.Text = compactLines == 0 ? app : title;
            preview.Visibility = compactLines == 0 ? ViewStates.Gone : ViewStates.Visible;
            preview.Text = text;
            more.Text = "+" + additional.ToString(UiCulture);
            more.Visibility = additional > 0 ? ViewStates.Visible : ViewStates.Gone;
            string description = compactLines == 0 ? app : text == app ? $"{app}. {title}" : $"{app}. {title}. {text[..Math.Min(text.Length, 320)]}";
            if (additional > 0) description += ". " + Counted(additional, Resource.Plurals.home_more_notifications);
            if (ContentDescription != description) ContentDescription = description;
            FitContent();
        }

        private void FitContent()
        {
            int previousCompact = compactHeight;
            int previousLines = preview.MaxLines;
            compactHeight = MeasureContentHeight(Math.Max(1, compactLines));
            expandedHeight = Math.Min(heightLimit, Math.Max(compactHeight + host.Dp(12), MeasureContentHeight(5)));
            preview.SetMaxLines(previousLines);

            if (previousCompact == 0 || previousCompact == compactHeight || closing || opening || dragging) return;
            if (animation is null) PaintHeight(compactHeight);
            else AnimateHeight(compactHeight, 150, FinishCompactReveal);
        }

        private int MeasureContentHeight(int previewLines)
        {
            preview.SetMaxLines(previewLines);
            row.Measure(MeasureSpec.MakeMeasureSpec(contentWidth, MeasureSpecMode.Exactly),
                MeasureSpec.MakeMeasureSpec(0, MeasureSpecMode.Unspecified));
            return Math.Min(heightLimit, contentTop + row.MeasuredHeight + bottomPadding);
        }

        private void FinishCompactReveal()
        {
            preview.SetMaxLines(Math.Max(1, compactLines));
            IdleChanged?.Invoke(!touching);
        }

        public bool ContainsVisiblePoint(float screenX, float screenY)
        {
            GetLocationOnScreen(screenOrigin);
            float x = screenX - screenOrigin[0];
            float y = screenY - screenOrigin[1];
            return !closing && !opening && x >= shoulder && x < Width - shoulder && y >= plateTop && y < visibleHeight;
        }

        public void Reveal()
        {
            opening = closing = false;
            ImportantForAccessibility = ImportantForAccessibility.Auto;
            preview.SetMaxLines(Math.Max(1, compactLines));
            AnimateHeight(compactHeight, 240, FinishCompactReveal);
        }

        public void Retract(Action complete)
        {
            closing = true;
            ImportantForAccessibility = ImportantForAccessibility.NoHideDescendants;
            AnimateHeight(0, 180, complete);
        }

        public override bool DispatchTouchEvent(MotionEvent? ev)
        {
            if (ev is null || closing || opening) return false;
            switch (ev.ActionMasked)
            {
                case MotionEventActions.Down:
                    if (!ContainsVisiblePoint(ev.RawX, ev.RawY)) return false;
                    Parent?.RequestDisallowInterceptTouchEvent(true);
                    touching = true;
                    dragging = false;
                    downX = ev.GetX();
                    downY = ev.GetY();
                    dragStart = visibleHeight;
                    IdleChanged?.Invoke(false);
                    break;
                case MotionEventActions.Move when touching:
                    float dy = ev.GetY() - downY;
                    if (!dragging && Math.Abs(dy) > Math.Max(host.pageTouchSlop, Math.Abs(ev.GetX() - downX)))
                    {
                        StopAnimation();
                        dragging = true;
                        preview.SetMaxLines(5);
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
                    else if (vertical && distance >= dragThreshold) OpenAfterReveal();
                    else if (dragging) ReturnToCompact();
                    else if (Math.Max(Math.Abs(distance), cross) <= host.pageTouchSlop)
                        PerformClick();
                    else IdleChanged?.Invoke(true);
                    break;
                case MotionEventActions.Cancel or MotionEventActions.PointerDown when touching:
                    touching = false;
                    Parent?.RequestDisallowInterceptTouchEvent(false);
                    if (dragging) ReturnToCompact();
                    else IdleChanged?.Invoke(true);
                    break;
            }
            return true;
        }

        public override void OnInitializeAccessibilityNodeInfo(AccessibilityNodeInfo? info)
        {
            base.OnInitializeAccessibilityNodeInfo(info);
            if (info is null || closing || opening) return;
            using var label = new Java.Lang.String(Localize(Resource.String.home_notification_open_app));
            using var open = new AccessibilityNodeInfo.AccessibilityAction(AccessibilityNodeInfo.AccessibilityAction.ActionExpand!.Id, label);
            info.AddAction(open);
            info.AddAction(AccessibilityNodeInfo.AccessibilityAction.ActionDismiss);
        }

        public override bool PerformAccessibilityAction(AccessibilityAction action, Android.OS.Bundle? arguments)
        {
            if (closing || opening) return false;
            if ((int)action == (int)AccessibilityNodeInfo.AccessibilityAction.ActionDismiss!.Id)
            {
                DismissRequested?.Invoke();
                return true;
            }
            if ((int)action == (int)AccessibilityNodeInfo.AccessibilityAction.ActionExpand!.Id)
            {
                OpenAfterReveal();
                return true;
            }
            return base.PerformAccessibilityAction(action, arguments);
        }

        private void OpenAfterReveal()
        {
            opening = true;
            preview.SetMaxLines(5);
            IdleChanged?.Invoke(false);
            AnimateHeight(expandedHeight, 145, () =>
            {
                opening = false;
                OpenSourceRequested?.Invoke();
            });
        }

        private void ReturnToCompact()
        {
            dragging = false;
            IdleChanged?.Invoke(false);
            AnimateHeight(compactHeight, 175, FinishCompactReveal);
        }

        private void AnimateHeight(int target, int duration, Action complete)
        {
            StopAnimation();
            if (!host.SystemMotionEnabled || visibleHeight == target)
            {
                PaintHeight(target);
                complete();
                return;
            }

            var move = ValueAnimator.OfFloat(visibleHeight, target)!;
            animation = move;
            move.SetDuration(duration);
            move.SetInterpolator(new DecelerateInterpolator(1.5f));
            move.Update += (_, frame) => PaintHeight(((Java.Lang.Float)frame.Animation!.AnimatedValue!).FloatValue());
            move.AnimationEnd += (_, _) =>
            {
                if (!ReferenceEquals(animation, move)) return;
                animation = null;
                complete();
                move.Dispose();
            };
            move.Start();
        }

        private void StopAnimation()
        {
            var active = animation;
            animation = null;
            active?.Cancel();
            active?.Dispose();
        }

        private void PaintHeight(float height)
        {
            visibleHeight = height;
            TraceSilhouette();
            Invalidate();
        }

        protected override void OnSizeChanged(int w, int h, int oldw, int oldh)
        {
            base.OnSizeChanged(w, h, oldw, oldh);
            TraceSilhouette();
        }

        private void TraceSilhouette()
        {
            silhouette.Rewind();
            accentPlate.Rewind();
            if (Width <= 0 || visibleHeight <= 0) return;
            float inset = shoulder;
            float right = Width - inset;
            float plateBottom = visibleHeight - rim;
            float plateHeight = Math.Max(0, plateBottom - plateTop);
            float round = Math.Min(Math.Min(corner, visibleHeight * .4f), rim + plateHeight / 2);
            float tangent = visibleHeight - round;
            float neck = inset * .62f;
            float turn = tangent * .4f;
            silhouette.MoveTo(0, 0);
            // Run the shoulders down into the rounded corners, as on the side controls.
            silhouette.CubicTo(neck, 0, inset, turn, inset, tangent);
            cornerBounds.Set(inset, tangent - round, inset + 2 * round, visibleHeight);
            silhouette.ArcTo(cornerBounds, 180, -90);
            silhouette.LineTo(right - round, visibleHeight);
            cornerBounds.Set(right - 2 * round, tangent - round, right, visibleHeight);
            silhouette.ArcTo(cornerBounds, 90, -90);
            silhouette.CubicTo(right, turn, Width - neck, 0, Width, 0);
            silhouette.Close();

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
            float revealBottom = visibleHeight - bottomPadding;
            if (revealBottom <= contentTop) return;
            canvas.Save();
            canvas.ClipPath(silhouette);
            canvas.ClipPath(accentPlate);
            // Keep the contents stationary below the cutout while the black edge reveals them.
            canvas.ClipRect(0, contentTop, Width, revealBottom);
            base.DispatchDraw(canvas);
            canvas.Restore();
        }

        protected override void OnDetachedFromWindow()
        {
            StopAnimation();
            base.OnDetachedFromWindow();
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
