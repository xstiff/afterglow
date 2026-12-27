#!/bin/sh
# Builds the firmware and publishes the install page to GitHub Pages (branch gh-pages).
# site/publish.sh --build-only leaves the finished page in site/build.
set -e
cd "$(dirname "$0")/.."
if [ "$1" != --build-only ] && [ -n "$(git status --porcelain --untracked-files=no)" ]; then
  echo "Commit your changes first, so the published firmware matches the repo." >&2; exit 1
fi
command -v idf.py >/dev/null || . "${IDF_PATH:-$HOME/esp/esp-idf}/export.sh" >/dev/null
idf.py -C firmware build >/dev/null

out=site/build
rm -rf "$out"; mkdir -p "$out"
cp site/index.html panel/icon.svg "$out"
cp firmware/build/bootloader/bootloader.bin firmware/build/partition_table/partition-table.bin \
   firmware/build/ota_data_initial.bin firmware/build/afterglow.bin "$out"
touch "$out/.nojekyll"
version=$(sed -n 's/^static const char\* VERSION = "\(.*\)";/\1/p' firmware/main/main.cpp)
[ -n "$version" ]
# Separate parts, so that updating leaves the saved settings between them alone.
cat > "$out/manifest.json" <<JSON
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
      { "path": "afterglow.bin", "offset": 131072 }
    ]
  }]
}
JSON
echo "Built $version in $out"
[ "$1" = --build-only ] && exit 0

# One commit that replaces the last, so old builds do not pile up in the repo.
source=$(git rev-parse --short HEAD)
export GIT_INDEX_FILE="$(mktemp -d)/index"
git --work-tree="$out" add -Af .
tree=$(git write-tree)
commit=$(git commit-tree "$tree" -m "Afterglow $version, built from $source")
git push -f origin "$commit:refs/heads/gh-pages"
