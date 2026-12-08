using System.Globalization;
using System.Text;
using Android.Graphics;
using Android.Graphics.Drawables;
using Android.Util;
using Android.Views;
using Android.Widget;
using Launcher.Core;

namespace LauncherApp;

public partial class MainActivity
{
    private DrawerAlphabetRail? drawerAlphabetRail;

    private record DrawerIndexEntry(string Letter, int Row);

    private DrawerIndexEntry[] BuildDrawerIndex(IReadOnlyList<DrawerRow> rows)
    {
        if (!state.ShowDrawerAlphabetIndex || state.DrawerLayout == "Category")
            return [];

        var culture = UiCulture;
        var entries = new List<DrawerIndexEntry>();
        var letters = new HashSet<string>(StringComparer.Create(culture, true));
        for (int row = 0; row < rows.Count; row++)
        {
            foreach (var app in rows[row].Apps)
            {
                string name = AppOrganization.DisplayName(state, app).TrimStart();
                string letter = Rune.TryGetRuneAt(name, 0, out var first) && Rune.IsLetter(first)
                    ? StringInfo.GetNextTextElement(name).ToUpper(culture) : "#";
                if (letters.Add(letter))
                    entries.Add(new(letter, row));
            }
        }
        return entries.ToArray();
    }

    private void AddAllAppsViewport(View viewport, DrawerIndexEntry[] index, Action<int> jump)
    {
        if (index.Length < 2)
        {
            body.AddView(viewport, new LinearLayout.LayoutParams(-1, 0, 1));
            return;
        }

        int railWidth = Dp(32);
        var container = new FrameLayout(this);
        container.AddView(viewport, new FrameLayout.LayoutParams(-1, -1) { RightMargin = railWidth });
        var preview = Text("", 25, true, palette.OnAccent);
        preview.Gravity = GravityFlags.Center;
        preview.Background = Background(palette.Accent, 16);
        preview.ImportantForAccessibility = ImportantForAccessibility.No;
        preview.Alpha = 0;
        container.AddView(preview, new FrameLayout.LayoutParams(Dp(48), Dp(48), GravityFlags.Right | GravityFlags.Top)
        {
            RightMargin = railWidth + Dp(6)
        });
        var rail = drawerAlphabetRail = new DrawerAlphabetRail(this, index, jump, preview);
        container.AddView(rail, new FrameLayout.LayoutParams(railWidth, -2, GravityFlags.Right | GravityFlags.CenterVertical));
        body.AddView(container, new LinearLayout.LayoutParams(-1, 0, 1));
    }

    private sealed class DrawerAlphabetRail : LinearLayout
    {
        private readonly MainActivity host;
        private readonly DrawerIndexEntry[] index;
        private readonly Action<int> jump;
        private readonly TextView preview;
        private readonly TextView[] labels;
        private readonly Action[] refreshLabels;
        private readonly GradientDrawable selection;
        private readonly Color idleInk;
        private int active = -1;
        private int pointer = -1;

        internal DrawerAlphabetRail(MainActivity host, DrawerIndexEntry[] index, Action<int> jump, TextView preview) : base(host)
        {
            this.host = host;
            this.index = index;
            this.jump = jump;
            this.preview = preview;
            labels = new TextView[index.Length];
            refreshLabels = new Action[index.Length];
            selection = host.Background(host.palette.Accent, 10);
            var ink = host.palette.Text;
            idleInk = new Color(ink.R, ink.G, ink.B, (byte)170);
            Orientation = Android.Widget.Orientation.Vertical;
            ImportantForAccessibility = ImportantForAccessibility.No;

            for (int i = 0; i < index.Length; i++)
            {
                int section = i;
                var entry = index[i];
                var label = host.Text(entry.Letter, 12, true, idleInk);
                label.Gravity = GravityFlags.Center;
                label.SetSingleLine(true);
                if (OperatingSystem.IsAndroidVersionAtLeast(26))
                    label.SetAutoSizeTextTypeUniformWithConfiguration(7, 14, 1, (int)ComplexUnitType.Sp);
                label.ContentDescription = entry.Letter == "#" ? Localize(Resource.String.drawer_jump_symbols)
                    : Localize(Resource.String.drawer_jump_letter, entry.Letter);
                label.Focusable = true;
                label.Click += (_, _) => jump(entry.Row);
                labels[i] = label;
                refreshLabels[i] = host.TrackPageText(label, idleInk, updateInk: () => active != section);
                AddView(label, new LinearLayout.LayoutParams(-1, 0, 1));
            }
        }

        protected override void OnMeasure(int widthMeasureSpec, int heightMeasureSpec)
        {
            int height = Math.Min(host.Dp(22) * index.Length, MeasureSpec.GetSize(heightMeasureSpec));
            base.OnMeasure(widthMeasureSpec, MeasureSpec.MakeMeasureSpec(height, MeasureSpecMode.Exactly));
        }

        public override bool OnInterceptTouchEvent(MotionEvent? touch) => touch?.ActionMasked == MotionEventActions.Down;

        public override bool OnTouchEvent(MotionEvent? touch)
        {
            if (touch is null) return false;
            switch (touch.ActionMasked)
            {
                case MotionEventActions.Down:
                    pointer = touch.GetPointerId(0);
                    Parent?.RequestDisallowInterceptTouchEvent(true);
                    MoveTo(touch.GetY());
                    break;
                case MotionEventActions.Move when pointer >= 0:
                    int position = touch.FindPointerIndex(pointer);
                    if (position >= 0)
                        MoveTo(touch.GetY(position));
                    break;
                case MotionEventActions.PointerUp when touch.GetPointerId(touch.ActionIndex) == pointer:
                case MotionEventActions.Up:
                case MotionEventActions.Cancel:
                    SetActive(-1);
                    pointer = -1;
                    Parent?.RequestDisallowInterceptTouchEvent(false);
                    break;
            }
            return true;
        }

        private void MoveTo(float y)
        {
            if (Height == 0) return;
            int section = Math.Clamp((int)(y * index.Length / Height), 0, index.Length - 1);
            if (section == active) return;
            SetActive(section);
            jump(index[section].Row);
        }

        private void SetActive(int section)
        {
            bool wasActive = active >= 0;
            int previous = active;
            active = section;
            if (previous >= 0)
            {
                labels[previous].Background = null;
                refreshLabels[previous]();
            }
            if (active >= 0)
            {
                var label = labels[active];
                label.Background = selection;
                label.SetTextColor(host.palette.OnAccent);
                preview.Text = index[active].Letter;
                float maxTop = Math.Max(0, ((View?)Parent)?.Height - preview.Height ?? 0);
                preview.TranslationY = Math.Clamp(Top + label.Top + (label.Height - preview.Height) / 2f, 0, maxTop);
                if (!wasActive)
                    FadePreview(true);
            }
            else if (wasActive)
                FadePreview(false);
        }

        private void FadePreview(bool show)
        {
            var animator = preview.Animate()!;
            animator.Cancel();
            animator.Alpha(show ? 1 : 0).SetDuration(show ? 95 : 160).Start();
        }
    }
}
