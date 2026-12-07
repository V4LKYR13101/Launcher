# Release builds

Use **Actions → Build signed release artifacts → Run workflow** on the canonical Launcher repository's `master` branch. Select one distribution and have the signing environment reviewer approve the run. The workflow uses the versions in the source and records the source revision and SHA-256 checksums with the artifacts. It produces downloadable Actions artifacts for release review. Publishing to GitHub Releases, Kevlog or Google Play is a separate action.

| Input | Signed outputs | Package IDs |
| --- | --- | --- |
| `play` | `Launcher-Phone-Play.aab`, `Launcher-for-Wear-Play.aab`, `Launcher-Roll-Play.aab` | `com.kevlog.launcher` (Phone and Wear), `com.kevlog.launcher.roll` (Roll) |
| `kevlog` | Phone and Wear APKs and their release metadata in separate folders | `com.launcher.home` |
| `roll-apk` | Standalone Watch Face Push Roll APK, checked with the Watch Face Push validator | `com.launcher.home.watchfacepush.roll` |

Play AABs are for upload to the appropriate Play package and form factor. The Kevlog phone and Wear APKs are for their matching devices. The Watch Face Push feed assembly remains a local maintainer step using [Launcher Roll tooling](../src/Launcher.WatchFace/README.md).

## Configure signing environments

A repository administrator first creates the environments listed below. Restrict each environment to the `master` branch, require reviewer approval and prevent self-review. Keep the credentials as environment secrets. After these controls and the corresponding values are in place, set the environment variable `SIGNED_BUILDS_ENABLED` to `true`. GitHub Actions artifacts from a public repository are downloadable by signed-in GitHub users with access to the repository. Use the signing workstation if a build must stay private.

| Environment | Environment secrets | Environment variables |
| --- | --- | --- |
| `launcher-play-signing` | `PLAY_KEY_BASE64` (established Play upload PKCS#12), `KEY_PASSWORD` | `KEY_ALIAS`, `CERT_SHA256` (Play **upload** certificate) |
| `launcher-kevlog-signing` | `KEVLOG_LEGACY_KEY_BASE64`, `KEVLOG_RELEASE_KEY_BASE64`, `KEVLOG_LINEAGE_BASE64`, `KEY_PASSWORD` (established release-key password) | `CERT_SHA256` (current Kevlog release certificate) |
| `launcher-roll-signing` | `ROLL_KEY_BASE64` (established Watch Face Push key), `KEY_PASSWORD` | `KEY_ALIAS`, `CERT_SHA256` (Watch Face Push certificate) |

Use the SHA-256 certificate fingerprint as 64 hexadecimal characters without separators. Match the existing signing identity for each distribution. Keep local credentials in their existing workstation locations. Contributor builds and PR checks need no release credentials.

The same packaging scripts also run locally on the signing workstation:

- [Build-LauncherWearPlay.ps1](../tools/Build-LauncherWearPlay.ps1) packages Wear and Roll by default. Use `-Product All` for the three Play AABs, or `-Product Phone` for only the phone bundle.
- [Build-LauncherRelease.ps1](../tools/Build-LauncherRelease.ps1) builds the lineage-signed Kevlog phone APK. Add `-Wear` for the companion APK.
- [Build-LauncherWatchFace.ps1](../tools/Build-LauncherWatchFace.ps1) builds the standalone Watch Face Push APK and its feed entry.
