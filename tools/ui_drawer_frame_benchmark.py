"""Measure real swipe-open frames on a connected, unlocked Launcher Volume Test device."""
import argparse
import csv
import io
import json
import re
import statistics
import subprocess
import time
import xml.etree.ElementTree as ET
from pathlib import Path

parser = argparse.ArgumentParser()
parser.add_argument("--serial", required=True)
parser.add_argument("--samples", type=int, default=5)
parser.add_argument("--output", required=True)
parser.add_argument("--resume", action="store_true", help="Continue interrupted measurements of the same build and device.")
args = parser.parse_args()
package = "com.kevlog.launcher.volumeqa"
component = package + "/com.launcher.home.MainActivity"

def shell(command):
    return subprocess.check_output(["adb", "-s", args.serial, "shell", command],
                                   timeout=30, encoding="utf-8", errors="replace")

def hierarchy():
    for _ in range(3):
        raw = shell("f=$(mktemp /data/local/tmp/launcher-frames.XXXXXXXX); "
                    'uiautomator dump --compressed "$f" >/dev/null && cat "$f"; rm -f "$f"')
        if "<?xml" in raw and "</hierarchy>" in raw:
            return ET.fromstring(raw[raw.index("<?xml"):raw.index("</hierarchy>")+12])
        time.sleep(.5)
    raise RuntimeError("Could not read Android UI hierarchy")

def frames(text):
    result = {}
    for section in text.split("---PROFILEDATA---"):
        lines = [line.strip() for line in section.splitlines() if line.strip()]
        if not lines or not lines[0].startswith("Flags,"):
            continue
        for row in csv.DictReader(lines):
            if row.get("Flags") != "0":
                continue
            fields = {k:int(v) for k,v in row.items() if k and v}
            if fields["FrameCompleted"] < (1 << 62):
                result[fields["IntendedVsync"]] = fields
    return result

samples = []
if args.resume and Path(args.output).is_file():
    samples = json.loads(Path(args.output).read_text(encoding="utf-8"))
for mode in ("cold", "warm"):
    for trial in range(args.samples):
        if any(s["mode"] == mode and s["trial"] == trial+1 for s in samples):
            continue
        if "showing=true" in shell("dumpsys window policy | grep -m1 showing="):
            raise RuntimeError("Unlock the test device before measuring")
        stop = f"am force-stop --user 0 {package}; " if mode == "cold" else ""
        shell(stop + f"am start -W --user 0 -a android.intent.action.MAIN -c android.intent.category.HOME -n {component}")
        nodes = list(hierarchy().iter("node"))
        button = next((n for n in nodes if n.get("package")==package and n.get("content-desc")=="Volume"), None)
        if button is None:
            raise RuntimeError("Start on the English test launcher's wallpaper home")
        width, height = map(int, re.findall(r"\d+", nodes[0].get("bounds"))[-2:])
        x, y1, y2 = int(width*.28), int(height*.72), int(height*.31)
        prev = frames(shell(f"dumpsys gfxinfo {package} framestats"))
        before = max(prev,default=0)
        raw = shell(f"dumpsys gfxinfo {package} reset >/dev/null; input swipe {x} {y1} {x} {y2} 240; sleep 0.45; dumpsys gfxinfo {package} framestats")
        sample = [v for k,v in sorted(frames(raw).items()) if k>before]
        after = list(hierarchy().iter("node"))
        if not any(n.get("package")==package and (n.get("content-desc")=="Close app drawer" or n.get("class")=="android.widget.EditText") for n in after):
            raise RuntimeError("Swipe did not open drawer")
        if len(sample)<2:
            raise RuntimeError("Too few rendered frames to measure")
        cost = [(f["FrameCompleted"]-f["IntendedVsync"])/1e6 for f in sample]
        missed = sum(f["FrameCompleted"]>f["FrameDeadline"] for f in sample)
        # FrameStats are hardware-renderer frame costs, not touch-to-photon timestamps.
        item = dict(mode=mode, trial=trial+1, frames=len(sample), missed=missed,
                    first_ms=round(cost[0],2), worst_ms=round(max(cost),2),
                    p90_ms=round(sorted(cost)[int(.9*(len(cost)-1))],2))
        samples.append(item)
        print(item,flush=True)
        with open(args.output,"w",encoding="utf-8") as out:
            json.dump(samples,out,indent=2)

for mode in ("cold","warm"):
    subset = [s for s in samples if s["mode"]==mode]
    print(mode,{k:statistics.median(s[k] for s in subset) for k in ("worst_ms","first_ms","p90_ms","missed")})
