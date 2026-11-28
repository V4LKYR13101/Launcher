"""Exercise Home controls on the isolated English-language Galaxy test install."""
import argparse
import re
import subprocess
import time
import xml.etree.ElementTree as ET

PACKAGE = "com.kevlog.launcher.volumeqa"
COMPONENT = f"{PACKAGE}/com.launcher.home.MainActivity"
CLOCK = "Open clock app. Touch and hold to customise the clock."


def main():
    parser = argparse.ArgumentParser(description=__doc__)
    parser.add_argument("--serial", required=True)
    parser.add_argument("check", choices=["clock", "clock-launch", "volume", "appearance", "gesture-setup", "gesture-off", "lock-disabled", "lock"])
    parser.add_argument("--manual-theme", choices=["Dark", "Light"], help="Original manually selected theme, required for appearance checks.")
    args = parser.parse_args()

    def shell(command):
        return subprocess.check_output(["adb", "-s", args.serial, "shell", command],
                                       encoding="utf-8", errors="replace", timeout=30)

    def tree():
        for _ in range(3):
            raw = shell('f=$(mktemp /data/local/tmp/launcher-home.XXXXXXXX); '
                        'uiautomator dump "$f" >/dev/null && cat "$f"; rm -f "$f"')
            if "<hierarchy" in raw:
                return list(ET.fromstring(raw[raw.index("<?xml"):raw.index("</hierarchy>")+12]).iter("node"))
        raise RuntimeError("Android did not return a UI tree")

    def find(label, scroll=False, nodes=None):
        for _ in range(6 if scroll else 1):
            current = nodes if nodes is not None else tree()
            if not any(n.get("package") == PACKAGE for n in current):
                raise RuntimeError("Test launcher is not in the foreground")
            matches = [n for n in current if n.get("package") == PACKAGE and
                       label in ((n.get("content-desc") or "").removesuffix(", selected"),
                                 (n.get("text") or "").removesuffix("   ✓"))]
            if matches:
                return matches[0]
            if scroll:
                shell(f"input swipe {width//2} {int(height*.78)} {width//2} {int(height*.42)} 340")
        raise RuntimeError(f"Missing control {label}")

    def bounds(n):
        return list(map(int, re.findall(r"-?\d+", n.get("bounds"))))

    def act(node, hold=False):
        l, t, r, b = bounds(node)
        x, y = (l+r)//2, (t+b)//2
        shell(f"input swipe {x} {y} {x} {y} 700" if hold else f"input tap {x} {y}")

    def home():
        shell(f"am start -W --user 0 -a android.intent.action.MAIN -c android.intent.category.HOME -n {COMPONENT}")
        find("Volume")

    def clock_settings():
        home()
        act(find(CLOCK), hold=True)
        try:
            return find("Show home screen clock")
        except RuntimeError:
            shell(f"input swipe {width//2} {int(height*.58)} {width//2} {int(height*.88)} 330")
            return find("Show home screen clock")

    def selected_choice():
        for n in tree():
            if n.get("selected") == "true" and n.get("clickable") == "true":
                return n.get("content-desc", "").removesuffix(", selected") or n.get("text", "").strip(" ✓")
        raise RuntimeError("The selected choice is missing")

    def preview_clock_height():
        label = next(n for n in tree() if n.get("package") == PACKAGE and
                     re.fullmatch(r"\d{2}:\d{2}", n.get("text", "")))
        _, top, _, bottom = bounds(label)
        return bottom - top

    def settings():
        home()
        shell(f"input swipe {int(width*.8)} {int(height*.32)} {int(width*.16)} {int(height*.32)} 330")
        act(find("Launcher Settings"))

    def quick_controls():
        home()
        x, y = int(width*.23), int(height*.64)
        shell(f"input swipe {x} {y} {x} {y} 750")

    def done_button():
        for _ in range(5):
            nodes = tree()
            found = next((n for n in nodes if n.get("package") == PACKAGE and "Done" in (n.get("text"), n.get("content-desc"))), None)
            if found is not None:
                return found
            scroll = next(n for n in nodes if n.get("package") == PACKAGE and n.get("class") == "android.widget.ScrollView")
            left, top, right, bottom = bounds(scroll)
            # Drag in the card's gutter to avoid changing any system audio stream.
            x = left + max(3, int((right-left)*.025))
            shell(f"input swipe {x} {int(top+(bottom-top)*.8)} {x} {int(top+(bottom-top)*.25)} 350")
        raise RuntimeError("Could not reach Done in the volume dialog")

    orientation = shell("dumpsys window displays | grep -m1 -E 'cur=[0-9]+x[0-9]+' || true")
    sizes = re.findall(r"cur=(\d+)x(\d+)", orientation) or re.findall(r"(\d+)x(\d+)", shell("wm size"))
    width, height = map(int, sizes[-1])
    home()
    if args.check == "volume":
        act(find("Volume"))
        nodes = tree()
        for label in ("Media", "Call", "Ring", "Notifications", "Alarm"):
            if not any(label in (n.get("content-desc") or "") or n.get("text") == label for n in nodes):
                raise RuntimeError(f"Missing volume control {label}")
        act(done_button())
        find("Volume")
        print("Five system streams appeared and Done returned to Home.")
    elif args.check == "appearance":
        from io import BytesIO
        from PIL import Image
        if args.manual_theme is None:
            raise RuntimeError("Verify the original manual theme before exercising the appearance settings")

        def sample_accent():
            home()
            act(find("Volume"))
            done = done_button()
            left, top, right, bottom = bounds(done)
            png = subprocess.check_output(["adb", "-s", args.serial, "exec-out", "screencap", "-p"], timeout=25)
            with Image.open(BytesIO(png)) as source:
                pixel = source.convert("RGB").getpixel((int(left+(right-left)*.19), (top+bottom)//2))
            act(done)
            return pixel

        def swatches():
            quick_controls()
            act(find("Accent", scroll=True))
            return tree()

        def theme(name):
            quick_controls()
            act(find(name, scroll=True))

        def swatch(name):
            nodes = swatches()
            act(find(name, nodes=nodes))
            shell("input keyevent KEYCODE_BACK")

        initial = sample_accent()
        nodes = swatches()
        prior = next(n.get("content-desc") for n in nodes if n.get("selected") == "true" and n.get("content-desc"))
        alternate = "Sky" if prior != "Sky" else "Acid yellow"
        shell("input keyevent KEYCODE_BACK")
        try:
            swatch(alternate)
            alternate_colour = sample_accent()
            assert max(abs(a-b) for a,b in zip(initial, alternate_colour)) > 35
            theme("Light" if args.manual_theme == "Dark" else "Dark")
            other_theme = sample_accent()
            assert other_theme != alternate_colour
        finally:
            theme(args.manual_theme)
            swatch(prior)
        assert sample_accent() == initial
        print(f"Volume Done fill RGB: initial {initial}, changed accent {alternate_colour}, other theme {other_theme}. Restored.")
    elif args.check in ("clock-launch", "clock"):
        resolved = shell("cmd package resolve-activity --brief --user 0 -a android.intent.action.SHOW_ALARMS").splitlines()[-1].split("/")[0]
        act(find(CLOCK))
        time.sleep(.5)
        if resolved not in shell("dumpsys activity activities | grep -m1 -E 'mResumedActivity|topResumedActivity' || true"):
            if resolved not in shell("dumpsys window | grep -m1 mCurrentFocus"):
                raise RuntimeError("Android did not bring its preferred alarm app to the front")
        print("Clock opened " + resolved, flush=True)
        if args.check == "clock-launch":
            home()
            return
        toggle = clock_settings()
        assert toggle.get("checked") == "true"
        for key, options in (("Home clock font", ("Serif", "Monospace")), ("Home clock size", ("115%", "85%")),
                             ("Home clock weight", ("Bold", "Regular"))):
            old_height = preview_clock_height() if key == "Home clock size" else None
            act(find(key, scroll=True))
            prior = selected_choice()
            destination = next(value for value in options if value != prior)
            act(find(destination))
            try:
                if old_height is not None:
                    assert preview_clock_height() != old_height, "Preview clock did not resize"
                act(find(key, scroll=True))
                assert selected_choice() == destination
            finally:
                act(find(prior))
            print(key + " updated and its original selection was restored.", flush=True)
        toggle = clock_settings()
        act(find("Clock alignment"))
        restored = selected_choice()
        side = "Left" if restored != "Left" else "Right"
        if restored not in ("Left","Center","Right"):
            raise RuntimeError("Could not identify the original clock alignment")
        try:
            act(find(side))
            home()
            l, _, r, _ = bounds(find(CLOCK))
            assert (l+r)/2 < width*.4 if side == "Left" else (l+r)/2 > width*.6
            toggle = clock_settings()
            act(toggle)
            home()
            assert not any(n.get("content-desc") == CLOCK for n in tree())
        finally:
            # Home settings are also reachable when the clock itself is hidden.
            settings()
            act(find("Appearance", scroll=True))
            act(find("Home screen", scroll=True))
            toggle = find("Show home screen clock")
            if toggle.get("checked") == "false":
                act(toggle)
            act(find("Clock alignment"))
            act(find(restored))
        print("Alignment and visibility changed on Home and were restored.")
    elif args.check in ("gesture-setup", "gesture-off"):
        settings()
        act(find("Screen gestures", scroll=True))
        switch = find("Double-tap to lock screen")
        print("Screen gestures visible, initial toggle " + switch.get("checked"), flush=True)
        if args.check == "gesture-off":
            if switch.get("checked") == "true":
                act(switch)
            assert find("Double-tap to lock screen").get("checked") == "false"
            home()
            print("Restored the original disabled screen-lock gesture.")
            return
        connected = PACKAGE + "/com.launcher.home.SystemPanelService" in shell("settings get secure enabled_accessibility_services")
        if switch.get("checked") == "false":
            act(switch)
        elif not connected:
            act(find("Launcher accessibility"))
        nodes = tree()
        consent = next((n for n in nodes if n.get("package") == PACKAGE and
                        n.get("text") in ("Agree and open Android settings", "Continue to Android settings", "Allow screen locking")), None)
        if consent is not None:
            act(consent)
        if not connected:
            assert any(n.get("package") == "com.android.settings" for n in tree()), "Android accessibility settings did not open"
            print("Android accessibility consent screen opened.")
    elif args.check == "lock-disabled":
        settings()
        act(find("Screen gestures", scroll=True))
        if find("Double-tap to lock screen").get("checked") != "false":
            raise RuntimeError("The opt-in must be disabled for the negative lock check")
        home()
        x, y = int(width*.23), int(height*.64)
        shell(f"input tap {x} {y}; input tap {x} {y}; sleep 0.5")
        assert "showing=false" in shell("dumpsys window policy | grep -m1 showing=")
        print("Double-tapping empty Home with lock disabled left the device unlocked.")
    else:
        if PACKAGE + "/com.launcher.home.SystemPanelService" not in shell("settings get secure enabled_accessibility_services"):
            raise RuntimeError("Enable the test launcher's screen lock service in Android accessibility settings")
        x, y = int(width*.23), int(height*.64)
        shell(f"input tap {x} {y}; input tap {x} {y}")
        for _ in range(8):
            policy = shell("dumpsys window policy | grep -m1 showing=")
            sleep = shell("dumpsys power | grep -m1 mWakefulness=")
            if "showing=true" in policy and ("Dozing" in sleep or "Asleep" in sleep):
                print("Physical double-tap locked the screen. Android keyguard is showing.")
                return
            time.sleep(.3)
        raise RuntimeError("Android did not lock after a background double tap")


if __name__ == "__main__":
    main()
