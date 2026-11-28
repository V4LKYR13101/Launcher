# Launcher UI flow implementation and test report

## Shared wallpaper and page glass

### Typography, drawer headings and wallpaper controls

Long-pressing Home opens a centred glass card containing Wallpaper, Accent, Quick access, Add drawer and Settings. The initial Wallpaper source chooser, Accent picker and Solid colour picker use the floating glass card and translucent Android window used for Volume. The brightness slider adjusts the Launcher window immediately while Android manages the rest of the phone. Follow system clears that override. Use manual device brightness explicitly switches the device to manual mode and applies the chosen level with Android write-settings access.

On the owner’s gallery photo, the handset confirmed that wallpaper detail was visible across the three centred picker headers. Brightness overrides of 43% and 67% were independently read from Android’s display service. The original device brightness and adaptive-mode setting were preserved. [Picker verification](../artifacts/ui-flow-qa/galaxy-colour-cards.json) · [Brightness verification](../artifacts/ui-flow-qa/galaxy-brightness-control.json)

The Galaxy accessibility tree confirmed all six controls arranged in two columns and three rows, and both Home shortcut centres at y = 84 px. Adaptive brightness was enabled and that earlier build disabled the level control. The swatch picker updated the hex value and Cancel preserved the original. Android resolved the network, Bluetooth and display settings intents. ChatGPT regained foreground before every destination could be tapped in sequence. Final-build drawer frame timings were not established in this pass. [Home controls](../artifacts/ui-flow-qa/home-controls.json)

Both Home corner controls sit 8 dp below their previous positions. Brightness uses the same labelled level bar as the five audio streams, including the translucent selected accent, percentage, rounded fill and TalkBack seek control. The wallpaper colour selector uses the accent picker’s horizontal swatch strip and selection checkmark. A swatch or custom hex value previews locally until Apply. Cancel preserves the saved wallpaper and Launcher accent.

Home’s two upper shortcuts use the Favorites tile renderer, with 36 dp plates, 12 dp corners, a 48 dp touch target and the muted accent ink. The right button opens Volume. The left opens Brightness and connections, with a system brightness slider, Display settings and a two-column grid shared with Quick Access. Wi-Fi, Bluetooth, Sound, Focus, Grayscale and Dark theme show their current states and invoke the same actions as their Quick Access counterparts. Launcher can preview brightness locally. Device-wide changes use the existing Android write-settings access. Tap targets and TalkBack labels are separate for each action.

Across six Galaxy label samples, introducing the compact shadow improved near-edge contrast by a median 14.6%. The surrounding control ring 8–12 physical pixels away changed by at most 0.001 ratio units. A further adjustment to secondary section text raised the measured System volume caption from 3.04 to 4.97 on the chosen photo. [Matched labels](../artifacts/ui-flow-qa/gallery-label-contrast.json) · [Caption](../artifacts/ui-flow-qa/gallery-caption.json)

The Galaxy A26 received the signed Release test APK in place under `com.kevlog.launcher.volumeqa`, version 2.0.7 (60), on Android 17. The installed SHA-256 is `c0baa6a18f0f691cdcf3f0a4e0d2988556b0f1a55e08f55081100d0a738d2237`. The certificate and requested permissions match the previous test build. Android retained the original first-install timestamp and the Play installation as its default Home. [Installed test APK](../artifacts/ui-flow-qa/Launcher-Test-2.0.7-60-glass-contrast.apk) · [Device verification](../artifacts/ui-flow-qa/galaxy-glass-contrast-install.json)

Glass labels use a neutral 1.1 dp shadow with a 0.35 dp downward offset. Light lettering takes a dark edge and dark lettering takes a lighter, lower-opacity edge. The material styles Launcher’s own text when it joins a glass surface. Solid buttons keep their existing text treatment. The drawer’s expandable section headings sit directly on the page and retain their touch targets. The wallpaper editor shows the photo to the top edge. Its zoom, cancel, reset and apply controls share a single floating toolbar above the navigation inset.

Launcher prepares one softened image when a gallery photo is loaded and glass is enabled. Its long edge is limited to 720 pixels. The original photo supplies the sharp page background. Inline glass cards sample the shared softened image with their own refracted coordinates. A floating surface can additionally soften the live Launcher content behind it. Neither the text shadow nor the photo filter uses a timer.

On the Galaxy A26, the 0eb2c949 refinement build left the former editor header region within three colour levels of the unobstructed photo at every sampled pixel. Eight grouped drawer headings yielded 106 matching wallpaper patches with a median displacement of zero pixels. On the volume surface, 51 matched photo patches retained 44% of their fine-detail contrast and 71% of their middle-band contrast. Six unobstructed editor toolbar patches retained 75% of their fine detail. The surrounding photo retained essentially all its detail. [Editor and drawer layout](../artifacts/ui-flow-qa/gallery-editor-layout.json) · [Volume blur](../artifacts/ui-flow-qa/gallery-volume-blur.json) · [Editor toolbar blur](../artifacts/ui-flow-qa/gallery-editor-blur.json)

Under simulated allocation pressure, eight filter failures preserved the original bitmap and released intermediate images. Thirty later renders made no further allocation attempt for that source. Five simulated startup failures retained the saved photo and crop, which loaded when a fresh activity could decode the photo again. These 57 assertions used host stubs for Android memory and storage failures.

### Wallpaper and optical verification

Long-press Home and choose **Wallpaper**, or open Settings → Appearance → Theme & wallpaper. Choose **System wallpaper**, **Solid colour**, or **Choose from gallery**. A gallery photo opens in a full-screen editor. Drag to place the image, pinch or use the zoom controls to change its scale, then Apply or Cancel. The same editor can reopen the saved crop. Colours and photos apply to Launcher. System mode follows Android, including live wallpapers. Samsung documents the corresponding Gallery preview and positioning gestures in its wallpaper guide. [Samsung wallpaper controls](https://www.samsung.com/us/support/answer/ANS10001632/)

The photo picker grants access to the selected image. Launcher handles image orientation and limits the decoded result to four million pixels and 4,096 pixels on the long edge. A private copy and the chosen zoom and position survive restarts. The window, Home preview and glass sample the same crop. Every card shares the photo buffer. Solid colour uses a constant shader. Over a system-managed live wallpaper, Launcher can refract its own content. Android composites the live wallpaper separately. [Android wallpaper access](https://developer.android.com/reference/android/app/WallpaperManager#getWallpaperFile(int))

Today, drawer surfaces, settings groups, Quick Access and common sheets use the shared optical material. The updated shader varies the reflection along a straight edge and draws a second reflection inside its shaded shoulder. On a synthetic neutral background the measured intensity range along a straight edge increased from zero to 71–105 levels out of 255 across the tested material and theme combinations. These measurements describe the production shader on controlled inputs. [Apple's Liquid Glass presentation](https://developer.apple.com/videos/play/wwdc2025/219/)

The gallery baseline was `Launcher-Test-2.0.7-60-wallpaper.apk`, version 2.0.7 (60), package `com.kevlog.launcher.volumeqa`, SHA-256 `697daf810795a674962ec612c2e500b6aa9c312135997b88d4fc8c257c71c796`. In-place installation preserved the original first-install time. The Play edition remained the default Home app. The independent arm64 Release APK also built and signed locally. The test APK requests the same permissions as the pre-capture build.

On the owner's chosen gallery photo, 25 independently matched interior patches moved outward under the volume card. Nine lay in the header, fourteen between sliders, and two in the footer. Median displacement was 56.6 physical pixels. Among 2,549 exterior control matches the 95th-percentile displacement was 0.13 pixels. Across the selected interior patches, fitted radial magnification was 1.154×. The owner's 130% framing survived a fresh process. On the prior system-live-wallpaper build, the corresponding interior motion had a median under 0.1 pixels. The comparison artifact contains coordinates on a diagram and keeps the photo private. [Measured Galaxy landmarks](../artifacts/ui-flow-qa/Galaxy-A26-glass-refraction.png)

The same handset confirmed that cancelling colour selection preserved the previous source and that applying Slate produced the selected #586373 on Home. The previous build had also crashed while navigating to Today. Its trace contained repeated managed pre-draw listener dispatch. A native lifecycle-bound observer now deregisters from the exact view tree that dispatched it. The charging indicator reuses its fill layer, pauses when hidden and limits its visible pulse to 12.5 changes per second.

Three separate Today cards yielded 244, 349 and 256 spatially deduplicated matches against the same gallery background. Their median outward displacements were 29.3, 33.7 and 34.1 pixels. Their median radial magnifications were 1.195×, 1.181× and 1.187×. Exterior alignment error at the 95th percentile was 0.30 pixels.

## Previous Liquid Glass reference revision

The supplied animation moves a pill across a fixed geometric background. Tracking the violet corner in two frames gave horizontal distances from the pill centre that grew by factors of 1.30 and 1.44. Broad violet and dark regions stayed close to the uncovered colours. The thin neutral highlight fell to half brightness within about 7–9 pixels on a 387-pixel-high pill. These are measurements of the supplied clip. Apple describes lensing, light that responds to movement, and stronger separation for larger controls and panels. [Meet Liquid Glass](https://developer.apple.com/videos/play/wwdc2025/219/) · [Apple's material guidance](https://developer.apple.com/design/human-interface-guidelines/materials)

Launcher now samples a curved, magnifying face with a softly refracting shoulder. Small controls transmit more background colour. Larger cards use additional neutral tint where the background competes with the foreground. Text and controls draw above the lens. The volume and reply dialogs share the same material and drop the duplicate window outline. With Tilt depth enabled, the highlight follows the motion sensor while the home layout stays still. The floating lens reuses its compiled shader across those updates.

Using a synthetic high-contrast scene, the production shader gave 1.40× off-centre magnification for the compact clear material and 1.27× for a regular card. The normalised centre contrast of three-pixel stripes rose from about 0.30 to 1.00. The optics test also checks the foreground and wallpaper composition order, directional edge lighting, movement, dark and light themes and pixels outside the mask. Run it with `python -B tests/check_glass_optics.py` in a Python environment with NumPy and skia-python. [Optics regression](../tests/check_glass_optics.py) · [Animated shader comparison](../artifacts/ui-flow-qa/Liquid-Glass-comparison.gif)

Samsung's live wallpaper runs on a separate Android surface. The floating material transmits that surface and requests a small compositor blur where available. Only content Launcher can sample, including its own clock or an accessible wallpaper bitmap, can undergo the refraction shown in the shader comparison. The user's wallpaper and its settings stay in place. [Android window blurs](https://source.android.com/docs/core/display/window-blurs) · [Android wallpaper access](https://developer.android.com/reference/android/app/WallpaperManager)

The revised isolated Release was signed and installed in place on the Galaxy A26. Its SHA-256 is `105bb7dd203a406a4b717b608d255c35c3c641773828bb7c5aed497d7561255b`. The installed file matched the local APK, the activity started, all five volume sliders appeared, and the modal dismissed to Home. Before and after, the same header-area sample of the exposed wallpaper averaged 164/255. Through the dialog it measured 105/255 previously and 136/255 after the revision. This measures increased transmission. The branches of the Samsung wallpaper still occupy the same positions on the two sides of the rim. The Galaxy comparison therefore does **not** reproduce the wallpaper lensing in the user's GIF. [Revised test APK](../artifacts/ui-flow-qa/Launcher-Test-2.0.7-60-glass.apk) · [Install and on-device checksum](../artifacts/ui-flow-qa/glass-installed.txt) · [Shader measurements](../artifacts/ui-flow-qa/glass-optics.txt)

## Source and distribution

Development takes place on `enhancements/ui_flow_functionality`. The remote default branch is `master`. Its tip at verification was `0302686`. The development branch starts at `1acce55`, a direct descendant that also contains the five commits on `fix/third_party_widgets` and the Home volume card. This preserves the previously unpushed work. The physical test package is `com.kevlog.launcher.volumeqa`. The installed Google Play and independent editions have separate identities.

## Regression audit

The original Screen gestures UI and accessibility-based lock were introduced in `b4616c0`. In `0302686`, Play preparation hid the settings row, returned early from the gesture handler and excluded the Android service declaration. Restoring the row alone could never have locked a Play device. Both entry points now use the original service. The Play service has its own metadata, uses no window-content capability, subscribes to no accessibility events and performs the explicitly requested lock. The independent build retains its optional overlay service. Launcher checks the package as well as the service class when reporting the permission state, which matters on phones with both editions installed.

On the Galaxy, Android's service resolver returned zero accessibility services for the installed Play 2.0.7 package and both the grayscale and panel services for the installed independent package. The isolated build exposes the scoped lock service.

Compared the remote default, earlier release tags and local feature branches. All local branch tips were ancestors of this development base. Vertical widget gesture arbitration, All Apps keyboard opening, home clock styles, settings previews and permission setup had landed on the separate widgets branch after the last remote default commit. Those features are included. Play’s updater, all-files access, grayscale, global panel and Wear setup restrictions are deliberate distribution differences. Play submission with screen lock requires an AccessibilityService declaration, demonstration and review. [Google Play policy](https://support.google.com/googleplay/android-developer/answer/10964491?hl=en)

Today’s Memory and Storage cards previously chose their detail screen by comparing translated text with English names. Both could open Battery details in Spanish. Routing now uses stable resource IDs. A second issue affected Play users who enabled accessibility directly in Android. Device permission and affirmative in-app consent are now checked separately before a lock, including after an imported layout and when using the test button.

Grouped notifications came from `98c0962`. Quick Panel enabled the existing swipe path, while the Notification Centre's grouped rendering enabled action buttons alone. Both surfaces now use the same notification-row gesture implementation. Existing conversation exclusions remain independent of the new Quick Access visibility rules.

## Design and platform behavior

- **Notification Centre and Quick Access.** Horizontal drags animate individual rows and route completed dismissals through the Android notification listener. Incomplete drags spring back. Reply uses Launcher typography and glass, respects the selected accent, and sends Android RemoteInput through the originating PendingIntent. Quick Access filters persist independently of the Notification Centre and operate on visibility. Counts use the filtered set.
- **Clock.** Tapping Home’s clock resolves Android’s SHOW_ALARMS intent and handles a preferred app, multiple candidates and an empty result. Holding the clock opens its preview. Clock controls include font, size, weight, alignment and visibility. Older layouts inherit visibility from their minimal-status setting until the user explicitly chooses otherwise. [Android AlarmClock](https://developer.android.com/reference/android/provider/AlarmClock)
- **Drawer.** Existing grouped navigation remains available. Settings also offer vertical, horizontal and category views. They share the tile implementation, full accessible/searchable app names and profile-aware actions. Horizontal pages use the device viewport. Category headings use Android metadata and an Other fallback. The drawer swipe keyboard preference can be changed independently of earlier All Apps behavior.
- **Drawer rendering.** Previously, the first recognized MOVE synchronously built the destination. Off-screen tile allocation, icon lookup and repeated system-service work ran during opening. The new path submits a finger-tracked Home frame first, materializes visible rows or pages, uses bounded icon workers and reuses cached results. Private-profile lock state is checked live when a private profile exists.
- **Today widgets.** The Today scroll parent and the activity’s horizontal page navigator both check the touched AppWidgetHostView subtree before taking over a drag. Direction, component bounds and the child’s ability to scroll determine ownership. A widget receives DOWN when a new touch stops a Today fling.
- **Liquid Glass.** A shared Android 13+ RuntimeShader bends pixels available to Launcher and adds a neutral reflective rim. The volume modal uses translucent tracks and accent fills at 65% opacity. The lightweight Home speaker glyph grew from 19 to 22 dp, with 78% opacity inside its 48 dp touch target. Wallpaper and its Android settings stay under the user’s control. Samsung’s live wallpaper is composed in a separate layer. The glass can transmit that wallpaper, but Launcher cannot sample those pixels for optical distortion. It can refract its own scene and readable wallpaper images. Older devices use themed fallback surfaces.
- **Localization.** The shared Android resources supply English, Spanish and Swedish. Android 13+ uses the system per-app locale manager and migrates existing explicit preferences. Regional variants are retained for formatting. The first supported preferred language wins, with English as fallback. Companion Swedish resources use the existing Wear pipeline.

Android restricts direct wallpaper access on modern versions. The Play edition uses the normal wallpaper window and does not acquire all-files access to sample a static wallpaper. Private Space app enumeration also requires the default Home role as well as the manifest permission. The Galaxy keeps its existing Play launcher as default throughout the side-by-side tests. [WallpaperManager](https://developer.android.com/reference/android/app/WallpaperManager) · [Android Private Space launcher requirements](https://developer.android.com/about/versions/15/behavior-changes-all#private-space)

Samsung advertises an alarm handler but protects that activity with `com.android.alarm.permission.SET_ALARM`. Physical testing reproduced the permission denial. Launcher now resolves the preferred clock package and uses its regular app entry point when the alarm activity is protected. This preserves the existing permission list.

Android 12+ can additionally blur content behind a floating window. Its compositor can suspend that blur for battery saving or on hardware that lacks support. The foreground controls retain their themed fills, and the Android 13+ lens uses the Launcher scene available to its shader. [Android window blurs](https://source.android.com/docs/core/display/window-blurs)

## Verification methodology

The device is a Samsung Galaxy A26 (SM-A266B) running Android API 37 at 1080 × 2340. Its default Home component at baseline was the Play launcher. The isolated version was 2.0.7 (60), first installed at 18:26 device-local time. Tests target that side-by-side package by explicit component.

The drawer benchmark uses Android hardware-renderer FrameStats around a 240 ms ADB swipe and checks that the drawer actually opened. Cold means force-stopping the test process before launching Home. Warm means reopening in that process. Home is allowed to finish layout before input in both cases. The first-frame measurement includes render scheduling and completion. It does not measure touch-to-photon latency. Each reported median uses four swipes. The original Debug version's cold first-frame median was 288.24 ms, and its warm median was 116.82 ms. The original warm series included a 730.89 ms outlier.

| Build / process state | First frame | Worst frame | Within-trial 90th percentile | Missed deadlines per swipe |
| --- | ---: | ---: | ---: | ---: |
| Original Debug, cold | 288.24 ms | 288.24 ms | 20.99 ms | 1 |
| Updated Debug, cold | 46.19 ms | 189.60 ms | 55.50 ms | 10 |
| Original Debug, warm | 116.82 ms | 117.55 ms | 24.45 ms | 2 |
| Updated Debug, warm | 12.00 ms | 71.29 ms | 33.55 ms | 6.5 |
| Optimized Debug, cold | 9.11 ms | 206.40 ms | 46.65 ms | 9.5 |
| Optimized Debug, warm | 4.11 ms | 69.35 ms | 35.76 ms | 4.5 |

The matched builds substantially reduced the first measured frame cost. FrameStats reports the first newly submitted frame in the swipe window. Background drawing may also contribute to that frame. The updated Debug build spread work across more frames and missed additional deadlines. Testing identified a repeated texture upload while the background glow was animating. The revised glass draws over the actual glow and reuses its undimmed texture during the swipe.

The optimized Debug build also creates native press animations on first press, builds badge styling on demand and obtains usage access in the catalog worker. Across the four swipes, late frames were 6/109 cold and 11/135 warm on the baseline, and 39/140 cold and 18/189 warm on the optimized Debug build. A single long frame can span many display refreshes. The late-frame count measures submitted frames that finished past their deadline.

Raw samples are available in the local build artifacts. [Original Debug](../artifacts/ui-flow-qa/drawer-debug-before.json) · [First optimization](../artifacts/ui-flow-qa/drawer-debug-after.json) · [Optimized Debug](../artifacts/ui-flow-qa/drawer-debug-optimized.json)

The independent Release build produced an arm64-v8a and x86_64 APK under package `com.launcher.home`, version 2.0.7 (60). Source manifest comparison against the development base found the same 20 requested permissions in Play and 25 in the independent edition. Android protects the new Play service with its signature-level binding permission.

The resource audit compared 1,707 phone entries, 15 Wear entries and 14 watch-face entries per language, including placeholder order and plural quantities. AAPT2 compiled all 29 resource XML files. The Release core suite passed 151 checks. A packaged-manifest comparison using AAPT found the same 21 permissions in the original and updated Debug APKs, including library-generated entries.

An independent Skia run of the shared shader placed a white stripe on a known background. The floating modal, in-page lens and readable-wallpaper paths agreed within two colour levels. Light from the stripe moved 23 pixels at the rim, the centre of the transparent input retained alpha 0.23, and tilting the lighting vector moved the highlight.

## Galaxy verification

| Feature | Physical evidence |
| --- | --- |
| Installation | Android installed the signed Release APK in place under `com.kevlog.launcher.volumeqa`. The first-install time remained 18:26:29. Android's installed `base.apk` matched the local SHA-256. [Installation evidence](../artifacts/ui-flow-qa/installed-release.json) |
| Clock application | Samsung Clock came to the foreground after tapping the launcher clock. This was verified on the Release build with the protected-activity fallback. |
| Clock customisation | Holding the clock opened its live preview. The installed Release changed font, size and weight, and the measured preview height changed with the size selection. Left alignment moved the Home clock into the left portion of the screen. Hiding it removed the Home clock from the accessibility hierarchy. The original font, size, weight, center alignment and visible state were restored using Launcher settings. [Clock controls](../artifacts/ui-flow-qa/clock-controls.txt) |
| Volume modal | The native sheet presented Media, Call, Ring, Notifications and Alarm. In landscape the footer was reachable by scrolling the card, and Done returned to Home. |
| Themes and accent | With the original dark theme the Done button measured RGB (228, 255, 0). Choosing Sky changed it to (155, 203, 255). Switching to the light theme resolved Sky to (71, 92, 116) for contrast. After restoring the original dark theme and accent, the sampled pixel matched the original exactly. [Theme and accent check](../artifacts/ui-flow-qa/appearance.txt) |
| Screen gestures | A double-tap on empty Home left the phone unlocked with the toggle off. The restored settings row opened the disclosure and Samsung's accessibility settings. After enabling the isolated lock service, two actual taps on empty Home put Android into sleep/doze with the keyguard showing. The test used the Home gesture, independently of the Test screen lock button. [Disabled gesture](../artifacts/ui-flow-qa/lock-disabled.txt) · [Consent screen](../artifacts/ui-flow-qa/gesture-setup.txt) · [Physical lock](../artifacts/ui-flow-qa/lock-physical.txt) |
| Drawer layouts | Release `b329bbc3` passed vertical/category scrolling, horizontal paging, search, Studio Player long-press actions, Back, swipe keyboard on/off and IME dismissal. Label lengths observed were 17, 17 and 14 characters respectively for vertical, horizontal and category. Accessible names were complete and comparable cells measured 293 px high in all three layouts. Process restart preserved the selected layout and keyboard preferences. |
| Reboot persistence | On the installed Release, Category and automatic keyboard were enabled before the reboot. Android's boot counter advanced from 19 to 20. Launcher still reported both choices in settings. The original Last used layout, grouped drawer and disabled keyboard were restored. [Reboot check](../artifacts/ui-flow-qa/drawer-reboot-sentinel.json) |
| Notification Centre | With slow partial, left and right swipes, the originating fixture app independently confirmed which Android notification IDs remained. Full left and right swipes removed separate test IDs. An ongoing test ID survived a full swipe. The focused reply field delivered the exact test string to Studio Player via RemoteInput. |
| Persistent filter | The ongoing item disappeared from Quick Access and its filtered count decreased while Android still reported its ID. The filter survived a force-stop and restart. The original preference was restored. |
| Quick Access on the installed Release | Two real swipes in opposite directions cleared their originating test notifications. A short swipe returned to position, an ongoing notification survived, and Studio Player received the exact text sent from the glass reply field. With the silent filter enabled, a low-importance item disappeared, its Android notification ID remained active and the visible count decreased. Restoring the filter restored visibility. |
| Application filter | Hiding Studio Player reduced the displayed notification count from 26 to 21. Android still reported all five originating notification IDs. Restoring the application selection made its notifications visible again. |
| Vertical widget ownership | On the installed Release, two external RemoteViews providers supplied a list and a grid. Three list rows and six grid cells were visible at the tested 140 dp height. Drags changed their visible contents while the Today header stayed in place. Fresh drags at the top edge scrolled Today. Removing the widgets released both Android IDs. Samsung Calendar also bound successfully. Its current Upcoming events face exposed no scrollable collection at that size. The actual widget picker listed 93 distinct provider labels in the available profile, with no exact “Notification Widget” entry. [Widget and notification checks](../artifacts/ui-flow-qa/notification-widget-release.json) |
| Horizontal widget ownership | A real AppWidgetHostView containing a native horizontal scroll view in the QA harness advanced horizontally while Today stayed in place, and yielded the outward gesture at its boundary. Android limits layouts supported through remote widget XML. This test exercised the shared gesture arbitration separately from the externally hosted widget tests. [Android RemoteViews](https://developer.android.com/reference/android/widget/RemoteViews) |
| Language selection | After changing Android's system language, the installed Release showed Swedish volume controls and Spanish Home text. Per-app choices covered English, Spanish, Swedish (Sweden), Swedish (Finland), and French followed by Swedish in the preferred list. The original system order of English (South Africa), English (United Kingdom) and the empty app override were restored. [Locale observations](../artifacts/ui-flow-qa/locale-device.json) |

## Build and runtime evidence

The Play Release AAB built at 85,499,624 bytes. The independent dual-ABI Release APK built at 87,661,476 bytes. The isolated Release APK is 44,910,645 bytes, signed with the same certificate as the previously installed test package. Its SHA-256 is `93dec8fafecec7626efac46d13043ddab6bec67e071932a0c3755eaa4a4c7d39`. AAPT found the same 21 packaged permissions in the original APK and this Release. [Play build](../artifacts/ui-flow-qa/play-build.json) · [Independent build](../artifacts/ui-flow-qa/standalone-build.json) · [Signed test APK](../artifacts/ui-flow-qa/Launcher-Test-2.0.7-60.apk) · [Packaged permissions and signing certificate](../artifacts/ui-flow-qa/packaged-permissions.json)

After reboot and the physical lock test, a second SHA-256 check matched the installed and local APKs. The first-install timestamp stayed at 18:26:29. Android's default Home resolver still selected the original Play installation. The post-reboot crash buffer contained zero AndroidRuntime crashes attributed to the test package. [Post-reboot package check](../artifacts/ui-flow-qa/post-reboot-package.json)

The temporary Studio Player fixture was removed. The original screen timeout (120 seconds), rotation policy, system languages, app language, wallpaper, notification access and Android accessibility service selection were preserved or restored. When the Galaxy was unlocked, the isolated app's own lock toggle was restored to Off. Supplementary Release measurements on build 926192b recorded first-frame costs of 13.98–30.16 ms across four process-cold openings (median 22.79 ms), and 6.42 and 6.21 ms in two warm openings. A further automated warm swipe failed the drawer-open check. [Release samples](../artifacts/ui-flow-qa/drawer-release-before-centered-menu.json) Cold and warm comparisons on matched Debug builds are recorded above. [Device restoration](../artifacts/ui-flow-qa/restoration.json) · [Restored gesture setting](../artifacts/ui-flow-qa/glass-gesture-restored.txt)

The isolated Release started successfully, and Android recorded 2,812 ms for the measured activity launch. During repeated system-wide language changes, Android's low-memory killer terminated multiple processes, including the installed Play launcher, the UI automation service and the test launcher. Android recorded nine low-memory exits for the test launcher during that period. A foreground memory snapshot measured 202,406 KiB PSS. A source audit found an activity-scoped 128-entry icon cache with two workers and a 680 px cap on each scene's glass texture. The audit found no retained-activity path that explains the device-wide pressure. [Process exit reasons](../artifacts/ui-flow-qa/process-exits-before-reboot.json) · [Foreground memory snapshot](../artifacts/ui-flow-qa/foreground-memory.txt)

## Limits of physical coverage

- The Galaxy had one preferred clock application. Multiple-handler selection and the missing-app message were checked in the implementation. They require different installed handlers to exercise on a phone.
- The isolated launcher shared the phone with the user's default Play launcher. Private Space requires the default Home role, and the device supplied no managed work profile for tests. Shared tile and profile actions were preserved in code. The independent accessibility overlay was compiled and the in-app notification surfaces were exercised on the phone.
- Google Keep reached its provider-owned setup screen. Testing ended before any account or personal note selection. The two scrolling collections were real widgets hosted across an application boundary and populated with synthetic data. The exact reported provider was unavailable in the Galaxy's accessible widget picker.
- English, Spanish and Swedish resource keys, plural forms, and formatting placeholders passed the automated audit. Device checks rendered representative controls and dates. The corrected Spanish Memory and Storage detail navigation was source-verified. Wear and watch-face translations were verified as resources.
- The newly restored Play lock service requires a declaration, demonstration and review before public submission. Both production editions were built locally. The Galaxy received only the isolated test APK.

## Files in this change

The directory column is relative to the repository root. The inventory includes the glass changes carried into this branch.

| Change | Directory | Files |
| --- | --- | --- |
| Created | `docs` | `UI-FLOW-IMPLEMENTATION.md` |
| Created | `src/Launcher` | `MainActivity.DrawerLayouts.cs` |
| Created | `src/Launcher.Core` | `LauncherLanguages.cs` |
| Created | `src/Launcher.WatchFace/res/values-es` | `strings.xml` |
| Created | `src/Launcher.WatchFace/res/values-sv` | `strings.xml` |
| Created | `src/Launcher.Wear/Resources/values-sv` | `strings.xml` |
| Created | `src/Launcher/Resources/values` | `drawer_layout_strings.xml`, `home_interaction_strings.xml`, `interface_strings.xml`, `notification_filter_strings.xml` |
| Created | `src/Launcher/Resources/values-es` | `drawer_layout_strings.xml`, `home_interaction_strings.xml`, `interface_strings.xml`, `notification_filter_strings.xml` |
| Created | `src/Launcher/Resources/values-sv` | `drawer_layout_strings.xml`, `home_interaction_strings.xml`, `home_volume_strings.xml`, `interface_strings.xml`, `notification_filter_strings.xml`, `strings.xml`, `ui_strings.xml` |
| Created | `src/Launcher/Resources/xml` | `screen_lock_service.xml` |
| Created | `src/Launcher/UI` | `NotificationReplyCard.cs` |
| Created | `tests` | `check_locales.py` |
| Created | `tools` | `drawer_acceptance.py`, `test_device_locales.py`, `ui_drawer_frame_benchmark.py`, `ui_home_checks.py`, `ui_notification_checks.py`, `ui_widget_scroll_checks.py` |
| Created | `tools/UiFixture` | `GestureProbeActivity.cs`, `NotificationChecks.cs`, `WidgetChecks.cs` |
| Created | `tools/UiFixture/Resources/layout` | `qa_widget_grid.xml`, `qa_widget_item.xml`, `qa_widget_list.xml` |
| Created | `tools/UiFixture/Resources/xml` | `qa_grid_info.xml`, `qa_list_info.xml` |
| Created | `tools/locale-test` | `DeviceLocales.java` |
| Modified | `.` | `README.md` |
| Modified | `docs` | `GOOGLE-PLAY.md` |
| Modified | `src/Launcher` | `AndroidManifest.Play.xml`, `AndroidManifest.xml`, `MainActivity.AccentPicker.cs`, `MainActivity.AppDashboard.cs`, `MainActivity.AppLayers.cs`, `MainActivity.AppSearch.cs`, `MainActivity.AppSecurity.cs`, `MainActivity.Capture.cs`, `MainActivity.Commands.cs`, `MainActivity.ConversationFilters.cs`, `MainActivity.DownloadSearch.cs`, `MainActivity.DrawerPages.cs`, `MainActivity.Feeds.cs`, `MainActivity.GestureSetup.cs`, `MainActivity.Grayscale.cs`, `MainActivity.Haptics.cs`, `MainActivity.HomeSettings.cs`, `MainActivity.HomeSurface.cs`, `MainActivity.HomeVolume.cs`, `MainActivity.ImageSearch.cs`, `MainActivity.KokoroModel.cs`, `MainActivity.LayerMotion.cs`, `MainActivity.MessageHistory.cs`, `MainActivity.NativeIntegration.cs`, `MainActivity.Notifications.cs`, `MainActivity.PageTransitions.cs`, `MainActivity.People.cs`, `MainActivity.PlayEdition.cs`, `MainActivity.QuickPanel.cs`, `MainActivity.Resources.cs`, `MainActivity.Root.cs`, `MainActivity.Settings.cs`, `MainActivity.Speech.cs`, `MainActivity.SystemPanel.cs`, `MainActivity.Tasks.cs`, `MainActivity.Tiles.cs`, `MainActivity.TouchGlow.cs`, `MainActivity.Updates.cs`, `MainActivity.Visuals.cs`, `MainActivity.Weather.cs`, `MainActivity.Workspace.cs`, `MainActivity.cs`, `UiText.cs` |
| Modified | `src/Launcher.Core` | `LauncherState.cs` |
| Modified | `src/Launcher.Wear` | `AccentComplicationService.cs`, `RollServices.cs` |
| Modified | `src/Launcher.Wear/Resources/values` | `strings.xml` |
| Modified | `src/Launcher.Wear/Resources/values-es` | `strings.xml` |
| Modified | `src/Launcher/Resources/values` | `home_volume_strings.xml`, `strings.xml`, `styles.xml` |
| Modified | `src/Launcher/Resources/values-es` | `home_volume_strings.xml`, `strings.xml` |
| Modified | `src/Launcher/Resources/xml` | `launcher_locales.xml` |
| Modified | `src/Launcher/Services` | `AppCatalog.cs`, `BuiltinIcons.cs`, `ConversationService.cs`, `DirectDownloadService.cs`, `DownloadRequest.cs`, `FeedReader.cs`, `IconPacks.cs`, `MainActivity.ScreenLockGesture.cs`, `PhoneResources.cs`, `SharedStorage.cs`, `SystemPanelService.cs`, `UsageProfile.cs` |
| Modified | `src/Launcher/Services/ImageSearch` | `ImageSearchService.cs`, `PhotoSearchPack.cs` |
| Modified | `src/Launcher/Services/Speech` | `KokoroModelInstaller.cs`, `KokoroReaderDialog.cs`, `NotificationWhispers.cs`, `TimerSpeechNotifier.cs` |
| Modified | `src/Launcher/UI` | `AccentGlowDrawable.cs`, `GestureListeners.cs`, `LiquidGlass.cs`, `TodayScrollView.cs` |
| Modified | `tests/Launcher.Core.Tests` | `Program.cs` |
| Modified | `tools/UiFixture` | `AndroidManifest.xml`, `UiFixture.csproj` |


### Wallpaper, material and typography follow-up

| Change | Directory | Files |
| --- | --- | --- |
| Created | `src/Launcher` | `MainActivity.Background.cs`, `MainActivity.SheetGlass.cs`, `MainActivity.WallpaperPicker.cs`, `MainActivity.WallpaperPreview.cs` |
| Created | `src/Launcher/Java/com/kevlog/launcher/glass` | `GlassInk.java`, `GlassObserver.java` |
| Created | `src/Launcher/Resources/values` | `wallpaper_preview.xml`, `wallpaper_preview_ids.xml`, `wallpaper_strings.xml` |
| Created | `src/Launcher/Resources/values-es` | `wallpaper_preview.xml`, `wallpaper_strings.xml` |
| Created | `src/Launcher/Resources/values-sv` | `wallpaper_preview.xml`, `wallpaper_strings.xml` |
| Created | `src/Launcher/Services` | `LauncherBackgroundPhoto.cs` |
| Created | `src/Launcher/UI` | `GlassPhotoFilter.cs`, `LauncherWallpaperDrawable.cs`, `WallpaperCropView.cs` |
| Modified | `src/Launcher` | `Launcher.csproj`, `MainActivity.AddCards.cs`, `MainActivity.AppDashboard.cs`, `MainActivity.AppLayers.cs`, `MainActivity.AppSearch.cs`, `MainActivity.AutomaticTheme.cs`, `MainActivity.Battery.cs`, `MainActivity.DrawerIcons.cs`, `MainActivity.DrawerLayouts.cs`, `MainActivity.DrawerPages.cs`, `MainActivity.FileSearch.cs`, `MainActivity.Grayscale.cs`, `MainActivity.Haptics.cs`, `MainActivity.HomeSettings.cs`, `MainActivity.HomeSurface.cs`, `MainActivity.IconPacks.cs`, `MainActivity.IconSize.cs`, `MainActivity.LayerMotion.cs`, `MainActivity.LayoutEditor.cs`, `MainActivity.Notifications.cs`, `MainActivity.PermissionSetup.cs`, `MainActivity.PlayUpdates.cs`, `MainActivity.PlaybackCard.cs`, `MainActivity.QuickPanel.cs`, `MainActivity.Root.cs`, `MainActivity.Settings.cs`, `MainActivity.SettingsNavigation.cs`, `MainActivity.Tiles.cs`, `MainActivity.Updates.cs`, `MainActivity.Visuals.cs`, `MainActivity.WatchFaceUpdates.cs`, `MainActivity.cs` |
| Modified | `src/Launcher.Core` | `LauncherState.cs` |
| Modified | `src/Launcher/Services` | `DepthMotionMonitor.cs`, `SystemPanelService.cs` |
| Modified | `src/Launcher/UI` | `BatteryView.cs`, `HistoryChart.cs`, `LiquidGlass.cs`, `ResourceDonutView.cs` |
| Modified | `tests` | `check_glass_optics.py` |
| Modified | `tests/Launcher.Core.Tests` | `Program.cs` |
