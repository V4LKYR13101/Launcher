"""Verify a drag scrolls a remote widget's children while the Today card stays still."""
import argparse
import base64
import hashlib
import io
import re
import subprocess
import time
import xml.etree.ElementTree as ET
from functools import cache
from pathlib import Path
from PIL import Image, ImageChops, ImageStat

PACKAGE = "com.kevlog.launcher.volumeqa"
FIXTURE = "com.launcher.uifixture"
COMPONENT = PACKAGE + "/com.launcher.home.MainActivity"
PROVIDERS = {
    "calendar": "com.samsung.android.calendar/com.android.calendar.widget.list.ListWidgetProvider",
    "month": "com.samsung.android.calendar/com.android.calendar.widget.month.MonthWidgetProvider",
    "notes": "com.samsung.android.app.notes/com.samsung.android.app.notes.widget.WidgetListProvider",
    "keep": "com.google.android.keep/com.google.android.keep.homescreenwidget.MemoryAppWidgetProvider",
    "fixture-list": FIXTURE + "/com.launcher.uifixture.ListWidget",
    "fixture-grid": FIXTURE + "/com.launcher.uifixture.GridWidget",
}
RES = Path(__file__).resolve().parents[1] / "src" / "Launcher" / "Resources"


def shell(*cmd):
    return subprocess.check_output(["adb", "-s", args.serial, "shell", *map(str, cmd)],
                                   encoding="utf8", errors="replace", timeout=22)


def bindings():
    raw = shell("dumpsys", "appwidget")
    if "Widgets:" not in raw:
        raise RuntimeError("Android did not supply AppWidgetService's host bindings")
    widgets = raw.split("Widgets:", 1)[1].split("Hosts:", 1)[0]
    result = {}
    for ident, block in re.findall(r"\[\d+\] id=(\d+)\s+(.+?)(?=\n  \[\d+\] id=|\Z)", widgets, re.S):
        if not re.search(r"host=HostId\{user:0,[^\n]*pkg:" + re.escape(PACKAGE) + r"\}", block):
            continue
        p = re.search(r"provider=ProviderId\{[^\n]*cmp:ComponentInfo\{([^}]+)\}", block)
        result[int(ident)] = p[1] if p else ""
    return result


@cache
def label(provider):
    raw = shell("am", "broadcast", "--include-stopped-packages", "-n", FIXTURE + "/.NotificationChecks",
                "--es", "operation", "widget-label", "--es", "component", provider)
    match = re.search(r'label=([A-Za-z0-9+/=]+)', raw)
    if not match:
        raise RuntimeError("Provider is unavailable in the personal profile or fixture needs updating")
    return base64.b64decode(match[1]).decode()


@cache
def text(key):
    result = set()
    for values in ("values", "values-es", "values-sv"):
        element = ET.parse(RES / values / "ui_strings.xml").find(f".//string[@name='{key}']")
        if element is not None:
            result.add((element.text or "").strip('"'))
    return result


def hierarchy():
    # Provider content is used only in memory. It never appears in output or artifacts.
    xml = shell('f=$(mktemp /data/local/tmp/widget-probe.XXXXXXXX); '
                'uiautomator dump "$f" >/dev/null && cat "$f"; rm -f "$f"')
    if "<?xml" not in xml or "</hierarchy>" not in xml:
        raise RuntimeError("Unable to read Android view hierarchy")
    return ET.fromstring(xml[xml.index("<?xml"):xml.index("</hierarchy>") + 12])


def bounds(n):
    return list(map(int, re.findall(r"\d+", n.get("bounds", ""))))


def tap(n, hold=False):
    x1, y1, x2, y2 = bounds(n)
    x, y = (x1 + x2) // 2, (y1 + y2) // 2
    if hold:
        shell("input", "swipe", x, y, x, y, 720)
    else:
        shell("input", "tap", x, y)


def today():
    shell("am", "start", "-W", "-n", COMPONENT, "--ez", "open_root", "true")


def seek(predicate, sheet=False):
    # Drag along the Today card's outside margin to avoid manipulating any other widget.
    x = width // 2 if sheet else int(width * .025)
    previous = None
    foreign = 0
    unchanged = 0
    for _ in range(34):
        root = hierarchy()
        ours = [n for n in root.iter("node") if n.get("package") == PACKAGE]
        if not ours:
            foreign += 1
            if foreign >= 3:
                packages = {n.get("package", "") for n in root.iter("node")}
                raise RuntimeError("Expected isolated launcher foreground, saw " + ",".join(sorted(packages)))
            time.sleep(.3)
            continue
        hit = next((n for n in ours if predicate(n)), None)
        if hit is not None:
            return root, hit
        signature = tuple((n.get("bounds"), n.get("text"), n.get("content-desc")) for n in ours)
        unchanged = unchanged + 1 if signature == previous else 0
        if unchanged >= 3: break
        previous = signature
        shell("input", "swipe", x, int(height * .79), x, int(height * .40), 370)
    raise RuntimeError("Could not locate the expected launcher control")


def find_option(values, sheet=True):
    return seek(lambda n: n.get("text") in values or n.get("content-desc") in values, sheet)[1]


def header_name(title):
    return {title + suffix for suffix in text("ui_collapsed") | text("ui_expanded")}


def header(title):
    names = header_name(title)
    return seek(lambda n: n.get("content-desc") in names and n.get("long-clickable") == "true")


def complete_binding(provider):
    package = provider.split("/")[0]
    used_default = False
    for _ in range(4):
        root = hierarchy()
        nodes = list(root.iter("node"))
        if any(n.get("package") == PACKAGE for n in nodes):
            return
        # Only the one-off Android binding confirmation. Leave the "always allow" choice alone.
        yes = next((n for n in nodes if n.get("package") in ("com.android.settings", "com.android.systemui", "android")
                    and n.get("resource-id") == "android:id/button1" and n.get("enabled") == "true"), None)
        if yes is not None:
            tap(yes)
            continue
        if any(n.get("package") == package for n in nodes):
            accept = {"save", "done", "spara", "klar", "guardar", "listo"}
            save = next((n for n in nodes if n.get("package") == package and n.get("enabled") == "true" and
                         (re.search(r"/(action_|menu_|button_)?(save|done)(_button)?$", n.get("resource-id", ""))
                          or n.get("text", "").strip().casefold() in accept
                          or n.get("content-desc", "").strip().casefold() in accept)), None)
            if save is not None:
                tap(save)
                continue
            safe_defaults = {"all notes", "all calendars", "all events", "alla anteckningar", "alla kalendrar",
                             "todas las notas", "todos los calendarios"}
            selection = next((n for n in nodes if n.get("package") == package and n.get("enabled") == "true" and
                              (n.get("text", "").strip().casefold() in safe_defaults or
                               n.get("content-desc", "").strip().casefold() in safe_defaults)), None)
            if selection is not None and not used_default:
                used_default = True
                tap(selection)
                continue
            resources = sorted({n.get("resource-id") for n in nodes if n.get("package") == package and
                                n.get("clickable") == "true" and n.get("resource-id")})
            shell("input", "keyevent", "BACK")
            raise RuntimeError(f"Provider configuration offered no safe widget-only default; canceled. Controls={resources[:12]}")
        raise RuntimeError("Unrecognized configuration window")


def collection(root, head, provider):
    _, _, _, bottom = bounds(head)
    candidates = []
    for node in root.iter("node"):
        x1, y1, x2, y2 = bounds(node)
        kind = node.get("class", "").split(".")[-1]
        fixture = provider.startswith(FIXTURE + "/")
        remote_collection = node.get("resource-id", "").endswith("/qa_collection")
        if fixture and not (remote_collection or any(c.get("text", "").startswith("Fixture entry ") for c in node)):
            continue
        if (remote_collection or kind in ("ListView", "GridView", "StackView", "RecyclerView", "HorizontalScrollView")
                or node.get("scrollable") == "true") and y1 >= bottom - 2 and y1 < bottom + height * .185:
            if y2 - y1 >= height * .035 and x2 - x1 >= width * .22:
                candidates.append((y1, -(x2-x1)*(y2-y1), node))
    if not candidates:
        raise RuntimeError("The bound widget has no visible collection")
    return min(candidates, key=lambda item: item[:2])[2]


def card_body(root, head):
    # After the explicit 140 dp resize, the widget immediately follows this
    # header. Verify its full body fits above the footer before sending input.
    left, _, right, top = bounds(head)
    bottom = top + round(140 * density)
    foot = next((n for n in root.iter("node") if n.get("text") in text("ui_add_widget_action")), None)
    if foot is None or bottom > bounds(foot)[1] + 3 or right-left < width*.4:
        raise RuntimeError("The whole new widget does not fit between its header and the footer")
    return [left+4, top+2, right-4, bottom-2]


def pixels(box):
    data = subprocess.check_output(["adb", "-s", args.serial, "exec-out", "screencap", "-p"], timeout=18)
    # Only the widget is evaluated. Neither the full image nor its crop is saved.
    with Image.open(io.BytesIO(data)) as screen:
        return screen.crop(box).convert("L").resize((126, 84))


def texture_shift(before, after, forward):
    w, h = before.size
    def difference(a,b):
        return ImageStat.Stat(ImageChops.difference(a,b)).mean[0]
    zero = difference(before, after)
    scores = []
    for step in range(3, (h if args.axis == "vertical" else w)//2+1):
        if args.axis == "vertical":
            leading, trailing = (0, 0, w, h-step), (0, step, w, h)
        else:
            leading, trailing = (0, 0, w-step, h), (step, 0, w, h)
        a, b = (trailing, leading) if forward else (leading, trailing)
        scores.append(difference(before.crop(a), after.crop(b)))
    return zero > 1 and min(scores) < zero * .55


def position(title, provider):
    # A just-added widget is the final card above Today's action footer.
    # Header visibility on its own can leave the collection below the viewport.
    find_option(text("ui_add_widget_action"), sheet=False)
    x = int(width * .025)
    shell("input", "swipe", x, int(height * .74), x, int(height * .39), 195)
    previous = None
    for attempt in range(7):
        root = hierarchy()
        head = next((n for n in root.iter("node") if n.get("package") == PACKAGE and
                     n.get("content-desc") in header_name(title)), None)
        if head is None:
            raise RuntimeError("Added widget header is not visible above the Today footer")
        if head.get("content-desc") in {title + suffix for suffix in text("ui_collapsed")}:
            tap(head)
            previous = None
            continue
        try:
            scroll = collection(root, head, provider)
        except RuntimeError:
            scroll = None
        current = bounds(head), bounds(scroll) if scroll is not None else card_body(root, head), 0 if scroll is None else len(scroll)
        if current == previous:
            return root, head, scroll
        previous = current
        time.sleep(.25)
    raise RuntimeError("Remote widget layout did not stabilize")


def fingerprint(node):
    # Hash visible item text, descriptions and bounds in memory, including for OEM widgets.
    h = hashlib.sha256()
    left, top, _, _ = bounds(node)
    for item in node.iter("node"):
        for attr in ("text", "content-desc"):
            h.update(item.get(attr, "").encode())
            h.update(b"\0")
        x1, y1, x2, y2 = bounds(item)
        h.update(f"{x1-left},{y1-top},{x2-left},{y2-top};".encode())
    return h.digest()


def verify_scroll(title, provider):
    root, head, scroll = position(title, provider)
    first = bounds(head)
    if scroll is not None:
        print("Gesture target:", scroll.get("class"), scroll.get("resource-id"), bounds(scroll),
              "scrollable=" + scroll.get("scrollable", "?"), "children=" + str(len(scroll)), flush=True)
    else:
        print("Measuring visible directional movement within the 140 dp widget.", flush=True)
    for forward in (True, False):
        box = bounds(scroll) if scroll is not None else card_body(root, head)
        before = fingerprint(scroll) if scroll is not None and len(scroll) else None
        reference = pixels(box) if before is None else None
        x1, y1, x2, y2 = box
        top, bottom = int(y1 + (y2-y1)*.33), int(y1 + (y2-y1)*.66)
        left, right = int(x1 + (x2-x1)*.33), int(x1 + (x2-x1)*.66)
        if args.axis == "vertical":
            x = (x1+x2)//2
            shell("input", "swipe", x, bottom if forward else top, x, top if forward else bottom, 490)
        else:
            y = (y1+y2)//2
            shell("input", "swipe", right if forward else left, y, left if forward else right, y, 310)
        after = hierarchy()
        head = next((n for n in after.iter("node") if n.get("content-desc") in header_name(title)), None)
        if head is None or any(abs(a-b) > 3 for a,b in zip(first, bounds(head))):
            raise RuntimeError(f"Today header moved from {first} to {bounds(head) if head is not None else 'offscreen'}")
        root = after
        if reference is not None and texture_shift(reference, pixels(box), forward):
            return
        if scroll is not None:
            scroll = collection(after, head, provider)
            if before is not None and fingerprint(scroll) != before:
                return
    raise RuntimeError("No visible inner scroll. The collection may have too few items.")


def verify_vertical_edge(title, provider):
    root, head, scroll = position(title, provider)
    original = bounds(head)
    for _ in range(15):
        x1, y1, x2, y2 = bounds(scroll) if scroll is not None else card_body(root, head)
        x = (x1 + x2) // 2
        shell("input", "swipe", x, int(y1 + (y2-y1)*.17), x, int(y1 + (y2-y1)*.83), 190)
        root = hierarchy()
        if not any(n.get("package") == PACKAGE for n in root.iter("node")):
            raise RuntimeError("Gesture left the Today page")
        head = next((n for n in root.iter("node") if n.get("content-desc") in header_name(title)), None)
        if head is None or bounds(head)[1] > original[1] + 8:
            return
        if scroll is not None:
            scroll = collection(root, head, provider)
    raise RuntimeError("A drag at the widget's upper edge did not scroll Today")


def verify_horizontal_probe():
    shell("am", "start", "-W", "-n", FIXTURE + "/.GestureProbeActivity")
    def controls():
        root = hierarchy()
        ours = [n for n in root.iter("node") if n.get("package") == FIXTURE]
        strip = next(n for n in ours if n.get("content-desc") == "Horizontal fixture viewport")
        reset = next(n for n in ours if n.get("text", "").casefold() == "reset horizontal probe")
        progress = next(n.get("text") for n in ours if n.get("text", "").startswith("PROBE x="))
        return strip, reset, progress
    try:
        strip, reset, _ = controls()
        tap(reset)
        x1,y1,x2,y2 = bounds(strip)
        y = (y1+y2)//2
        left, right = int(x1+(x2-x1)*.22), int(x1+(x2-x1)*.78)
        shell("input", "swipe", right, y, left, y, 320)
        _, reset, state = controls()
        assert re.fullmatch(r"PROBE x=[1-9]\d* y=0 classified=True claimed=True", state), state
        tap(reset)
        shell("input", "swipe", left, y, right, y, 320)
        _, _, state = controls()
        assert state == "PROBE x=0 y=0 classified=True claimed=False", state
        print("Native horizontal descendant scrolled inside AppWidgetHostView. At its edge, the home-page gesture was available.")
    finally:
        today()


def lookup(title):
    today()
    tap(find_option(text("ui_add_widget_action"), sheet=False))
    try:
        seek(lambda n: n.get("text") in text("ui_add_android_widget"), sheet=True)
        prior = ()
        seen = set()
        for _ in range(110):
            root = hierarchy()
            options = tuple(n.get("text").strip() for n in root.iter("node")
                            if n.get("package") == PACKAGE and n.get("clickable") == "true" and n.get("text")
                            and n.get("content-desc", "").strip() == n.get("text").strip())
            if not options:
                raise RuntimeError("The widget picker exposed no provider labels")
            found = next((option for option in options if option.split(" · ")[0].casefold() == title.casefold()), None)
            if found:
                print(f"{found}: present in Launcher's widget picker.")
                return
            if options == prior:
                print(f"{title}: absent from {len(seen)} distinct labels in Launcher's widget picker.")
                return
            if prior and not set(prior).intersection(options):
                raise RuntimeError("Picker rows did not overlap. Absence cannot be verified.")
            seen.update(options)
            prior = options
            x = width // 2
            shell("input", "swipe", x, int(height * .73), x, int(height * .48), 720)
        raise RuntimeError("Widget picker did not reach its final provider")
    finally:
        shell("input", "keyevent", "BACK")


def test(name):
    provider = PROVIDERS.get(name, name)
    if not re.fullmatch(r"[A-Za-z0-9_.]+/[A-Za-z0-9_.$]+", provider):
        raise ValueError("Expected a provider alias or Android component")
    title = label(provider)
    previous = bindings()
    if "" in previous.values() or title in [label(old) for old in previous.values()]:
        raise RuntimeError("A pre-existing widget is pending or shares this label. Its settings will be preserved.")
    today()
    print(f"{name}: opening Today widget picker.", flush=True)
    tap(find_option(text("ui_add_widget_action"), sheet=False))
    print(f"{name}: selecting provider.", flush=True)
    tap(find_option({title}))
    try:
        complete_binding(provider)
        current = bindings()
        added = set(current) - set(previous)
        if len(added) != 1 or current[next(iter(added))] != provider:
            raise RuntimeError("Android did not bind the requested provider to a unique test widget")
        ident = next(iter(added))
        print(f"{name}: Android allocated widget {ident}.", flush=True)
        today()
        _, head = header(title)
        tap(head, hold=True)
        tap(find_option(text("ui_small_140_dp")))
        print(f"{name}: selected the 140 dp size.", flush=True)
        verify_scroll(title, provider)
        print(f"{name}: child collection changed while Today stayed stationary.", flush=True)
        if args.axis == "vertical":
            verify_vertical_edge(title, provider)
            print(f"{name}: a drag at the widget's top edge scrolled the Today page.", flush=True)
    finally:
        current = bindings()
        created = {k:v for k,v in current.items() if k not in previous}
        if created:
            if len(created) != 1 or not next(iter(created.values())) or any(current.get(k) != v for k,v in previous.items()):
                raise RuntimeError("Host bindings changed unexpectedly. No widget removal attempted.")
            created_label = label(next(iter(created.values())))
            if created_label in [label(old) for old in previous.values()]:
                raise RuntimeError("New binding shares another widget's label. It cannot be safely removed by name.")
            today()
            _, head = header(created_label)
            tap(head, hold=True)
            tap(find_option(text("ui_remove_widget")))
            if bindings() != previous:
                raise RuntimeError("Android still reports a changed widget binding")
            print(f"{name}: only the new Android widget ID was removed.", flush=True)


if __name__ == "__main__":
    parser = argparse.ArgumentParser(description=__doc__)
    parser.add_argument("--serial", required=True)
    parser.add_argument("--providers", nargs="+", default=["calendar", "notes", "keep", "fixture-list", "fixture-grid"])
    parser.add_argument("--axis", choices=("vertical", "horizontal"), default="vertical")
    parser.add_argument("--probe-only", action="store_true", help="Exercise native horizontal scrolling and its edge in the QA host.")
    parser.add_argument("--lookup", help="Search the normal widget picker for an exact provider label.")
    args = parser.parse_args()
    width,height = map(int, re.findall(r"(\d+)x(\d+)", shell("wm", "size"))[-1])
    density = int(re.findall(r"density:\s*(\d+)", shell("wm", "density"))[-1]) / 160
    if args.probe_only:
        verify_horizontal_probe()
        raise SystemExit(0)
    if args.lookup:
        lookup(args.lookup)
        raise SystemExit(0)
    failures = 0
    for provider in args.providers:
        try:
            test(provider)
        except (RuntimeError, ValueError, subprocess.SubprocessError) as error:
            failures += 1
            print(f"{provider}: {error}", flush=True)
    raise SystemExit(1 if failures else 0)
