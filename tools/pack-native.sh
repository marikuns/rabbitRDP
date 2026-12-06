#!/usr/bin/env bash
# Stages native runtime files and packs RabbitRDP.Native into the local feed.
#
#   tools/pack-native.sh [--skip-native] [--version X.Y.Z] [--configuration Release] [--no-cache]
#
# The package contains runtimes/<rid>/native/* for the current host. Build the
# package on each target OS (or combine the staged native/out/runtime trees)
# when a single package must support several RIDs.
set -euo pipefail

root="$(cd "$(dirname "${BASH_SOURCE[0]}")/.." && pwd)"
configuration="Release"
version=""
skip_native=0
no_cache=0

while [[ $# -gt 0 ]]; do
    case "$1" in
        --skip-native) skip_native=1 ;;
        --no-cache) no_cache=1 ;;
        --version) version="${2:-}"; shift ;;
        --configuration) configuration="${2:-}"; shift ;;
        -h|--help) sed -n '2,10p' "${BASH_SOURCE[0]}" | sed 's/^# \{0,1\}//'; exit 0 ;;
        *) echo "unknown option: $1" >&2; exit 2 ;;
    esac
    shift
done

fail() { echo "ERROR: $*" >&2; exit 1; }

# NuGet.config points at this folder; create it before any restore/property query.
mkdir -p "$root/artifacts/packages"

if [[ -z "$version" ]]; then
    version="$(dotnet msbuild "$root/RabbitRDP.Native/RabbitRDP.Native.csproj" \
        -nologo -getProperty:RabbitRdpNativeVersion 2>/dev/null | tail -1)"
    [[ -n "$version" ]] || version="$(sed -n 's:.*<Version>\(.*\)</Version>.*:\1:p' "$root/Directory.Build.props" | head -1)"
fi
[[ -n "$version" ]] || fail "Version was not found in Directory.Build.props"

system="$(uname -s)"
machine="$(uname -m)"
case "$system" in
    Linux) rid="linux-$( [[ "$machine" == "aarch64" || "$machine" == "arm64" ]] && echo arm64 || echo x64 )" ;;
    Darwin) rid="osx-$( [[ "$machine" == "arm64" ]] && echo arm64 || echo x64 )" ;;
    *) fail "unsupported host: $system $machine" ;;
esac

if [[ $skip_native -eq 0 ]]; then
    bash "$root/native/build.sh" "$configuration"
fi

shimdir="$root/native/out/shim/lib"
runtime="$root/native/out/runtime/$rid"
feed="$root/artifacts/packages"

shimext="so"
[[ "$system" == "Darwin" ]] && shimext="dylib"
shim="$shimdir/libsuperrdp_shim.$shimext"
[[ -f "$shim" ]] || fail "shim was not found: $shim (run native/build.sh)"

rm -rf "$runtime"
mkdir -p "$runtime" "$feed"
cp -f "$shim" "$runtime/"

# Bundle non-system libraries next to the shim. The .NET host adds this
# directory to the native search path; rpath/install_name handles the shim's
# own dependencies at load time.
if [[ "$system" == "Linux" ]]; then
    excluded='^(linux-vdso|ld-linux|/lib.*/libc\.so|/lib.*/libm\.so|/lib.*/libpthread\.so|/lib.*/libdl\.so|/lib.*/librt\.so|/lib.*/libresolv\.so|/lib.*/libnsl\.so|/lib.*/libutil\.so|/lib.*/libcrypt\.so)'
    while IFS= read -r line; do
        lib="$(awk '{for (i = 1; i <= NF; i++) if ($i == "=>") { print $(i + 1); exit }}' <<<"$line")"
        [[ -n "$lib" && "$lib" == /* && -f "$lib" ]] || continue
        if [[ "$lib" =~ $excluded ]]; then continue; fi
        cp -f "$lib" "$runtime/"
    done < <(ldd "$shim" 2>/dev/null || true)
elif [[ "$system" == "Darwin" ]]; then
    while IFS= read -r lib; do
        [[ "$lib" == /usr/lib/* || "$lib" == /System/Library/* || ! -f "$lib" ]] && continue
        cp -f "$lib" "$runtime/"
    done < <(otool -L "$shim" 2>/dev/null | tail -n +2 | awk '{print $1}')
    # Homebrew dylibs keep absolute install names; the release packager rewrites
    # them to @loader_path. For a local feed on the build machine this is enough.
fi

if [[ $no_cache -eq 0 ]]; then
    cache_root="${NUGET_PACKAGES:-$HOME/.nuget/packages}"
    cache="$cache_root/rabbitrdp.native/$version"
    if [[ -d "$cache" ]]; then rm -rf "$cache"; fi
fi

dotnet pack "$root/RabbitRDP.Native/RabbitRDP.Native.csproj" \
    -c "$configuration" -o "$feed" -nologo \
    -p:PackageVersion="$version" -p:Version="$version"

echo "OK: $feed/RabbitRDP.Native.$version.nupkg ($rid)"
