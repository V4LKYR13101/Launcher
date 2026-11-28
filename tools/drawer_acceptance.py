"""Exercise the side-by-side Launcher through its public UI, then restore drawer preferences."""
import argparse
import hashlib
import json
import re
import xml.etree.ElementTree as ET
from pathlib import Path

from device_qa import adb


PACKAGE = "com.kevlog.launcher.volumeqa"
VALUES = Path(__file__).resolve().parents[1] / "src" / "Launcher" / "Resources"
SENTINEL = VALUES.parents[2] / "artifacts" / "ui-flow-qa" / "drawer-reboot-sentinel.json"
MODES = ["drawer_last_used", "drawer_vertical", "drawer_horizontal", "drawer_category"]


def resources():
    labels = {}
    for directory in ("values", "values-es", "values-sv"):
        for filename in ("ui_strings.xml", "drawer_layout_strings.xml"):
            for string in ET.parse(VALUES / directory / filename).getroot().findall("string"):
                labels.setdefault(string.get("name"), set()).add((string.text or "").strip('"'))
    return labels


def run(serial, fixture, reboot=None):
    labels = resources()

    def shell(*args):
        return adb(serial, "shell", *args)

    resolution = re.findall(r"(\d+)x(\d+)", shell("wm", "size"))[-1]
    width, height = map(int, resolution)

    def snapshot():
        # The hierarchy can contain personal app/notification names. Stream it to
        # memory and retain only Launcher nodes; never save or print the hierarchy.
        raw = adb(serial, "exec-out", "uiautomator", "dump", "/dev/stdout")
        start, end = raw.find("<hierarchy"), raw.rfind("</hierarchy>")
        if start < 0 or end < start:
            raise RuntimeError("Android could not read the current accessibility hierarchy")
        return [n for n in ET.fromstring(raw[start:end + 12]).iter("node") if n.get("package") == PACKAGE]

    def find(nodes, key):
        return next((n for n in nodes if any((n.get(a) or "").split("   ✓")[0] in labels[key]
                                              for a in ("text", "content-desc"))), None)

    def tap(node):
        x1, y1, x2, y2 = map(int, re.findall(r"\d+", node.get("bounds")))
        shell("input", "tap", (x1 + x2) // 2, (y1 + y2) // 2)

    def press(key, scroll=False):
        for attempt in range(5 if scroll else 1):
            node = find(snapshot(), key)
            if node is not None:
                tap(node)
                return
            if scroll and attempt < 4:
                swipe(.48, .77, .48, .29)
        raise AssertionError("Launcher control not found: " + key)

    def swipe(x1, y1, x2, y2):
        shell("input", "swipe", int(x1 * width), int(y1 * height), int(x2 * width), int(y2 * height), 300)

    def home():
        shell("am", "start", "-W", "-n", PACKAGE + "/com.launcher.home.MainActivity",
              "-a", "android.intent.action.MAIN", "-c", "android.intent.category.HOME")
        if find(snapshot(), "ui_open_app_drawer") is None:
            raise AssertionError("Side-by-side Launcher home is unavailable")

    def preferences():
        home()
        swipe(.8, .52, .16, .52)
        press("ui_launcher_settings")
        press("ui_apps_drawers", True)

    def read_preferences():
        nodes = snapshot()
        mode = next((key for key in MODES if find(nodes, key) is not None), None)
        toggle = find(nodes, "drawer_swipe_keyboard")
        if mode is None or toggle is None or toggle.get("checked") not in {"true", "false"}:
            raise AssertionError("Cannot read original preferences through settings")
        return mode, toggle.get("checked") == "true"

    def select(mode, keyboard):
        saved_mode, saved_keyboard = read_preferences()
        if saved_keyboard != keyboard:
            press("drawer_swipe_keyboard")
        if saved_mode != mode:
            press("drawer_layout")
            press(mode)
        if read_preferences() != (mode, keyboard):
            raise AssertionError("Drawer preferences did not update")

    def keyboard_visible():
        return re.search(r"\bmInputShown=true\b", shell("dumpsys", "input_method")) is not None

    def tiles(nodes):
        suffixes = tuple(labels["ui_hold_for_app_actions"] | labels["ui_hold_to_customize"])
        return [n for n in nodes if (n.get("content-desc") or "").endswith(suffixes)]

    def geometry(nodes, viewport, require_comparison=True):
        edges = tuple(map(int, re.findall(r"\d+", viewport.get("bounds"))))
        heights = []
        long_name = None
        for tile in tiles(nodes):
            x1, y1, x2, y2 = map(int, re.findall(r"\d+", tile.get("bounds")))
            if edges[1] < y1 < y2 < edges[3] and x2 > x1:
                heights.append(y2 - y1)
                spoken = tile.get("content-desc", "")
                for child in tile.iter("node"):
                    name = child.get("text", "")
                    if len(name) >= 14 and not name.endswith(("…", "...")) and spoken.startswith(name):
                        long_name = (len(name), y2 - y1)
        if len(heights) < 2:
            assert not require_comparison, "Too few fully visible app tiles to verify cell sizing"
            return None
        assert max(heights) - min(heights) <= 2, "Application tile heights vary by label"
        return long_name

    def audit_grid(mode):
        long_name = None
        actions_opened = fixture is None
        seen = set()
        for _ in range(40):
            nodes = snapshot()
            viewport = next(n for n in nodes if ("ViewPager" in n.get("class", "") if mode == "drawer_horizontal"
                                                  else n.get("class") == "android.widget.ListView"))
            complete = geometry(nodes, viewport, require_comparison=False)
            if complete:
                long_name = complete
            visible = tiles(nodes)
            if not actions_opened:
                target = next((tile for tile in visible if (tile.get("content-desc") or "").startswith(fixture + ",")), None)
                if target is not None:
                    x1, y1, x2, y2 = map(int, re.findall(r"\d+", target.get("bounds")))
                    x, y = (x1 + x2) // 2, (y1 + y2) // 2
                    shell("input", "swipe", x, y, x, y, 720)
                    menu = snapshot()
                    assert find(menu, "ui_close_app_actions") is not None, "Fixture long press did not open its actions"
                    assert find(menu, "ui_edit") is not None and find(menu, "ui_details") is not None, "Fixture actions are incomplete"
                    shell("input", "keyevent", 4)
                    restored = snapshot()
                    assert find(restored, "ui_close_app_actions") is None and find(restored, "ui_close_app_drawer") is not None, "Back did not close fixture actions in place"
                    actions_opened = True
            if actions_opened and long_name:
                chars, height_px = long_name
                print(f"PASS {mode} full {chars}-character accessible label, {height_px}px equal cell height"
                      + (" and fixture actions/Back" if fixture else ""), flush=True)
                return
            shown = frozenset(n.get("content-desc") for n in visible)
            if shown in seen:
                break
            seen.add(shown)
            if mode == "drawer_horizontal":
                next_page = find(nodes, "drawer_next")
                if next_page is None or next_page.get("enabled") != "true":
                    break
                tap(next_page)
            else:
                swipe(.52, .75, .52, .30)
        raise AssertionError("Could not verify the full long label and fixture actions in " + mode)

    def current_surface(mode):
        if mode != "drawer_last_used":
            return None
        home()
        press("ui_open_app_drawer")
        nodes = snapshot()
        surface = next((key for key in ("ui_grouped_apps", "ui_all_apps_grid")
                        if (button := find(nodes, key)) is not None and button.get("selected") == "true"), None)
        if surface is None:
            raise AssertionError("Cannot identify the original drawer surface")
        preferences()
        return surface

    def restore(original, surface):
        preferences()
        select(*original)
        if surface:
            home()
            press("ui_open_app_drawer")
            option = find(snapshot(), surface)
            if option is None:
                raise AssertionError("Cannot restore the original drawer surface")
            if option.get("selected") != "true":
                tap(option)
        home()

    def save_record(record):
        SENTINEL.parent.mkdir(parents=True, exist_ok=True)
        temporary = SENTINEL.with_suffix(".tmp")
        temporary.write_text(json.dumps(record, indent=2) + "\n", encoding="utf-8")
        temporary.replace(SENTINEL)

    if reboot:
        device = hashlib.sha256(shell("getprop", "ro.serialno").strip().encode()).hexdigest()
        attempt = shell("settings", "get", "global", "boot_count").strip()
        if not attempt.isdigit():
            raise RuntimeError("Android did not report its boot counter")
        boot_count = int(attempt)
        previous = json.loads(SENTINEL.read_text(encoding="utf-8")) if SENTINEL.exists() else None
        if reboot == "verify":
            if not previous or previous["device"] != device or previous["status"] != "armed":
                raise RuntimeError("There is no armed drawer sentinel for this handset")
            if boot_count <= previous["boot_before"]:
                raise RuntimeError("Android's boot counter has not advanced; the sentinel remains armed")
            preferences()
            previous["observed"] = list(read_preferences())
            previous["boot_after"] = boot_count
            restore(previous["original"], previous["original_surface"])
            previous["status"] = "restored"
            save_record(previous)
            if previous["observed"] != previous["expected"]:
                raise AssertionError("Drawer preferences changed during reboot; original settings restored")
            print("PASS physical reboot preserved drawer layout and keyboard; original preferences restored", flush=True)
            return
        if previous and previous["status"] in ("arming", "armed"):
            raise RuntimeError("A prior drawer sentinel already holds the original preferences")

    preferences()
    original = read_preferences()
    original_surface = current_surface(original[0])
    if reboot == "arm":
        expected = ("drawer_horizontal" if original[0] == "drawer_category" else "drawer_category", not original[1])
        record = dict(device=device, boot_before=boot_count, original=list(original),
                      original_surface=original_surface, expected=list(expected), status="arming")
        save_record(record)
        try:
            select(*expected)
            home()
        except Exception:
            restore(original, original_surface)
            record["status"] = "restored"
            save_record(record)
            raise
        record["status"] = "armed"
        save_record(record)
        print("ARMED drawer layout and keyboard reboot sentinel", flush=True)
        return
    try:
        for mode in MODES[1:]:
            keyboard = mode != "drawer_vertical"
            select(mode, keyboard)
            home()
            swipe(.48, .72, .48, .25)
            nodes = snapshot()
            assert find(nodes, "ui_close_app_drawer") is not None, "Swipe did not open the drawer"
            assert keyboard_visible() == keyboard, "Swipe keyboard preference ignored"
            if keyboard:
                assert any(n.get("class") == "android.widget.EditText" and n.get("focused") == "true" for n in nodes), "Search is unfocused"
                shell("input", "keyevent", 4)
                nodes = snapshot()
                assert not keyboard_visible() and find(nodes, "ui_close_app_drawer") is not None, "IME dismissal closed drawer"
            if mode == "drawer_horizontal":
                next_page = find(nodes, "drawer_next")
                assert next_page is not None and next_page.get("enabled") == "true", "Insufficient applications to verify paging"
                viewport = next(n for n in nodes if "ViewPager" in n.get("class", ""))
                geometry(nodes, viewport)
                swipe(.79, .43, .18, .43)
                previous = find(snapshot(), "drawer_previous")
                assert previous is not None and previous.get("enabled") == "true", "Horizontal swipe did not advance"
                tap(previous)
                assert find(snapshot(), "drawer_previous").get("enabled") == "false", "Previous page did not restore first page"
            else:
                viewport = next((n for n in nodes if n.get("class") == "android.widget.ListView"), None)
                assert viewport is not None, "Vertical grid is unavailable"
                geometry(nodes, viewport)
                if mode == "drawer_category":
                    category_keys = ["drawer_" + s for s in ["accessibility", "audio", "video", "games", "images", "news", "maps", "uncategorised"]]
                    category_keys += ["ui_" + s for s in ["social", "productivity", "essentials", "messaging", "finance", "creativity", "entertainment", "lifestyle"]]
                    assert any(find(nodes, key) is not None for key in category_keys), "No category heading visible"
                if viewport.get("scrollable") == "true":
                    before = {n.get("content-desc") for n in tiles(nodes)}
                    swipe(.52, .70, .52, .32)
                    after = {n.get("content-desc") for n in tiles(snapshot())}
                    assert before != after, "Vertical swipe did not scroll installed apps"
                    swipe(.52, .32, .52, .70)
            audit_grid(mode)
            press("ui_search_apps")
            assert any(n.get("class") == "android.widget.EditText" and n.get("focused") == "true" for n in snapshot()), "Search field did not focus"
            shell("input", "text", fixture.replace(" ", "%s") if fixture else "zzdrawerqafind")
            nodes = snapshot()
            if fixture:
                assert any(n.get("text") == fixture and n.get("class") != "android.widget.EditText" for n in nodes), "Fixture app missing from search"
            else:
                assert find(nodes, "ui_no_matches_hidden_apps_can_be_restored_in_settings") is not None, "Search did not filter apps"
            print("PASS", mode, "swipe / keyboard / navigation / search", flush=True)
            preferences()
        shell("am", "force-stop", PACKAGE)
        preferences()
        assert read_preferences() == (MODES[-1], True), "Settings lost after process restart"
        print("PASS drawer settings survive process restart", flush=True)
    finally:
        restore(original, original_surface)
        print("RESTORED original drawer preferences", flush=True)


if __name__ == "__main__":
    parser = argparse.ArgumentParser(description=__doc__)
    parser.add_argument("serial")
    parser.add_argument("--fixture", help="Installed synthetic fixture app label (ASCII letters, digits, spaces)")
    phases = parser.add_mutually_exclusive_group()
    phases.add_argument("--arm-reboot-sentinel", action="store_const", const="arm", dest="reboot")
    phases.add_argument("--verify-reboot-sentinel", action="store_const", const="verify", dest="reboot")
    options = parser.parse_args()
    if options.fixture and not re.fullmatch(r"[A-Za-z0-9 ]+", options.fixture):
        parser.error("Use an alphanumeric fixture label")
    run(options.serial, options.fixture, options.reboot)
