#!/usr/bin/env python3
"""Targeted V2 wallet+skins+professions class protocol audit, no game execution."""
import os,sys,re,subprocess,io,contextlib,hashlib,struct,collections
from pathlib import Path
from dotnet_sce.bundle import Bundle
exe=Path(sys.argv[1]).resolve();tool=sys.argv[2]
folder=Path(os.environ.get("RUNNER_TEMP","/tmp"))/"kabra-ui-v57-actual"
folder.mkdir(exist_ok=True,parents=True)
bundle=Bundle(str(exe),Bundle.find_bundle_offset(str(exe)))
with contextlib.redirect_stdout(io.StringIO()):
    assert bundle.read_bundle();bundle.extract_files(str(folder))
print("HASH",hashlib.sha256(exe.read_bytes()).hexdigest())
targets=[
("Kabra.Skins50.Client.dll","Kabra.Skins50.Client",r"(?:\\b)?Wallet|Tender|_wallet|Balance|_balance|Price|ThemeCatalog|Catalog\\s*=|Owned|_owned|Equipped|SendChatMsg|SendPacket|KABRA_|/kabra-|Review\\(|Confirm\\(|Receive\\(|Parse\\(|Consume\\(|SyncBlocked|Request|Refresh|Skin\\(|Buy|Purchase|Currency",650),
("Kabra.Professions.Client.dll","Intersect.Client.Interface.Game.KabraProfessions",r"Receive|Parse|KABRA_|Prof|SendChatMsg|Snapshot|Levels|number|xp|Level\\(|Get|Owner",500),
("Kabra.Exploration.Client.dll","",r"map|Map|Radar|Toggle|Open|Panel|Minimap|Popup|Fullscreen|BigMap|Expand|onClick|M\\b",230),
("Kabra.Swim.Client.dll","Kabra.Swim.Client.SwimClient",r"Jump|_jump|/kabra-swim63|Key|TrySend|Receive",150),
]
for asm,typ,pattern,cap in targets:
    dll=folder/asm
    if not dll.exists():print("MISSING",asm);continue
    if not typ:
       j=subprocess.run([tool,"--list","c",str(dll)],capture_output=True,text=True)
       classes=[x.partition(" ")[2].strip() for x in j.stdout.splitlines() if x.startswith("Class ") and "<>" not in x]
       print("OTHER_CLASSES",asm,str(classes[:100]))
       typ=next((x for x in classes if x.endswith(".Exploration")),classes[0])
    out=subprocess.run([tool,"-t",typ,str(dll)],capture_output=True,text=True,timeout=60)
    if out.returncode:print("FAIL",asm,typ,out.stderr[-700:]);continue
    lines=out.stdout.splitlines();reg=re.compile(pattern.replace("\\\\", "\\"),re.I)
    hits=[i for i,x in enumerate(lines) if reg.search(x)]
    print("MATCH_BEGIN",asm,typ,"linecount",len(lines),"HITS",len(hits))
    for i in hits[:cap]:
       x=lines[i].replace("\t","  ")
       if len(x)>390:x=x[:390]
       print(f"{i+1}: {x}")
    print("MATCH_END",asm)
    if asm == "Kabra.Skins50.Client.dll":
      for lo,hi in [(3405,3535),(3605,3709),(3770,3828),(3954,3983),(3970,4078),(4135,4225)]:
        print("SOURCE_RANGE_BEGIN",lo,hi)
        for i in range(lo-1,min(hi,len(lines))):
          line=lines[i]
          if len(line)>400:line=line[:400]+"..."
          print(f"L{i+1}: {line}")
        print("SOURCE_RANGE_END",lo,hi)
    if asm == "Kabra.Professions.Client.dll":
      for lo,hi in [(338,352),(365,388),(419,470)]:
        print("SOURCE_RANGE_BEGIN",lo,hi)
        for i in range(lo-1,min(hi,len(lines))): print(f"L{i+1}: {lines[i]}")
        print("SOURCE_RANGE_END",lo,hi)

# inspect one per-map PNG metadata without opening or exposing image contents
root=Path(sys.argv[3])
c=collections.Counter()
example=[]
for p in (root/"resources"/"gui").glob("kradar_*.png"):
  with p.open("rb") as f:b=f.read(24)
  if len(b)>23 and b[:8]==bytes.fromhex("89504e470d0a1a0a"):
    w,h=struct.unpack(">II",b[16:24]);c[(w,h)]+=1
    if len(example)<5: example.append((p.name,w,h))
print("KABRA_RADAR_IMAGE_DIMENSIONS",c.most_common(25))
print("RADAR_IMAGES_SAMPLE",example)
