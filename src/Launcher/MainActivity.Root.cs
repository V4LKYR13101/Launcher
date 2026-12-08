using Android.App;
using Android.Appwidget;
using Android.Content;
using Android.Graphics;
using Android.OS;
using Android.Media.Session;
using Android.Views;
using Android.Widget;
using Launcher.Core;
using LauncherApp.Services;
using LauncherApp.UI;
using Uri = Android.Net.Uri;

namespace LauncherApp;

public partial class MainActivity
{
    private const int HomeCardSpacingDp = 12;
    private string conversationFilter = "All";
    private HorizontalScrollView? conversationFilterScroll;

    private void RootCard(string id, string title, string glyph, Action<LinearLayout> build, string? summary = null,
        Func<string>? liveSummary = null, LinearLayout? parent = null, bool collapseByDefault = false)
    {
        bool IsCollapsed() => state.CollapsedCards.GetValueOrDefault(id, collapseByDefault || id == "weather");
        bool collapsed = IsCollapsed();
        var card = Stack();
        card.Tag = "root-card:" + id;
        card.SetPadding(Dp(16), Dp(8), Dp(16), Dp(8));
        if (!ApplyGlassCard(card))
        {
            card.Background = Surface(palette.Card, 22);
            if (LayerMotionEnabled)
                card.Elevation = Dp(2);
        }
        var header = Stack(true);
        header.SetGravity(GravityFlags.CenterVertical);
        header.ContentDescription = title + (collapsed ? Localize(Resource.String.ui_collapsed) : Localize(Resource.String.ui_expanded));
        header.AddView(new GlyphView(this, glyph, palette.Muted), new LinearLayout.LayoutParams(Dp(16), Dp(16)));
        var name = Text(title.ToUpperInvariant(), 11, true, palette.Muted);
        name.LetterSpacing = .10f;
        name.SetPadding(Dp(10), 0, 0, 0);
        name.SetSingleLine(true);
        name.Ellipsize = Android.Text.TextUtils.TruncateAt.End;
        header.AddView(name, new LinearLayout.LayoutParams(0, -2, 1));
        View? newNote = null;
        if (id == "notes")
        {
            newNote = TodayIcon("plus", Resource.String.ui_new_note_action, () => CreateNote(""));
            newNote.Tag = NewTodayNoteTag;
            header.AddView(newNote);
        }
        if (id == "feeds")
            header.AddView(FeedRefreshControl(), new LinearLayout.LayoutParams(Dp(44), Dp(44)));
        header.AddView(new GlyphView(this, collapsed ? "down" : "up", palette.Muted), new LinearLayout.LayoutParams(Dp(14), Dp(14)));
        depthHeadings.Add(header);
        TouchFeedback(header, 8);
        BindHoldHaptics(header);
        header.LongClick += (_, _) => { if (id == "private-space") ShowProfiles(); else RootOptions(id, title); };
        card.AddView(header, Match(Dp(Math.Max(48, 15 * FontScale * 1.3f + 12))));
        var viewport = new FrameLayout(this);
        viewport.SetClipChildren(true);
        card.AddView(viewport, Match());
        LinearLayout Contents(bool folded)
        {
            var inner = Stack();
            inner.SetPadding(0, Dp(4), 0, Dp(4));
            if (!folded)
                build(inner);
            else if (id == "weather")
                BuildForecast(inner, details: false);
            else
            {
                if ((liveSummary?.Invoke() ?? summary) is { Length: > 0 } summaryText)
                {
                    var preview = Text(summaryText, 13, color: palette.Muted);
                    preview.SetMaxLines(2);
                    inner.AddView(preview, Match());
                }
                if (id == "media" && media.Controller is { } controller)
                {
                    var actions = Stack(true);
                    var transport = controller.GetTransportControls();
                    long supported = controller.PlaybackState?.Actions ?? 0;
                    void Control(string glyph, string label, long required, Action action)
                    {
                        var control = IconButton(glyph, label, action);
                        control.Enabled = (supported & required) != 0;
                        control.Alpha = control.Enabled ? 1 : .32f;
                        actions.AddView(control, new LinearLayout.LayoutParams(Dp(48), Dp(48)));
                    }
                    Control("previous", Localize(Resource.String.ui_previous_track), PlaybackState.ActionSkipToPrevious, () => transport?.SkipToPrevious());
                    Control(media.Playing ? "pause" : "play", media.Playing ? Localize(Resource.String.ui_pause) : Localize(Resource.String.ui_play), media.Playing ? PlaybackState.ActionPause | PlaybackState.ActionPlayPause : PlaybackState.ActionPlay | PlaybackState.ActionPlayPause, () => { if (media.Playing) transport?.Pause(); else transport?.Play(); });
                    Control("next", Localize(Resource.String.ui_next_track), PlaybackState.ActionSkipToNext, () => transport?.SkipToNext());
                    inner.AddView(actions, Match());
                }
                if (id == "timers")
                foreach (var timer in state.Timers.Take(3))
                {
                    var row = Stack(true);
                    row.SetGravity(GravityFlags.CenterVertical);
                    var value = Text(TimerDisplay(timer), 21, true, palette.Accent);
                    workspaceTimerViews.Add((timer, value));
                    row.AddView(value, new LinearLayout.LayoutParams(0, -2, 1));
                    row.AddView(IconButton(timer.EndsAt > 0 ? "pause" : "play", timer.EndsAt > 0 ? Localize(Resource.String.ui_pause_timer) : Localize(Resource.String.ui_start_timer), () => ToggleTimer(timer)));
                    inner.AddView(row, Match());
                }
            }
            if (newNote is not null)
                newNote.Visibility = folded || todayNoteId is null ? ViewStates.Visible : ViewStates.Gone;
            return inner;
        }
        viewport.AddView(Contents(collapsed), new FrameLayout.LayoutParams(-1, -2));
        header.Click += (_, _) =>
        {
            bool folded = !IsCollapsed();
            state.CollapsedCards[id] = folded;
            Save();
            if (!LayerMotionEnabled)
            {
                RefreshBodyInPlace();
                return;
            }
            header.ContentDescription = title + (folded ? Localize(Resource.String.ui_collapsed) : Localize(Resource.String.ui_expanded));
            header.RemoveViewAt(header.ChildCount - 1);
            header.AddView(new GlyphView(this, folded ? "down" : "up", palette.Muted), new LinearLayout.LayoutParams(Dp(14), Dp(14)));
            if (folded && id == "feeds")
            {
                feedImageLifetime?.Cancel();
                feedPanel = null;
                feedStatus = null;
            }
            if (folded && id == "resources")
                resourcesPanel = null;
            SwapRootPane(id, viewport, Contents(folded));
        };
        var lp = Match();
        lp.BottomMargin = Dp(HomeCardSpacingDp);
        (parent ?? body).AddView(card, lp);
    }

    private void RenderRoot() => RenderWorkspace();

    private string FocusTime()
    {
        if (state.FocusEndsAt <= 0)
            return state.Focus ? Localize(Resource.String.interface_in_focus) : "25:00";
        var t = TimeSpan.FromMilliseconds(Math.Max(0, state.FocusEndsAt - Now));
        return $"{(int)t.TotalMinutes:00}:{t.Seconds:00}";
    }

    private void RenderRootSettings()
    {
        Title(Localize(Resource.String.ui_root_cards));
        AddTodayCardVisibilitySettings(body);
        Gap(body);
        body.AddView(Button(Localize(Resource.String.ui_add_android_widget_action), AddWidget, true), Match());
        Gap(body);
        Paragraph(Localize(Resource.String.ui_your_installed_apps_provide_android_widgets_tap_a_widget));
        foreach (var slot in state.Widgets.ToArray())
            SettingRow(body, WidgetLabel(slot.Id), slot.Height + Localize(Resource.String.ui_dp), () => WidgetOptions(slot));
    }

    private void AddTodayCardVisibilitySettings(LinearLayout parent)
    {
        ToggleRow(parent, Localize(Resource.String.ui_calendar_card), state.CalendarVisible, v => { state.CalendarVisible = v; Save(); });
        ToggleRow(parent, Localize(Resource.String.ui_focus_card), state.FocusCardVisible, v => { state.FocusCardVisible = v; Save(); });
        ToggleRow(parent, Localize(Resource.String.ui_notes_card), state.NotesVisible, v => { state.NotesVisible = v; Save(); });
        ToggleRow(parent, Localize(Resource.String.ui_phone_resources_card), state.ResourcesVisible, v => { state.ResourcesVisible = v; if (v) state.RootHidden.Remove("resources"); Save(); });
        ToggleRow(parent, Localize(Resource.String.ui_calculator_card), state.CalculatorVisible, v => { state.CalculatorVisible = v; Save(); });
        SettingRow(parent, Localize(Resource.String.ui_manage_cards), Localize(Resource.String.ui_restore_hidden_cards), ManageRootCards, "grid");
    }

    private string WidgetLabel(int id) => WidgetLabel(AppWidgetManager.GetInstance(this)?.GetAppWidgetInfo(id));

    private string WidgetLabel(AppWidgetProviderInfo? provider)
    {
        try
        {
            if (provider?.LoadLabel(PackageManager) is { Length: > 0 } label)
                return label;
        }
        catch (Java.Lang.RuntimeException) { /* Provider label resources can be missing. */ }
        return provider?.Provider?.PackageName ?? Localize(Resource.String.ui_android_widget);
    }
    private void AddWidget()
    {
        if (pendingWidget > 0)
            return;
        if (state.Widgets.Count >= 20)
        {
            Toast(Localize(Resource.String.ui_you_can_add_up_to_20_widgets));
            return;
        }
        try
        {
            var manager = AppWidgetManager.GetInstance(this)!;
            var choices = new List<(AppWidgetProviderInfo Info, long Profile, string Suffix)>();
            void AddProviders(IEnumerable<AppWidgetProviderInfo> providers, long profile, string suffix)
            {
                foreach (var provider in providers)
                    if (provider.Provider is not null && !(OperatingSystem.IsAndroidVersionAtLeast(28) &&
                        provider.WidgetFeatures.HasFlag(WidgetFeatures.HideFromPicker)))
                        choices.Add((provider, profile, suffix));
            }
            AddProviders(manager.GetInstalledProvidersForProfile(Android.OS.Process.MyUserHandle()) ?? [], -1, "");
            foreach (var profile in ProfileCatalog.Profiles(this))
            {
                if (profile.User.Equals(Android.OS.Process.MyUserHandle()) || !profile.Unlocked || profile.Quiet || profile.Private && !state.ShowPrivateSpace)
                    continue;
                try
                {
                    AddProviders(manager.GetInstalledProvidersForProfile(profile.User) ?? [], profile.Serial,
                        " · " + Localize(profile.Private ? Resource.String.ui_private_space : Resource.String.ui_work_profile));
                }
                catch (Java.Lang.SecurityException) { /* Profile access can change while the picker opens. */ }
            }
            if (choices.Count == 0)
            {
                Toast(Localize(Resource.String.ui_no_widget_providers));
                return;
            }
            var groups = choices.GroupBy(p => (p.Profile, p.Info.Provider!.PackageName))
                .Select(group => (Name: WidgetAppName(group.First().Info, group.Key.Profile), group.First().Suffix,
                    Providers: group.Select(p => p.Info).DistinctBy(p => p.Provider!.ClassName).ToArray()))
                .OrderBy(group => group.Name, StringComparer.CurrentCultureIgnoreCase).ThenBy(group => group.Suffix);
            Sheet(Localize(Resource.String.ui_add_android_widget), (panel, dialog) =>
            {
                foreach (var group in groups)
                    AddWidgetPickerGroup(panel, dialog, group.Name, group.Suffix, group.Providers);
            });
        }
        catch (Java.Lang.RuntimeException) { Toast(Localize(Resource.String.ui_widget_picker_is_unavailable_on_this_device)); }
    }
    private void BindWidget(AppWidgetProviderInfo provider)
    {
        if (pendingWidget > 0)
            return;
        try
        {
            pendingWidget = widgetHost.AllocateAppWidgetId();
            if (AppWidgetManager.GetInstance(this)!.BindAppWidgetIdIfAllowed(pendingWidget, provider.Profile, provider.Provider!, null))
            {
                FinishWidgetResult(801);
                return;
            }
            using var bind = new Intent(AppWidgetManager.ActionAppwidgetBind);
            bind.PutExtra(AppWidgetManager.ExtraAppwidgetId, pendingWidget);
            bind.PutExtra(AppWidgetManager.ExtraAppwidgetProvider, provider.Provider);
            bind.PutExtra(AppWidgetManager.ExtraAppwidgetProviderProfile, provider.Profile);
            StartActivityForResult(bind, 801);
        }
        catch (Java.Lang.RuntimeException) { CancelPendingWidget(); Toast(Localize(Resource.String.ui_could_not_add_this_widget)); }
    }
    private void FinishWidgetResult(int requestCode)
    {
        var info = AppWidgetManager.GetInstance(this)?.GetAppWidgetInfo(pendingWidget);
        if (info is null)
        {
            CancelPendingWidget();
            Toast(Localize(Resource.String.ui_could_not_add_this_widget));
            return;
        }
        if (requestCode == 801 && info.Configure is not null)
        {
            ConfigurePendingWidget();
            return;
        }
        state.Widgets.Add(new()
        {
            Id = pendingWidget,
            Height = Math.Clamp((int)Math.Ceiling(info.MinHeight / Resources!.DisplayMetrics!.Density), 64, 440),
            AutoHeight = true
        });
        pendingWidget = -1;
        Save();
        Navigate("Root");
    }
    private void CancelPendingWidget()
    {
        if (pendingWidget <= 0)
            return;
        widgetHost.DeleteAppWidgetId(pendingWidget);
        pendingWidget = -1;
    }
    private void ConfigurePendingWidget()
    {
        try
        {
            widgetHost.StartAppWidgetConfigureActivityForResult(this, pendingWidget, 0, 802, null);
        }
        catch (Java.Lang.RuntimeException) { CancelPendingWidget(); Toast(Localize(Resource.String.ui_widget_setup_is_unavailable)); }
    }
    private void RenderWidget(WidgetSlot slot)
    {
        var info = AppWidgetManager.GetInstance(this)?.GetAppWidgetInfo(slot.Id);
        if (info is null)
            return;
        var card = Stack();
        card.Tag = "root-widget:" + slot.Id;
        bool glass = ApplyGlassCard(card);
        int inset = glass ? Dp(12) : 0;
        card.SetPadding(inset, glass ? Dp(4) : 0, inset, Dp(slot.Collapsed ? glass ? 4 : 0 : 8));
        var header = Stack(true);
        header.SetGravity(GravityFlags.CenterVertical);
        string name = WidgetLabel(info);
        header.ContentDescription = name + (slot.Collapsed ? Localize(Resource.String.ui_collapsed) : Localize(Resource.String.ui_expanded));
        header.SetPadding(0, 0, 0, 0);
        var providerApp = apps.FirstOrDefault(a => a.PackageName == info.Provider?.PackageName);
        header.AddView(providerApp is not null ? AppIcon(providerApp, PanelAppIconInk) : new GlyphView(this, "grid", palette.Muted), new LinearLayout.LayoutParams(Dp(19), Dp(19)));
        var label = Text(name, 15, true);
        label.Gravity = GravityFlags.CenterVertical;
        label.SetPadding(Dp(10), 0, Dp(8), 0);
        label.SetSingleLine(true);
        label.Ellipsize = Android.Text.TextUtils.TruncateAt.End;
        header.AddView(label, new LinearLayout.LayoutParams(0, Math.Max(Dp(48), Dp(15 * FontScale * 1.3f + 16)), 1));
        header.AddView(new GlyphView(this, slot.Collapsed ? "down" : "up", palette.Muted), new LinearLayout.LayoutParams(Dp(18), Dp(18)));
        TouchFeedback(header, 8);
        BindHoldHaptics(header);
        header.Click += (_, _) => { slot.Collapsed = !slot.Collapsed; Save(); RenderBody(); };
        header.LongClick += (_, _) => WidgetOptions(slot);
        card.AddView(header, Match());
        if (!slot.Collapsed)
        {
            try
            {
                var view = widgetHost.CreateView(this, slot.Id, info)!;
                view.SetPadding(0, 0, 0, 0);
                float density = Resources!.DisplayMetrics!.Density;
                int height = slot.AutoHeight ? Math.Clamp((int)Math.Ceiling(info.MinHeight / density), 64, 440) : slot.Height;
                view.LayoutChange += (_, e) =>
                {
                    int width = e.Right - e.Left;
                    if (width <= 0 || width == e.OldRight - e.OldLeft && e.Bottom - e.Top == e.OldBottom - e.OldTop)
                        return;
                    try
                    {
                        if (OperatingSystem.IsAndroidVersionAtLeast(31))
                        {
                            using var options = new Bundle();
                            using var size = new Android.Util.SizeF(width / density, (e.Bottom - e.Top) / density);
                            view.UpdateAppWidgetSize(options, new List<Android.Util.SizeF> { size });
                        }
                        else
                        {
                            int widthDp = (int)Math.Round(width / density);
#pragma warning disable CA1422 // Android 7–11 widget size API.
                            view.UpdateAppWidgetSize(null, widthDp, height, widthDp, height);
#pragma warning restore CA1422
                        }
                    }
                    catch (Java.Lang.RuntimeException) { /* The provider can disappear during layout. */ }
                };
                card.AddView(view, Match(Dp(height)));
            }
            catch (Java.Lang.RuntimeException) { Paragraph(Localize(Resource.String.ui_this_widget_is_unavailable_hold_its_header_to_remove), card); }
        }
        var lp = Match();
        lp.SetMargins(0, 0, 0, Dp(14));
        body.AddView(card, lp);
    }
    private void WidgetOptions(WidgetSlot slot) => Choose(WidgetLabel(slot.Id), [Localize(Resource.String.ui_fit_widget_automatically), Localize(Resource.String.ui_compact_72_dp), Localize(Resource.String.ui_small_140_dp), Localize(Resource.String.ui_medium_220_dp), Localize(Resource.String.ui_large_320_dp), Localize(Resource.String.ui_tall_440_dp), Localize(Resource.String.ui_move_up), Localize(Resource.String.ui_move_down), Localize(Resource.String.ui_remove_widget)], i =>
    {
        if (i == 0)
            slot.AutoHeight = true;
        else if (i < 6)
        {
            slot.AutoHeight = false;
            slot.Height = new[] { 0, 72, 140, 220, 320, 440 }[i];
        }
        else if (i == 8)
        {
            widgetHost.DeleteAppWidgetId(slot.Id);
            state.Widgets.Remove(slot);
            state.RootOrder.Remove("widget:" + slot.Id);
            state.RootPinned.Remove("widget:" + slot.Id);
            state.RootHidden.Remove("widget:" + slot.Id);
        }
        else
        {
            MoveTodayCard("widget:" + slot.Id, i == 6 ? -1 : 1);
        }
        Save();
        Render();
    });

    private void RenderConversations()
    {
        var conversationHeader = CreateSurfaceHeader(Localize(Resource.String.ui_notifications), out var heading, insideBody: true);
        TrackPageText(heading, palette.Text);
        conversationHeader.AddView(HeaderAction("settings", Localize(Resource.String.ui_launcher_settings), () => Navigate("Settings"), palette.Accent));
        conversationHeader.AddView(HeaderAction("filter", Localize(Resource.String.ui_filter_notification_apps), PickConversationSources));
        body.AddView(conversationHeader, Match());
        if (!ConversationService.Enabled(this))
        {
            Paragraph(Localize(Resource.String.ui_your_messages_in_one_quiet_place_connect_android_notifications));
            body.AddView(Button(Localize(Resource.String.ui_enable_notification_access), OpenNotificationAccessSettings, true), Match());
            Gap(body);
            Paragraph(Localize(Resource.String.ui_launcher_displays_current_notifications_optional_local_history_can_save));
            return;
        }
        var keyguard = (KeyguardManager?)GetSystemService(KeyguardService);
        if (keyguard?.IsDeviceLocked == true)
        {
            Paragraph(Localize(Resource.String.ui_unlock_your_phone_to_view_message_previews));
            return;
        }
        var messages = (state.ConversationMessagesOnly ? ConversationService.Snapshot() : ConversationService.NotificationSnapshot())
            .Where(m => !state.ConversationExcludedApps.Contains(m.Package)).ToArray();
        if (state.ConversationMessagesOnly)
            Paragraph(Localize(Resource.String.ui_messages_only));
        if (conversationFilter != "All" && !messages.Any(m => m.Package == conversationFilter))
            conversationFilter = "All";
        var filters = Stack(true);
        var filterScroll = conversationFilterScroll = new HorizontalScrollView(this) { HorizontalScrollBarEnabled = false };
        filterScroll.AddView(filters);
        foreach (var package in new[] { "All" }.Concat(messages.Select(m => m.Package).Distinct()))
        {
            string label = package == "All" ? Localize(Resource.String.ui_all) : PackageLabel(package);
            var chip = RootAction(label, () => { conversationFilter = package; RenderBody(); });
            bool glass = ApplyGlassCard(chip, 20);
            chip.SetTextColor(conversationFilter == package ? palette.OnAccent : palette.Text);
            chip.Background = Background(conversationFilter == package ? SelectedChipFill : Color.Transparent, 20, glass || conversationFilter == package ? null : palette.Divider);
            var lp = new LinearLayout.LayoutParams(-2, -2);
            lp.SetMargins(0, 0, Dp(8), 0);
            filters.AddView(chip, lp);
        }
        body.AddView(filterScroll, Match());
        Gap(body, 16);
        var visible = messages.Where(m => (conversationFilter == "All" || m.Package == conversationFilter)
            && (ConcealPreview(m.Package) ? PackageLabel(m.Package).Contains(query, StringComparison.CurrentCultureIgnoreCase) : m.Title.Contains(query, StringComparison.CurrentCultureIgnoreCase) || m.Text.Contains(query, StringComparison.CurrentCultureIgnoreCase))).ToArray();
        if (visible.Length == 0)
        {
            Paragraph(query.Trim().Length > 0 ? Localize(Resource.String.ui_no_notifications_match_your_search) : Localize(Resource.String.ui_no_notifications_from_the_selected_apps_use_the_filter));
            if (query.Trim().Length > 0)
                body.AddView(Button(Localize(Resource.String.drawer_clear_search), () => { if (searchInput is { } input) input.Text = ""; }),
                    new LinearLayout.LayoutParams(-2, -2));
            else if (conversationFilter != "All")
                body.AddView(Button(Localize(Resource.String.drawer_show_all_apps), () => { conversationFilter = "All"; RenderBody(); }),
                    new LinearLayout.LayoutParams(-2, -2));
        }
        AddNotificationGroups(body, visible, actions: true);
    }

    protected override void OnActivityResult(int requestCode, Result resultCode, Intent? data)
    {
        base.OnActivityResult(requestCode, resultCode, data);
        if (requestCode == SaveThemePackageRequest)
        {
            SaveThemePackage(resultCode == Result.Ok ? data?.Data : null);
            return;
        }
        if (requestCode == OpenThemePackageRequest)
        {
            if (resultCode == Result.Ok && data?.Data is { } setup) ReadThemePackage(setup);
            return;
        }
        if (requestCode == WallpaperPhotoRequest)
        {
            if (resultCode == Result.Ok && data?.Data is { } photo)
                ImportBackgroundPhoto(photo);
            return;
        }
        if (requestCode == OpenPlayFileRequest)
        {
            if (resultCode == Result.Ok && data?.Data is { } uri)
                ViewPlayFile(uri);
            return;
        }
        if (requestCode == 811)
        {
            CompleteCredentialAuthentication(resultCode);
            return;
        }
        if (requestCode == 815)
        {
            if (resultCode == Result.Ok && data?.Data is { } folder)
            {
                try
                {
                    ContentResolver!.TakePersistableUriPermission(folder, data.Flags & (ActivityFlags.GrantReadUriPermission | ActivityFlags.GrantWriteUriPermission));
                    companion.SetFolder(folder.ToString()!);
                    if (companionSession && resumed)
                        companion.Start();
                    RenderBody();
                }
                catch (Java.Lang.SecurityException) { Toast(Localize(Resource.String.ui_folder_access_was_not_granted)); }
            }
            return;
        }
        if (requestCode == 813)
        {
            if (resultCode == Result.Ok && data?.Data is { } attachment && state.Tickets.FirstOrDefault(t => t.Id == attachingTicket) is { } ticket)
            {
                try
                {
                    ContentResolver!.TakePersistableUriPermission(attachment, ActivityFlags.GrantReadUriPermission);
                }
                catch (Java.Lang.SecurityException) { }
                ticket.Attachment = attachment.ToString() ?? "";
                Save();
                RenderBody();
            }
            attachingTicket = null;
            return;
        }
        if (requestCode is 801 or 802)
        {
            if (resultCode != Result.Ok)
            {
                CancelPendingWidget();
                return;
            }
            int id = data?.GetIntExtra(AppWidgetManager.ExtraAppwidgetId, pendingWidget) ?? pendingWidget;
            if (id <= 0 || id != pendingWidget)
            {
                CancelPendingWidget();
                Toast(Localize(Resource.String.ui_could_not_add_this_widget));
                return;
            }
            FinishWidgetResult(requestCode);
            return;
        }
        if (resultCode != Result.Ok || data?.Data is null)
            return;
        try
        {
            if (requestCode == 701)
            {
                string json = state.Serialize();
                using (var stream = ContentResolver!.OpenOutputStream(data.Data, "wt") ?? throw new IOException(Localize(Resource.String.interface_doc_unavailable)))
                using (var writer = new StreamWriter(stream))
                    writer.Write(json);
                Toast(Localize(Resource.String.ui_layout_saved));
            }
            if (requestCode == 702)
            {
                using var stream = ContentResolver!.OpenInputStream(data.Data) ?? throw new IOException(Localize(Resource.String.interface_doc_unavailable));
                using var reader = new StreamReader(stream);
                var text = new System.Text.StringBuilder();
                var buffer = new char[16384];
                int n;
                while ((n = reader.Read(buffer)) > 0)
                {
                    if (text.Length + n > LauncherState.MaximumJsonCharacters)
                        throw new InvalidDataException(Localize(Resource.String.interface_backup_too_large));
                    text.Append(buffer, 0, n);
                }
                var restored = LauncherState.Deserialize(text.ToString());
                ShowRestoreOptions(restored);
            }
        }
        catch (Exception e) when (e is IOException or System.Text.Json.JsonException or InvalidDataException or Java.Lang.RuntimeException or UnauthorizedAccessException)
        {
            Toast(Localize(Resource.String.ui_could_not_read_or_write_this_backup_choose_a));
        }
    }
}
