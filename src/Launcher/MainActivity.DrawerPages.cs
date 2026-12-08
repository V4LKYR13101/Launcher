using Android.Graphics;
using Android.Text;
using Android.Views;
using Android.Views.InputMethods;
using Android.Widget;
using Launcher.Core;
using LauncherApp.UI;

namespace LauncherApp;

public partial class MainActivity
{
    private const string GroupedDrawerPage = "App drawer";
    private const string AllAppsDrawerPage = "All apps drawer";
    private string DrawerOpenPage => state.EffectiveDrawerStyle == "AllApps" ? AllAppsDrawerPage : GroupedDrawerPage;
    private View? launcherStatusRow;
    private EditText? drawerSearchInput;
    private LinearLayout? drawerTopMatch;
    private Action? updateDrawerSearchHeader, pendingDrawerSearchRefresh;
    private bool drawerSearchActive;
    private string drawerSearchQuery = "";
    private bool HasDrawerFilter => page == AllAppsDrawerPage && !string.IsNullOrWhiteSpace(drawerSearchQuery);

    private static bool IsDrawerPage(string value) => value is GroupedDrawerPage or AllAppsDrawerPage;
    private bool IsAppsSurface => page == "Tiles" || IsDrawerPage(page);
    private bool HasTransparentDrawer => IsDrawerPage(page) && state.TransparentDrawerBackground;
    private bool OpensWithDrawerKeyboard(string target) =>
        target == AllAppsDrawerPage && page != target && state.AutoKeyboardInAllApps;

    private void AddDrawerSearch(LinearLayout header, TextView title, bool preferSystemKeyboard)
    {
        var input = drawerSearchInput = new EditText(this)
        {
            Text = drawerSearchQuery,
            Hint = Localize(Resource.String.ui_search_apps),
            ContentDescription = Localize(Resource.String.ui_search_apps),
            FocusableInTouchMode = true,
            InputType = InputTypes.ClassText | InputTypes.TextFlagNoSuggestions,
            ImeOptions = ImeAction.Search | (ImeAction)ImeFlags.NoExtractUi
        };
        input.SetSingleLine(true);
        input.SetMinimumHeight(Dp(44));
        var card = palette.Card;
        input.Background = Background(new Color(card.R, card.G, card.B, (byte)224), 14, palette.Divider);
        input.SetPaddingRelative(Dp(12), 0, Dp(12), 0);
        StyleEntry(input);
        input.SetSelection(input.Text?.Length ?? 0);

        var slot = new FrameLayout(this);
        header.RemoveView(title);
        header.AddView(slot, new LinearLayout.LayoutParams(0, -2, 1));
        slot.AddView(title, new FrameLayout.LayoutParams(-1, -2, GravityFlags.CenterVertical));
        slot.AddView(input);
        var search = HeaderAction("search", Localize(Resource.String.ui_search_apps), () =>
        {
            drawerSearchActive = true;
            updateDrawerSearchHeader?.Invoke();
            launcherKeyboard?.Show(animate: false);
        });
        var clear = HeaderAction("close", Localize(Resource.String.drawer_clear_search), ClearDrawerSearch);
        header.AddView(search);
        header.AddView(clear);
        void PositionField()
        {
            int cutout = OperatingSystem.IsAndroidVersionAtLeast(28)
                ? root.RootWindowInsets?.DisplayCutout?.SafeInsetTop ?? 0 : 0;
            int top = drawerSearchActive ? Math.Max(0, cutout - root.PaddingTop) + Dp(8) : 0;
            if (header.PaddingTop != top)
                header.SetPaddingRelative(SurfaceInset, top, SurfaceInset, 0);
        }
        header.LayoutChange += (_, _) => PositionField();
        updateDrawerSearchHeader = () =>
        {
            title.Visibility = drawerSearchActive ? ViewStates.Invisible : ViewStates.Visible;
            input.Alpha = drawerSearchActive ? 1 : 0;
            input.ImportantForAccessibility = drawerSearchActive ? ImportantForAccessibility.Yes : ImportantForAccessibility.No;
            input.LayoutParameters = new FrameLayout.LayoutParams(drawerSearchActive ? -1 : 1, drawerSearchActive ? -2 : 1,
                GravityFlags.CenterVertical | GravityFlags.Start);
            clear.Visibility = drawerSearchQuery.Length > 0 ? ViewStates.Visible : ViewStates.Gone;
            search.Visibility = drawerSearchQuery.Length > 0 ? ViewStates.Gone : ViewStates.Visible;
            PositionField();
        };
        updateDrawerSearchHeader();

        input.TextChanged += (_, _) =>
        {
            if (page != AllAppsDrawerPage || !ReferenceEquals(drawerSearchInput, input)) return;
            string text = input.Text ?? "";
            if (text == drawerSearchQuery) return;
            bool updateHeader = !drawerSearchActive || (text.Length == 0) != (drawerSearchQuery.Length == 0);
            drawerSearchQuery = text;
            drawerSearchActive = true;
            if (updateHeader) updateDrawerSearchHeader?.Invoke();
            CancelDrawerSearchRefresh();
            pendingDrawerSearchRefresh = () =>
            {
                pendingDrawerSearchRefresh = null;
                if (page == AllAppsDrawerPage && ReferenceEquals(drawerSearchInput, input))
                    RenderBody();
            };
            handler.PostDelayed(pendingDrawerSearchRefresh, 55);
        };
        input.EditorAction += (_, e) =>
        {
            if (e.ActionId != ImeAction.Search) return;
            e.Handled = true;
            SubmitDrawerSearch();
        };
        launcherKeyboard = new LauncherKeyboard(input, state, palette, regular, SampleKeyboardBackdrop,
            Localize(Resource.String.ui_search_apps), SubmitDrawerSearch, preferSystemKeyboard);
    }

    private void SubmitDrawerSearch()
    {
        if (HasDrawerFilter && AppSearchMatches(VisibleDrawerApps(), drawerSearchQuery).FirstOrDefault() is { } app)
            Launch(app);
        else
            HideKeyboard();
    }

    private void ShowDrawerTopMatch(AppEntry? app)
    {
        if (drawerTopMatch is not { } slot) return;
        slot.RemoveAllViews();
        slot.Visibility = app is null ? ViewStates.Gone : ViewStates.Visible;
        if (app is null)
        {
            launcherKeyboard?.SetActionTarget(null);
            return;
        }

        string name = AppOrganization.DisplayName(state, app);
        string open = Localize(Resource.String.drawer_open_match, name);
        launcherKeyboard?.SetActionTarget(open);
        var row = Stack(true);
        row.SetGravity(GravityFlags.CenterVertical);
        row.SetPaddingRelative(Dp(12), Dp(7), Dp(8), Dp(7));
        row.SetMinimumHeight(Dp(52));
        row.Background = Surface(palette.Card, 18);
        if (ApplyGlassCard(row))
        {
            var shade = palette.Card;
            row.Background = Background(new Color(shade.R, shade.G, shade.B, (byte)194), 18, palette.Divider);
        }
        row.AddView(DrawerAppIcon(app, PanelAppIconInk), new LinearLayout.LayoutParams(Dp(29), Dp(29)));
        var title = Text(name, 15, true);
        title.SetPaddingRelative(Dp(10), 0, Dp(8), 0);
        title.SetMaxLines(2);
        title.Ellipsize = TextUtils.TruncateAt.End;
        row.AddView(title, new LinearLayout.LayoutParams(0, -2, 1));
        row.AddView(new GlyphView(this, "chevron", palette.Accent), new LinearLayout.LayoutParams(Dp(22), Dp(22)));
        row.Tag = "app-tile:" + app.Id;
        row.ContentDescription = open + Localize(Resource.String.ui_hold_for_app_actions);
        TouchFeedback(row, 18);
        BindHoldHaptics(row);
        row.Click += (_, _) => Launch(app);
        row.LongClick += (_, _) => InspectAppTile(app, row);
        slot.AddView(row, Match());
    }

    private void ClearDrawerSearch()
    {
        if (drawerSearchInput is not { } input) return;
        input.Text = "";
        launcherKeyboard?.Show(animate: false);
    }

    private void CancelDrawerSearchRefresh()
    {
        if (pendingDrawerSearchRefresh is not { } refresh) return;
        handler.RemoveCallbacks(refresh);
        pendingDrawerSearchRefresh = null;
    }

    private void ResetDrawerSearch()
    {
        CancelDrawerSearchRefresh();
        drawerSearchQuery = "";
        drawerSearchActive = false;
    }

    private void CloseDrawerSearch()
    {
        HideKeyboard();
        ResetDrawerSearch();
        if (drawerSearchInput is { } input)
        {
            input.ClearFocus();
            input.Text = "";
        }
        updateDrawerSearchHeader?.Invoke();
        RenderBody();
    }

    private void AddDrawerBackgroundSetting(LinearLayout parent)
    {
        string[] options = [Localize(Resource.String.drawer_background_cards), Localize(Resource.String.drawer_background_transparent)];
        int selected = state.TransparentDrawerBackground ? 1 : 0;
        int title = Resource.String.drawer_background;
        SettingRow(parent, Localize(title), options[selected], () => Choose(title, options, index =>
        {
            if (index == selected) return;
            state.TransparentDrawerBackground = index == 1;
            Save();
            Render();
        }, selected), "grid", string.Join(" ", options) + " " + Localize(Resource.String.settings_opacity_keywords));
    }

    private void AddDrawerHeader(bool preferSystemKeyboard)
    {
        var header = CreateSurfaceHeader(page == AllAppsDrawerPage ? Localize(Resource.String.ui_all_apps) : Localize(Resource.String.ui_apps),
            out var title, leading: HeaderAction("down", Localize(Resource.String.ui_close_app_drawer), () => Navigate("Tiles")));
        TrackPageText(title, palette.Text);
        if (page == AllAppsDrawerPage)
            AddDrawerSearch(header, title, preferSystemKeyboard);
        shell.AddView(header, Match());
    }
}
