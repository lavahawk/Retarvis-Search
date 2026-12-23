#!/usr/bin/env bash
# Takes the newest EverythingToolbar release into this fork, builds, checks and restarts Retarvis Search.
#   update.sh            newest release      update.sh <tag or branch>   that one
#   update.sh --build    build and restart only          --no-start      leave the app closed
set -uo pipefail
cd "$(dirname "$0")/.."
BIN="EverythingToolbar.Launcher/bin/x64/Release/net8.0-windows10.0.17763.0"
want="" build_only="" start=1
for a in "$@"; do case "$a" in --build) build_only=1;; --no-start) start="";; *) want="$a";; esac; done

[ -f "$HOME/.dotnet-build/env.sh" ] || { echo "Build tools missing: $HOME/.dotnet-build/env.sh"; exit 1; }
. "$HOME/.dotnet-build/env.sh"

build() {
  # Only this program's own exe: a normal EverythingToolbar is left alone.
  taskkill /IM RetarvisSearch.exe /F >/dev/null 2>&1 && sleep 1
  bld /t:Restore /nr:false >/dev/null 2>&1
  local out; out=$(bld /nr:false 2>&1) || { echo "$out" | grep -E "error" | sort -u | head -20; return 1; }
  pwsh -NoProfile -File Retarvis/check.ps1 -Bin "$BIN"
}
launch() { [ -n "$start" ] && explorer.exe "$(cygpath -w "$BIN/RetarvisSearch.exe")"; return 0; }

if [ -n "$build_only" ]; then build && launch; exit; fi

[ -z "$(git status --porcelain)" ] || { echo "Commit your changes first."; exit 1; }
git remote get-url upstream >/dev/null 2>&1 || git remote add upstream https://github.com/srwi/EverythingToolbar.git
git fetch --quiet --tags upstream || exit 1
[ -n "$want" ] || want=$(git tag --list '[0-9]*' --sort=-v:refname | grep -E '^[0-9]+(\.[0-9]+)+$' | head -1)
if git merge-base --is-ancestor "$want" HEAD; then echo "Already on EverythingToolbar $want."; exit 0; fi

before=$(git rev-parse HEAD)
echo "Merging EverythingToolbar $want"
if ! git merge --no-edit --no-ff -m "merge: EverythingToolbar $want" "$want" >/dev/null 2>&1; then
  echo "These files changed on both sides:"; git diff --name-only --diff-filter=U
  git merge --abort; echo "Nothing was changed."; exit 2
fi
if ! build; then
  git reset --quiet --hard "$before"
  echo "$want does not build with our changes. Put back; rebuilding the version from before."; build && launch; exit 3
fi
launch
echo "Updated to EverythingToolbar $want. Push with: git push origin retarvis"
