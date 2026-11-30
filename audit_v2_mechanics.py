#!/usr/bin/env python3
"""Show specific game mechanics from decompiled *private* V2 assemblies.

Do not execute Windows binaries. Do not copy modules to a public repo.
Print line-numbered method context and exact signatures for port design.
"""
import sys,os,re,contextlib,io,subprocess,hashlib
from pathlib import Path
from dotnet_sce.bundle import Bundle
exe=Path(sys.argv[1]).resolve()
ilspy=sys.argv[2]
dest=Path(os.environ.get("RUNNER_TEMP","/tmp"))/"kabra-v2-unpacked"
dest.mkdir(parents=True,exist_ok=True)
offset=Bundle.find_bundle_offset(str(exe))
if offset is None: raise SystemExit("NOT_DOTNET_BUNDLE")
bundle=Bundle(str(exe),offset)
with contextlib.redirect_stdout(io.StringIO()):
    if not bundle.read_bundle(): raise SystemExit("BUNDLE_FAILURE")
    bundle.extract_files(str(dest))
print("KABRA_SOURCE_HASH",hashlib.sha256(exe.read_bytes()).hexdigest(),flush=True)
targets=[
("Kabra.Motion.Client.dll","Intersect.Client.Interface.Game.KabraMotion",r"RunHeld|RunNative|LocateSprint|_stamina|StaminaHeader|StaminaTarget|SendChatMsg|RunPressed|_desired|_mayBeRunning|StaminaHud\.Present|_runKey|Move|KABRA_STAM|CanAct|Install|Patch|Register|Hook|Bootstrap"),
("Kabra.Survival68.Client.dll","Kabra.Survival68.Client.SurvivalClient",r"UpdateStatus|_status|Hunger|Thirst|Bleeding|KABRA_|Read|Packet|Receive|OnMessage|Install|Uninstall|Hook|Register|Init|Refresh|Tick|Name"),
("Kabra.Sleep696.Client.dll","",r"sleep|sleeping|fatigue|tired|rest|sue|cans|zz|event|KABRA_|Read|Packet|Register|Tick|Hud|Install|Update"),
("Kabra.Swim.Client.dll","Kabra.Swim.Client.SwimClient",r"oxygen|underwater|swim|water|KABRA_|Packet|Install|Read|Update|State"),
("Kabra.Motion.Client.dll","Kabra.StaminaHud",r"Present|Amount|Max|Current|Exhaust"),
]
for asm,typ,pattern in targets:
    dll=dest/asm
    if not dll.is_file(): print("DLL_NOT_FOUND",asm); continue
    if not typ:
        l=subprocess.run([ilspy,"--list","c",str(dll)],capture_output=True,text=True,timeout=30)
        types=[x.partition(" ")[2].strip() for x in l.stdout.splitlines() if x.startswith("Class ")]
        typ=next((t for t in types if "Sleep" in t or "Fatigue" in t), "")
        if not typ: print("TYPE_NOT_FOUND",asm,types[:35]);continue
    c=subprocess.run([ilspy,"-t",typ,str(dll)],capture_output=True,text=True,timeout=45)
    if c.returncode:print("FAILED",asm,typ,c.stderr[-500:]);continue
    lines=c.stdout.splitlines()
    p=re.compile(pattern,re.IGNORECASE)
    indices=[i for i,l in enumerate(lines) if p.search(l)]
    # For each region show at most 30 lines with merges to bound log.
    selected=set(range(min(40,len(lines))))
    for i in indices[:105]:
        selected.update(range(max(0,i-10),min(i+20,len(lines))))
    order=sorted(selected)
    print("BEGIN_SELECTED",asm,typ,"TOTAL_LINES",len(lines),"MATCHES",len(indices),"OUTPUT_LINES",len(order),flush=True)
    prev=-5
    for i in order[:900]:
        if i>prev+1: print("... SKIP ...")
        line=lines[i]
        line=re.sub(r"(?:\d{1,3}\.){3}\d{1,3}","[PRIVATE_HOST]",line)
        line=re.sub(r"(?i)(privatekey|password|token|secret)\s*=\s*\"[^\"]+\"",r'\1="[REDACTED]"',line)
        if len(line)>400:line=line[:400]+"..."
        print(f"L{i+1}: {line}",flush=True)
        prev=i
    print("END_SELECTED",asm,typ,flush=True)
