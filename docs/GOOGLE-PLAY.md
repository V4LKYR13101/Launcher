# Launcher on Google Play

The default phone build produces an Android App Bundle for `com.kevlog.launcher`. The separately distributed Kevlog APK has package `com.launcher.home`; build it with `-p:LauncherDistribution=Kevlog` or use the existing Kevlog release script. A package rename is a new install, not an upgrade. Test exporting a layout from Kevlog and restoring it in the Play app before advertising that migration.

## Internal testing

1. Build the Release bundle, signed with the Play upload key. Keep signing material and passwords outside the repository.
2. Verify the bundle identity and manifest. Play includes an optional accessibility service for double-tap screen lock. Its metadata requests no window content or accessibility events. Test its separate disclosure, opt-in and revocation. The Kevlog edition also offers the system panel, grayscale controls and Launcher Roll setup/sync.
3. Upload the signed bundle to **Internal testing** for this app in Play Console. Use the tester opt-in link to test the Play-installed build. A new personal account also needs a separate eligible closed test before applying for production.
4. Check home role, app drawers, backup/restore, English, Spanish and Swedish, the Android file picker, direct downloads, notification onboarding, and native Google Discover plus fallback. Test Discover on a Google-equipped device.

Before submitting a build with screen lock, complete the AccessibilityService declaration and demonstration in Play Console and ensure the store listing accurately describes its use. [Google Play AccessibilityService requirements](https://support.google.com/googleplay/android-developer/answer/10964491?hl=en)

## Listing draft

- Short description: A clean Android home screen with app drawers, search, notes and timers.
- Initial release notes: Try a custom home layout, app drawers, quick search, Today cards, notes and timers. Launcher supports English, Spanish and Swedish. You can enable double-tap to lock in Screen Gestures. This optional feature uses Android's accessibility service to lock the screen at your request.
- Use real app screenshots and the Launcher icon. Review the complete data flows before publishing the privacy policy and submitting Data Safety; the in-app copy is a starting point, not a completed declaration.
