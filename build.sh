#!/usr/bin/env bash
# Builds ViewmodelTuner.dll and the release zip.
#   GAME_DIR  folder of "7 Days To Die" (with 0_TFP_Harmony in Mods)
#   CSC       C# compiler command, for example "csc" or "dotnet /path/to/csc.dll"
set -euo pipefail
cd "$(dirname "$0")"
: "${GAME_DIR:?set GAME_DIR to the 7 Days To Die folder}"
CSC="${CSC:-csc}"
M="$GAME_DIR/7DaysToDie_Data/Managed"
R=()
for f in mscorlib netstandard System System.Core Assembly-CSharp Assembly-CSharp-firstpass LogLibrary UnityEngine UnityEngine.CoreModule UnityEngine.InputLegacyModule; do
  if [ -e "$M/$f.dll" ]; then R+=("-r:$M/$f.dll"); fi
done
# Newer game versions ship Harmony in Mods_Core instead of Mods.
H="$GAME_DIR/Mods/0_TFP_Harmony/0Harmony.dll"
[ -e "$H" ] || H="$GAME_DIR/Mods_Core/0_TFP_Harmony/0Harmony.dll"
$CSC -nologo -noconfig -nostdlib+ -target:library -optimize+ -deterministic+ -debug- -langversion:9 \
  -out:ViewmodelTuner/ViewmodelTuner.dll "${R[@]}" "-r:$H" src/ViewmodelTuner.cs
V=$(sed -n 's/.*<Version value="\([^"]*\)".*/\1/p' ViewmodelTuner/ModInfo.xml)
python3 - "$V" <<'P'
import sys, zipfile
out = 'ViewmodelTuner-%s.zip' % sys.argv[1]
with zipfile.ZipFile(out, 'w', zipfile.ZIP_DEFLATED) as z:
    for f in ('ModInfo.xml', 'ViewmodelTuner.dll', 'Config/Localization.csv', 'Config/XUi_Menu/windows.xml', 'Config/XUi_Menu/templates.xml'):
        z.write('ViewmodelTuner/' + f, 'ViewmodelTuner/' + f)
print(out)
P
