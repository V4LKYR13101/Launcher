# Launcher on Google Play

The default phone build produces an Android App Bundle for `com.kevlog.launcher`. The separately distributed Kevlog APK has package `com.launcher.home`; build it with `-p:LauncherDistribution=Kevlog` or use the existing Kevlog release script. A package rename is a new install, not an upgrade. Test exporting a layout from Kevlog and restoring it in the Play app before advertising that migration.

## Internal testing

1. Build the Release bundle, signed with the Play upload key. Keep signing material and passwords outside the repository.
2. Verify the bundle identity and confirm that its base manifest has no accessibility service or `BIND_ACCESSIBILITY_SERVICE` declaration. On a clean install, complete onboarding and check that no screen lock permission or disclosure appears.
3. Upload the signed bundle to **Internal testing** for this app in Play Console. Use the tester opt-in link to test the Play-installed build. A new personal account also needs a separate eligible closed test before applying for production.
4. Check home role, app drawers, backup/restore, English, Spanish and Swedish, the Android file picker, direct downloads, notification onboarding, and native Google Discover plus fallback. Test Discover on a Google-equipped device.

## Wear OS and Launcher Roll

Run `tools/Build-LauncherWearPlay.ps1` on the signing workstation to produce the two Play-ready bundles in `artifacts/play/wear`.

- **Launcher for Wear OS** uses `com.kevlog.launcher`, the mobile app’s package. Upload it to the **Wear OS only** testing track of the existing Launcher listing. Wear OS version codes start at 10001 to keep them distinct from mobile version codes. Both device builds use the same Play App Signing identity.
- **Launcher Roll** is a standalone, resource-only Watch Face Format bundle under `com.kevlog.launcher.roll`. Upload it to the separate Launcher Roll listing’s Wear OS track. The face works by itself and can use the accent and activity complications from Launcher for Wear OS when installed.
- Install the phone and watch builds from their Play test tracks on a paired device. Verify accent changes, optional activity, and selecting the face with and without the companion. Verify the face’s time format, Daily and Pure layouts, date options, and always-on rendering on the watch. Add current Wear screenshots and the face’s watch-face tag before submitting.
- The independent Kevlog releases use the existing watch setup and Watch Face Push installer. Their build commands and package identities remain in the [Launcher Roll README](../src/Launcher.WatchFace/README.md).

## Listing draft

- Short description: A clean Android home screen with app drawers, search, notes and timers.
- Initial release notes: Try a custom home layout, app drawers, quick search, Today cards, notes and timers. Launcher supports English, Spanish and Swedish.
- Use real app screenshots and the Launcher icon. Review the complete data flows before publishing the privacy policy and submitting Data Safety; the in-app copy is a starting point, not a completed declaration.
