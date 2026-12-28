#!/bin/sh
# Builds the firmware and publishes it with the install page to GitHub Pages (branch gh-pages).
# firmware/version.txt decides the channel: 1.2.3-beta.4 goes to beta, 1.2.3 to stable and beta.
# site/publish.sh --page-only publishes changed pages and keeps the firmware that is already there.
# site/publish.sh --build-only leaves the finished page in site/build.
set -e
cd "$(dirname "$0")/.."
version=$(cat firmware/version.txt)
if echo "$version" | grep -qxE '[0-9]+\.[0-9]+\.[0-9]+'; then channels="stable beta"
elif echo "$version" | grep -qxE '[0-9]+\.[0-9]+\.[0-9]+-beta\.[0-9]+'; then channels="beta"
else echo "firmware/version.txt must look like 1.2.3 or 1.2.3-beta.4" >&2; exit 1; fi
if [ "$1" != --build-only ] && [ -n "$(git status --porcelain --untracked-files=no)" ]; then
  echo "Commit your changes first, so the published firmware matches the repo." >&2; exit 1
fi

[ "$1" = --page-only ] && channels=""
out=$PWD/site/build
rm -rf "$out"; mkdir -p "$out"
# Keep what the other channel already has.
git fetch -q origin gh-pages
for channel in stable beta; do
  if git cat-file -e "FETCH_HEAD:$channel" 2>/dev/null; then git archive FETCH_HEAD "$channel" | tar -x -C "$out"; fi
done
for channel in $channels; do
  if [ "$1" != --build-only ] && [ -f "$out/$channel/afterglow-$version.bin" ]; then
    echo "$version is already published. Boards only install a higher version, so raise firmware/version.txt." >&2; exit 1
  fi
done

# The TV app, for tv.html. Apps2Samsung signs it again for each person's TV.
rm -f tv/app/bin/Release/tizen90/*.tpk
"${DOTNET_ROOT:+$DOTNET_ROOT/}dotnet" build tv/app/AfterglowTv.csproj -c Release >/dev/null
cp tv/app/bin/Release/tizen90/*.tpk "$out/afterglow-tv.tpk"

if [ -n "$channels" ]; then
command -v idf.py >/dev/null || . "${IDF_PATH:-$HOME/esp/esp-idf}/export.sh" >/dev/null
idf.py -C firmware reconfigure build >/dev/null  # reconfigure picks up a changed version.txt
idf.py -C firmware merge-bin -o "$out/full.bin" >/dev/null
fi

cp -R site/*.html site/style.css site/img panel/icon.svg LICENSE.md THIRD-PARTY.txt "$out"
touch "$out/.nojekyll"
for channel in $channels; do
  dir=$out/$channel
  rm -rf "$dir"; mkdir "$dir"
  cp firmware/build/bootloader/bootloader.bin firmware/build/partition_table/partition-table.bin firmware/build/ota_data_initial.bin "$dir"
  cp firmware/build/afterglow.bin "$dir/afterglow-$version.bin"
  cp "$out/full.bin" "$dir/afterglow-$version-full.bin"
  (cd "$dir" && shasum -a 256 *.bin > SHA256SUMS)
  # Separate parts, so that updating leaves the saved settings between them alone.
  cat > "$dir/manifest.json" <<JSON
{
  "name": "Afterglow",
  "version": "$version",
  "new_install_prompt_erase": true,
  "new_install_improv_wait_time": 0,
  "builds": [{
    "chipFamily": "ESP32-S3",
    "parts": [
      { "path": "bootloader.bin", "offset": 0 },
      { "path": "partition-table.bin", "offset": 32768 },
      { "path": "ota_data_initial.bin", "offset": 61440 },
      { "path": "afterglow-$version.bin", "offset": 131072 }
    ]
  }]
}
JSON
done
rm -f "$out/full.bin"
echo "Built ${channels:+$version for: }${channels:-the pages only}"
[ "$1" = --build-only ] && exit 0

# One commit that replaces the last, so old builds do not pile up in the repo.
source=$(git rev-parse --short HEAD)
export GIT_INDEX_FILE="$(mktemp -d)/index"
git --work-tree="$out" add -Af .
tree=$(git write-tree)
message="Afterglow $version, built from $source"
[ -n "$channels" ] || message="Update the pages from $source"
commit=$(git commit-tree "$tree" -m "$message")
git push -f origin "$commit:refs/heads/gh-pages"

# The same files as a GitHub release, for people who look there.
if [ -n "$channels" ]; then
  dir=$out/${channels%% *}
  prerelease=; [ "$channels" = beta ] && prerelease=--prerelease
  gh release create "v$version" --target "$(git rev-parse HEAD)" --title "Afterglow $version" $prerelease --generate-notes \
    "$dir"/*.bin "$dir/SHA256SUMS" "$out/afterglow-tv.tpk" LICENSE.md THIRD-PARTY.txt
fi
