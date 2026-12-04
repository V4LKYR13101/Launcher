"""Verify the physical QA launcher's displayed languages and restore its original override."""
import argparse
import os
import re
import shutil
import subprocess
import tempfile
import time
import uuid
import xml.etree.ElementTree as ET
from pathlib import Path

PACKAGE = "com.kevlog.launcher.volumeqa"
COMPONENT = PACKAGE + "/com.launcher.home.MainActivity"
RESOURCES = Path(__file__).resolve().parents[1] / "src/Launcher/Resources"
HOME_KEYS = ("ui_volume", "ui_screen_brightness", "ui_open_app_drawer", "ui_settings", "ui_all_apps", "ui_app_drawer", "ui_search", "ui_today",
             "ui_quick_panel", "ui_apps", "ui_notifications")


def home_labels():
    labels = {}
    for tag, folder in (("en", "values"), ("es", "values-es"), ("it", "values-it"), ("sv", "values-sv")):
        tree = ET.parse(RESOURCES / folder / "ui_strings.xml")
        labels[tag] = {item.text.strip('"') for item in tree.getroot() if item.get("name") in HOME_KEYS}
    return {tag: words - set.union(*(labels[k] for k in labels if k != tag)) for tag, words in labels.items()}


def build_locale_helper(output):
    sdk = Path(os.environ["ANDROID_HOME"])
    android = sdk / "platforms/android-37/android.jar"
    javac = shutil.which("javac")
    if not javac:
        raise RuntimeError("A JDK with javac is required for system language testing")
    source = Path(__file__).parent / "locale-test/DeviceLocales.java"
    subprocess.run([javac, "--release", "8", "-cp", android, "-d", output, source], check=True)
    d8 = sdk / "build-tools/37.0.0" / ("d8.bat" if os.name == "nt" else "d8")
    env = dict(os.environ, JAVA_HOME=str(Path(javac).resolve().parents[1]))
    payload = output / "locale.jar"
    subprocess.run([d8, "--min-api", "33", "--lib", android, "--output", payload,
                    output / "DeviceLocales.class"], env=env, check=True)
    return payload


def main():
    parser = argparse.ArgumentParser(description=__doc__)
    parser.add_argument("--serial", required=True)
    parser.add_argument("--system-switch", action="store_true",
                        help="Also change Android's actual system language temporarily, then restore the full list.")
    parser.add_argument("--system-only", action="store_true",
                        help="Run the actual system language checks without repeating the per-app matrix.")
    parser.add_argument("--today-resources", action="store_true",
                        help="Also open the Spanish Today memory and storage detail sheets when the card is visible.")
    args = parser.parse_args()
    adb = ["adb", "-s", args.serial]

    def shell(*command):
        return subprocess.check_output([*adb, "shell", *command], encoding="utf-8", errors="replace", timeout=30).strip()

    def override():
        value = shell("cmd", "locale", "get-app-locales", PACKAGE)
        match = re.search(r"are \[([A-Za-z0-9,_ \-]*)\]\s*$", value)
        if not match:
            raise RuntimeError("Cannot read the original per-app language list. " + value)
        return match[1].replace("_", "-").replace(" ", "")

    def apply(tags):
        shell("cmd", "locale", "set-app-locales", PACKAGE, *(["--locales", tags] if tags else []))
        if override().casefold() != tags.casefold():
            raise RuntimeError("Android did not apply the requested per-app language list")

    def launch():
        shell("am", "start", "-W", "-a", "android.intent.action.MAIN", "-c", "android.intent.category.HOME", "-n", COMPONENT)

    words = home_labels()
    verified_cards = set()

    def hierarchy():
        xml = shell('f=$(mktemp /data/local/tmp/launcher-locale.XXXXXXXX); '
                    'uiautomator dump --compressed "$f" >/dev/null && cat "$f"; rm -f "$f"')
        start, end = xml.find("<hierarchy"), xml.rfind("</hierarchy>")
        if start < 0 or end < 0:
            return []
        root = ET.fromstring(xml[start:end + len("</hierarchy>")])
        return [node for node in root.iter("node") if node.get("package") == PACKAGE]

    def labels(nodes):
        return {node.get(attr, "") for node in nodes for attr in ("text", "content-desc")}

    def tap(node):
        left, top, right, bottom = map(int, re.findall(r"-?\d+", node.attrib["bounds"]))
        shell("input", "tap", str((left + right) // 2), str((top + bottom) // 2))

    def verify_volume_card(tag, nodes):
        folder = RESOURCES / ("values" if tag == "en" else "values-" + tag)
        volume = ET.parse(folder / "ui_strings.xml").find("*[@name='ui_volume']").text.strip('"')
        button = next((node for node in nodes if node.get("content-desc") == volume and node.get("clickable") == "true"), None)
        if button is None:
            return []
        tap(button)
        expected_keys = {"ui_home_volume_output", "ui_home_volume_media", "ui_home_volume_call",
                         "ui_home_volume_ring", "ui_home_volume_alarm"}
        expected = {node.text.strip('"') for node in ET.parse(folder / "home_volume_strings.xml").getroot()
                    if node.get("name") in expected_keys}
        try:
            for _ in range(3):
                present = expected & labels(hierarchy())
                if len(present) >= 3:
                    verified_cards.add(tag)
                    return sorted(present)
            raise RuntimeError(f"The {tag} volume card did not expose three localised labels")
        finally:
            shell("input", "keyevent", "KEYCODE_BACK")

    def verify(tag, check_card=True):
        launch()
        for _ in range(4):
            nodes = hierarchy()
            found = sorted(labels(nodes) & words[tag])
            if found:
                if check_card and tag not in verified_cards:
                    found.extend(verify_volume_card(tag, nodes))
                return found
            time.sleep(0.6)
        raise RuntimeError(f"No recognisable {tag} home control in the QA package's UI")

    def spanish_resources():
        apply("es")
        verify("es", check_card=False)
        sizes = re.findall(r"(\d+)x(\d+)", shell("wm", "size"))
        width, height = map(int, sizes[-1])
        shell("input", "swipe", str(width // 4), str(height // 2), str(width * 4 // 5), str(height // 2), "350")
        before = None
        scrolled = 0
        try:
            while scrolled <= 6:
                nodes = hierarchy()
                current = labels(nodes)
                if {"Memoria", "Almacenamiento"}.issubset(current):
                    for heading, detail in (("Memoria", "Total del sistema"), ("Almacenamiento", "Total del volumen de datos")):
                        button = next(node for node in hierarchy() if node.get("text") == heading)
                        tap(button)
                        if detail not in labels(hierarchy()):
                            raise RuntimeError(f"The Spanish {heading} card did not open its own details")
                        print("Spanish Today:", heading, "=>", detail)
                        shell("input", "keyevent", "KEYCODE_BACK")
                    return
                if current == before or scrolled == 6:
                    print("Spanish Today: resource card not visible in current configuration")
                    return
                before = current
                shell("input", "swipe", str(width // 2), str(height * 4 // 5), str(width // 2), str(height * 2 // 5), "350")
                scrolled += 1
        finally:
            launch()

    if not shell("pm", "path", PACKAGE).startswith("package:"):
        raise RuntimeError("The QA package must be installed")
    original = override()
    configured = shell("settings", "get", "system", "system_locales")
    if configured in ("null", ""):
        raise RuntimeError("Cannot determine the system preference list to verify Follow system.")
    device_tags = configured.replace("_", "-").split(",")
    system_tag = next((t.split("-")[0] for t in device_tags if t.split("-")[0] in words), "en")
    print("Android system preferences:", configured)
    try:
        if args.system_only:
            apply("")
        else:
            for target, expected in (("en", "en"), ("es", "es"), ("it-IT", "it"), ("it-CH", "it"), ("sv-SE", "sv"), ("sv-FI", "sv"),
                                     ("fr-FR,sv-FI", "sv"), ("", system_tag)):
                apply(target)
                evidence = verify(expected)
                print(target or "Follow system", "=>", expected, "|", ", ".join(evidence))
        if args.system_switch or args.system_only:
            with tempfile.TemporaryDirectory(prefix="launcher-system-locale-") as temp:
                payload = build_locale_helper(Path(temp))
                remote = "/data/local/tmp/launcher-locale-" + uuid.uuid4().hex + ".jar"
                subprocess.run([*adb, "push", payload, remote], check=True, timeout=30)

                def system(tags=None):
                    arguments = ["env", "CLASSPATH=" + remote, "app_process", "/system/bin", "DeviceLocales"]
                    output = shell(*arguments, *([tags] if tags else []))
                    match = re.search(r"^locales=([A-Za-z0-9,-]+)$", output, re.M)
                    if not match:
                        raise RuntimeError("Could not verify Android's active locale list: " + output)
                    return match[1]

                try:
                    if system() != configured or system(configured) != configured:
                        raise RuntimeError("Cannot confirm an exact read/write round trip for the original list")
                    try:
                        for tags, expected in (("sv-FI," + configured, "sv"), ("es-ES," + configured, "es"), ("it-IT," + configured, "it")):
                            requested = ",".join(dict.fromkeys(tags.split(",")))
                            if system(requested) != requested or override():
                                raise RuntimeError("Could not verify system language or Follow system")
                            evidence = verify(expected, check_card=False)
                            print("Actual Android system", requested, "=>", expected, "|", ", ".join(evidence))
                    finally:
                        if system(configured) != configured:
                            raise RuntimeError("Could not restore Android's original system language list")
                        print("Restored Android system preferences:", configured)
                finally:
                    shell("rm", "-f", remote)
        if args.today_resources:
            spanish_resources()
    finally:
        apply(original)
        launch()
        if shell("settings", "get", "system", "system_locales") != configured:
            raise RuntimeError("The device's system locale changed during the test")
        print("Restored original QA package locale:", original or "Follow system")
    return 0


if __name__ == "__main__":
    raise SystemExit(main())
