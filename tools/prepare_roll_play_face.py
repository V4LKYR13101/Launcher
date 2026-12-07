"""Prepare the Play-only Roll face from the shared, standalone Roll layout."""

import argparse
from copy import deepcopy
from pathlib import Path
from shutil import copyfile
import xml.etree.ElementTree as ET


CLOCK_STYLES = (
    ("r", "roll_rounded", "outfit_regular", "NORMAL", "NORMAL"),
    ("rb", "roll_rounded_bold", "outfit_bold", "NORMAL", "NORMAL"),
    ("s", "roll_sharp", "SYNC_TO_DEVICE", "CONDENSED", "NORMAL"),
    ("sb", "roll_sharp_bold", "SYNC_TO_DEVICE", "CONDENSED", "BOLD"),
)
LABELS = {
    "values": ("Glass from phone", "Wallpaper colour wash", "Clock style", "Follow Launcher",
               "Roll default", "Rounded", "Rounded bold", "Sharp", "Sharp bold"),
    "values-es": ("Cristal del teléfono", "Tono del fondo de pantalla", "Estilo del reloj", "Seguir Launcher",
                  "Predeterminado de Roll", "Redondeado", "Redondeado en negrita", "Angular", "Angular en negrita"),
    "values-it": ("Vetro dal telefono", "Tonalità dello sfondo", "Stile dell’orologio", "Segui Launcher",
                  "Predefinito di Roll", "Arrotondato", "Arrotondato grassetto", "Angolare", "Angolare grassetto"),
    "values-sv": ("Glas från telefonen", "Färgton från bakgrunden", "Klockstil", "Följ Launcher",
                  "Rolls standard", "Rundad", "Rundad fet", "Kantig", "Kantig fet"),
}
LABEL_KEYS = ("roll_match_glass", "roll_match_wash", "roll_clock_style", "roll_follow_launcher",
              "roll_clock_default", *(style[1] for style in CLOCK_STYLES))


def slot(slot_id, label, service, content_type, bounds):
    item = ET.Element("ComplicationSlot", slotId=slot_id, supportedTypes=f"{content_type} EMPTY",
                      x="0", y="0", width="450", height="450", displayName=f"@string/{label}",
                      isCustomizable="FALSE")
    # A WFF renderer can clip the complication to these bounds, even for a fixed provider.
    x, y, width, height = map(str, bounds)
    ET.SubElement(item, "BoundingBox", x=x, y=y, width=width, height=height)
    ET.SubElement(item, "Variant", mode="AMBIENT", target="alpha", value="0")
    ET.SubElement(item, "DefaultProviderPolicy",
                  primaryProvider=f"com.kevlog.launcher/com.launcher.wear.{service}",
                  primaryProviderType=content_type, defaultSystemProvider="EMPTY", defaultSystemProviderType="EMPTY")
    return item


def layer(slot_id, label, service, toggle, bounds):
    item = slot(slot_id, label, service, "SMALL_IMAGE", bounds)
    complication = ET.SubElement(item, "Complication", type="SMALL_IMAGE")
    condition = ET.SubElement(complication, "Condition")
    expressions = ET.SubElement(condition, "Expressions")
    ET.SubElement(expressions, "Expression", name="follow").text = f'[CONFIGURATION.{toggle}] == "TRUE"'
    compare = ET.SubElement(condition, "Compare", expression="follow")
    part = ET.SubElement(compare, "PartImage", x="0", y="0", width="450", height="450")
    ET.SubElement(part, "Image", resource="[COMPLICATION.SMALL_IMAGE]")
    ET.SubElement(item, "Complication", type="EMPTY")
    return item


def clock_slot(digits):
    item = slot("6", "roll_clock_style", "RollClockStyleService", "SHORT_TEXT", (147, 126, 156, 183))
    for content_type in ("SHORT_TEXT", "EMPTY"):
        complication = ET.SubElement(item, "Complication", type=content_type)
        condition = ET.SubElement(complication, "Condition")
        expressions = ET.SubElement(condition, "Expressions")
        configuration = "[CONFIGURATION.roll_clock_style]"
        for style, _, family, width, weight in CLOCK_STYLES:
            predicate = f'{configuration} == "{style}"'
            if content_type == "SHORT_TEXT":
                predicate += f' || ({configuration} == "follow" && [COMPLICATION.TEXT] == "{style}")'
            ET.SubElement(expressions, "Expression", name=style).text = predicate
            compare = ET.SubElement(condition, "Compare", expression=style)
            clock = ET.SubElement(compare, "Group", name=f"Clock {style}", x="0", y="0", width="450", height="450")
            for original in digits:
                digit = deepcopy(original)
                font = digit.find("Text/Font")
                font.attrib.update(family=family, width=width, weight=weight)
                clock.append(digit)
        fallback = ET.SubElement(condition, "Default")
        clock = ET.SubElement(fallback, "Group", name="Default clock", x="0", y="0", width="450", height="450")
        clock.extend(deepcopy(digits))
    return item


def prepare(resources: Path, font_assets: Path):
    face_path = resources / "raw" / "watchface.xml"
    face = ET.parse(face_path)
    root = face.getroot()
    scene = root.find("Scene")
    settings = root.find("UserConfigurations")
    for toggle, label in (("roll_follow_glass", "roll_match_glass"), ("roll_follow_wash", "roll_match_wash")):
        ET.SubElement(settings, "BooleanConfiguration", id=toggle, displayName=f"@string/{label}", defaultValue="TRUE")
    clock = ET.SubElement(settings, "ListConfiguration", id="roll_clock_style",
                          displayName="@string/roll_clock_style", defaultValue="follow")
    modes = (("follow", "roll_follow_launcher"), ("default", "roll_clock_default"),
             *((style[0], style[1]) for style in CLOCK_STYLES))
    for value, label in modes:
        ET.SubElement(clock, "ListOption", id=value, displayName=f"@string/{label}")

    digits = [part for part in scene.findall("PartText") if part.find("Variant") is None]
    if len(digits) != 2:
        raise ValueError("Expected the original active hour and minute digits")
    index = list(scene).index(digits[0])
    for digit in digits:
        scene.remove(digit)
    scene.insert(index, clock_slot(digits))
    ambient = ET.Element("Group", name="Ambient clock", x="0", y="0", width="450", height="450", alpha="0")
    ET.SubElement(ambient, "Variant", mode="AMBIENT", target="alpha", value="255")
    ambient.extend(digits)
    scene.insert(index + 1, ambient)
    scene.insert(0, layer("4", "roll_match_wash", "RollWallpaperWashService", "roll_follow_wash", (0, 0, 450, 450)))
    scene.insert(1, layer("5", "roll_match_glass", "RollGlassService", "roll_follow_glass", (144, 125, 162, 183)))

    for provider in root.iter("DefaultProviderPolicy"):
        if (value := provider.get("primaryProvider", "")).startswith("com.launcher.home/"):
            provider.set("primaryProvider", value.replace("com.launcher.home/", "com.kevlog.launcher/", 1))
    ET.indent(face, space="  ")
    face.write(face_path, encoding="utf-8", xml_declaration=True)

    fonts = resources / "font"
    fonts.mkdir()
    copyfile(font_assets / "Outfit-Regular.ttf", fonts / "outfit_regular.ttf")
    copyfile(font_assets / "Outfit-Bold.ttf", fonts / "outfit_bold.ttf")
    copyfile(font_assets / "Outfit-OFL.txt", resources / "raw" / "outfit_ofl.txt")
    for directory, labels in LABELS.items():
        strings = ET.Element("resources")
        for key, label in zip(LABEL_KEYS, labels, strict=True):
            ET.SubElement(strings, "string", name=key).text = label
        ET.indent(strings, space="  ")
        ET.ElementTree(strings).write(resources / directory / "roll_theme.xml", encoding="utf-8", xml_declaration=True)


if __name__ == "__main__":
    parser = argparse.ArgumentParser(description=__doc__)
    parser.add_argument("resources", type=Path)
    parser.add_argument("font_assets", type=Path)
    args = parser.parse_args()
    prepare(args.resources, args.font_assets)
