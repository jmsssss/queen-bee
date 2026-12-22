#!/bin/bash
set -euo pipefail
cd "$(dirname "$0")/.."
source tools/env.sh
rid="${1:-osx-arm64}"
case "$rid" in
osx-arm64) out="$PWD/artifacts/0.4.0/$rid/Queen Bee.app/Contents/MacOS"; mkdir -p "$out"; cp packaging/Info.plist "$out/../Info.plist" ;;
win-x64) out="$PWD/artifacts/0.4.0/$rid" ;;
*) exit 2 ;;
esac
for p in Desktop Agent Runtime.Worker Cli; do
  dotnet publish "src/QueenBee.$p" -r "$rid" -c Release --no-restore --self-contained true -o "$out"
done
node packaging/stage-runtime.mjs "$rid" "$out"
if [ "$rid" = osx-arm64 ]; then
  for f in QueenBee.Desktop QueenBee.Agent QueenBee.Runtime.Worker nx; do
    test -x "$out/$f"; lipo "$out/$f" -verify_arch arm64; file "$out/$f"
  done
  plutil -lint "$out/../Info.plist"
  hdiutil create -ov -format UDZO -volname "Queen Bee Dev" -srcfolder "$PWD/artifacts/0.4.0/$rid" "$PWD/artifacts/0.4.0/QueenBee-$rid-dev.dmg"
  shasum -a 256 "artifacts/0.4.0/QueenBee-$rid-dev.dmg" >"artifacts/0.4.0/QueenBee-$rid-dev.dmg.sha256"
else
  file "$out/"{QueenBee.Desktop,QueenBee.Agent,QueenBee.Runtime.Worker,nx}.exe
  (cd "$out"; zip -q -X -r -FS "../QueenBee-$rid-dev.zip" .)
  shasum -a 256 "artifacts/0.4.0/QueenBee-$rid-dev.zip" >"artifacts/0.4.0/QueenBee-$rid-dev.zip.sha256"
fi
