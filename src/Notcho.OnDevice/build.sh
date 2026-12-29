#!/bin/sh
# Builds libNotchoOnDevice.dylib for Apple silicon into $1 (default: ./bin/libNotchoOnDevice.dylib): the C functions the
# Mac head calls to reach the system's on-device language model. For macOS 14, as Notcho is, with FoundationModels
# weakly linked: below macOS 26 the library still loads and says the model isn't there.
set -e
here="$(cd "$(dirname "$0")" && pwd)"
out="${1:-$here/bin/libNotchoOnDevice.dylib}"
mkdir -p "$(dirname "$out")"
xcrun swiftc -O -target arm64-apple-macos14.0 -emit-library -module-name NotchoOnDevice \
    -Xlinker -weak_framework -Xlinker FoundationModels \
    -Xlinker -install_name -Xlinker @rpath/libNotchoOnDevice.dylib \
    -o "$out" \
    "$here/OnDeviceModel.swift"
