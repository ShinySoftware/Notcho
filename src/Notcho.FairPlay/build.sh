#!/bin/sh
# Builds notcho-fairplay into $1 (default: ./bin/notcho-fairplay): for Apple silicon on a Mac, and with the system's own
# C compiler for the machine it runs on elsewhere (Linux).
set -e
here="$(cd "$(dirname "$0")" && pwd)"
out="${1:-$here/bin/notcho-fairplay}"
mkdir -p "$(dirname "$out")"
if [ "$(uname)" = Darwin ]; then
    compile="xcrun clang -O2 -arch arm64 -mmacosx-version-min=14.0"
    libraries=""
else
    # $CC, else whichever of cc, clang and gcc is there (the release's Linux machine has clang alone).
    compiler="${CC:-$(command -v cc || command -v clang || command -v gcc)}"
    compile="$compiler -O2"
    # playfair's MD5 uses sin(), which is in libm there.
    libraries="-lm"
fi
$compile -w \
    -o "$out" \
    "$here/main.c" \
    "$here/playfair/playfair.c" \
    "$here/playfair/omg_hax.c" \
    "$here/playfair/modified_md5.c" \
    "$here/playfair/sap_hash.c" \
    "$here/playfair/hand_garble.c" \
    $libraries
