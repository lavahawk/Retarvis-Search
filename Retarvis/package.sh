#!/usr/bin/env bash
# Makes RetarvisSearch_<version>.zip and RetarvisSearchSetup_<version>.exe in the folder given
# (default: the one above this repository). The setup needs Inno Setup 6; TEST_SETUP=1 makes a trial one.
set -euo pipefail
cd "$(dirname "$0")/.."
BIN="EverythingToolbar.Launcher/bin/x64/Release/net8.0-windows10.0.17763.0"
version=$(git describe --tags --match '[0-9]*' | sed 's/-\([0-9]*\)-g.*/-r\1/')
out="$(cd "${1:-..}" && pwd)/RetarvisSearch_$version.zip"
work=$(mktemp -d); mkdir "$work/RetarvisSearch"
cp -r "$BIN/." "$work/RetarvisSearch/"
find "$work" \( -name '*.pdb' -o -name '*.xml' \) -delete
# The native DLLs name the folder they were built in; blank the user name, keeping the length.
perl -pi -e 'BEGIN { binmode STDIN; binmode STDOUT } s/(\\Users\\)([^\\\0]+)/$1 . ("x" x length $2)/ge' "$work"/RetarvisSearch/Everything*[34].dll
cp LICENSE "$work/RetarvisSearch/LICENSE.txt"
cp -r EverythingToolbar/Retarvis/Assets/Fonts/licenses "$work/RetarvisSearch/font-licenses"
rm -f "$out"
(cd "$work" && powershell.exe -NoProfile -Command "Compress-Archive -Path RetarvisSearch -DestinationPath '$(cygpath -w "$out")'")
echo "$out"
iscc="$LOCALAPPDATA/Programs/Inno Setup 6/ISCC.exe"; [ -f "$iscc" ] || iscc="/c/Program Files (x86)/Inno Setup 6/ISCC.exe"
if [ -f "$iscc" ]; then
  MSYS2_ARG_CONV_EXCL='*' "$iscc" /Q "/DVersion=$version" "/DFiles=$(cygpath -w "$work/RetarvisSearch")" ${TEST_SETUP:+/DTest} \
    "/O$(cygpath -w "$(dirname "$out")")" "$(cygpath -w "$PWD/Retarvis/setup.iss")"
else
  echo "No Inno Setup: only the zip was made." >&2
fi
rm -rf "$work"
