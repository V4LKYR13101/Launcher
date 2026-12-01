using Android.App;
using Android.Appwidget;
using Android.Content.PM;
using Android.Views;
using Android.Widget;
using Launcher.Core;
using LauncherApp.UI;

namespace LauncherApp;

public partial class MainActivity
{
    private string WidgetAppName(AppWidgetProviderInfo info, long profile)
    {
        string package = info.Provider!.PackageName!;
        try
        {
            var app = OperatingSystem.IsAndroidVersionAtLeast(31) ? info.ActivityInfo?.ApplicationInfo : null;
            if (app is null && profile == -1)
                app = PackageManager!.GetApplicationInfo(package, 0);
            if (app?.LoadLabel(PackageManager!) is { Length: > 0 } name)
                return name;
        }
        catch (PackageManager.NameNotFoundException) { }
        catch (Java.Lang.RuntimeException) { }
        return apps.FirstOrDefault(a => a.PackageName == package && a.ProfileSerial == profile && a.ShortcutId.Length == 0)?.Label ?? package;
    }

    private void AddWidgetPickerGroup(LinearLayout panel, Dialog dialog, string appName, string suffix, AppWidgetProviderInfo[] providers)
    {
        var header = Stack(true);
        header.SetGravity(GravityFlags.CenterVertical);
        header.SetMinimumHeight(Dp(56));
        string title = appName + suffix;
        header.AddView(Text(title, 16, true), new LinearLayout.LayoutParams(0, -2, 1));
        string count = LocalizeQuantity(Resource.Plurals.widget_picker_count, providers.Length);
        header.AddView(Text(count, 13, color: palette.Muted));
        var arrow = new GlyphView(this, "down", palette.Muted);
        header.AddView(arrow, new LinearLayout.LayoutParams(Dp(16), Dp(16)) { MarginStart = Dp(10) });
        var options = Stack();
        options.Visibility = ViewStates.Gone;
        header.ContentDescription = $"{title}, {count}" + Localize(Resource.String.ui_collapsed);
        TouchFeedback(header);
        header.Click += (_, _) =>
        {
            bool expand = options.Visibility == ViewStates.Gone;
            if (expand && options.ChildCount == 0)
            {
                var names = WidgetPickerNames.Resolve(providers.Select(p => (p.Provider!.ClassName!, WidgetLabel(p))), appName);
                foreach (var provider in providers.OrderBy(p => names[p.Provider!.ClassName!], StringComparer.CurrentCultureIgnoreCase))
                    AddWidgetPickerOption(options, dialog, provider, names[provider.Provider!.ClassName!]);
            }
            options.Visibility = expand ? ViewStates.Visible : ViewStates.Gone;
            arrow.Rotation = expand ? 180 : 0;
            header.ContentDescription = $"{title}, {count}" + Localize(expand ? Resource.String.ui_expanded : Resource.String.ui_collapsed);
        };
        panel.AddView(header, Match());
        panel.AddView(options, Match());
    }

    private void AddWidgetPickerOption(LinearLayout parent, Dialog dialog, AppWidgetProviderInfo provider, string title)
    {
        var row = Stack(true);
        row.SetPadding(Dp(12), Dp(10), Dp(4), Dp(10));
        row.SetGravity(GravityFlags.CenterVertical);
        row.SetMinimumHeight(Dp(64));
        var labels = Stack();
        labels.AddView(Text(title, 15, true), Match());
        string? description = null;
        if (OperatingSystem.IsAndroidVersionAtLeast(31))
        {
            try { description = provider.LoadDescription(this)?.Trim(); }
            catch (Java.Lang.RuntimeException) { /* An app update can invalidate the resource. */ }
        }
        if (!string.IsNullOrWhiteSpace(description) && description != title)
            labels.AddView(Text(description, 13, color: palette.Text), Match());
        float density = Resources!.DisplayMetrics!.Density;
        string size = "";
        if (OperatingSystem.IsAndroidVersionAtLeast(31) && provider.TargetCellWidth > 0 && provider.TargetCellHeight > 0)
            size = Localize(Resource.String.widget_picker_cells, provider.TargetCellWidth, provider.TargetCellHeight);
        else if (provider.MinWidth > 0 && provider.MinHeight > 0)
            size = Localize(Resource.String.widget_picker_min_size, Math.Round(provider.MinWidth / density), Math.Round(provider.MinHeight / density));
        if (size.Length > 0)
            labels.AddView(Text(size, 12, color: palette.Muted), Match());
        var preview = WidgetPreview(provider);
        if (preview is not null)
        {
            var image = new ImageView(this) { ImportantForAccessibility = ImportantForAccessibility.No };
            image.SetImageDrawable(preview);
            image.SetScaleType(ImageView.ScaleType.FitCenter);
            row.AddView(image, new LinearLayout.LayoutParams(Dp(88), Dp(68)) { MarginEnd = Dp(12) });
        }
        row.AddView(labels, new LinearLayout.LayoutParams(0, -2, 1));
        row.AddView(new GlyphView(this, "plus", palette.Accent), new LinearLayout.LayoutParams(Dp(20), Dp(20)) { MarginStart = Dp(8) });
        row.ContentDescription = string.Join(", ", new[] { Localize(Resource.String.ui_add_widget), title, description, size }.Where(s => !string.IsNullOrWhiteSpace(s)).Distinct());
        TouchFeedback(row);
        row.Click += (_, _) => { dialog.Dismiss(); BindWidget(provider); };
        parent.AddView(row, Match());
    }

    private Android.Graphics.Drawables.Drawable? WidgetPreview(AppWidgetProviderInfo provider)
    {
        try
        {
            if (provider.PreviewImage != 0 && provider.LoadPreviewImage(this, (int)Android.Util.DisplayMetricsDensity.Medium) is { } image)
                return image;
            if (!OperatingSystem.IsAndroidVersionAtLeast(31) || provider.PreviewLayout == 0 ||
                !Android.OS.Process.MyUserHandle()!.Equals(provider.Profile))
                return null;

            // Render the app's static preview at widget size, then fit it into the thumbnail.
            using var layout = new RemoteViews(provider.Provider!.PackageName, provider.PreviewLayout);
            using var parent = new FrameLayout(this);
            using var view = layout.Apply(this, parent);
            if (view is null)
                return null;
            int width = Math.Clamp(provider.MinWidth, Dp(48), Dp(480));
            int height = Math.Clamp(provider.MinHeight, Dp(48), Dp(480));
            view.Measure(View.MeasureSpec.MakeMeasureSpec(width, MeasureSpecMode.Exactly),
                View.MeasureSpec.MakeMeasureSpec(height, MeasureSpecMode.Exactly));
            view.Layout(0, 0, width, height);
            float scale = Math.Min((float)Dp(88) / width, (float)Dp(68) / height);
            using var thumbnail = Android.Graphics.Bitmap.CreateBitmap(Math.Max(1, (int)Math.Ceiling(width * scale)),
                Math.Max(1, (int)Math.Ceiling(height * scale)), Android.Graphics.Bitmap.Config.Argb8888!);
            using var canvas = new Android.Graphics.Canvas(thumbnail);
            canvas.Scale(scale, scale);
            view.Draw(canvas);
            return new Android.Graphics.Drawables.BitmapDrawable(Resources, thumbnail);
        }
        catch (Java.Lang.RuntimeException) { return null; }
    }
}
