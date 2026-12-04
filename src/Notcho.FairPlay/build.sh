#!/bin/sh
# Builds notcho-fairplay for Apple silicon into $1 (default: ./bin/notcho-fairplay).
set -e
here="$(cd "$(dirname "$0")" && pwd)"
out="${1:-$here/bin/notcho-fairplay}"
mkdir -p "$(dirname "$out")"
xcrun clang -O2 -arch arm64 -mmacosx-version-min=14.0 -w \
    -o "$out" \
    "$here/main.c" \
    "$here/playfair/playfair.c" \
    "$here/playfair/omg_hax.c" \
    "$here/playfair/modified_md5.c" \
    "$here/playfair/sap_hash.c" \
    "$here/playfair/hand_garble.c"
