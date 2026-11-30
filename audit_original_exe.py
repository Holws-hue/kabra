#!/usr/bin/env python3
"""Read-only audit of the exact uploaded Kabra Online.exe.

Do not execute the Windows application. Report file fingerprint and managed
types/method *names* related to running, stamina and survival. No literals,
credentials, private keys, binaries or full decompilation are logged.
"""
import hashlib
import os
from pathlib import Path
import re
import subprocess
import sys
import json

EXE = Path(sys.argv[1] if len(sys.argv) > 1 else "Kabra Online.exe")
TEMP = Path(os.environ.get("RUNNER_TEMP", ".")) / "kabra-audit-extracted"
TOKEN = re.compile(
    r"(?i)(kabra|run(?:ning)?|sprint|dash|stamina|endurance|fatigu|"
    r"exhaust|hunger|thirst|bleed|hemorr|oxygen|drown|swim|"
    r"sleep|surviv|hungr|hydrate|rest|water|wound|"
    r"correr|corrida|cansancio|aguante|hambre|sed$|hemorrag|"
    r"oxigen|nadar|sue[nñ]o|deshidr|aliment|vital|status|"
    r"condition|needs|host|packet)"
)
STOP = re.compile(r"(?i)^(system|microsoft|mono|mscorlib|netstandard)\.")
SHA = hashlib.sha256()
with EXE.open("rb") as file:
    while chunk := file.read(1024 * 1024):
        SHA.update(chunk)
print("KABRA_BINARY_AUDIT_BEGIN", flush=True)
print("EXE", EXE.name, "SIZE", EXE.stat().st_size, "SHA256", SHA.hexdigest(), flush=True)
try:
    import pefile
    pe = pefile.PE(str(EXE), fast_load=True)
    print("PE", hex(pe.FILE_HEADER.Machine), "CLR_HEADER_RVA",
          hex(pe.OPTIONAL_HEADER.DATA_DIRECTORY[14].VirtualAddress),
          flush=True)
except Exception as ex:
    print("PE_PARSE_FAILED", type(ex).__name__, str(ex)[:250], flush=True)

def describe_assembly(p):
    import dnfile
    try:
        d = dnfile.dnPE(str(p), fast_load=False)
    except Exception as ex:
        return {"name": p.name, "error": str(ex)[:100]}
    if not getattr(d, "net", None):
        return {"name": p.name, "managed": False}
    tables = getattr(d.net, "mdtables", None)
    types = [str(x.TypeName) for x in getattr(getattr(tables, "TypeDef", None), "rows", []) or []]
    method_rows = getattr(getattr(tables, "MethodDef", None), "rows", []) or []
    methods = [str(x.Name) for x in method_rows]
    found_types = [v for v in types if TOKEN.search(v) and not STOP.search(v)]
    found_methods = [v for v in methods if TOKEN.search(v) and not STOP.search(v)]
    return {"name": p.name, "managed": True, "types":len(types), "methods":len(methods),
            "matching_types":found_types[:120],"matching_methods":list(dict.fromkeys(found_methods))[:120]}

with EXE.open("rb") as f:
    marker_scan = f.read()
for needle in [b"DOTNETBUNDLE", b"Intersect.Client", b"runtimeconfig.json",
               b".deps.json", b"Kabra Online.dll"]:
    print("BINARY_MARKER", needle.decode("ascii", "replace"), marker_scan.find(needle), flush=True)

assemblies = [EXE]
if not any("managed" in (desc:=describe_assembly(EXE)) and desc["managed"] for _ in [0]):
    TEMP.mkdir(parents=True,exist_ok=True)
    print("EXE_NOT_DIRECT_MANAGED_ATTEMPT_SINGLE_FILE_EXTRACT", flush=True)
    try:
        # The published dotnet-sce CLI has a bug (args.input_path vs args.file).
        # Call its read-only bundle parser directly instead of using its CLI.
        from dotnet_sce.bundle import Bundle
        offset = Bundle.find_bundle_offset(str(EXE.resolve()))
        print("DOTNET_BUNDLE_OFFSET", offset, flush=True)
        if offset is not None:
            bundle = Bundle(str(EXE.resolve()), offset)
            if bundle.read_bundle():
                bundle.extract_files(str(TEMP.resolve()))
                print("BUNDLE_EXTRACT_EXIT", 0, flush=True)
            else:
                print("BUNDLE_EXTRACT_EXIT", 2, flush=True)
        else:
            print("BUNDLE_EXTRACT_EXIT", 3, flush=True)
        assemblies += [p for p in TEMP.rglob("*") if p.suffix.lower() in (".dll",".exe")]
        print("EXTRACTED_ASSEMBLY_COUNT", len(assemblies)-1, flush=True)
        print("EXTRACTED_ENTRY_NAMES", sorted(x.name for x in assemblies[1:]
            if not STOP.search(x.name))[:90], flush=True)
    except Exception as ex:
        print("BUNDLE_EXTRACT_FAILED", type(ex).__name__, str(ex)[:250], flush=True)
else:
    print("EXE_DIRECT_MANAGED", flush=True)
print("ASSEMBLY_INSPECTION_BEGIN", flush=True)
counts = 0
priority = [
    "Kabra.Survival68.Client.dll", "Kabra.Motion.Client.dll",
    "Kabra.Movement.Smooth.dll", "Kabra.Swim.Client.dll",
    "Kabra.Controls.V36.dll", "Kabra.Input.V37.dll",
    "Kabra.Hud.Layout.dll", "Kabra.Hud36.Client.dll",
    "Kabra.Minimap49.Client.dll", "Kabra.MobileCast.Client.dll",
    "Intersect Client Core.dll", "Intersect Client.dll",
]
lookup = {p.name: p for p in assemblies}
for file_name in priority:
    a = lookup.get(file_name)
    if not a: continue
    info = describe_assembly(a)
    print("TARGET_ASSEMBLY_METADATA",json.dumps(info,ensure_ascii=False),flush=True)
    counts += 1
print("TARGET_MODULES_FOUND", counts, flush=True)
print("ASSEMBLY_MATCHING_COUNT",counts,flush=True)
print("KABRA_BINARY_AUDIT_END", flush=True)
