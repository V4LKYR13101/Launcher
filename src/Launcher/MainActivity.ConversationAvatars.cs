using Android.Graphics.Drawables;
using Android.Text;
using Android.Views;
using Android.Widget;
using LauncherApp.Services;

namespace LauncherApp;

public partial class MainActivity
{
    private const int ConversationAvatarLimit = 20;
    private HorizontalScrollView? conversationAvatarStrip;
    private int conversationAvatarOffset;

    private void AddConversationAvatars(IEnumerable<InboxThread> threads, Conversation[] messages)
    {
        // The snapshot is newest first, so the first live notification supplies each thread's portrait.
        var live = messages.DistinctBy(message => (message.Package, ConversationService.Thread(message)))
            .ToDictionary(message => (message.Package, ConversationService.Thread(message)));
        var strip = conversationAvatarStrip = new HorizontalScrollView(this)
        {
            Tag = "conversation-avatars",
            HorizontalScrollBarEnabled = false,
            OverScrollMode = OverScrollMode.IfContentScrolls
        };
        var items = Stack(true);
        strip.AddView(items);
        foreach (var thread in threads)
        {
            var source = live.GetValueOrDefault((thread.Package, thread.Id));
            items.AddView(ConversationAvatarTile(thread, source, strip), new LinearLayout.LayoutParams(Dp(78), -2));
        }
        if (state.ConversationAvatarPosition == "Bottom")
        {
            shell.AddView(strip, shell.IndexOfChild(scroll) + 1, new LinearLayout.LayoutParams(-1, -2)
            {
                BottomMargin = Dp(8)
            });
        }
        else
        {
            body.SetClipToPadding(false);
            body.AddView(strip, new LinearLayout.LayoutParams(-1, -2)
            {
                MarginStart = -body.PaddingStart,
                MarginEnd = -body.PaddingEnd
            });
            Gap(body, 8);
        }
        int offset = conversationAvatarOffset;
        if (offset > 0)
            strip.LayoutChange += RestoreOffset;

        void RestoreOffset(object? sender, View.LayoutChangeEventArgs args)
        {
            strip.LayoutChange -= RestoreOffset;
            strip.ScrollTo(offset, 0);
        }
    }

    private View ConversationAvatarTile(InboxThread thread, Conversation? source, HorizontalScrollView strip)
    {
        bool concealed = ConcealPreview(thread.Package);
        string app = PackageLabel(thread.Package);
        string title = concealed ? app : thread.Title;
        var tile = Stack();
        tile.SetGravity(GravityFlags.CenterHorizontal);
        tile.SetPaddingRelative(Dp(4), Dp(4), Dp(4), Dp(5));
        tile.ContentDescription = concealed ? app : title + ", " + app;

        var art = new FrameLayout(this);
        tile.AddView(art, new LinearLayout.LayoutParams(Dp(62), Dp(62)));
        var portrait = new FrameLayout(this)
        {
            Background = Background(palette.Panel, 28, palette.Divider),
            ClipToOutline = true,
            ImportantForAccessibility = ImportantForAccessibility.NoHideDescendants
        };
        art.AddView(portrait, new FrameLayout.LayoutParams(Dp(56), Dp(56), GravityFlags.Top | GravityFlags.Start));
        var fallback = NotificationIcon(thread.Package);
        portrait.AddView(fallback, new FrameLayout.LayoutParams(Dp(32), Dp(32), GravityFlags.Center));

        if (!concealed && source is not null && (source.SenderAvatar is not null || source.NotificationAvatar is not null))
        {
            var photo = new ImageView(this) { Visibility = ViewStates.Gone };
            photo.SetScaleType(ImageView.ScaleType.CenterCrop);
            portrait.AddView(photo, new FrameLayout.LayoutParams(-1, -1));
            var badge = new FrameLayout(this)
            {
                Background = Background(palette.Panel, 12, palette.Accent),
                ImportantForAccessibility = ImportantForAccessibility.NoHideDescendants,
                Visibility = ViewStates.Gone
            };
            badge.AddView(NotificationIcon(thread.Package), new FrameLayout.LayoutParams(Dp(16), Dp(16), GravityFlags.Center));
            art.AddView(badge, new FrameLayout.LayoutParams(Dp(24), Dp(24), GravityFlags.Bottom | GravityFlags.End));
            _ = LoadPortraitAsync();

            async Task LoadPortraitAsync()
            {
                var context = ApplicationContext!;
                var image = await Task.Run(() => LoadAvatar(source.SenderAvatar) ?? LoadAvatar(source.NotificationAvatar));
                if (image is null) return;
                if (!ReferenceEquals(conversationAvatarStrip, strip) || IsDestroyed || ConcealPreview(thread.Package))
                {
                    image.Dispose();
                    return;
                }

                photo.SetImageDrawable(image);
                fallback.Visibility = ViewStates.Gone;
                photo.Visibility = badge.Visibility = ViewStates.Visible;

                Drawable? LoadAvatar(Icon? icon)
                {
                    try { return icon?.LoadDrawable(context); }
                    catch (Java.Lang.RuntimeException) { return null; }
                }
            }
        }

        var label = Text(title, 12);
        label.SetSingleLine(true);
        label.Ellipsize = TextUtils.TruncateAt.End;
        label.Gravity = GravityFlags.Center;
        label.ImportantForAccessibility = ImportantForAccessibility.No;
        tile.AddView(label, Match());
        TouchFeedback(tile, 14);
        tile.Click += (_, _) => OpenInboxThread(thread);
        return tile;
    }
}
