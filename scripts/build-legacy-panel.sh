#!/usr/bin/env bash
# Optional Safari 12 build. The agent embeds the source tree, so use --in-place
# in a clean checkout before publishing it. See docs/OLD-BROWSER.md.
set -euo pipefail

if [[ $# -gt 1 || ( $# -eq 1 && ${1:-} != --in-place ) ]]; then
  echo "Usage: $0 [--in-place]" >&2
  exit 2
fi
command -v npx >/dev/null || { echo "Missing npx. Install Node.js with npm first." >&2; exit 1; }

root="$(cd "$(dirname "${BASH_SOURCE[0]}")/.." && pwd)"
cd "$root/android/app/src/main/assets/www"
mkdir -p "$root/dist"
stage="$(mktemp -d "$root/dist/.www-legacy.XXXXXX")"
trap 'rm -rf "$stage"' EXIT

# Stage both modes so a syntax error cannot leave half the panel rewritten.
# Use a NUL-delimited list and an array even on the Bash 3.2 shipped with macOS.
find . -type f -name '*.js' -print0 > "$stage/inputs"
files=()
while IFS= read -r -d '' file; do files+=("$file"); done < "$stage/inputs"
[[ -s "$stage/inputs" ]] || { echo "No panel scripts found." >&2; exit 1; }
if [[ ${1:-} != --in-place ]]; then
  cp -R . "$stage/www"
fi

# Safari 12 accepts catch without a binding, but the ES2018 parser does not.
# No bundle or format conversion: classic scripts stay classic and imports keep their paths.
npx --yes esbuild@0.25.0 "${files[@]}" --target=safari12,chrome80 --supported:optional-catch-binding=false \
  --outbase=. --outdir="$stage/www" --allow-overwrite --charset=utf8 --legal-comments=inline --log-level=warning

if [[ ${1:-} == --in-place ]]; then
  cp -R "$stage/www/." .
  echo "Updated ${#files[@]} scripts in $PWD"
else
  dest="$root/dist/www-legacy"
  # Replace the tree so files removed from the source disappear on the next build.
  if [[ -e "$dest" || -L "$dest" ]]; then mv "$dest" "$stage/previous"; fi
  mv "$stage/www" "$dest"
  echo "Built ${#files[@]} scripts and copied panel assets to $dest"
fi
