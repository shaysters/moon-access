#!/bin/sh
# Builds everything and packs dist/MoonAccess.zip, the one download for all six games. The installer knows from
# loadstone-packages/moon-access.json (written by scripts/manifest.py) which part goes where:
#   remaster/       the loader (BepInEx) and the mod, for each remaster's folder
#   2011/           the mod for the 2011 games; MoonAccessStart.dll is for the two Minisodes only
#   keys/           the installer's question about the keyboard, one word each
# BepInEx comes from third_party/BepInEx_win_x64_5.4.23.5.zip (https://github.com/BepInEx/BepInEx/releases/tag/v5.4.23.5).
set -e
cd "$(dirname "$0")/.."
B=third_party/BepInEx_win_x64_5.4.23.5.zip; S=dist/stage
echo "82f9878551030f54657792c0740d9d51a09500eeae1fba21106b0c441e6732c4 *$B" | sha256sum -c --quiet
rm -rf dist/stage dist/build; mkdir -p "$S/remaster" "$S/2011/moonaccess" "$S/keys" "$S/licenses"
(cd src/MoonAccess && dotnet build -c Release -p:SkipDeploy=true -p:DevTools=false -o ../../dist/build/remaster 2>&1 | grep -E " error |Build succeeded" | sort -u)
(cd original/voice && dotnet build -c Release -o ../../dist/build/voice 2>&1 | grep -E " error |Build succeeded" | sort -u)
[ -f original/xpstart/MoonAccessStart.dll ] || { echo "run original/xpstart/build.bat first"; exit 1; }
python -I -c "import sys, zipfile; zipfile.ZipFile(sys.argv[1]).extractall(sys.argv[2])" "$B" "$S/remaster"; rm "$S/remaster/changelog.txt"
mkdir -p "$S/remaster/BepInEx/plugins"; cp dist/build/remaster/MoonAccess.dll src/MoonAccess/lib/prism/prism.dll "$S/remaster/BepInEx/plugins/"
M="$S/2011/moonaccess"; mkdir -p "$M/voice" "$M/sounds" "$M/names" "$M/lang"
cp original/mod/*.rb "$M/"; rm -f "$M/test.rb"; cp original/sounds/*.wav "$M/sounds/"
cp src/MoonAccess/Names/*.txt original/names/*.txt "$M/names/"; cp src/MoonAccess/Lang/*.txt "$M/lang/"
cp dist/build/voice/* "$M/voice/"; rm -f "$M"/voice/*.pdb
cp original/xpstart/MoonAccessStart.dll "$S/2011/"
printf full > "$S/keys/full.txt"; printf compact > "$S/keys/compact.txt"
cp -r licenses/. "$S/licenses/"
for f in README CHANGELOG; do cp $f.md "$S/MoonAccess-$f.md"; done; cp PlayerManual.md "$S/MoonAccess-MANUAL.md"
rm -f dist/MoonAccess.zip
python -I -c "
import os, sys, zipfile
stage, out = sys.argv[1:]
with zipfile.ZipFile(out, 'w', zipfile.ZIP_DEFLATED) as z:
    for d, _, files in sorted(os.walk(stage)):
        for f in sorted(files):
            p = os.path.join(d, f); z.write(p, os.path.relpath(p, stage))
" dist/stage dist/MoonAccess.zip
ls -l dist/MoonAccess.zip
