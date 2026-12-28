#!/usr/bin/env bash
# Down-level the bundled panel's syntax for the JavaScript engine that ships with iOS 12 (Safari 12, an
# ES2018-class engine): optional chaining and nullish coalescing become plain equivalents, everything
# else passes through. The modern runtime APIs the panel used were replaced at the source (ResizeObserver
# guards, matchAll, Array.at, globalThis), so this is syntax only. ES modules stay modules; every file
# that parses is rewritten in place.
#
# The target is es2018, not "safari12": esbuild's safari12 data asks for destructuring to be
# down-levelled, which it does not do; Safari 12's engine has destructuring and async/await already,
# so ES2018 is exactly the right floor (it still transforms the ES2020 ?. and ??).
#
# esbuild is the tool: CI installs it (npm install -g esbuild), a local build of the legacy target
# needs it on PATH once.
set -eu
dir="${1:?usage: transpile-panel.sh <www-dir>}"
esbuild="$(command -v esbuild || true)"
if [ -z "$esbuild" ]; then
  echo "transpile-panel.sh: esbuild not found — npm install -g esbuild" >&2
  exit 1
fi
count=0
while IFS= read -r -d '' f; do
  tmp="$f.esb.tmp"
  if ! "$esbuild" "$f" --target=es2018 --outfile="$tmp"; then
    echo "transpile-panel.sh: esbuild failed on $f" >&2
    rm -f "$tmp"
    exit 1
  fi
  mv "$tmp" "$f"
  count=$((count + 1))
done < <(find "$dir" -name '*.js' -print0)
echo "transpile-panel.sh: down-levelled $count files for the iOS 12 engine"