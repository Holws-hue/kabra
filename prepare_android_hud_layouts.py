"""Android-only HUD layout positions, without editing Windows client data.

The original Windows JSON is staged in a private CI runner. Modify only
the copied Android resources; no private GUI assets are committed to GitHub.
"""
import json
from pathlib import Path
import sys

resources = Path(sys.argv[1] if len(sys.argv) > 1 else "Kabra.Android/Assets/resources")
game = resources / "gui" / "layouts" / "game"
if not game.is_dir():
    raise SystemExit(f"ANDROID_HUD_LAYOUT_DIR_MISSING: {game}")

rules = {
    # Restore the original Windows reference: character panel upper left.
    "PlayerBox": {"Alignments": "Top,Left", "Margin": "12,12,0,0"},
    # Chat above the left thumbstick rather than directly under it.
    "ChatboxWindow": {"Alignments": "Left,Bottom", "Margin": "12,0,0,158"},
    # Native mobile slot bar shows real inventory/spells. The GWEN bar
    # continues to exist for HotbarItem.Activate() but must not draw twice.
    "HotbarWindow": {"Hidden": True},
    # Native mobile drawer has exact core inventory/spells/character keys.
    "MenuContainer": {"Hidden": True},
    "TargetBox": {"Alignments": "Top,CenterH", "Margin": "0,20,0,0"},
}
changed = []
for layout in game.glob("*.json"):
    basename = layout.name.split(".")[0]
    if basename not in rules:
        continue
    original = json.loads(layout.read_text(encoding="utf-8-sig"))
    for key, value in rules[basename].items():
        original[key] = value
    layout.write_text(json.dumps(original, ensure_ascii=False, indent=2) + "\n",
                      encoding="utf-8")
    changed.append(layout.name)

for required in ("PlayerBox.json", "HotbarWindow.json", "ChatboxWindow.json",
                 "MenuContainer.json", "TargetBox.json"):
    if required not in changed:
        raise SystemExit("ANDROID_HUD_LAYOUT_MISSING: " + required)
print("ANDROID_NATIVE_V54_HUD_LAYOUTS_PATCHED:", len(changed))
for name in changed:
    print("  HUD:", name)
