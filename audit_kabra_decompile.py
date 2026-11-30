#!/usr/bin/env python3
"""Read-only .NET single-file Kabra plugin decompilation for private CI.

Emits selected class/method excerpts and saves complete target C# decompilation
to private-runner artifact. It does NOT execute the original EXE or client.
"""
from pathlib import Path
import subprocess,sys,os,io,contextlib,json,re,hashlib
from dotnet_sce.bundle import Bundle

exe=Path(sys.argv[1]).resolve()
tools=Path(sys.argv[2]).resolve()
root=Path(os.environ.get("RUNNER_TEMP","/tmp"))/"kabra-v56-code-audit"
extracted=root/"assemblies"
report=root/"target-source"
extracted.mkdir(parents=True,exist_ok=True)
report.mkdir(parents=True,exist_ok=True)
offset=Bundle.find_bundle_offset(str(exe))
if offset is None:raise SystemExit("DOTNET_BUNDLE_OFFSET_NOT_FOUND")
bundle=Bundle(str(exe),offset)
with contextlib.redirect_stdout(io.StringIO()) as audit_logs:
    if not bundle.read_bundle():raise SystemExit("DOTNET_BUNDLE_PARSE_FAILED")
    bundle.extract_files(str(extracted))
print("EXE_SHA256",hashlib.sha256(exe.read_bytes()).hexdigest(),flush=True)
print("BUNDLE_FILE_COUNT",len(bundle.embedded_files),flush=True)

target_names=[
  "Kabra.Motion.Client.dll",
  "Kabra.Survival68.Client.dll",
  "Kabra.Swim.Client.dll",
  "Kabra.Movement.Smooth.dll",
  "Kabra.Controls.V36.dll",
  "Kabra.Input.V37.dll",
]
keywords=re.compile(r"(?i)(RunHeld|LocateSprint|RunNative|Stamina|Sprint|Hunger|Thirst|Bleed|Surviv|Oxygen|Swim|Rest|Sleep|Fatigue|CanRun|SetRun|Hook|Packet|Input|UpdateStatus|Tick|Plugin|PluginLoaded|Install|Initialize|Harmony|Bind|Sync)")
# Strip network addresses and assignment of literal tokens if they appear inside excerpts.
def clean(text):
    text=re.sub(r"(?:\d{1,3}\.){3}\d{1,3}", "[IP_REDACTED]",text)
    text=re.sub(r"(?i)(password|secret|token|privatekey)\s*=\s*\"[^\"]+\"",r'\1="[REDACTED]"',text)
    return text
for name in target_names:
    assembly=extracted/name
    if not assembly.is_file():
        print("MISSING_TARGET_ASSEMBLY",name,flush=True)
        continue
    stem=name[:-4]
    listing=subprocess.run([str(tools),"--list","c",str(assembly)],text=True,capture_output=True,timeout=45)
    if listing.returncode!=0:
        print("ILSPY_LIST_FAILED",name,listing.stderr[-250:],flush=True)
        continue
    classes=[line.partition(" ")[2].strip() for line in listing.stdout.splitlines() if line.startswith("Class ")]
    print("ASSEMBLY_CLASSES",name,len(classes),json.dumps(classes[:70],ensure_ascii=False),flush=True)
    wanted=[x for x in classes if any(x.endswith("."+y) or x==y for y in (
        "KabraMotion","StaminaHud","KabraPeerInput","SurvivalClient",
        "SwimClient","KabraSmoothMovement","Status","KabraPadPreferences",
        "KabraInput","KabraControl"))]
    wanted+= [x for x in classes if keywords.search(x) and x not in wanted][:5]
    for typ in wanted[:9]:
        p=subprocess.run([str(tools),"-t",typ,str(assembly)],capture_output=True,text=True,timeout=55)
        if p.returncode!=0:
            print("DECOMPILE_FAILED",name,typ,p.stderr[-250:],flush=True)
            continue
        src=p.stdout
        fname=report/(stem+"_"+re.sub(r"[^A-Za-z0-9_]","_",typ)+".cs")
        fname.write_text(src,encoding="utf-8")
        lines=src.splitlines()
        indices=[i for i,x in enumerate(lines) if keywords.search(x)]
        selected=set(range(min(65,len(lines))))
        for i in indices[:28]:
            selected.update(range(max(0,i-13),min(len(lines),i+31)))
        values=[(i+1,clean(lines[i])) for i in sorted(selected)]
        print("CLASS",typ,"LINES",len(lines),"SELECTED",len(values),flush=True)
        print("BEGIN_SOURCE_EXCERPT",typ,flush=True)
        for idx,val in values[:260]:
            if val.strip():print(f"L{idx}: {val[:220]}",flush=True)
        print("END_SOURCE_EXCERPT",typ,flush=True)
print("DECOMPILED_REPORT_DIR",report)
