"""Verify actual Android dismissals and RemoteInput using only the isolated launcher and synthetic notifications."""
import argparse
import re
import subprocess
import time
import xml.etree.ElementTree as ET
from pathlib import Path
from functools import cache

PACKAGE = "com.kevlog.launcher.volumeqa"
FIXTURE = "com.launcher.uifixture"
TITLES = {41: "Launcher QA swipe left", 42: "Launcher QA swipe right", 43: "Launcher QA direct reply",
          44: "Launcher QA ongoing", 45: "Launcher QA silent"}
RESOURCES = Path(__file__).resolve().parents[1] / "src" / "Launcher" / "Resources"
parser = argparse.ArgumentParser(description=__doc__)
parser.add_argument("--serial", required=True)
parser.add_argument("--surface", choices=("centre", "quick"), default="centre")
parser.add_argument("--filters", action="store_true", help="Also exercise the quick panel visibility controls.")
parser.add_argument("--filters-only", action="store_true", help="Exercise filtering without repeating the gesture and reply checks.")
parser.add_argument("--rules", nargs="+", choices=("persistent", "silent", "app"), default=("persistent", "silent", "app"))
parser.add_argument("--restart-filter", action="store_true", help="Reopen the isolated process with one filter active.")


def shell(*command):
    return subprocess.check_output(["adb", "-s", args.serial, "shell", *map(str, command)], encoding="utf-8",
                                   errors="replace", timeout=24)


def fixture(operation, ident=0):
    reply = shell("am", "broadcast", "--include-stopped-packages", "-n", FIXTURE + "/.NotificationChecks",
                  "--es", "operation", operation, "--ei", "id", ident)
    match = re.search(r'ids=([\d,]*)\|reply=(True|False)', reply)
    if not match:
        raise RuntimeError("The shell-restricted notification fixture did not respond. Install its test APK first.")
    return {int(i) for i in match[1].split(",") if i}, match[2] == "True"


def android_ids():
    # Filter on-device: no other app's notification key or contents leave the handset.
    raw = shell("cmd notification list | grep -F '|com.launcher.uifixture|' | grep -F '|launcher-notification-test|' || true")
    return {int(m) for m in re.findall(r'\|com\.launcher\.uifixture\|(\d+)\|launcher-notification-test\|', raw)}


def expect_fixture(ids, ack=None):
    for _ in range(8):
        if ack is None:
            active, replied = android_ids(), None
        else:
            active, replied = fixture("status")
        if active == set(ids) and (ack is None or ack == replied):
            return
        time.sleep(.2)
    raise AssertionError(f"Expected fixture IDs {ids}, reply {ack}. Android reported {active}, reply {replied}.")


def tree():
    for _ in range(3):
        raw = shell('f=$(mktemp /data/local/tmp/launcher-notifications.XXXXXXXX); '
                    'uiautomator dump "$f" >/dev/null && cat "$f"; rm -f "$f"')
        if "<?xml" in raw and "</hierarchy>" in raw:
            break
        time.sleep(.4)
    else:
        raise RuntimeError("Android did not return a UI hierarchy")
    root = ET.fromstring(raw[raw.index("<?xml"):raw.index("</hierarchy>") + 12])
    if not any(n.get("package") == PACKAGE for n in root.iter("node")):
        raise RuntimeError("The isolated launcher must be visible and the phone unlocked")
    return root


def bounds(n):
    return list(map(int, re.findall(r"\d+", n.get("bounds", ""))))


def center(n):
    a, b, c, d = bounds(n)
    return (a + c) // 2, (b + d) // 2


def tap(n):
    assert n.get("package") == PACKAGE, "Input target must belong to the isolated launcher"
    shell("input", "tap", *center(n))


@cache
def labels(key):
    result = set()
    for directory in ("values", "values-es", "values-sv"):
        for filename in ("ui_strings.xml", "notification_filter_strings.xml"):
            strings = ET.parse(RESOURCES / directory / filename)
            value = strings.find(f".//string[@name='{key}']")
            if value is not None:
                result.add((value.text or "").strip('"'))
    if not result:
        raise KeyError(key)
    return result


def label_in(n, values):
    return n.get("text") in values or n.get("content-desc") in values


def seek(predicate, scroll=True):
    for attempts in range(7 if scroll else 2):
        root = tree()
        for node in root.iter("node"):
            if node.get("package") == PACKAGE and predicate(node):
                return root, node
        if not scroll:
            continue
        # Only vertical scrolling is allowed when locating content in a list containing real notifications.
        shell("input", "swipe", width // 2, int(height * .76), width // 2, int(height * .40), 410)
    raise AssertionError("Expected fixture row or launcher control is absent")


def home():
    shell("am", "start", "-W", "-a", "android.intent.action.MAIN", "-c", "android.intent.category.HOME",
          "-n", PACKAGE + "/com.launcher.home.MainActivity")
    root, _ = seek(lambda n: label_in(n, labels_volume), False)
    return root


def panel_count():
    root = home()
    patterns = [re.escape(s).replace(r"\{0\}", r"(\d+)") for s in labels("ui_value_active_notifications")]
    for node in root.iter("node"):
        desc = node.get("content-desc", "")
        for pattern in patterns:
            match = re.fullmatch(pattern, desc)
            if match:
                return int(match[1])
    return 0


def open_page(surface):
    home()
    if surface == "centre":
        shell("input", "swipe", int(width * .74), int(height * .32), int(width * .21), int(height * .32), 330)
    else:
        shell("input", "swipe", int(width * .52), int(height * .29), int(width * .52), int(height * .66), 380)
    # The launcher retains each page's scroll anchor across visits.
    for _ in range(2):
        shell("input", "swipe", width // 2, int(height * .29), width // 2, int(height * .80), 125)


def notification(ident):
    expect_fixture([ident])
    root = tree()
    title = next((n for n in root.iter("node") if n.get("package") == PACKAGE and n.get("text") == TITLES[ident]), None)
    if title is None:
        shell("input", "swipe", width // 2, int(height * .29), width // 2, int(height * .80), 125)
        root, title = seek(lambda n: n.get("text") == TITLES[ident])
    parents = {child: parent for parent in root.iter() for child in parent}
    row = title
    while row in parents and row.get("long-clickable") != "true":
        row = parents[row]
    assert row.get("long-clickable") == "true" and row.get("package") == PACKAGE
    return row, title


def swipe(ident, direction, fraction):
    row, title = notification(ident)
    l, _, r, _ = bounds(row)
    start = l + int((r - l) * (.78 if direction < 0 else .22))
    y = center(title)[1]
    shell("input", "swipe", start, y, start + int(direction * fraction * (r - l)), y, 370)


def verify_swipes_and_reply():
    fixture("post", 41)
    expect_fixture([41])
    open_page(args.surface)
    swipe(41, -1, .16)
    expect_fixture([41])
    swipe(41, -1, .57)
    expect_fixture([])
    print("Partial swipe restored. Left swipe removed the Android notification.", flush=True)
    fixture("post", 42)
    swipe(42, 1, .57)
    expect_fixture([])
    print("Right swipe removed the Android notification.", flush=True)
    fixture("post", 44)
    swipe(44, -1, .57)
    expect_fixture([44])
    notification(44)
    print("Ongoing notification survived the swipe.", flush=True)
    fixture("cleanup")
    fixture("post", 43)
    row, _ = notification(43)
    reply = next(n for n in row.iter("node") if label_in(n, labels("ui_reply")))
    tap(reply)
    root, _ = seek(lambda n: n.get("class") == "android.widget.EditText" and n.get("focused") == "true", False)
    assert any(TITLES[43] in n.get("text", "") for n in root.iter("node")), "Reply editor must target the fixture"
    shell("input", "text", "LauncherFixtureReply")
    _, send = seek(lambda n: label_in(n, labels("ui_send_reply")), False)
    tap(send)
    expect_fixture([43], True)
    print("Originating app received the exact RemoteInput payload.", flush=True)


def filter_sheet():
    # This is also the production entry point used by the independent system panel.
    shell("am", "start", "-W", "-n", PACKAGE + "/com.launcher.home.MainActivity", "--ez", "quick_notification_filters", "true")


def toggle_rule(key):
    filter_sheet()
    _, toggle = seek(lambda n: label_in(n, labels(key)))
    tap(toggle)
    _, apply = seek(lambda n: label_in(n, labels("ui_apply_filters")), False)
    tap(apply)


def toggle_fixture_app():
    filter_sheet()
    _, search = seek(lambda n: n.get("class") == "android.widget.EditText")
    tap(search)
    shell("input", "text", "Studio")
    ime = shell("dumpsys input_method | grep -m 1 -E 'mInputShown=(true|false)' || true")
    if "mInputShown=true" in ime:
        shell("input", "keyevent", "BACK")
    _, checkbox = seek(lambda n: n.get("class") == "android.widget.CheckBox" and n.get("text") == "Studio Player")
    tap(checkbox)
    # The Apply footer is pinned above the IME in a themed sheet.
    _, apply = seek(lambda n: label_in(n, labels("ui_apply_filters")), False)
    tap(apply)


def visible_fixture(ident):
    open_page("quick")
    seek(lambda n: label_in(n, labels("quick_notification_filters")))
    for _ in range(4):
        root = tree()
        if any(n.get("text") == TITLES[ident] for n in root.iter("node")):
            return True
        shell("input", "swipe", width // 2, int(height * .77), width // 2, int(height * .43), 380)
    return False


def verify_filters():
    cases = {"persistent": (44, "quick_hide_persistent"), "silent": (45, "quick_hide_silent"), "app": (41, None)}
    for rule in args.rules:
        ident, key = cases[rule]
        fixture("cleanup")
        ids = [ident]
        if rule == "app":
            # Make the count change distinguishable from unrelated live Android traffic.
            ids = [42, 43, 44, 45, ident]
            for other in ids[:-1]:
                fixture("post", other)
        fixture("post", ident)
        before = visible_fixture(ident)
        count = panel_count()
        print(f"{rule}: baseline fixture visibility={before}, count={count}", flush=True)
        toggle = (lambda: toggle_rule(key)) if key else toggle_fixture_app
        toggle()
        try:
            assert visible_fixture(ident) != before, f"Filter did not change visibility for fixture {ident}"
            expect_fixture(ids)
            filtered_count = panel_count()
            print(f"{rule}: count after applying rule={filtered_count}; Android retained {len(ids)} fixture IDs.", flush=True)
            assert filtered_count < count if before else filtered_count > count, "Visible notification count did not follow the filter"
            if args.restart_filter and ident == 44:
                shell("am", "force-stop", PACKAGE)
                assert visible_fixture(ident) != before, "Visibility preference did not survive process restart"
        finally:
            toggle()
        assert visible_fixture(ident) == before, "Original filter choice was not restored"
        print(f"Filter {key or 'application'} changed visibility only and was restored.", flush=True)


if __name__ == "__main__":
    args = parser.parse_args()
    listeners = shell("settings", "get", "secure", "enabled_notification_listeners")
    if PACKAGE + "/" not in listeners:
        raise SystemExit("Notification access is required for Launcher Volume Test.")
    labels_volume = labels("ui_volume")
    width, height = map(int, re.findall(r"(\d+)x(\d+)", shell("wm", "size"))[-1])
    fixture("cleanup")
    try:
        if not args.filters_only:
            verify_swipes_and_reply()
        if args.filters or args.filters_only:
            verify_filters()
    finally:
        fixture("cleanup")
