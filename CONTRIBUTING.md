# Contributing to Launcher

Search the [issue tracker](https://github.com/V4LKYR13101/Launcher/issues) before opening a [bug report, feature proposal, or translation issue](https://github.com/V4LKYR13101/Launcher/issues/new/choose). Changes that affect home gestures, permissions, saved layouts, or watch sync benefit from agreeing on the expected behavior in the issue first.

## Claim work

Comment `/take` or `I'll take it` by itself on an open, unassigned issue. Wait for the bot to confirm the assignment before starting. Each contributor can have one assigned open issue at a time. Comment `/release` on your issue to remove your assignment, or close it through your merged pull request with `Fixes #123`. A maintainer can help if an existing assignment needs attention.

In a fork, branch from `master`, keep the change focused, and open a pull request into `master`. Explain how you tested the affected feature. Include device model, Android or Wear OS version, and before/after screenshots for visual changes when possible. Remove personal information from screenshots and logs.

## Test the phone launcher

Use the .NET SDK pinned in [global.json](global.json), the .NET Android workload, Android SDK platform 37 and build-tools 37.0.0, and JDK 21.

```powershell
dotnet workload install android
dotnet run --project tests/Launcher.Core.Tests -c Release
pwsh -File tools/Build-LauncherContributor.ps1
```

The contributor APK uses `com.kevlog.launcher.contrib` and a development signature. It can be installed alongside the Play and Kevlog apps without updating either one. Its app data starts separately. It uses the phone Play feature set. Wear sync requires a matching app identity and signing on both devices, so use the existing testing tracks to test sync.

The **Validate Launcher** check is designed to run these checks and store a downloadable **Launcher-contributor-debug** artifact on the GitHub Actions run. GitHub may require a maintainer to approve a first-time fork run. A runner can generate a fresh development key, so updating a contributor APK from another run can require removing the previous contributor install and its test data.

## Translate

Start from the English XML in [src/Launcher/Resources/values](src/Launcher/Resources/values). Keep resource identifiers, placeholders such as `{0}`, plural forms and intentional formatting. For a new locale, see the [language setup](README.md#language). Show the translated screens or identify which ones you checked and where English fallback remains.

## Maintainer merge policy

The GitHub Actions workflow **Validate Launcher** produces the **validate** job, displayed as **Validate Launcher / validate** on pull requests. The `pull_request` trigger covers forks targeting `master`. Fork runs use a read-only token and no release credentials. GitHub applies the repository's first-time contributor approval setting.

After enabling the reviewed workflow, verify a successful hosted PR run and its contributor APK before making **validate** required. In repository Settings, create an active branch ruleset targeting `master`. Require a pull request before merging and require the successful **validate** check from GitHub Actions. Block force pushes and deletions and leave auto-merge off.

With one maintainer, keep the required approval count at zero and keep write access with the maintainer. The maintainer makes each merge decision manually. Mandatory approvals would block the maintainer's own pull requests. If a second reviewer is available and required reviews are desired later, revisit that setting together.

## Maintainer release builds

See [Release builds](docs/RELEASE-BUILDS.md) for manual signed APK and AAB packaging and artifact verification.
