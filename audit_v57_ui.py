#!/usr/bin/env python3
"""Inspect actual V2 UI module interfaces without executing Kabra Online.exe.
Inspect only named class/method regions; report to private GitHub Action logs.
"""
import os,io,contextlib,re,sys,subprocess,hashlib
from pathlib import Path
from dotnet_sce.bundle import Bundle
exe=Path(sys.argv[1]).resolve();tool=sys.argv[2];dest=Path(os.environ.get("RUNNER_TEMP","/tmp"))/"kabra-v57-extracted"
dest.mkdir(exist_ok=True,parents=True)
bundle=Bundle(str(exe),Bundle.find_bundle_offset(str(exe)))
with contextlib.redirect_stdout(io.StringIO()):
  assert bundle.read_bundle()
  bundle.extract_files(str(dest))
print("KABRA_V57_SOURCE_HASH",hashlib.sha256(exe.read_bytes()).hexdigest(),flush=True)
specs=[
("Kabra.Minimap49.Client.dll",r".+",r"map|radar|minimap|tile|draw|image|open|show|toggle|texture|window|M\b",440),
("Kabra.AccountBank.Client.dll",r"Coins|Wallet|Bank|Balance|Currency|Account|Gold|Silver|Bronze",r"coin|wallet|gold|silver|bronze|copper|money|balance|currency|Item|Packet|server|format|Read",500),
("Kabra.Hud.Layout.dll",r"KabraHud|Wallet|Coin|Target|Hud|Money",r"coin|wallet|target|player|gold|silver|bronze|paperdoll|dock|money|currency|font|design",560),
("Kabra.Skins50.Client.dll",r".+",r"buy|purchase|shop|offer|price|skin|brush|currency|wallet|balance|equip|sender|packet|ChatMsg|PlayerBox|Target|Show|Open|Button",620),
("Kabra.Professions.Client.dll",r".+",r"profession|skill|menu|tab|show|open|level|exp|mine|fish|lumber|wood|craft|button|window",550),
("Kabra.Profile36.Client.dll",r".+",r"character|tab|profession|wardrobe|vestuario|profesiones|button|window|open|show|toggle|select|profile|currency",520),
("Kabra.Ficha14.ClientStyle.dll",r".+",r"character|tab|profession|wardrobe|vestuario|profesiones|button|window|open|show|toggle|select|profile|currency",450),
("Kabra.Swim.Client.dll",r"SwimClient$",r"Jump|_jump|/kabra-swim63|Press|Key|TrySend|Initialize|Tick|Render|Draw|Request",510),
("Kabra.Motion.Client.dll",r"KabraMotion$",r"Coin|Currency|Bronze|Silver|Gold|Hud|Map|Minimap|PlayerBox|OpenMap",250),
("Kabra.Presentation.V33.dll",r".+",r"map|character|inventory|profession|wardrobe|tab|skin|coin|widget",250),
]
for asm,classregex,wordregex,budget in specs:
  p=dest/asm
  if not p.exists(): print("MISSING_ASSEMBLY",asm);continue
  listing=subprocess.run([tool,"--list","c",str(p)],text=True,capture_output=True,timeout=40)
  cls=[x.partition(" ")[2].strip() for x in listing.stdout.splitlines() if x.startswith("Class ") and "<>" not in x and "<Module>" not in x]
  print("MODULE_CLASSES",asm,str(cls[:70]),flush=True)
  selected=[c for c in cls if re.search(classregex,c,re.I)]
  if not selected: selected=cls[:1]
  for typ in selected[:5]:
    decomp=subprocess.run([tool,"-t",typ,str(p)],capture_output=True,text=True,timeout=50)
    if decomp.returncode:print("DECOMP_FAILED",asm,typ,decomp.stderr[-220:]);continue
    a=decomp.stdout.splitlines();reg=re.compile(wordregex,re.I);indices=[i for i,line in enumerate(a) if reg.search(line)]
    chosen=set(range(min(30,len(a))))
    for i in indices[:65]:
      chosen.update(range(max(0,i-5),min(len(a),i+12)))
    print("MODULE_BEGIN",asm,typ,"TOTAL",len(a),"MATCHES",len(indices),flush=True)
    previous=-4
    for i in sorted(chosen)[:budget]:
      if i>previous+1:print("...")
      line=re.sub(r"(?:\d{1,3}\.){3}\d{1,3}","[PRIVATE_IP]",a[i])
      if len(line)>330:line=line[:330]+"..."
      print(f"L{i+1}: {line}",flush=True)
      previous=i
    print("MODULE_END",asm,typ,flush=True)
