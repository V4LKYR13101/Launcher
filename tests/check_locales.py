"""Check all Android translation keys, plural forms and .NET format arguments."""
import re
import xml.etree.ElementTree as ET
from pathlib import Path

ROOT = Path(__file__).resolve().parents[1]
ANDROID_NAME = "{http://schemas.android.com/apk/res/android}name"
FORMAT_ARG = re.compile(r"(?<!\{)\{\d+(?:,[^}:]+)?(?::[^}]+)?\}(?!\})")


def entries(directory):
    catalog = {}
    for path in sorted(directory.glob("*.xml")):
        for item in ET.parse(path).getroot():
            if item.tag not in ("string", "plurals") or item.get("translatable") == "false":
                continue
            key = item.attrib["name"]
            if key in catalog:
                raise ValueError(f"{path}: repeated key {key}")
            forms = {"string": item} if item.tag == "string" else {v.attrib["quantity"]: v for v in item}
            catalog[key] = {
                form: sorted(FORMAT_ARG.findall("".join(node.itertext()))) for form, node in forms.items()
            }
            if not all("".join(node.itertext()).strip().strip('"') for node in forms.values()):
                raise ValueError(f"{path}: empty translation for {key}")
    return catalog


def main():
    phone = ROOT / "src/Launcher/Resources"
    locales = [node.attrib[ANDROID_NAME] for node in ET.parse(phone / "xml/launcher_locales.xml").getroot()]
    if not {"en", "es", "sv"}.issubset(locales):
        raise ValueError(f"Required locales absent from picker: {locales}")
    for manifest in ("AndroidManifest.xml", "AndroidManifest.Play.xml"):
        app = ET.parse(phone.parent / manifest).find("application")
        assert app.get(ANDROID_NAME.replace("}name", "}localeConfig")) == "@xml/launcher_locales", manifest
    for module in (phone, ROOT / "src/Launcher.Wear/Resources", ROOT / "src/Launcher.WatchFace/res"):
        reference = entries(module / "values")
        for locale in (lang for lang in locales if lang != "en"):
            translated = entries(module / ("values-" + locale))
            differences = [key for key in sorted(reference.keys() | translated.keys())
                           if reference.get(key) != translated.get(key)]
            if differences:
                raise ValueError(f"{module.parent.name}/{locale}: key, plural or format mismatch: {differences}")
            print(f"{module.parent.name}/{locale}: {len(reference)} translated entries")


if __name__ == "__main__":
    main()
