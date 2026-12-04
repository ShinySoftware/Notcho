#!/usr/bin/env bash
# Release notes from release-notes/<version>.md (see release-notes/README.md).
#
#   scripts/release-notes.sh 4.0.0            updates the published v4.0.0 release's name and notes
#   scripts/release-notes.sh 4.0.0 --print    prints the name, then the notes, without touching GitHub
#
# The release workflow runs it with --out <dir> to write title.txt and notes.md for `gh release create`.
set -euo pipefail

VERSION="${1:?usage: release-notes.sh <version> [--print | --out <dir>]}"
VERSION="${VERSION#v}"
MODE="${2:-}"
ROOT="$(cd "$(dirname "$0")/.." && pwd)"
FILE="$ROOT/release-notes/$VERSION.md"

if [ ! -f "$FILE" ]; then
  echo "No release notes for $VERSION: write release-notes/$VERSION.md first (see release-notes/README.md)." >&2
  exit 1
fi

# Releases before 1.4 shipped as Shiny Notch, and keep that name.
PRODUCT="Notcho"
IFS=. read -r MAJOR MINOR _ <<< "${VERSION%%-*}"
if [ "$MAJOR" -eq 0 ] || { [ "$MAJOR" -eq 1 ] && [ "$MINOR" -lt 4 ]; }; then
  PRODUCT="Shiny Notch"
fi

# The first line is the title when it's a "# " heading; the notes are the rest, without the blank lines after it.
FIRST="$(head -n 1 "$FILE")"
if [[ "$FIRST" == "# "* ]]; then
  TITLE="$PRODUCT $VERSION: ${FIRST#\# }"
  NOTES="$(tail -n +2 "$FILE" | sed '/./,$!d')"
else
  TITLE="$PRODUCT $VERSION"
  NOTES="$(cat "$FILE")"
fi

if [ -z "${NOTES//[[:space:]]/}" ]; then
  echo "release-notes/$VERSION.md has a title but no notes." >&2
  exit 1
fi

case "$MODE" in
  --print)
    printf '%s\n\n%s\n' "$TITLE" "$NOTES"
    ;;
  --out)
    OUT="${3:?--out needs a directory}"
    mkdir -p "$OUT"
    printf '%s' "$TITLE" > "$OUT/title.txt"
    printf '%s\n' "$NOTES" > "$OUT/notes.md"
    ;;
  "")
    printf '%s\n' "$NOTES" | gh release edit "v$VERSION" --title "$TITLE" --notes-file -
    echo "Updated v$VERSION: $TITLE"
    ;;
  *)
    echo "Unknown option $MODE" >&2
    exit 1
    ;;
esac
