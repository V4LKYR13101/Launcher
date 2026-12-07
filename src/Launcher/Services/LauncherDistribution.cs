namespace LauncherApp.Services;

internal static class LauncherDistribution
{
#if LAUNCHER_CONTRIBUTOR
    public const string ActivityLabel = "Launcher (Contributor)";
#elif LAUNCHER_VOLUME_QA
    public const string ActivityLabel = "Launcher Volume Test";
#else
    public const string ActivityLabel = "Launcher";
#endif
#if LAUNCHER_PLAY
    internal static bool IsPlay => true;
#if LAUNCHER_CONTRIBUTOR
    internal const string FileAuthority = "com.kevlog.launcher.contrib.searchfiles";
#elif LAUNCHER_VOLUME_QA
    internal const string FileAuthority = "com.kevlog.launcher.volumeqa.searchfiles";
#else
    internal const string FileAuthority = "com.kevlog.launcher.searchfiles";
#endif
#else
    internal static bool IsPlay => false;
    internal const string FileAuthority = "com.launcher.home.searchfiles";
#endif
}
