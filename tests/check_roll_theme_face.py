"""Check that Play theme slots preserve Roll's standalone clock and ambient layout."""

from pathlib import Path
from shutil import copytree
import sys
from tempfile import TemporaryDirectory
import xml.etree.ElementTree as ET

ROOT = Path(__file__).resolve().parents[1]
sys.path.insert(0, str(ROOT / "tools"))
from prepare_roll_play_face import prepare


def geometry(elements):
    return [(part.attrib, part.find(".//Parameter").get("expression")) for part in elements]


base = ROOT / "src/Launcher.WatchFace/res"
with TemporaryDirectory() as directory:
    output = Path(directory) / "res"
    copytree(base, output)
    prepare(output, ROOT / "src/Launcher/Assets")
    before = ET.parse(base / "raw/watchface.xml").getroot()
    after = ET.parse(output / "raw/watchface.xml").getroot()

old_scene = before.find("Scene")
scene = after.find("Scene")
old_parts = old_scene.findall("PartText")
clock = geometry([part for part in old_parts if part.find("Variant") is None])
assert geometry(scene.findall("PartText")) == geometry([part for part in old_parts if part.find("Variant") is not None])
ambient = scene.find("Group[@name='Ambient clock']")
assert ambient.get("alpha") == "0"
assert ambient.find("Variant[@mode='AMBIENT']").get("value") == "255"
assert geometry(ambient.findall("PartText")) == clock
for slot_id in ("4", "5", "6"):
    assert scene.find(f"ComplicationSlot[@slotId='{slot_id}']/Variant[@mode='AMBIENT']").get("value") == "0"
for slot_id, toggle in (("4", "roll_follow_wash"), ("5", "roll_follow_glass")):
    slot = scene.find(f"ComplicationSlot[@slotId='{slot_id}']")
    assert slot.find(".//Expression").text == f'[CONFIGURATION.{toggle}] == "TRUE"'
    assert slot.find("Complication[@type='EMPTY']") is not None
style = scene.find("ComplicationSlot[@slotId='6']")
assert scene.find("ComplicationSlot[@slotId='4']/BoundingBox").attrib == {
    "x": "0", "y": "0", "width": "450", "height": "450",
}
assert scene.find("ComplicationSlot[@slotId='5']/BoundingBox").attrib == {
    "x": "144", "y": "125", "width": "162", "height": "183",
}
clock_bounds = style.find("BoundingBox")
left, top, width, height = (int(clock_bounds.get(name)) for name in ("x", "y", "width", "height"))
for part, _ in clock:
    x, y, w, h = (int(part[name]) for name in ("x", "y", "width", "height"))
    assert left <= x and top <= y and x + w <= left + width and y + h <= top + height
for kind in ("SHORT_TEXT", "EMPTY"):
    condition = style.find(f"Complication[@type='{kind}']/Condition")
    assert geometry(condition.find("Default/Group").findall("PartText")) == clock
    assert len(condition.find("Default")) == 1
    for choice in ("r", "rb", "s", "sb"):
        expression = condition.find(f"Expressions/Expression[@name='{choice}']").text
        assert f'[CONFIGURATION.roll_clock_style] == "{choice}"' in expression
        assert ("[COMPLICATION.TEXT]" in expression) == (kind == "SHORT_TEXT")
        branch = condition.find(f"Compare[@expression='{choice}']")
        assert len(branch) == 1
        assert geometry(branch.findall("Group/PartText")) == clock
assert [slot.get("slotId") for slot in old_scene.findall("ComplicationSlot")] == ["1", "2", "3"]
print("Roll keeps the original clock geometry, neighbouring digits, offline fallback, and ambient clock")
