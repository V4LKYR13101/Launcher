import android.content.res.Configuration;
import android.os.LocaleList;
import java.lang.reflect.Method;

/** Shell-only QA utility for preserving Android's entire ordered list during a language test. */
public final class DeviceLocales {
    public static void main(String[] args) throws Exception {
        Class<?> manager = Class.forName("android.app.IActivityManager");
        Object service = Class.forName("android.app.ActivityManager").getMethod("getService").invoke(null);
        if (args.length == 1) {
            LocaleList locales = LocaleList.forLanguageTags(args[0]);
            if (locales.isEmpty() || !args[0].equalsIgnoreCase(locales.toLanguageTags()))
                throw new IllegalArgumentException("Invalid locale list");
            Configuration change = new Configuration();
            change.setLocales(locales);
            Configuration.class.getField("userSetLocale").setBoolean(change, true);
            Method update = manager.getMethod("updatePersistentConfigurationWithAttribution",
                    Configuration.class, String.class, String.class);
            update.invoke(service, change, "com.android.shell", null);
        } else if (args.length != 0) {
            throw new IllegalArgumentException("Expected an optional comma-separated locale list");
        }
        Configuration applied = (Configuration) manager.getMethod("getConfiguration").invoke(service);
        System.out.println("locales=" + applied.getLocales().toLanguageTags());
    }
}
