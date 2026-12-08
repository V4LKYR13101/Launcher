using Android.Graphics;
using Android.Graphics.Drawables;
using Android.Views;
using Android.Widget;
using AndroidX.ViewPager.Widget;
using Launcher.Core;
using LauncherApp.Services;

namespace LauncherApp;

public partial class MainActivity
{
    private ListView? drawerList;
    private ViewPager? drawerPager;
    private int drawerListPosition, drawerListOffset, firstPagedRow;
    private GroupedDrawerRows? groupedDrawerRows;
    private View ContentViewport => ReferenceEquals(body.Parent, scroll) ? scroll : body;
    private (int Position, int Offset) ContentScrollPosition => drawerList is { } list
        ? (list.FirstVisiblePosition, list.GetChildAt(0)?.Top ?? 0) : (0, drawerPager?.ScrollX ?? scroll.ScrollY);

    private bool DrawerCanScrollUp()
    {
        if (drawerList is not null)
            return drawerList.CanScrollVertically(-1);
        if (drawerPager is { } pager)
        {
            for (int i = 0; i < pager.ChildCount; i++)
                if (pager.GetChildAt(i) is ScrollView child && child.Left <= pager.ScrollX &&
                    child.Right > pager.ScrollX && child.CanScrollVertically(-1))
                    return true;
        }
        return scroll.CanScrollVertically(-1);
    }

    private void AddDrawerLayoutSettings(LinearLayout parent)
    {
        string[] styles = ["Drawers", "AllApps"];
        string[] styleLabels = [Localize(Resource.String.ui_drawers), Localize(Resource.String.ui_all_apps)];
        int currentStyle = state.EffectiveDrawerStyle == "AllApps" ? 1 : 0;
        SettingRow(parent, Localize(Resource.String.drawer_style), styleLabels[currentStyle],
            () => Choose(Resource.String.drawer_style, styleLabels, index =>
            {
                state.DrawerStyle = styles[index];
                Save();
                Render();
            }, currentStyle), "grid", string.Join(" ", styleLabels) + " " + Localize(Resource.String.drawer_style_keywords));

        string[] modes = ["Vertical", "Horizontal", "Category"];
        string[] labels =
        [
            Localize(Resource.String.drawer_vertical),
            Localize(Resource.String.drawer_horizontal),
            Localize(Resource.String.drawer_category)
        ];
        int selected = Math.Max(0, Array.IndexOf(modes, state.DrawerLayout));
        SettingRow(parent, Localize(Resource.String.drawer_layout), labels[selected], () =>
            Choose(Localize(Resource.String.drawer_layout), labels, index =>
            {
                state.DrawerStyle ??= state.EffectiveDrawerStyle;
                state.DrawerLayout = modes[index];
                drawerListPosition = drawerListOffset = firstPagedRow = 0;
                Save();
                Render();
            }, selected), "grid");
    }

    private LinearLayout DrawerTileRow(AppEntry[] entries, bool showUsage, bool recycled = false, LinearLayout? row = null)
    {
        row ??= Stack(true);
        row.RemoveAllViews();
        ConfigureDrawerRow(row);
        foreach (var app in entries)
            AddDrawerCell(row, app, showUsage, recycled);
        return row;
    }

    private void ConfigureDrawerRow(LinearLayout row)
    {
        row.WeightSum = EffectiveColumns;
        row.BaselineAligned = false;
    }

    private void AddDrawerCell(LinearLayout row, AppEntry app, bool showUsage, bool recycled)
    {
        var cell = new FrameLayout(this);
        var inner = new FrameLayout.LayoutParams(-1, -1);
        int inset = Dp(4);
        inner.SetMargins(inset, inset, inset, inset);
        cell.AddView(AppTile(app, showUsage, recycled), inner);
        int span = AppOrganization.TileSpan(state.Apps[app.Id], EffectiveColumns);
        row.AddView(cell, new LinearLayout.LayoutParams(0, Dp(DisplayTileHeight + 8), span));
    }

    // Keep native group headings, folding and scroll positions while instantiating expensive
    // app views and icons only near the viewport. Fixed row heights keep the scrollbar stable.
    private sealed class GroupedDrawerRows
    {
        private sealed record Row(LinearLayout Slot, AppEntry[] Apps)
        {
            public int Bound;
        }
        private readonly MainActivity host;
        private readonly LinearLayout owner;
        private readonly ScrollView viewport;
        private readonly bool showUsage;
        private readonly int rowHeight;
        private readonly Java.Lang.Runnable update;
        private readonly List<(LinearLayout Container, List<Row> Rows)> groups = [];
        private bool scheduled;
        private int minimumScroll = 1, maximumScroll;

        public GroupedDrawerRows(MainActivity host, bool showUsage)
        {
            this.host = host;
            this.showUsage = showUsage;
            owner = host.body;
            viewport = host.scroll;
            update = new Java.Lang.Runnable(Update);
            rowHeight = host.Dp(host.DisplayTileHeight + 8);
            viewport.ScrollChange += Scrolled;
            viewport.LayoutChange += Relayout;
        }

        public void Add(LinearLayout group, IEnumerable<AppEntry> entries)
        {
            var rows = new List<Row>();
            foreach (var apps in AppOrganization.TileRows(host.state, entries, host.EffectiveColumns))
            {
                var slot = host.Stack(true);
                host.ConfigureDrawerRow(slot);
                group.AddView(slot, Match(rowHeight));
                rows.Add(new(slot, apps));
            }
            groups.Add((group, rows));
            group.LayoutChange += Relayout;
            Schedule();
        }

        public void Stop()
        {
            viewport.RemoveCallbacks(update);
            viewport.ScrollChange -= Scrolled;
            viewport.LayoutChange -= Relayout;
            foreach (var group in groups)
                group.Container.LayoutChange -= Relayout;
            groups.Clear();
        }

        private void Scrolled(object? sender, View.ScrollChangeEventArgs e)
        {
            if (e.ScrollY < minimumScroll || e.ScrollY > maximumScroll)
                Schedule();
        }
        private void Relayout(object? sender, View.LayoutChangeEventArgs e) => Schedule();
        private void Schedule()
        {
            if (scheduled) return;
            scheduled = true;
            viewport.PostOnAnimation(update);
        }

        private void Update()
        {
            scheduled = false;
            if (!ReferenceEquals(host.groupedDrawerRows, this) || !ReferenceEquals(host.body, owner) ||
                !viewport.IsAttachedToWindow || viewport.Height == 0 || host.page != GroupedDrawerPage || host.searching)
                return;
            int height = viewport.Height, top = viewport.ScrollY, bottom = top + height;
            int min = int.MinValue, max = int.MaxValue;
            long start = System.Diagnostics.Stopwatch.GetTimestamp();
            foreach (var (container, rows) in groups)
            {
                if (container.Parent is not View section) continue;
                int groupTop = section.Top + container.Top;
                int groupHeight = container.Visibility == ViewStates.Visible ? container.Height : 0;
                for (int i = 0; i < rows.Count; i++)
                {
                    var row = rows[i];
                    int y = groupTop + i * rowHeight;
                    bool exposed = i * rowHeight < groupHeight;
                    if (exposed && y < bottom && y + rowHeight > top)
                    {
                        while (row.Bound < row.Apps.Length)
                        {
                            host.AddDrawerCell(row.Slot, row.Apps[row.Bound++], showUsage, true);
                            if (System.Diagnostics.Stopwatch.GetElapsedTime(start).TotalMilliseconds >= 5)
                            {
                                Schedule();
                                return;
                            }
                        }
                    }
                    else if (row.Bound > 0 && (!exposed || y >= bottom + height || y + rowHeight <= top - height))
                    {
                        row.Slot.RemoveAllViews();
                        row.Bound = 0;
                    }
                    if (!exposed) continue;
                    // Between these boundaries, a finger scroll cannot change
                    // the set of rows to populate or release. Layout events
                    // still recalculate the range when a group opens or folds.
                    if (row.Bound > 0)
                    {
                        min = Math.Max(min, y - height * 2 + 1);
                        max = Math.Min(max, y + rowHeight + height - 1);
                    }
                    if (row.Bound < row.Apps.Length)
                    {
                        if (y >= bottom) max = Math.Min(max, y - height);
                        if (y + rowHeight <= top) min = Math.Max(min, y + rowHeight);
                    }
                }
            }
            minimumScroll = min;
            maximumScroll = max;
        }
    }

    private record DrawerRow(string? Heading, AppEntry[] Apps);

    private void AddAllApps(AppEntry[] visible)
    {
        var rows = AllAppsRows(visible).ToList();
        var index = BuildDrawerIndex(rows);
        var privateSpace = Stack();
        RenderPrivateSpace(privateSpace);
        bool showUsage = state.ShowUsage && usageAccess;
        if (state.DrawerLayout == "Horizontal")
            AddPagedDrawer(rows, privateSpace, showUsage, index);
        else
            AddVerticalDrawer(rows, privateSpace, showUsage, index);
    }

    private void AddFilteredDrawerApps(AppEntry[] matches)
    {
        var rows = AppOrganization.TileRows(state, matches, EffectiveColumns)
            .Select(entries => new DrawerRow(null, entries)).ToList();
        AddVerticalDrawer(rows, null, state.ShowUsage && usageAccess, [], rememberPosition: false);
    }

    private IEnumerable<DrawerRow> AllAppsRows(AppEntry[] visible)
    {
        var comparer = StringComparer.Create(UiCulture, true);
        var sorted = visible.OrderBy(a => AppOrganization.DisplayName(state, a), comparer);
        int columns = EffectiveColumns;
        if (state.DrawerLayout != "Category")
        {
            foreach (var entries in AppOrganization.TileRows(state, sorted, columns))
                yield return new(null, entries);
            yield break;
        }

        foreach (var group in sorted.GroupBy(AppOrganization.Category)
            .OrderBy(g => g.Key == "other").ThenBy(g => CategoryName(g.Key), comparer))
        {
            yield return new(CategoryName(group.Key), []);
            foreach (var entries in AppOrganization.TileRows(state, group, columns))
                yield return new(null, entries);
        }
    }

    private static string CategoryName(string key) => Localize(key switch
    {
        "accessibility" => Resource.String.drawer_accessibility,
        "audio" => Resource.String.drawer_audio,
        "video" => Resource.String.drawer_video,
        "games" => Resource.String.drawer_games,
        "images" => Resource.String.drawer_images,
        "news" => Resource.String.drawer_news,
        "maps" => Resource.String.drawer_maps,
        "social" => Resource.String.ui_social,
        "productivity" => Resource.String.ui_productivity,
        "essentials" => Resource.String.ui_essentials,
        "messaging" => Resource.String.ui_messaging,
        "finance" => Resource.String.ui_finance,
        "creativity" => Resource.String.ui_creativity,
        "entertainment" => Resource.String.ui_entertainment,
        "lifestyle" => Resource.String.ui_lifestyle,
        _ => Resource.String.drawer_uncategorised
    });

    private void AddVerticalDrawer(List<DrawerRow> rows, LinearLayout? privateSpace, bool showUsage, DrawerIndexEntry[] index, bool rememberPosition = true)
    {
        var list = new ListView(this)
        {
            Divider = null, Selector = new ColorDrawable(Color.Transparent), ItemsCanFocus = true,
            VerticalScrollBarEnabled = false, CacheColorHint = Color.Transparent
        };
        if (liquidGlass is not null)
            list.ScrollingCacheEnabled = false;
        drawerList = list;
        if (privateSpace is { ChildCount: > 0 })
            list.AddFooterView(privateSpace, null, false);
        list.Adapter = new DrawerListAdapter(this, rows, showUsage);
        if (rememberPosition)
        {
            list.SetSelectionFromTop(Math.Clamp(drawerListPosition, 0, Math.Max(0, list.Count - 1)), drawerListOffset);
            list.Scroll += (_, e) =>
            {
                if (ReferenceEquals(drawerList, list) && !HasDrawerFilter && list.ChildCount > 0)
                {
                    drawerListPosition = e.FirstVisibleItem;
                    drawerListOffset = list.GetChildAt(0)!.Top;
                }
            };
        }
        AddAllAppsViewport(list, index, row => list.SetSelectionFromTop(row, 0));
    }

    private sealed class DrawerListAdapter(MainActivity host, List<DrawerRow> rows, bool showUsage) : BaseAdapter<DrawerRow>
    {
        public override int Count => rows.Count;
        public override DrawerRow this[int position] => rows[position];
        public override long GetItemId(int position) => position;
        public override int ViewTypeCount => 2;
        public override int GetItemViewType(int position) => rows[position].Heading is null ? 0 : 1;
        public override View GetView(int position, View? convertView, ViewGroup? parent)
        {
            var entry = rows[position];
            if (entry.Heading is { } name)
            {
                var title = convertView as TextView ?? host.Text("", 20, true);
                title.Text = name;
                title.SetPadding(host.Dp(4), host.Dp(16), host.Dp(4), host.Dp(6));
                if (OperatingSystem.IsAndroidVersionAtLeast(28)) title.AccessibilityHeading = true;
                return title;
            }
            if (convertView is LinearLayout row && row.Tag is Java.Lang.Integer index && index.IntValue() == position)
                return row;
            var result = host.DrawerTileRow(entry.Apps, showUsage, true, convertView as LinearLayout);
            result.Tag = Java.Lang.Integer.ValueOf(position);
            return result;
        }
    }

    private void AddPagedDrawer(List<DrawerRow> rows, LinearLayout privateSpace, bool showUsage, DrawerIndexEntry[] index)
    {
        if (rows.Count == 0 && privateSpace.ChildCount == 0)
            return;
        var pager = new ViewPager(this);
        drawerPager = pager;
        int rowsPerPage = 0;
        AddAllAppsViewport(pager, index, row =>
        {
            if (rowsPerPage > 0)
                pager.SetCurrentItem(row / rowsPerPage, false);
        });
        ScrollView? privatePage = null;
        if (privateSpace.ChildCount > 0)
        {
            privatePage = new ScrollView(this);
            privatePage.AddView(privateSpace);
        }
        var controls = Stack(true);
        controls.SetGravity(GravityFlags.Center);
        var previous = IconButton("back", Localize(Resource.String.drawer_previous), () => pager.SetCurrentItem(pager.CurrentItem - 1, true));
        var next = IconButton("chevron", Localize(Resource.String.drawer_next), () => pager.SetCurrentItem(pager.CurrentItem + 1, true));
        var indicator = Text("", 13, true);
        indicator.Gravity = GravityFlags.Center;
        indicator.SetPadding(Dp(8), 0, Dp(8), 0);
        controls.AddView(previous);
        controls.AddView(indicator);
        controls.AddView(next);
        ApplyGlassCard(controls, 24);
        body.AddView(controls, new LinearLayout.LayoutParams(-2, Dp(48)) { Gravity = GravityFlags.CenterHorizontal });

        pager.PageSelected += (_, e) =>
        {
            if (!ReferenceEquals(pager, drawerPager)) return;
            firstPagedRow = Math.Min(rows.Count, e.Position * rowsPerPage);
            UpdateIndicator();
        };
        // Keep page membership stable while the IME animates. Each page can scroll
        // vertically in a short viewport; rotation and split-screen still repaginate.
        pager.LayoutChange += (_, e) =>
        {
            if (!ReferenceEquals(pager, drawerPager)) return;
            int height = e.Bottom - e.Top;
            if (launcherKeyboard is { Visibility: ViewStates.Visible, LayoutParameters.Height: > 0 } keyboardView)
                height += keyboardView.LayoutParameters!.Height;
            if (OperatingSystem.IsAndroidVersionAtLeast(30) && pager.RootWindowInsets is { } insets)
            {
                int keyboard = insets.GetInsets(WindowInsets.Type.Ime()).Bottom;
                int system = insets.GetInsets(WindowInsets.Type.SystemBars() | WindowInsets.Type.DisplayCutout()).Bottom;
                height += Math.Max(0, keyboard - system);
            }
            else if (rowsPerPage > 0 && drawerSearchInput?.HasFocus == true && height < e.OldBottom - e.OldTop)
                return;
            int capacity = Math.Max(1, height / Dp(DisplayTileHeight + 8));
            if (rowsPerPage == capacity) return;
            int anchor = firstPagedRow;
            rowsPerPage = capacity;
            var adapter = new DrawerPagerAdapter(this, rows, rowsPerPage, showUsage, privatePage);
            pager.Adapter = adapter;
            int anchoredPage = anchor >= rows.Count && privatePage is not null ? adapter.Count - 1 : anchor / rowsPerPage;
            pager.SetCurrentItem(Math.Clamp(anchoredPage, 0, adapter.Count - 1), false);
            UpdateIndicator();
        };
        void UpdateIndicator()
        {
            int index = pager.CurrentItem, total = pager.Adapter?.Count ?? 0;
            indicator.Text = Localize(Resource.String.drawer_page_count, index + 1, total);
            previous.Enabled = index > 0;
            next.Enabled = index + 1 < total;
            previous.Alpha = previous.Enabled ? 1f : .35f;
            next.Alpha = next.Enabled ? 1f : .35f;
            controls.Visibility = total > 1 ? ViewStates.Visible : ViewStates.Invisible;
        }
    }

    private sealed class DrawerPagerAdapter(MainActivity host, List<DrawerRow> rows, int capacity, bool showUsage, ScrollView? privatePage)
        : PagerAdapter
    {
        private int AppPages => (rows.Count + capacity - 1) / capacity;
        public override int Count => AppPages + (privatePage is null ? 0 : 1);
        public override bool IsViewFromObject(View view, Java.Lang.Object value) => ReferenceEquals(view, value);
        public override Java.Lang.Object InstantiateItem(ViewGroup container, int position)
        {
            if (position == AppPages && privatePage is not null)
            {
                container.AddView(privatePage);
                return privatePage;
            }
            var page = host.Stack();
            for (int i = position * capacity; i < Math.Min(rows.Count, (position + 1) * capacity); i++)
                page.AddView(host.DrawerTileRow(rows[i].Apps, showUsage, true), Match());
            // At a very large font size or in a short multi-window viewport a single row can exceed the page height.
            var viewport = new ScrollView(host) { VerticalScrollBarEnabled = false };
            viewport.AddView(page);
            container.AddView(viewport);
            return viewport;
        }
        public override void DestroyItem(ViewGroup container, int position, Java.Lang.Object value) => container.RemoveView((View)value);
    }
}
