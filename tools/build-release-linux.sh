#!/usr/bin/env bash
# Builds the Linux release artifacts for RabbitRDP.Avalonia.
#
#   dist/RabbitRDP-<version>-linux-x64.tar.gz
#   dist/RabbitRDP-<version>-x86_64.AppImage      (with --appimage)
#
# The native shim and its non-system shared libraries are bundled under libs/;
# the launcher points LD_LIBRARY_PATH there. glibc and the loader are always
# taken from the target system.
set -euo pipefail

root="$(cd "$(dirname "${BASH_SOURCE[0]}")/.." && pwd)"
dist="$root/dist"
skip_native=0
make_appimage=0

while [[ $# -gt 0 ]]; do
    case "$1" in
        --skip-native) skip_native=1 ;;
        --appimage) make_appimage=1 ;;
        -h|--help)
            sed -n '2,12p' "${BASH_SOURCE[0]}" | sed 's/^# \{0,1\}//'
            exit 0
            ;;
        *) echo "unknown option: $1" >&2; exit 2 ;;
    esac
    shift
done

fail() { echo "ERROR: $*" >&2; exit 1; }

command -v dotnet >/dev/null 2>&1 || fail "dotnet was not found (install the .NET 8 SDK)"
command -v tar >/dev/null 2>&1 || fail "tar was not found"

version="$(sed -n 's:.*<Version>\(.*\)</Version>.*:\1:p' "$root/Directory.Build.props" | head -1)"
[[ -n "$version" ]] || fail "Version was not found in Directory.Build.props"

if [[ $skip_native -eq 0 ]]; then
    echo "Building native shim..."
    bash "$root/native/build.sh"
fi

shim="$root/native/out/shim/lib/libsuperrdp_shim.so"
[[ -f "$shim" ]] || fail "libsuperrdp_shim.so was not found at $shim"

package="RabbitRDP-$version-linux-x64"
stage="$dist/$package"
archive="$dist/$package.tar.gz"

rm -rf "$stage" "$archive"
mkdir -p "$stage/libs" "$stage/LICENSES"

echo "Publishing RabbitRDP.Avalonia $version..."
dotnet publish "$root/RabbitRDP.Avalonia/RabbitRDP.Avalonia.csproj" \
    -c Release -r linux-x64 --self-contained true \
    -p:PublishSingleFile=false \
    -p:Version="$version" -o "$stage" -nologo

cp -f "$shim" "$stage/libs/"

# Bundle the shim's non-system dependencies. The dynamic loader and glibc are
# intentionally left to the target distribution.
excluded='^(linux-vdso|ld-linux|/lib.*/libc\.so|/lib.*/libm\.so|/lib.*/libpthread\.so|/lib.*/libdl\.so|/lib.*/librt\.so|/lib.*/libresolv\.so|/lib.*/libnsl\.so|/lib.*/libutil\.so|/lib.*/libcrypt\.so)'
while IFS= read -r line; do
    lib="$(awk '{for (i = 1; i <= NF; i++) if ($i == "=>") { print $(i + 1); exit }}' <<<"$line")"
    [[ -n "$lib" && "$lib" == /* && -f "$lib" ]] || continue
    if [[ ! "$lib" =~ $excluded ]]; then
        cp -f "$lib" "$stage/libs/"
    fi
done < <(ldd "$shim" 2>/dev/null || true)

# The Avalonia app also links SkiaSharp/HarfBuzz from the publish output.
for lib in "$root"/native/out/shim/lib/*.so*; do
    [[ -f "$lib" ]] && cp -f "$lib" "$stage/libs/" || true
done

cat > "$stage/rabbitrdp" <<'LAUNCHER'
#!/bin/sh
HERE=$(dirname "$(readlink -f "$0")")
export LD_LIBRARY_PATH="$HERE/libs${LD_LIBRARY_PATH:+:$LD_LIBRARY_PATH}"
exec "$HERE/RabbitRDP.Avalonia" "$@"
LAUNCHER
chmod +x "$stage/rabbitrdp" "$stage/RabbitRDP.Avalonia"

cp -f "$root/rabbitrdp/config.example.json" "$stage/config.example.json"
cp -f "$root/LICENSE" "$stage/LICENSE"
cp -f "$root/THIRD_PARTY_LICENSES.md" "$stage/THIRD_PARTY_LICENSES.md"
cp -f "$root/SOURCE.md" "$stage/SOURCE.md"

for pair in \
    "native/third_party/freerdp/LICENSE:FreeRDP-LICENSE.txt" \
    "native/third_party/openssl/LICENSE.txt:OpenSSL-LICENSE.txt" \
    "native/third_party/zlib/LICENSE:zlib-LICENSE.txt" \
    "native/third_party/ffmpeg/LICENSE.txt:FFmpeg-LICENSE.txt"; do
    src="${pair%%:*}"; dst="${pair##*:}"
    [[ -f "$root/$src" ]] && cp -f "$root/$src" "$stage/LICENSES/$dst" || true
done

cp -f "$root/rabbitrdp/Assets/favicon.png" "$stage/rabbitrdp.png"

cat > "$stage/rabbitrdp.desktop" <<'DESKTOP'
[Desktop Entry]
Type=Application
Name=RabbitRDP
Comment=Every remote monitor in its own window
Exec=rabbitrdp %U
Icon=rabbitrdp
Terminal=false
Categories=Network;RemoteAccess;
StartupWMClass=RabbitRDP.Avalonia
DESKTOP

# Never ship real credentials, agent instructions, logs or build-only symbols.
rm -f "$stage/config.json"
rm -f "$stage"/*.pdb
leaks="$(find "$stage" -type f \( -name 'config.json' -o -name '*.log' -o -name '.env' \
    -o -name 'AGENTS*.md' -o -name '*.pem' -o -name '*.pfx' -o -name '*.snk' \) -print)"
if [[ -n "$leaks" ]]; then
    echo "ERROR: forbidden files in the package:" >&2
    echo "$leaks" >&2
    exit 1
fi

( cd "$stage" && find . -type f ! -name SHA256SUMS -print0 \
    | sort -z | xargs -0 sha256sum > SHA256SUMS )

echo "Creating $archive..."
tar -C "$dist" -czf "$archive" "$package"

if [[ $make_appimage -eq 1 ]]; then
    appdir="$dist/RabbitRDP-$version.AppDir"
    appimage="$dist/RabbitRDP-$version-x86_64.AppImage"
    rm -rf "$appdir" "$appimage"
    mkdir -p "$appdir/usr/lib/rabbitrdp" \
             "$appdir/usr/share/icons/hicolor/256x256/apps" \
             "$appdir/usr/share/applications"

    cp -a "$stage/." "$appdir/usr/lib/rabbitrdp/"
    cp -f "$stage/rabbitrdp.png" "$appdir/rabbitrdp.png"
    cp -f "$stage/rabbitrdp.png" "$appdir/usr/share/icons/hicolor/256x256/apps/rabbitrdp.png"
    cp -f "$stage/rabbitrdp.desktop" "$appdir/rabbitrdp.desktop"
    cp -f "$stage/rabbitrdp.desktop" "$appdir/usr/share/applications/rabbitrdp.desktop"

    cat > "$appdir/AppRun" <<'APPRUN'
#!/bin/sh
HERE=$(dirname "$(readlink -f "$0")")
export LD_LIBRARY_PATH="$HERE/usr/lib/rabbitrdp/libs${LD_LIBRARY_PATH:+:$LD_LIBRARY_PATH}"
exec "$HERE/usr/lib/rabbitrdp/RabbitRDP.Avalonia" "$@"
APPRUN
    chmod +x "$appdir/AppRun"

    tool="$(command -v appimagetool || true)"
    if [[ -z "$tool" ]]; then
        tool="$dist/appimagetool-x86_64.AppImage"
        if [[ ! -x "$tool" ]]; then
            echo "Downloading appimagetool..."
            curl -fsSL -o "$tool" \
                https://github.com/AppImage/AppImageKit/releases/download/continuous/appimagetool-x86_64.AppImage
            chmod +x "$tool"
        fi
    fi

    echo "Creating $appimage..."
    APPIMAGE_EXTRACT_AND_RUN=1 ARCH=x86_64 "$tool" "$appdir" "$appimage"
    rm -rf "$appdir"
    echo "AppImage: $appimage"
fi

echo "Linux package: $archive"
echo "Version: $version"
