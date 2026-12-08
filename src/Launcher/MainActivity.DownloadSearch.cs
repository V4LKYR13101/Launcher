using Android.Content;
using Android.Views;
using Android.Widget;
using LauncherApp.Services;
using LauncherApp.UI;

namespace LauncherApp;

public partial class MainActivity
{
    private enum SearchMode { Commands, Apps, Files, Download }
    private const string DownloadsSettingsPage = "Downloads";
    internal const string DownloadHomeExtra = "open_home_after_download";
    private SearchMode searchMode;
    private System.Uri? pendingDownloadUrl;
    private string searchBeforeDownload = "";

    private bool IsTodaySearch => searching && page == "Root";
    private bool UsesSearchList => IsTodaySearch && searchMode is SearchMode.Apps or SearchMode.Files;
    private bool IsDownloadInput => IsTodaySearch && searchMode is SearchMode.Commands or SearchMode.Download;
    private bool SearchingDownloads => IsTodaySearch && searchMode == SearchMode.Download;

    private void AddSearchModeToggle(LinearLayout pill)
    {
        var next = !searching ? SearchMode.Files : searchMode switch
        {
            SearchMode.Commands => SearchMode.Files,
            SearchMode.Files when DownloadRequest.Enabled(this) => SearchMode.Download,
            SearchMode.Files or SearchMode.Download => SearchMode.Apps,
            _ => SearchMode.Commands
        };
        string glyph = (searching ? searchMode : SearchMode.Files) switch
        {
            SearchMode.Files => "file",
            SearchMode.Download => "download",
            SearchMode.Apps => "grid",
            _ => "typeface"
        };
        var toggle = new FrameLayout(this)
        {
            ContentDescription = next switch
            {
                SearchMode.Files => searching ? Localize(Resource.String.ui_switch_to_file_search) : Localize(Resource.String.ui_search_files),
                SearchMode.Download => Localize(Resource.String.ui_switch_to_download),
                SearchMode.Apps => Localize(Resource.String.ui_switch_to_app_search),
                _ => Localize(Resource.String.ui_switch_to_commands)
            }
        };
        var icon = new GlyphView(this, glyph, searching && searchMode != SearchMode.Commands ? palette.Accent : palette.Text)
        {
            ImportantForAccessibility = ImportantForAccessibility.No
        };
        toggle.AddView(icon, new FrameLayout.LayoutParams(Dp(22), Dp(22), GravityFlags.Center));
        TouchFeedback(toggle, 24);
        toggle.Click += (_, _) =>
        {
            if (next == SearchMode.Download)
            {
                searchBeforeDownload = query;
                BeginSearch(next, keepQuery: false);
                return;
            }
            if (SearchingDownloads)
                query = searchBeforeDownload;
            BeginSearch(next, keepQuery: searching);
        };
        if (!searching)
        {
            BindHoldHaptics(toggle);
            toggle.LongClick += (_, _) => QuickControls();
        }
        pill.AddView(toggle, new LinearLayout.LayoutParams(Dp(48), Dp(48)) { LeftMargin = Dp(2), RightMargin = Dp(4) });
    }

    private void UpdateDownloadButton(View button) =>
        button.Visibility = DirectFileTransfer.TryGetUrl(query, out _) ? ViewStates.Visible : ViewStates.Gone;

    private void RenderDownloadSearch()
    {
        Title(Localize(Resource.String.ui_download));
        bool enabled = DownloadRequest.Enabled(this);
        Paragraph(Localize(enabled ? Resource.String.ui_save_a_file_from_a_direct_link_to_downloads
            : Resource.String.ui_downloads_are_off_in_launcher_settings));
        if (!enabled)
            body.AddView(Button(PageLabel(DownloadsSettingsPage), () => Navigate(DownloadsSettingsPage)), Match());
    }

    private void DownloadSearchUrl()
    {
        if (!IsDownloadInput || !DirectFileTransfer.TryGetUrl(query, out var url))
            return;
        if (!DownloadRequest.Enabled(this))
        {
            Toast(Localize(Resource.String.ui_downloads_are_off_in_launcher_settings));
            return;
        }
        if (pendingDownloadUrl is not null)
            return;
        pendingDownloadUrl = url;
        if (!DownloadRequest.RequestPermission(this))
            ContinueSearchDownload();
    }

    private void ContinueSearchDownload()
    {
        var url = pendingDownloadUrl;
        pendingDownloadUrl = null;
        if (url is null || IsDestroyed)
            return;
        if (DownloadRequest.Start(this, url) is { } error)
            Toast(error);
        else
        {
            HideKeyboard();
            Navigate("Tiles");
        }
    }

    private void AddDownloadsSettingsLink(LinearLayout parent) => SettingRow(parent, PageLabel(DownloadsSettingsPage),
        DownloadRequest.Enabled(this) ? Localize(Resource.String.ui_on_download_files_and_view_history) : Localize(Resource.String.ui_off_view_download_history),
        () => Navigate(DownloadsSettingsPage), "download", Localize(Resource.String.ui_share_links_transfer_file_history));

    private void RenderDownloadsSettings()
    {
        AddDownloadOptions(AddSettingsCard());
        var history = AddSettingsCard(Localize(Resource.String.ui_download_history));
        var entries = DownloadHistory.Read(this);
        if (entries.Length == 0)
            Paragraph(Localize(Resource.String.ui_files_downloaded_with_launcher_will_appear_here), history);
        foreach (var entry in entries)
            SettingRow(history, entry.Name, entry.CompletedAt.ToLocalTime().ToString("g", UiCulture), () => OpenDownload(entry), "file");
    }

    private void AddDownloadOptions(LinearLayout parent) =>
        ToggleRow(parent, Localize(Resource.String.ui_enable_downloads), DownloadRequest.Enabled(this),
            enabled => DownloadRequest.SetEnabled(this, enabled));

    private void RefreshDownloadHistory()
    {
        if (page == DownloadsSettingsPage && resumed && !IsDestroyed)
            RefreshBodyInPlace();
    }

    private void OpenDownload(DownloadHistory.Entry entry)
    {
        using var uri = entry.IsLegacyPath ? SharedFileProvider.UriFor(entry.Location) : Android.Net.Uri.Parse(entry.Location)!;
        try
        {
            using var file = ContentResolver!.OpenFileDescriptor(uri, "r");
            if (file is null)
            {
                Toast(Localize(Resource.String.ui_this_downloaded_file_is_no_longer_available));
                return;
            }
        }
        catch (Exception error) when (error is Java.IO.FileNotFoundException or Java.Lang.SecurityException)
        {
            Toast(Localize(Resource.String.ui_this_downloaded_file_is_no_longer_available));
            return;
        }
        using var intent = new Intent(Intent.ActionView);
        intent.SetDataAndType(uri, entry.MimeType);
        intent.AddFlags(ActivityFlags.GrantReadUriPermission);
        OpenIntent(intent);
    }
}
