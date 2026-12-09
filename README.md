# Launcher

Launcher is a native Android home-screen replacement written in C# with .NET for Android. It brings your apps, widgets, conversations and quick controls together in a customisable home screen. No Launcher account is required.

[Download Launcher on Kevlog](https://kevlog.co.za/projects/launcher/) · [GitHub Releases](https://github.com/V4LKYR13101/Launcher/releases) · [Building Launcher for Android](https://kevlog.co.za/blog/building-launcher-for-android/)

## Install and update

Launcher supports **Android 7.0 and later** on **arm64** and **x86-64**. The current Kevlog phone release is **2.2.7 (build 104)**. [Kevlog release notes](https://kevlog.co.za/projects/launcher/#release-launcher-android-104)

| Edition | Android package | Update channel |
| --- | --- | --- |
| Kevlog / GitHub | `com.launcher.home` | **App updates** in Launcher Settings or a signed APK from Kevlog or GitHub |
| Google Play | `com.kevlog.launcher` | Google Play |
| Contributor | `com.kevlog.launcher.contrib` | Development APK built locally or downloaded from GitHub Actions |

Update through the edition you already use to keep your layout and widget bindings. Android treats the editions as separate apps. The Kevlog updater verifies the APK's size, SHA-256, package, version and signing certificate before opening Android's installer.

After installing, open **Launcher → Settings → Permissions → Default home app** and select Launcher in Android's chooser. Use **Run permission setup** in Launcher Settings to review optional permissions at any time.

## What you can do

### Home and apps

- Pin apps to **Favorites**. The dock scrolls edge to edge when the icons exceed the available width. Adjust **Favorites icon size** from the Home long-press menu or **Settings → Appearance → Home**. The setting changes only the dock.
- Organise apps into drawers, use the alphabet index to jump through All apps, and choose icon packs, icon styling and tile layouts. Long-press an app or drawer heading to edit it.
- Personalise the clock, wallpaper, accent and Liquid Glass. Wallpaper Depth can place a photo's subject in front of the clock using on-device processing after an optional model download. Hold the clock to open Home settings.
- Use optional Home notification pop-ups and brightness and volume shortcuts. Choose visible controls or edge swipes for brightness and volume.

### Today, search and Quick Panel

- Today has cards for calendar, notes, calculator, focus, weather and media, plus Android widgets. Use the settings gear to arrange and manage the page.
- Search apps and files from the Today command bar. Optional on-device models enable photo and document search. Paste a direct file link into the command bar to start a download.
- Swipe down on Home to open Quick Panel. The collapsed header shows the time, date, battery level and percentage. Expand it for more controls.
- Use the optional Launcher keyboard for search and other Launcher text fields, or keep your Android keyboard.

### Conversations and notifications

- With Android notification access, see app-grouped conversations and active notifications. Choose **Conversations**, **Notifications** or **Both** from the page's settings gear. Each view has its own app filters. Tabs appear when **Both** is selected.
- Set the avatar strip to **Top**, **Bottom**, or **Off**. It uses the sender's image when the notification provides one, with a themed app icon as the fallback.
- App headers can show badges even when the group is collapsed. The badges count active individual notifications that Android exposes. Group summaries and your own inline replies are excluded.
- Reply from supported notifications. The reply field shows progress along its top edge while sending. Optional local message history keeps notification-derived messages on the device.

### Studio and backups

Save, preview and switch between appearance setups in **Studio**. Export and share a `.launcher` file to move a look between devices. Use **backup and restore** for your broader settings and notes. Android widget bindings are tied to the device that created them.

## Build and test

Install the .NET SDK pinned in [`global.json`](global.json), the .NET Android workload, Android SDK Platform 37 and Build-Tools 37.0.0, and JDK 21. On Windows, point `ANDROID_HOME` and `JAVA_HOME` to those installations.

```powershell
dotnet workload install android
dotnet run --project tests/Launcher.Core.Tests -c Release
pwsh -File tools/Build-LauncherContributor.ps1
```

The Contributor script builds a development-signed APK under `artifacts/contributor/` with its own package and app data. For release packaging and signature verification, see [Release builds](docs/RELEASE-BUILDS.md) and [Google Play setup](docs/GOOGLE-PLAY.md). Wear OS and the standalone Roll watch face have their own [build instructions](src/Launcher.WatchFace/README.md).

## Language

Launcher supports English, Spanish, Italian and Swedish. It follows Android's preferred languages by default. Choose a language in **Settings → Language**. Android 13 and later also expose Launcher in Android's per-app language settings.

For a new translation, use the [English resources](src/Launcher/Resources/values) as the starting point. Preserve resource identifiers, numbered placeholders and plural forms, then add the language tag to [`launcher_locales.xml`](src/Launcher/Resources/xml/launcher_locales.xml). English supplies missing strings.

## Android and privacy

Android manages the notification shade, lock screen, recent apps, navigation gestures and system permission prompts. Launcher hosts home-screen widgets supplied by other apps and opens Android controls when needed.

Launcher stores layouts, notes and preferences on the device. Notification access, usage access and other optional permissions enable the features that need them. Network features include weather, feeds, downloads, model downloads and app updates.

## Contribute

Read the [contributor guide](CONTRIBUTING.md) to claim an issue, test a Contributor build or submit a translation. Use the [issue forms](https://github.com/V4LKYR13101/Launcher/issues/new/choose) for bugs and feature requests.

| Path | Contents |
| --- | --- |
| [`src/Launcher`](src/Launcher) | Native Android UI, activities and services |
| [`src/Launcher.Core`](src/Launcher.Core) | Shared state, layout, search and backup logic |
| [`tests/Launcher.Core.Tests`](tests/Launcher.Core.Tests) | Core behavioural tests |
| [`src/Launcher.Wear`](src/Launcher.Wear) and [`src/Launcher.WatchFace`](src/Launcher.WatchFace) | Wear OS companion and Roll watch face |
| [`src/Launcher.Companion`](src/Launcher.Companion) | Windows companion |

Launcher includes the Outfit font family under the [SIL Open Font License](src/Launcher/Assets/Outfit-OFL.txt).
