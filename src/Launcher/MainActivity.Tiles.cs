using Android.App;
using Android.Content;
using Android.Graphics;
using Android.Graphics.Drawables;
using Android.Views;
using Android.Widget;
using Launcher.Core;
using LauncherApp.Services;
using LauncherApp.UI;
using System.Runtime.Versioning;
using Uri = Android.Net.Uri;

namespace LauncherApp;

public partial class MainActivity
{
    private readonly Dictionary<string, Android.Animation.ValueAnimator> drawerAnimations = new();
    private bool drawerTouchActive;
    private void StopDrawerAnimations()
    {
        foreach (var animation in drawerAnimations.Values.ToArray())
            animation.Cancel();
        drawerAnimations.Clear();
        drawerTouchActive = false;
    }
    private void FoldDrawer(Drawer drawer, LinearLayout content, View heading, Action populate, bool? force = null)
    {
        ResetDeviceDepth();
        int from = content.Visibility == ViewStates.Gone ? 0 : content.Height;
        if (drawerAnimations.Remove(drawer.Id, out var previous))
            previous.Cancel();
        bool wasExpanded = drawer.Expanded;
        drawer.Expanded = force ?? !drawer.Expanded;
        Save();
        if (force.HasValue && wasExpanded != drawer.Expanded)
            Haptic(heading, HapticCue.Commit);
        bool expanding = drawer.Expanded;
        heading.ContentDescription = DrawerName(drawer) + (expanding ? Localize(Resource.String.ui_expanded) : Localize(Resource.String.ui_collapsed));
        if (content.ChildCount == 0)
            populate();
        content.Visibility = ViewStates.Visible;
        int width = body.Width > 0 ? body.Width : Resources!.DisplayMetrics!.WidthPixels - Dp(32);
        content.Measure(View.MeasureSpec.MakeMeasureSpec(width, MeasureSpecMode.Exactly), View.MeasureSpec.MakeMeasureSpec(0, MeasureSpecMode.Unspecified));
        int natural = content.MeasuredHeight, target = expanding ? natural : 0;
        var layout = content.LayoutParameters!;
        layout.Height = from;
        content.LayoutParameters = layout;
        content.PivotY = 0;
        content.SetCameraDistance(Dp(1200));
        heading.Selected = expanding;
        if (!LayerMotionEnabled)
        {
            content.Visibility = expanding ? ViewStates.Visible : ViewStates.Gone;
            content.Alpha = 1;
            content.RotationX = 0;
            PaintDrawerCells(content, 1);
            layout.Height = -2;
            content.LayoutParameters = layout;
            return;
        }
        var animation = Android.Animation.ValueAnimator.OfInt(from, target)!;
        animation.SetDuration(240);
        animation.SetInterpolator(new Android.Views.Animations.DecelerateInterpolator(1.5f));
        bool cancelled = false;
        animation.AnimationCancel += (_, _) => cancelled = true;
        animation.Update += (_, e) =>
        {
            int height = ((Java.Lang.Integer)e.Animation!.AnimatedValue!).IntValue();
            var lp = content.LayoutParameters!;
            lp.Height = height;
            content.LayoutParameters = lp;
            float fraction = natural > 0 ? Math.Clamp(height / (float)natural, 0, 1) : 1;
            content.Alpha = state.LayeredInterface ? .35f + .65f * fraction : 1;
            content.RotationX = state.LayeredInterface ? -9 * (1 - fraction) : 0;
            PaintDrawerCells(content, fraction);
        };
        animation.AnimationEnd += (_, _) =>
        {
            if (cancelled)
                return;
            content.Visibility = expanding ? ViewStates.Visible : ViewStates.Gone;
            content.Alpha = 1;
            content.RotationX = 0;
            PaintDrawerCells(content, 1);
            var lp = content.LayoutParameters!;
            lp.Height = -2;
            content.LayoutParameters = lp;
            drawerAnimations.Remove(drawer.Id);
        };
        drawerAnimations[drawer.Id] = animation;
        animation.Start();
    }
    private void RenderTiles()
    {
        homeFavoritesDock = null;
        RenderHomeWeather();
        if (!capturingStudioHome && state.Focus)
        {
            var focus = Button(Localize(Resource.String.ui_ii_focus_is_on), () => { state.Focus = false; state.FocusEndsAt = 0; Save(); Render(); });
            body.AddView(focus, Match());
            Gap(body, 12);
        }

        body.AddView(new Space(this), new LinearLayout.LayoutParams(-1, 0, 1));
        if (!capturingStudioHome) AddMediaPlayer(home: true);
        var visible = AppOrganization.Visible(state, apps).Where(a => !a.PrivateProfile).ToArray();
        AddHomeDock(AppOrganization.QuickAccessEntries(state, visible));
        var open = IconButton("up", Localize(Resource.String.ui_open_app_drawer), () => Navigate(DrawerOpenPage));
        BindHoldHaptics(open);
        open.LongClick += (_, _) => ShowQuickAccess();
        homeDrawerMarker = open;
        open.LayoutChange += (_, _) => open.Post(() =>
        {
            PositionHomeBattery();
            PositionHomeDownloads();
        });
        var dockHandle = new FrameLayout(this);
        dockHandle.AddView(open, new FrameLayout.LayoutParams(Dp(56), Dp(48), GravityFlags.Center));
        body.AddView(dockHandle, Match());
        if (!capturingStudioHome) AddHomeDownloads();
        ScheduleDrawerIconWarmup();
    }

    private AppEntry[] VisibleDrawerApps() => AppOrganization.Visible(state, apps).Where(a => !a.PrivateProfile).ToArray();

    private void RenderAppDrawer()
    {
        drawerUsageDirty = false;
        if (page == GroupedDrawerPage)
            body.SetGravity(state.Alignment switch
            {
                "Bottom" => GravityFlags.Bottom,
                "Center" => GravityFlags.CenterVertical,
                _ => GravityFlags.Top
            });

        if (loading && apps.Count == 0)
        {
            Paragraph(Localize(Resource.String.ui_finding_your_apps));
            return;
        }
        var visible = VisibleDrawerApps();
        if (page == AllAppsDrawerPage)
        {
            if (HasDrawerFilter)
            {
                var matches = AppSearchMatches(visible, drawerSearchQuery);
                if (matches.Length == 0)
                    AddDrawerEmptyAction(Resource.String.drawer_no_search_results, Resource.String.drawer_clear_search, ClearDrawerSearch, body);
                else
                {
                    ShowDrawerTopMatch(matches[0]);
                    if (matches.Length > 1)
                        AddFilteredDrawerApps(matches[1..]);
                }
                return;
            }
            if (visible.Length == 0)
            {
                if (apps.Any(app => !app.PrivateProfile && state.Apps[app.Id].Hidden))
                    AddDrawerEmptyAction(Resource.String.drawer_no_visible_apps, Resource.String.ui_hidden_apps, () => Navigate("Hidden"), body);
                else
                    AddDrawerEmptyAction(Resource.String.ui_installed_apps_will_appear_here, Resource.String.ui_refresh, () => RefreshApps(true), body);
            }
            AddAllApps(visible);
        }
        else
        {
            AddGroupedApps(visible);
            RenderPrivateSpace();
        }
    }

    private void AddDrawerEmptyAction(int message, int label, Action action, LinearLayout parent)
    {
        var content = Stack();
        content.SetPadding(Dp(4), Dp(9), Dp(4), Dp(10));
        var caption = Text(Localize(message), 14, color: palette.Muted);
        TrackPageText(caption, palette.Muted);
        content.AddView(caption, Match());
        Gap(content, 4);
        content.AddView(Button(Localize(label), action), new LinearLayout.LayoutParams(-2, -2));
        parent.AddView(content, Match());
    }

    private void AddGroupedApps(AppEntry[] visible)
    {
        bool showUsage = state.ShowUsage && usageAccess;
        var grouped = groupedDrawerRows = new GroupedDrawerRows(this, showUsage);
        var groups = visible.ToLookup(a => state.Apps[a.Id].DrawerId);
        foreach (var drawer in state.Drawers)
        {
            var contents = groups[drawer.Id].ToArray();
            var heading = new FrameLayout(this) { ContentDescription = DrawerName(drawer) + (drawer.Expanded ? Localize(Resource.String.ui_expanded) : Localize(Resource.String.ui_collapsed)) };
            heading.SetPaddingRelative(Dp(4), 0, Dp(4), 0);
            if (OperatingSystem.IsAndroidVersionAtLeast(28))
                heading.AccessibilityHeading = true;
            int detailWidth = (int)(54 + Math.Max(0, FontScale - 1) * 24), headingInset = FontScale > 1.15f ? detailWidth + 8 : 40;
            var name = Text(DrawerName(drawer), state.CenterHeadings ? 21 : 23, true);
            TrackPageText(name, palette.Text);
            name.Gravity = state.CenterHeadings ? GravityFlags.Center : GravityFlags.CenterVertical;
            name.SetPaddingRelative(state.CenterHeadings ? Dp(headingInset) : 0, 0, state.CenterHeadings ? Dp(headingInset) : Dp(detailWidth + 28), 0);
            name.SetSingleLine(true);
            name.Ellipsize = Android.Text.TextUtils.TruncateAt.End;
            heading.AddView(name, new FrameLayout.LayoutParams(-1, -1));
            var iconPosition = new FrameLayout.LayoutParams(Dp(19), Dp(19), GravityFlags.CenterVertical | (state.CenterHeadings ? GravityFlags.Start : GravityFlags.End));
            if (!state.CenterHeadings) iconPosition.MarginEnd = Dp(detailWidth);
            heading.AddView(DrawerIconView(drawer), iconPosition);
            bool showDuration = showUsage;
            var detail = Text(showDuration ? AppOrganization.FormatDuration(contents.Select(a => a.PackageName).Distinct().Sum(p => usage.GetValueOrDefault(p))) : contents.Length.ToString(), showDuration ? 9 : 11, true);
            TrackPageText(detail, palette.Muted);
            detail.ContentDescription = showDuration ? Localize(Resource.String.ui_drawer_usage) + detail.Text : Counted(contents.Length, Resource.Plurals.app);
            if (!showDuration)
                detail.SetPadding(Dp(6), 0, Dp(6), 0);
            detail.SetSingleLine(true);
            detail.Ellipsize = Android.Text.TextUtils.TruncateAt.End;
            detail.Gravity = GravityFlags.End | GravityFlags.CenterVertical;
            heading.AddView(detail, new FrameLayout.LayoutParams(Dp(detailWidth), showDuration ? -1 : Dp(Math.Max(28, 9 * FontScale * 1.3f + 10)), GravityFlags.End | GravityFlags.CenterVertical));
            heading.Selected = drawer.Expanded;
            TouchFeedback(heading, 10);
            var drawerContent = Stack();
            drawerContent.SetClipChildren(true);
            void Populate()
            {
                if (contents.Length == 0)
                    AddDrawerEmptyAction(Resource.String.drawer_is_empty, Resource.String.drawer_add_apps, () => SelectDrawerApps(drawer), drawerContent);
                else
                {
                    grouped.Add(drawerContent, contents);
                    Gap(drawerContent, 2);
                }
            }
            heading.Click += (_, _) => FoldDrawer(drawer, drawerContent, heading, Populate);
            BindHoldHaptics(heading);
            heading.LongClick += (_, _) => EditDrawer(drawer);
            int dragStart = 0, naturalHeight = 0;
            bool startedExpanded = false;
            if (state.DragDrawerHeadings)
                heading.SetOnTouchListener(new DrawerPullListener(Dp(8), () => drawer.Expanded, () =>
            {
                if (drawerAnimations.Remove(drawer.Id, out var running))
                    running.Cancel();
                startedExpanded = drawer.Expanded;
                dragStart = drawerContent.Visibility == ViewStates.Gone ? 0 : drawerContent.Height;
                if (drawerContent.ChildCount == 0)
                    Populate();
                drawerContent.Visibility = ViewStates.Visible;
                var lp = drawerContent.LayoutParameters!;
                lp.Height = -2;
                drawerContent.LayoutParameters = lp;
                drawerContent.Measure(View.MeasureSpec.MakeMeasureSpec(body.Width, MeasureSpecMode.Exactly), View.MeasureSpec.MakeMeasureSpec(0, MeasureSpecMode.Unspecified));
                naturalHeight = drawerContent.MeasuredHeight;
            }, dy =>
            {
                int height = (int)Math.Clamp(dragStart + dy, 0, naturalHeight);
                var lp = drawerContent.LayoutParameters!;
                lp.Height = height;
                drawerContent.LayoutParameters = lp;
                float fraction = height / (float)Math.Max(1, naturalHeight);
                drawerContent.Alpha = LayerMotionEnabled ? .35f + .65f * fraction : 1;
                drawerContent.PivotY = 0;
                drawerContent.RotationX = LayerMotionEnabled ? -7 * (1 - fraction) : 0;
            }, (dy, cancel) =>
            {
                bool open = cancel ? startedExpanded : Math.Abs(dy) > Dp(32) ? dy > 0 : startedExpanded;
                FoldDrawer(drawer, drawerContent, heading, Populate, open);
            }, active => drawerTouchActive = active));
            var section = Stack();
            section.Tag = "drawer:" + drawer.Id;
            depthHeadings.Add(heading);
            var headingSize = Match(Math.Max(Dp(48), Dp(23 * FontScale * 1.3f)));
            headingSize.BottomMargin = Dp(1);
            section.AddView(heading, headingSize);
            section.AddView(drawerContent, Match());
            body.AddView(section, Match());
            if (drawer.Expanded)
                Populate();
            else
                drawerContent.Visibility = ViewStates.Gone;
        }
    }

    private Color AppInk(Color normal, Color surface) => state.AccentAppLabelsAndIcons
        ? Palette.ReadableOn(Color.ParseColor(palette.SourceAccent), surface) : normal;

    private Color PanelAppIconInk => state.AccentAppLabelsAndIcons && state.IconStyle == "Monochrome"
        ? AppInk(palette.Text, liquidGlass is null ? palette.Card : GlassAppSurface()) : palette.Text;

    private Color FavoriteIconInk => state.AccentAppLabelsAndIcons && state.IconStyle == "Monochrome"
        ? AppInk(palette.Text, GlassAppSurface()) : AccentGlowDrawable.Blend(palette.Muted, palette.Accent, .42f);

    private void StyleAppLabel(TextView label, Color ink, bool accented)
    {
        label.SetTextColor(ink);
        Com.Kevlog.Launcher.Glass.GlassInk.Accented(label, accented);
    }

    [SupportedOSPlatform("android31.0")]
    private Dictionary<(float Radius, Color Outline), RenderEffect>? appIconEdges;

    private void EdgeAppIcon(ImageView icon, Color ink)
    {
        if (!state.AccentAppLabelsAndIcons || state.IconStyle != "Monochrome" ||
            !OperatingSystem.IsAndroidVersionAtLeast(31) || !(state.LiquidGlassCards || IsWallpaperHome)) return;
        var opposite = ColorContrast.UseDarkText($"#{ink.R:X2}{ink.G:X2}{ink.B:X2}") ? Color.Black : Color.White;
        float radius = Resources!.DisplayMetrics!.Density * 1.4f;
        var key = (radius, opposite);
        var effects = appIconEdges ??= new();
        if (!effects.TryGetValue(key, out var combined))
        {
            using var filter = new BlendModeColorFilter(opposite, BlendMode.SrcIn!);
            using var tint = RenderEffect.CreateColorFilterEffect(filter);
            using var halo = RenderEffect.CreateBlurEffect(radius, radius, tint!, Shader.TileMode.Decal!);
            using var original = RenderEffect.CreateOffsetEffect(0, 0);
            effects[key] = combined = RenderEffect.CreateBlendModeEffect(halo!, original!, BlendMode.SrcOver!)!;
        }
        icon.SetRenderEffect(combined);
    }

    private FrameLayout AddFavoritePlate(FrameLayout target, bool persistent = false, int size = 36)
    {
        var plate = new FrameLayout(this);
        if (OperatingSystem.IsAndroidVersionAtLeast(33) && dockGlass is { } glass)
        {
            if (persistent)
                glass.AddPanel(plate, 12, persistent: true, appIcon: true);
            else
                glass.AddRecycledPanel(plate, 12, appIcon: true);
        }
        target.AddView(plate, new FrameLayout.LayoutParams(Dp(size), Dp(size), GravityFlags.Center));
        TouchFeedback(target, 12);
        return plate;
    }

    private View FavoriteAppIcon(AppEntry app, Color ink) => AppIcon(app, ink, tintMonochromeFallback: true);

    private void AddHomeDock(AppEntry[] entries)
    {
        if (entries.Length == 0)
            return;

        var dock = homeFavoritesDock = new HorizontalScrollView(this)
        {
            FillViewport = true,
            HorizontalScrollBarEnabled = false,
            OverScrollMode = OverScrollMode.IfContentScrolls
        };
        var items = Stack(true);
        items.SetGravity(GravityFlags.Center);
        dock.AddView(items, new FrameLayout.LayoutParams(-2, -1));
        var ink = FavoriteIconInk;
        var layout = HomeDockLayout.ForIconScale(state.EffectiveFavoritesIconScale);
        int cellWidth = Dp(layout.CellWidth);
        foreach (var app in entries)
        {
            var icon = new FrameLayout(this)
            {
                ContentDescription = AppOrganization.DisplayName(state, app) + (state.Apps[app.Id].Pinned ? Localize(Resource.String.ui_pinned) : ""),
                Tag = "app-tile:" + app.Id
            };
            var tile = AddFavoritePlate(icon, size: layout.PlateSize);
            if (dockGlass is not null && PackageLocked(app.PackageName))
                tile.Background = new FingerprintDrawable(Color.Transparent, palette.Accent, Dp(12));
            tile.AddView(FavoriteAppIcon(app, ink),
                new FrameLayout.LayoutParams(Dp(layout.IconSize), Dp(layout.IconSize), GravityFlags.Center));
            if (!capturingStudioHome) AddBadge(tile, app.PackageName, compact: true);
            BindHoldHaptics(icon);
            icon.Click += (_, _) => Launch(app);
            icon.LongClick += (_, _) => InspectAppTile(app, icon);
            items.AddView(icon, new LinearLayout.LayoutParams(cellWidth, Dp(48)));
        }
        if (!capturingStudioHome)
        {
            if (homeFavoritesOffset > 0)
                dock.LayoutChange += RestoreDockOffset;
            dock.ScrollChange += (_, e) =>
            {
                if (ReferenceEquals(homeFavoritesDock, dock))
                    homeFavoritesOffset = e.ScrollX;
            };
        }
        if (OperatingSystem.IsAndroidVersionAtLeast(33) && dockGlass is { } glass)
            dock.ScrollChange += (_, _) => glass.InvalidateSelf();
        dock.LayoutChange += (_, _) => dock.Post(PositionHomeDownloads);
        body.SetClipToPadding(false);
        body.AddView(dock, new LinearLayout.LayoutParams(-1, Dp(48))
        {
            MarginStart = -body.PaddingStart,
            MarginEnd = -body.PaddingEnd
        });

        void RestoreDockOffset(object? sender, View.LayoutChangeEventArgs e)
        {
            dock.LayoutChange -= RestoreDockOffset;
            dock.ScrollTo(homeFavoritesOffset, 0);
        }
    }

    private int EffectiveColumns => Math.Min(state.Columns, FontScale >= 1.8f ? 2 : FontScale >= 1.3f ? 3 : state.Columns);
    private bool UseDrawerListRows => EffectiveColumns == 1;
    private const int ListRowLabelSize = 15;
    private int RequestedTileIconSize(int percent, bool wide = false) => UseDrawerListRows
        ? (int)Math.Round(30 * percent / 100d)
        : Math.Min((int)Math.Round((wide ? 44 : EffectiveColumns >= 6 ? 38 : EffectiveColumns == 5 ? 44 : 52) * percent / 100d),
        Math.Max(24, wide ? (Math.Min(720, Resources!.Configuration!.ScreenWidthDp) - 32) * 2 / EffectiveColumns - 72 : (Math.Min(720, Resources!.Configuration!.ScreenWidthDp) - 32) / EffectiveColumns - 20));
    private int TileIconSize => RequestedTileIconSize(state.TileIconScale);
    private Action<int> FitTileIcon(FrameLayout slot, View icon, int size)
    {
        int desired = size;
        slot.AddView(icon, new FrameLayout.LayoutParams(Dp(size), Dp(size), GravityFlags.Center));
        void Resize()
        {
            int available = slot.Width > 0 && slot.Height > 0 ? Math.Min(slot.Width, slot.Height) : Dp(desired);
            int fit = Math.Min(Dp(desired), available);
            if (fit <= 0)
                return;
            if (icon.LayoutParameters is FrameLayout.LayoutParams lp && (lp.Width != fit || lp.Height != fit))
            {
                lp.Width = lp.Height = fit;
                icon.LayoutParameters = lp;
            }
            if (icon is TextView initials)
                initials.SetTextSize(Android.Util.ComplexUnitType.Px, fit * .5f);
        }
        slot.LayoutChange += (_, _) => Resize();
        return value => { desired = value; Resize(); };
    }
    private int DrawerLabelSize => EffectiveColumns >= 5 ? 12 : 13;
    private float DisplayTileHeight
    {
        get
        {
            if (UseDrawerListRows)
            {
                float textHeight = (state.ShowLabels ? ListRowLabelSize : 0) + (state.ShowUsage ? 11 : 0);
                float contentHeight = Math.Max(TileIconSize, textHeight * FontScale * 1.3f);
                return Math.Max(Math.Max(48, state.TileHeight / 2f), contentHeight + 12);
            }
            if (FontScale <= 1.1f)
                return state.TileHeight;
            int icon = RequestedTileIconSize(100);
            float text = (state.ShowLabels ? DrawerLabelSize * FontScale * 1.2f : 0) + (state.ShowUsage ? 9 * FontScale * 1.2f + 3 : 0);
            return Math.Max(state.TileHeight + (FontScale - 1) * ((state.ShowLabels ? 26 : 0) + (state.ShowUsage ? 12 : 0)), icon + 12 + text);
        }
    }
    private void AddTileGrid(LinearLayout parent, IEnumerable<AppEntry> entries, bool? showUsage = null)
    {
        bool usageVisible = showUsage ?? (state.ShowUsage && usageAccess);
        foreach (var row in AppOrganization.TileRows(state, entries, EffectiveColumns))
            parent.AddView(DrawerTileRow(row, usageVisible), Match());
    }

    private readonly SemaphoreSlim drawerIconWorkers = new(2);
    private readonly Queue<string> cachedIconOrder = new();
    private Action? drawerIconWarmup;
    private int drawerIconWarmupGeneration;
    private sealed record PreparedIcon(Drawable Drawable, bool HasMonochrome, bool Blank, bool UsesMonochrome, IconGeometry? Geometry);

    private AppIconChoice IconChoice(AppEntry app)
    {
        var rule = state.Apps[app.Id];
        return new(state.IconPack, rule.UseOriginalIcon, rule.IconPackage, rule.IconResource);
    }

    private PreparedIcon PrepareIcon(AppEntry app, AppIconChoice choice, bool monochromeStyle)
    {
        var source = (app.ShortcutId.Length > 0 || app.ProfileSerial >= 0 ? ProfileCatalog.Icon(this, app) : null)
            ?? IconPacks.ForApp(this, choice, app) ?? PackageManager!.GetActivityIcon(new ComponentName(app.PackageName, app.ActivityName));
        var monochrome = OperatingSystem.IsAndroidVersionAtLeast(33) && source is AdaptiveIconDrawable adaptive ? adaptive.Monochrome : null;
        bool usable = monochrome is not null && IconQuality.UsableMonochrome(monochrome);
        bool blank = source is not FontIconDrawable && choice.Pack.Length == 0 && IconQuality.Blank(source);
        bool useMono = monochromeStyle && usable;
        var optical = useMono ? monochrome : blank || source is FontIconDrawable ? null : source;
        return new(source, usable, blank, useMono, optical is null ? null : IconGeometry.Measure(optical));
    }

    private void CacheIcon(string id, PreparedIcon item)
    {
        const int capacity = 128;
        if (iconCache.Count == 0) cachedIconOrder.Clear();
        if (!iconCache.ContainsKey(id))
        {
            if (iconCache.Count >= capacity)
            {
                string evicted = cachedIconOrder.Dequeue();
                iconCache.Remove(evicted);
                iconQualityCache.Remove(evicted);
                iconGeometryCache.Remove(evicted + ":full");
                iconGeometryCache.Remove(evicted + ":mono");
            }
            cachedIconOrder.Enqueue(id);
        }
        iconCache[id] = item.Drawable;
        iconQualityCache[id] = (item.HasMonochrome, item.Blank);
        if (item.Geometry is { } bounds)
            iconGeometryCache[id + (item.UsesMonochrome ? ":mono" : ":full")] = bounds;
    }

    private void ScheduleDrawerIconWarmup()
    {
        if (!resumed || !catalogLoaded || page != "Tiles" || searching || capturingStudioHome)
            return;

        CancelDrawerIconWarmup();
        int generation = drawerIconWarmupGeneration;
        int revision = catalogRevision;
        bool Current() => generation == drawerIconWarmupGeneration && revision == catalogRevision && resumed &&
            !IsDestroyed && page == "Tiles" && !searching && !capturingStudioHome && openSheetCount == 0 &&
            !swipePending && !pageSwipeActive && pageSlide is null;
        drawerIconWarmup = async () =>
        {
            drawerIconWarmup = null;
            if (!Current()) return;
            var visible = VisibleDrawerApps();
            int rows = Math.Clamp(body.Height / Dp(DisplayTileHeight + 8), 1, 6);
            AppEntry[] upcoming;
            if (DrawerOpenPage == GroupedDrawerPage)
            {
                var groups = visible.ToLookup(app => state.Apps[app.Id].DrawerId);
                upcoming = state.Drawers.Where(drawer => drawer.Expanded)
                    .SelectMany(drawer => AppOrganization.TileRows(state, groups[drawer.Id], EffectiveColumns))
                    .Take(rows).SelectMany(row => row).Take(24).ToArray();
            }
            else
            {
                int anchor = state.DrawerLayout == "Horizontal" ? firstPagedRow : drawerListPosition;
                upcoming = AllAppsRows(visible).Skip(anchor).Take(rows).SelectMany(row => row.Apps).Take(24).ToArray();
            }

            // Warm one icon at a time so a newly opened drawer can use the other worker.
            foreach (var app in upcoming)
            {
                if (!Current()) return;
                await LoadDrawerIcon(app, Current);
            }
        };
        handler.PostDelayed(drawerIconWarmup, 350);
    }

    private void CancelDrawerIconWarmup()
    {
        if (drawerIconWarmup is not null)
            handler.RemoveCallbacks(drawerIconWarmup);
        drawerIconWarmup = null;
        drawerIconWarmupGeneration++;
    }

    private async Task<bool> LoadDrawerIcon(AppEntry app, Func<bool> current)
    {
        if (iconCache.ContainsKey(app.Id)) return true;
        var choice = IconChoice(app);
        bool monochrome = state.IconStyle == "Monochrome";
        await drawerIconWorkers.WaitAsync();
        try
        {
            if (!current()) return false;
            if (iconCache.ContainsKey(app.Id)) return true;
            var result = await Task.Run(() => PrepareIcon(app, choice, monochrome));
            if (!current()) return false;
            CacheIcon(app.Id, result);
            return true;
        }
        catch (Exception e) when (e is Java.Lang.RuntimeException or Android.Content.PM.PackageManager.NameNotFoundException)
        {
            return false;
        }
        finally
        {
            drawerIconWorkers.Release();
        }
    }

    private View DrawerAppIcon(AppEntry app, Color color)
    {
        var icon = CreateAppIconView(color);
        if (iconCache.TryGetValue(app.Id, out var cached) && SetAppIcon(icon, app.Id, cached, color))
            return icon;

        var initials = new FontIconDrawable(bold, AppIconLetters(app), .5f);
        initials.SetInk(color);
        icon.SetImageDrawable(initials);
        if (cached is not null) return icon;

        var owner = body;
        int revision = catalogRevision;
        bool binding = false;
        bool Current() => !IsDestroyed && ReferenceEquals(body, owner) && revision == catalogRevision && icon.IsAttachedToWindow;
        icon.ViewAttachedToWindow += Bind;
        async void Bind(object? sender, View.ViewAttachedToWindowEventArgs e)
        {
            if (binding || !Current()) return;
            binding = true;
            try
            {
                if (await LoadDrawerIcon(app, Current) && Current() && iconCache.TryGetValue(app.Id, out var drawable))
                {
                    SetAppIcon(icon, app.Id, drawable, color);
                    icon.ViewAttachedToWindow -= Bind;
                }
            }
            catch (Exception error) when (error is Java.Lang.RuntimeException or Android.Content.PM.PackageManager.NameNotFoundException)
            {
                icon.ViewAttachedToWindow -= Bind;
            }
            finally
            {
                binding = false;
            }
        }
        return icon;
    }

    private static string AppIconLetters(AppEntry app) =>
        string.Concat(app.Label.Split(' ', StringSplitOptions.RemoveEmptyEntries).Take(2).Select(word => word[0])).ToUpperInvariant();

    private TextView IconInitials(AppEntry app, Color color, int size = 16)
    {
        var fallback = Text(AppIconLetters(app), size, true, color);
        if (state.AccentAppLabelsAndIcons && state.IconStyle == "Monochrome") StyleAppLabel(fallback, color, true);
        fallback.Gravity = GravityFlags.Center;
        return fallback;
    }

    private ImageView CreateAppIconView(Color color)
    {
        var icon = new ImageView(this);
        icon.SetScaleType(ImageView.ScaleType.FitCenter);
        EdgeAppIcon(icon, color);
        return icon;
    }

    private View AppIcon(AppEntry app, Color color, bool tintMonochromeFallback = false)
    {
        var icon = CreateAppIconView(color);
        try
        {
            if (!iconCache.TryGetValue(app.Id, out var cached))
            {
                var result = PrepareIcon(app, IconChoice(app), state.IconStyle == "Monochrome");
                CacheIcon(app.Id, result);
                cached = result.Drawable;
            }
            return SetAppIcon(icon, app.Id, cached, color, tintMonochromeFallback) ? icon : IconInitials(app, color, 23);
        }
        catch (Android.Content.PM.PackageManager.NameNotFoundException)
        {
            return IconInitials(app, color);
        }
    }

    private bool SetAppIcon(ImageView icon, string id, Drawable cached, Color color, bool tintMonochromeFallback = false)
    {
        var actual = cached.GetConstantState()?.NewDrawable(Resources)?.Mutate() ?? cached.Mutate();
        if (actual is FontIconDrawable fontIcon)
        {
            fontIcon.SetInk(color);
            icon.SetImageDrawable(fontIcon);
            return true;
        }
        var quality = iconQualityCache.GetValueOrDefault(id);
        if (state.IconStyle == "Monochrome" && OperatingSystem.IsAndroidVersionAtLeast(33) && quality.Mono &&
            actual is AdaptiveIconDrawable adaptive && adaptive.Monochrome is { } monochrome)
        {
            var drawable = monochrome.Mutate()!;
            drawable.SetTint(color);
            icon.SetImageDrawable(OpticallySized(id + ":mono", drawable));
            return true;
        }
        if (quality.Blank) return false;
        icon.SetImageDrawable(OpticallySized(id + ":full", actual));
        if (state.IconStyle != "Original")
        {
            // Apply the accent in the same filter that renders icons without a themed mask.
            bool accented = state.IconStyle == "Monochrome" && (state.AccentAppLabelsAndIcons || tintMonochromeFallback);
            icon.SetColorFilter(AppIconTone(color, accented));
        }
        return true;
    }

    private static ColorMatrixColorFilter AppIconTone(Color color, bool accented)
    {
        using var matrix = new ColorMatrix();
        if (accented)
        {
            // Preserve the internal shapes of icons that have no themed mask.
            var baseInk = ColorContrast.UseDarkText($"#{color.R:X2}{color.G:X2}{color.B:X2}") ? Color.Black : Color.White;
            float[] tones = new float[20];
            byte[] start = [baseInk.R, baseInk.G, baseInk.B], end = [color.R, color.G, color.B];
            for (int channel = 0; channel < 3; channel++)
            {
                float delta = (end[channel] - start[channel]) / 255f;
                int i = 5 * channel;
                tones[i] = .2126f * delta;
                tones[i + 1] = .7152f * delta;
                tones[i + 2] = .0722f * delta;
                tones[i + 4] = start[channel];
            }
            tones[18] = 1;
            matrix.Set(tones);
        }
        else matrix.SetSaturation(0);
        return new ColorMatrixColorFilter(matrix);
    }

    private Drawable OpticallySized(string key, Drawable drawable)
    {
        if (!iconGeometryCache.TryGetValue(key, out var geometry))
            iconGeometryCache[key] = geometry = IconGeometry.Measure(drawable);
        return new OpticalIconDrawable(drawable, geometry);
    }

    private View AppTile(AppEntry app, bool showUsage, bool recycled)
    {
        var duration = usage.GetValueOrDefault(app.PackageName);
        showUsage &= duration > 0;
        var rule = state.Apps[app.Id];
        var colours = TileColours(rule);
        var foreground = colours.Ink;
        bool locked = PackageLocked(app.PackageName);
        bool outlined = colours.Outline;
        var tile = Stack();
        var surface = colours.Surface;
        var border = outlined && !rule.Highlight ? palette.Muted : (Color?)null;
        bool customTint = rule.TileStyle is "Light" or "Dark" or "Accent" || rule.TileStyle == "Default" && rule.Highlight;
        bool transparent = HasTransparentDrawer;
        bool glass = !transparent && state.DrawerIconGlass && ApplyGlassCard(tile, state.CornerRadius,
            customTint && !locked ? surface : null, recycled: recycled, appIcon: true);
        if (transparent || glass && (!customTint || locked))
            foreground = palette.Text;
        if (transparent && rule.Highlight)
            border = palette.Accent;
        Color appInk = state.AccentAppLabelsAndIcons
            ? AppInk(foreground, glass || transparent ? GlassAppSurface(glass && customTint && !locked ? surface : null) : surface) : foreground;
        Color? labelTint = glass ? customTint && !locked ? surface : palette.Card : null;
        Color preferredLabel = state.AccentAppLabelsAndIcons ? Color.ParseColor(palette.SourceAccent) : foreground;
        Color iconInk = state.IconStyle == "Monochrome" ? appInk : foreground;
        var fill = glass || transparent ? Color.Transparent : surface;
        tile.Background = locked
            ? new FingerprintDrawable(fill, glass || transparent || !rule.Highlight ? palette.Accent : palette.OnAccent, Dp(state.CornerRadius), border)
            : outlined || transparent && border.HasValue ? Background(fill, state.CornerRadius, border)
            : glass || transparent ? null : Surface(surface, state.CornerRadius, rule.Highlight);

        bool listRow = UseDrawerListRows;
        if (listRow)
            tile.SetPaddingRelative(Dp(12), Dp(6), Dp(12), Dp(6));
        else
            tile.SetPadding(Dp(6), Dp(6), Dp(6), Dp(10));

        tile.SetGravity(GravityFlags.Center);

        tile.ContentDescription =
            AppOrganization.DisplayName(state, app)
            + (locked ? Localize(Resource.String.ui_locked) : "")
            + (state.LayeredInterface ? Localize(Resource.String.ui_hold_for_app_actions) : Localize(Resource.String.ui_hold_to_customize));
        if (listRow || rule.Wide)
        {
            var top = Stack(true);
            top.SetGravity(GravityFlags.CenterVertical);
            var iconBox = new FrameLayout(this);
            int size = RequestedTileIconSize(state.TileIconScale, wide: !listRow);
            FitTileIcon(iconBox, DrawerAppIcon(app, iconInk), size);
            top.AddView(iconBox, new LinearLayout.LayoutParams(Dp(size), listRow ? Dp(size) : -1));
            var labels = Stack();
            labels.SetPaddingRelative(Dp(listRow ? 14 : 10), 0, listRow && state.ShowNotificationBadges ? Dp(24) : 0, 0);
            if (!listRow || state.ShowLabels)
            {
                var label = Text(AppOrganization.DisplayName(state, app), listRow ? ListRowLabelSize : 14, !listRow, foreground);
                StyleAppLabel(label, appInk, state.AccentAppLabelsAndIcons);
                if (transparent || glass) TrackPageText(label, preferredLabel, labelTint);
                label.SetSingleLine(true);
                label.Ellipsize = Android.Text.TextUtils.TruncateAt.End;
                labels.AddView(label, Match());
            }
            if (showUsage)
                labels.AddView(Text(AppOrganization.FormatDuration(duration), 9, color: foreground), Match());
            top.AddView(labels, new LinearLayout.LayoutParams(0, -2, 1));
            tile.AddView(top, new LinearLayout.LayoutParams(-1, 0, 1));
            if (!listRow)
                AddWideTileActions(tile, app, foreground);
        }
        else
        {
            var iconBox = new FrameLayout(this);
            int iconSize = TileIconSize;
            FitTileIcon(iconBox, DrawerAppIcon(app, iconInk), iconSize);
            tile.AddView(iconBox, new LinearLayout.LayoutParams(-1, 0, 1));
            if (state.ShowLabels)
            {
                var label = Text(AppOrganization.DisplayName(state, app), DrawerLabelSize, color: foreground);
                StyleAppLabel(label, appInk, state.AccentAppLabelsAndIcons);
                if (transparent || glass) TrackPageText(label, preferredLabel, labelTint);
                label.Gravity = GravityFlags.Center;
                label.SetSingleLine(true);
                label.Ellipsize = Android.Text.TextUtils.TruncateAt.End;
                tile.AddView(label, Match());
            }
            if (showUsage)
            {
                var time = Text(AppOrganization.FormatDuration(duration), 9, color: rule.Highlight ? foreground : new Color(foreground.R, foreground.G, foreground.B, (byte)175));
                time.Gravity = GravityFlags.Center;
                time.SetPadding(0, Dp(2), 0, 0);
                tile.AddView(time, Match());
            }
        }
        var wrapped = WithBadge(tile, app, recycled);
        wrapped.Tag = "app-tile:" + app.Id;
        TouchFeedback(tile, state.CornerRadius);
        BindHoldHaptics(tile);
        tile.Click += (_, _) => Launch(app);
        tile.LongClick += (_, _) => InspectAppTile(app, wrapped);
        return wrapped;
    }

    private void AddWideTileActions(LinearLayout tile, AppEntry app, Color foreground)
    {
        var actions = Stack(true);
        foreach (var (name, action) in new (string, Action)[] { (Localize(Resource.String.ui_open), () => Launch(app)), (Localize(Resource.String.drawer_app_info), () => AppInfo(app)) })
        {
            var chip = Text(name, 10, color: foreground);
            chip.Gravity = GravityFlags.Center;
            chip.Background = Background(Color.Transparent, 24, foreground);
            TouchFeedback(chip, 24);
            chip.Click += (_, _) => action();
            var cp = new LinearLayout.LayoutParams(0, Dp(48), 1);
            cp.SetMargins(Dp(2), Dp(4), Dp(2), 0);
            actions.AddView(chip, cp);
        }
        tile.AddView(actions, Match());
    }

    private View NotificationIcon(string package, Color? iconInk = null)
    {
        var ink = iconInk ?? PanelAppIconInk;
        var app = apps.FirstOrDefault(a => a.PackageName == package);
        if (app is not null)
            return AppIcon(app, ink);
        try
        {
            var raw = PackageManager!.GetApplicationIcon(package);
            var icon = new ImageView(this);
            icon.SetScaleType(ImageView.ScaleType.FitCenter);
            if (state.IconStyle == "Monochrome" && OperatingSystem.IsAndroidVersionAtLeast(33) && raw is AdaptiveIconDrawable adaptive && adaptive.Monochrome is { } mono)
            {
                var drawable = mono.Mutate()!;
                drawable.SetTint(ink);
                icon.SetImageDrawable(OpticallySized(package + ":notification-mono", drawable));
                EdgeAppIcon(icon, ink);
            }
            else
            {
                icon.SetImageDrawable(OpticallySized(package + ":notification-full", raw));
                if (state.IconStyle != "Original")
                {
                    using var matrix = new ColorMatrix();
                    matrix.SetSaturation(0);
                    icon.SetColorFilter(new ColorMatrixColorFilter(matrix));
                }
            }
            return icon;
        }
        catch (Android.Content.PM.PackageManager.NameNotFoundException)
        {
            var initial = Text(package.Split('.').Last()[..1].ToUpperInvariant(), 12, true, iconInk ?? palette.Muted);
            initial.Gravity = GravityFlags.Center;
            return initial;
        }
    }

    private readonly List<Action> drawerBadgeUpdates = [];
    private View WithBadge(View content, AppEntry app, bool recycled = false)
    {
        var frame = new FrameLayout(this);
        frame.AddView(content, new FrameLayout.LayoutParams(-1, -1));
        if (!recycled)
        {
            AddBadge(frame, app.PackageName);
            return frame;
        }
        var owner = body;
        TextView? badge = null;
        frame.ViewAttachedToWindow += (_, _) =>
        {
            if (!ReferenceEquals(owner, body)) return;
            drawerBadgeUpdates.Add(Refresh);
            Refresh();
        };
        frame.ViewDetachedFromWindow += (_, _) => drawerBadgeUpdates.Remove(Refresh);
        return frame;

        void Refresh()
        {
            if (badge is null)
            {
                if (!state.ShowNotificationBadges || badgeCounts.GetValueOrDefault(app.PackageName) == 0) return;
                badge = AddBadge(frame, app.PackageName, tracked: false);
            }
            else UpdateBadge(badge, app.PackageName);
        }
    }
    private TextView AddBadge(FrameLayout frame, string package, bool compact = false, bool tracked = true)
    {
        var badge = Text("", compact ? 8 : 9, true, palette.OnAccent);
        badge.Gravity = GravityFlags.Center;
        int sidePadding = Dp(compact ? 3 : 5);
        badge.SetPadding(sidePadding, 0, sidePadding, 0);
        badge.SetMinimumWidth(Dp(compact ? 13 : 19));
        if (compact)
        {
            badge.SetIncludeFontPadding(false);
            badge.SetMinimumHeight(Dp(13));
        }
        badge.Background = Background(palette.Accent, 20);
        var lp = new FrameLayout.LayoutParams(-2, compact ? -2 : Dp(19), GravityFlags.Top | GravityFlags.Right);
        lp.SetMargins(0, Dp(compact ? 2 : 6), Dp(compact ? 1 : 6), 0);
        frame.AddView(badge, lp);
        if (tracked) badgeViews.Add((badge, package));
        UpdateBadge(badge, package);
        return badge;
    }
    private void UpdateBadge(TextView badge, string package)
    {
        int count = badgeCounts.GetValueOrDefault(package);
        bool visible = count > 0 && state.ShowNotificationBadges && !state.Apps.Any(p => p.Value.MuteBadge && p.Key.StartsWith(package + "/", StringComparison.Ordinal));
        badge.Visibility = visible ? ViewStates.Visible : ViewStates.Gone;
        if (!visible) return;
        badge.Text = NotificationBadges.Label(count);
        badge.ContentDescription = Localize(Resource.String.ui_value_unread_notifications, count);
    }

    private void RenderSearchResults()
    {
        if (page == "Root")
        {
            if (SearchingDownloads || DirectFileTransfer.TryGetUrl(query, out _))
                RenderDownloadSearch();
            else
                RenderRootCommands();
            return;
        }
        if (page == "Conversations")
        {
            RenderConversations();
            return;
        }
    }

    private void AppInfo(AppEntry app) => OpenIntent(new Intent(Android.Provider.Settings.ActionApplicationDetailsSettings, Uri.Parse("package:" + app.PackageName)));

    private Dialog Sheet(string title, Action<LinearLayout, Dialog> build, Action<LinearLayout, Dialog>? footer = null,
        Action<LinearLayout, Dialog>? fixedHeader = null, AccentGlowDrawable? backgroundGlow = null, bool floating = false,
        bool allowSceneGlass = false, Func<ScrollView>? createScroller = null)
    {
        var dialog = floating ? new TouchGlowDialog(this, Resource.Style.VolumeGlassDialog) : new TouchGlowDialog(this);
        var overlay = new FrameLayout(this);
        overlay.SetOnApplyWindowInsetsListener(new InsetListener());
        var outside = new View(this);
        outside.Click += (_, _) => dialog.Dismiss();
        overlay.AddView(outside, new FrameLayout.LayoutParams(-1, -1));
        var plate = new FrameLayout(this);
        var container = new MaxHeightStack(this, (int)(Resources!.DisplayMetrics!.HeightPixels * .87));
        var shape = (GradientDrawable)Surface(palette.Sheet, 24);
        bool glass = OperatingSystem.IsAndroidVersionAtLeast(33) && state.LiquidGlassCards;
        if (!glass)
            shape.SetCornerRadii([Dp(24), Dp(24), Dp(24), Dp(24), 0, 0, 0, 0]);
        plate.Background = backgroundGlow is not null && !glass ? new LayerDrawable([shape, backgroundGlow]) : shape;
        plate.ClipToOutline = glass || backgroundGlow is not null;
        if (LayerMotionEnabled)
            plate.Elevation = Dp(8);
        container.SetPadding(Dp(20), 0, Dp(20), Dp(16));
        var handle = new FrameLayout(this) { ContentDescription = Localize(Resource.String.ui_drag_down_to_close_sheet) };
        var line = new View(this) { Background = Background(palette.Muted, 4) };
        handle.AddView(line, new FrameLayout.LayoutParams(Dp(38), Dp(4), GravityFlags.Center));
        handle.SetOnTouchListener(new SheetDragListener(plate, dialog, Dp(100), view => Haptic(view, HapticCue.Commit)));
        if (!floating) container.AddView(handle, Match(Dp(32)));
        else container.SetPadding(Dp(20), Dp(14), Dp(20), Dp(16));
        handle.ImportantForAccessibility = Android.Views.ImportantForAccessibility.No;
        var titleRow = Stack(true);
        titleRow.SetGravity(GravityFlags.CenterVertical);
        var heading = Text(title, 24, true);
        heading.SetPadding(0, Dp(4), Dp(8), Dp(16));
        heading.SetMaxLines(2);
        heading.Ellipsize = Android.Text.TextUtils.TruncateAt.End;
        if (OperatingSystem.IsAndroidVersionAtLeast(28))
            heading.AccessibilityHeading = true;
        heading.SetOnTouchListener(new SheetDragListener(plate, dialog, Dp(100), view => Haptic(view, HapticCue.Commit)));
        titleRow.AddView(heading, new LinearLayout.LayoutParams(0, -2, 1));
        titleRow.AddView(IconButton("close", Localize(Resource.String.ui_close_2) + title, dialog.Dismiss), new LinearLayout.LayoutParams(Dp(48), Dp(48)));
        container.AddView(titleRow, Match());
        if (fixedHeader is not null)
        {
            var controls = Stack();
            controls.SetPadding(0, 0, 0, Dp(10));
            controls.FocusableInTouchMode = true;
            fixedHeader(controls, dialog);
            container.AddView(controls, Match());
            controls.RequestFocus();
        }
        var content = Stack();
        build(content, dialog);
        var scroller = createScroller?.Invoke() ?? new ScrollView(this);
        scroller.VerticalScrollBarEnabled = false;
        scroller.FillViewport = false;
        scroller.OverScrollMode = OverScrollMode.Never;
        scroller.AddView(content);
        container.AddView(scroller, new LinearLayout.LayoutParams(-1, 0, 1));
        if (footer is not null)
        {
            var actions = Stack();
            actions.SetPadding(0, Dp(12), 0, 0);
            actions.AddView(new View(this) { Background = new ColorDrawable(palette.Divider) }, Match(Dp(1)));
            Gap(actions, 12);
            footer(actions, dialog);
            container.AddView(actions, Match());
        }
        plate.AddView(container, new FrameLayout.LayoutParams(floating ? -1 : -2, -2));
        if (floating)
        {
            // The picker lives in a separate window. Draw its gallery lens on
            // that window so the image stays visible throughout sheet handoff.
            if (OperatingSystem.IsAndroidVersionAtLeast(33) && glass && launcherWallpaperBitmap is { } original)
            {
                var material = new LiquidGlass(container, palette);
                material.SetWallpaper(filteredWallpaper ?? original, IsWallpaperHome ? 0 : state.WallpaperDim, true,
                    root, state.BackgroundZoom, state.BackgroundPositionX, state.BackgroundPositionY, original: original);
                container.Background = container.ChildGlass = material;
                material.AddPanel(container, 24);
            }
            ShowFloatingGlassDialog(dialog, plate, 24);
            dialog.Window?.SetSoftInputMode(SoftInput.AdjustResize | SoftInput.StateAlwaysHidden);
            return dialog;
        }
        overlay.AddView(plate, new FrameLayout.LayoutParams(-2, -2, GravityFlags.Bottom | GravityFlags.CenterHorizontal));
        ShowModalOverlay(dialog, overlay, plate, allowSceneGlass);
        if (LayerMotionEnabled)
        {
            plate.TranslationY = Dp(32);
            if (!glass) plate.Alpha = 0;
            plate.Animate()!.TranslationY(0).Alpha(1).SetDuration(220).SetInterpolator(new Android.Views.Animations.DecelerateInterpolator(1.5f))!.Start();
        }
        return dialog;
    }

    private void ShowModalOverlay(Dialog dialog, FrameLayout overlay, View plate, bool allowSceneGlass = false)
    {
        dialog.SetContentView(overlay);
        dialog.Window!.SetBackgroundDrawable(new ColorDrawable(Color.Transparent));
        dialog.Window.SetSoftInputMode(SoftInput.AdjustResize);
        dialog.Show();
        dialog.Window.DecorView.SetPadding(0, 0, 0, 0);
        dialog.Window.SetLayout(-1, -1);
        dialog.Window.SetGravity(GravityFlags.Fill);
        dialog.Window.AddFlags(WindowManagerFlags.DimBehind);
        bool glass = BindDialogGlass(dialog, overlay, plate, 24, allowSceneGlass);
        dialog.Window.SetDimAmount(glass ? .12f : .4f);
        TrackOpenSheet(dialog);
        if (OperatingSystem.IsAndroidVersionAtLeast(30))
            dialog.Window.InsetsController?.SetSystemBarsAppearance(palette.Light ? 24 : 0, 24);
        if (OperatingSystem.IsAndroidVersionAtLeast(30) && HidesAndroidStatusBar)
            dialog.Window.InsetsController?.Hide(WindowInsets.Type.StatusBars());
        overlay.RequestApplyInsets();
    }

    private void TrackOpenSheet(Dialog dialog)
    {
        activeSheets.Add(dialog);
        openSheetCount++;
        SyncDepthMotion();
        dialog.DismissEvent += (_, _) => { activeSheets.Remove(dialog); openSheetCount = Math.Max(0, openSheetCount - 1); SyncDepthMotion(); };
    }

    private sealed class MaxHeightStack(Android.Content.Context context, int maxHeight) : LinearLayout(context)
    {
        public LiquidGlass? ChildGlass { get; set; }

        protected override void OnMeasure(int widthMeasureSpec, int heightMeasureSpec)
        {
            Orientation = Orientation.Vertical;
            int available = MeasureSpec.GetSize(heightMeasureSpec);
            int maxWidth = (int)(640 * Resources!.DisplayMetrics!.Density + .5f);
            int width = Math.Min(MeasureSpec.GetSize(widthMeasureSpec), maxWidth);
            base.OnMeasure(MeasureSpec.MakeMeasureSpec(width, MeasureSpecMode.Exactly), MeasureSpec.MakeMeasureSpec(Math.Min(maxHeight, available), MeasureSpecMode.AtMost));
        }
    }

    private void EditApp(AppEntry app) => WithAppUnlock(app.PackageName, () => EditAppUnlocked(app));
    private void EditAppUnlocked(AppEntry app)
    {
        var rule = state.Apps[app.Id];
        Sheet(AppOrganization.DisplayName(state, app), (panel, dialog) =>
        {
            Paragraph(app.PackageName, panel);
            if (AppCatalog.HasUsageAccess(this))
            {
                var used = usage.GetValueOrDefault(app.PackageName);
                var card = Stack();
                card.SetPadding(Dp(16), Dp(14), Dp(16), Dp(14));
                card.Background = Background(palette.Panel);
                StyleSheetPlate(card, 12);
                card.AddView(Text(Localize(Resource.String.ui_today_upper), 10, true, palette.Muted), Match());
                card.AddView(Text(AppOrganization.FormatDuration(used), 32, true), Match());
                Paragraph(rule.DailyGoalMinutes > 0 ? Localize(Resource.String.ui_daily_goal_value_minutes, rule.DailyGoalMinutes) : Localize(Resource.String.ui_set_a_daily_goal_below_for_a_mindful_launch), card);
                panel.AddView(card, Match());
                Gap(panel);
            }
            void Change(Action action)
            {
                action();
                Save();
                dialog.Dismiss();
                Render();
            }
            SectionCaption(panel, Localize(Resource.String.ui_appearance));
            SettingRow(panel, Localize(Resource.String.ui_app_icon), rule.UseOriginalIcon ? Localize(Resource.String.ui_apps_own_icon) : rule.IconPackage.Length > 0 ? rule.IconResource.Replace('_', ' ').Replace('-', ' ') : Localize(Resource.String.ui_follow_the_global_selection), () => { dialog.Dismiss(); PickIconPack(app); }, "photo");
            SettingRow(panel, Localize(Resource.String.ui_tile_appearance), rule.TileStyle, () => PickTileStyle(app, () => { dialog.Dismiss(); Render(); }), "photo");
            SectionCaption(panel, Localize(Resource.String.ui_notifications));
            ToggleRow(panel, Localize(Resource.String.ui_mute_notification_badge), rule.MuteBadge, v => Change(() => { foreach (var p in state.Apps.Where(p => p.Key.StartsWith(app.PackageName + "/", StringComparison.Ordinal))) p.Value.MuteBadge = v; }));
            SettingRow(panel, Localize(Resource.String.ui_app_dashboard), Localize(Resource.String.ui_usage_charts_version_storage_data), () => { dialog.Dismiss(); ShowAppDashboard(app); }, "clock");
            SectionCaption(panel, Localize(Resource.String.ui_app_behaviour));
            SettingRow(panel, Localize(Resource.String.ui_biometric_lock), PackageLocked(app.PackageName) ? Localize(Resource.String.ui_on_authenticate_to_open) : Localize(Resource.String.ui_off), () =>
            {
                dialog.Dismiss();
                SetAppLock(app, !PackageLocked(app.PackageName));
            }, "lock");
            SettingRow(panel, Localize(Resource.String.ui_open_app_in_grayscale), rule.OpenInGrayscale ? Localize(Resource.String.ui_on_app_display_not_icon_colour) : Localize(Resource.String.ui_off_keep_app_colours), () =>
            {
                Choose(Resource.String.ui_app_display_colour, [Localize(Resource.String.ui_colour), Localize(Resource.String.ui_grayscale), Localize(Resource.String.ui_grayscale_setup)], i =>
                {
                    if (i == 2)
                    {
                        dialog.Dismiss();
                        Navigate("Grayscale setup");
                        return;
                    }
                    Change(() => { foreach (var p in state.Apps.Where(p => p.Key.StartsWith(app.PackageName + "/", StringComparison.Ordinal))) p.Value.OpenInGrayscale = i == 1; });
                    if (i == 1 && !Services.GrayscaleService.Ready(this))
                        Navigate("Grayscale setup");
                }, rule.OpenInGrayscale ? 1 : 0);
            }, "photo");
            Paragraph(Localize(Resource.String.ui_app_lock_protects_launches_and_app_editing_through_launcher), panel);
            SectionCaption(panel, Localize(Resource.String.ui_layout));
            SettingRow(panel, Localize(Resource.String.ui_drawer), state.Drawers.First(d => d.Id == rule.DrawerId).Name, () =>
                Choose(Resource.String.ui_move_to_drawer, state.Drawers.Select(DrawerName).ToArray(), i =>
                    Change(() => ChangeAppPlacement(Resource.String.app_placement_moved, [app.Id], () => rule.DrawerId = state.Drawers[i].Id)),
                    state.Drawers.FindIndex(d => d.Id == rule.DrawerId)));
            SettingRow(panel, Localize(Resource.String.ui_rename), rule.Label ?? app.Label, () => Prompt(Resource.String.ui_app_name, rule.Label ?? app.Label, s => Change(() => rule.Label = LauncherState.CleanName(s, app.Label))));
            SettingRow(panel, Localize(Resource.String.ui_search_aliases), rule.SearchAliases.Length == 0 ? Localize(Resource.String.ui_find_this_app_using_your_own_words) : rule.SearchAliases, () => Prompt(Resource.String.ui_search_aliases, rule.SearchAliases, s => Change(() => rule.SearchAliases = s.Trim()[..Math.Min(s.Trim().Length, 240)])));
            ToggleRow(panel, Localize(Resource.String.ui_expanded_tile), rule.Wide, v => Change(() => rule.Wide = v));
            ToggleRow(panel, Localize(Resource.String.ui_pin_to_favorites), rule.Pinned, v => Change(() => AppOrganization.SetFavorite(state, app.Id, v)));
            SettingRow(panel, Localize(Resource.String.ui_daily_usage_goal), rule.DailyGoalMinutes == 0 ? Localize(Resource.String.ui_off) : rule.DailyGoalMinutes + Localize(Resource.String.ui_min), () =>
                Choose(Resource.String.ui_daily_goal, [Localize(Resource.String.ui_off), Localize(Resource.String.ui_15_minutes), Localize(Resource.String.ui_30_minutes), Localize(Resource.String.ui_45_minutes), Localize(Resource.String.ui_60_minutes), Localize(Resource.String.ui_90_minutes), Localize(Resource.String.ui_120_minutes)], i => Change(() => rule.DailyGoalMinutes = new[] { 0, 15, 30, 45, 60, 90, 120 }[i]), Array.IndexOf(new[] { 0, 15, 30, 45, 60, 90, 120 }, rule.DailyGoalMinutes)));
            var move = Stack(true);
            RootActions(panel, (Localize(Resource.String.ui_move_earlier), () => Change(() => MoveApp(app, -1))), (Localize(Resource.String.ui_move_later), () => Change(() => MoveApp(app, 1))));
            panel.AddView(Button(rule.Hidden ? Localize(Resource.String.ui_show_app) : Localize(Resource.String.ui_hide_from_launcher), () =>
                Change(() => ChangeAppPlacement(rule.Hidden ? Resource.String.app_placement_shown : Resource.String.app_placement_hidden,
                    [app.Id], () => rule.Hidden = !rule.Hidden))), Match());
            Gap(panel);
            panel.AddView(Button(Localize(Resource.String.ui_android_app_info), () => { dialog.Dismiss(); AppInfo(app); }), Match());
            Gap(panel);
            if (app.ShortcutId.Length > 0)
            {
                panel.AddView(Button(Localize(Resource.String.ui_remove_shortcut), () => Confirm(Localize(Resource.String.ui_remove_shortcut_2), Localize(Resource.String.ui_remove_this_shortcut_from_launcher_the_app_stays_installed), Localize(Resource.String.ui_remove_shortcut), () => { RemovePinnedShortcut(app); dialog.Dismiss(); })), Match());
                Gap(panel);
            }
            panel.AddView(Button(Localize(Resource.String.ui_done), () => dialog.Dismiss(), true), Match());
        });
    }

    private void MoveApp(AppEntry app, int direction)
    {
        var rule = state.Apps[app.Id];
        var siblings = apps.Where(a => !a.PrivateProfile && state.Apps[a.Id].DrawerId == rule.DrawerId && state.Apps[a.Id].Pinned == rule.Pinned).OrderBy(a => state.Apps[a.Id].Order).ToList();
        int index = siblings.FindIndex(a => a.Id == app.Id), target = index + direction;
        if (target < 0 || target >= siblings.Count)
            return;
        var other = state.Apps[siblings[target].Id];
        ChangeAppPlacement(Resource.String.app_placement_moved, [app.Id, siblings[target].Id],
            () => (other.Order, rule.Order) = (rule.Order, other.Order));
    }
}
