#!/usr/bin/env bash
# Builds the native shim against FreeRDP on Linux/macOS.
#
# FreeRDP is resolved in this order:
#   1. native/out/deps/freerdp (the source-built prefix, same layout as Windows)
#   2. system packages (pkg-config: freerdp3, freerdp-client3, winpr3)
#
# Usage: native/build.sh [Configuration]
set -euo pipefail

ROOT="$(cd "$(dirname "${BASH_SOURCE[0]}")" && pwd)"
CONFIGURATION="${1:-Release}"
SYSTEM="$(uname -s | tr '[:upper:]' '[:lower:]')"
MACHINE="$(uname -m)"
OUT="$ROOT/out"
BUILD="$OUT/build/$SYSTEM-$MACHINE/$CONFIGURATION"
DEPS="${SRDP_DEPS_DIR:-$OUT/deps}"
INSTALL="$OUT/shim"

command -v cmake >/dev/null 2>&1 || { echo "cmake not found" >&2; exit 1; }
command -v ninja >/dev/null 2>&1 || { echo "ninja not found" >&2; exit 1; }

CMAKE_ARGS=(
  -S "$ROOT"
  -B "$BUILD"
  -G Ninja
  -DCMAKE_BUILD_TYPE="$CONFIGURATION"
  -DCMAKE_INSTALL_PREFIX="$INSTALL"
  -DSRDP_DEPS_DIR="$DEPS"
)

if [ -d "$DEPS/freerdp" ]; then
  echo "FreeRDP prefix: $DEPS/freerdp"
  CMAKE_ARGS+=("-DCMAKE_PREFIX_PATH=$DEPS/freerdp")
  export PKG_CONFIG_PATH="$DEPS/freerdp/lib/pkgconfig:$DEPS/freerdp/lib64/pkgconfig${PKG_CONFIG_PATH:+:$PKG_CONFIG_PATH}"
else
  echo "FreeRDP prefix: system packages"
fi

cmake "${CMAKE_ARGS[@]}"

JOBS="$(getconf _NPROCESSORS_ONLN 2>/dev/null || echo 2)"
cmake --build "$BUILD" --config "$CONFIGURATION" -j "$JOBS"
cmake --install "$BUILD"

EXT="so"
[ "$SYSTEM" = "darwin" ] && EXT="dylib"
LIB="$INSTALL/lib/libsuperrdp_shim.$EXT"
[ -f "$LIB" ] || { echo "shim library missing: $LIB" >&2; exit 1; }

if command -v nm >/dev/null 2>&1; then
  echo
  echo "== exported symbols =="
  if [ "$SYSTEM" = "darwin" ]; then
    nm -g "$LIB" | grep ' _srdp_' || true
  else
    nm -D --defined-only "$LIB" | grep ' srdp_' || true
  fi
fi

echo
echo "OK: $LIB"
