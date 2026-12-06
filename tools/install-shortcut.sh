#!/usr/bin/env bash
# Installs an application-menu / desktop shortcut for RabbitRDP.Avalonia.
#
#   tools/install-shortcut.sh [APPDIR] [--remove]
#
# APPDIR is the folder that contains RabbitRDP.Avalonia (or the release
# launcher `rabbitrdp`). Without an argument the script tries the current
# directory, ~/rabbitrdp-run, publish/linux and publish/avalonia-linux.
set -euo pipefail

root="$(cd "$(dirname "${BASH_SOURCE[0]}")/.." && pwd)"
app_dir=""
remove=0

for arg in "$@"; do
    case "$arg" in
        --remove) remove=1 ;;
        -h|--help)
            sed -n '2,9p' "${BASH_SOURCE[0]}" | sed 's/^# \{0,1\}//'
            exit 0
            ;;
        -*)
            echo "unknown option: $arg" >&2
            exit 2
            ;;
        *)
            [[ -z "$app_dir" ]] || { echo "only one APPDIR is allowed" >&2; exit 2; }
            app_dir="$arg"
            ;;
    esac
done

desktop_dir="${XDG_DATA_HOME:-$HOME/.local/share}/applications"
icon_dir="${XDG_DATA_HOME:-$HOME/.local/share}/icons/hicolor/256x256/apps"
menu_file="$desktop_dir/rabbitrdp.desktop"

desktop_path="${XDG_DESKTOP_DIR:-}"
if [[ -z "$desktop_path" ]] && command -v xdg-user-dir >/dev/null 2>&1; then
    desktop_path="$(xdg-user-dir DESKTOP 2>/dev/null || true)"
fi
desktop_path="${desktop_path:-$HOME/Desktop}"
desktop_file="$desktop_path/RabbitRDP.desktop"
icon_file="$icon_dir/rabbitrdp.png"

if [[ $remove -eq 1 ]]; then
    rm -f "$menu_file" "$desktop_file" "$icon_file"
    command -v update-desktop-database >/dev/null 2>&1 && \
        update-desktop-database "$desktop_dir" >/dev/null 2>&1 || true
    echo "RabbitRDP shortcut removed."
    exit 0
fi

if [[ -z "$app_dir" ]]; then
    for candidate in "$PWD" "$HOME/rabbitrdp-run" "$root/publish/linux" "$root/publish/avalonia-linux"; do
        if [[ -x "$candidate/RabbitRDP.Avalonia" || -x "$candidate/rabbitrdp" ]]; then
            app_dir="$candidate"
            break
        fi
    done
fi

[[ -n "$app_dir" ]] || {
    echo "ERROR: pass the folder with RabbitRDP.Avalonia, e.g." >&2
    echo "  tools/install-shortcut.sh ~/rabbitrdp-run" >&2
    exit 1
}
app_dir="$(cd "$app_dir" && pwd)"

if [[ -x "$app_dir/rabbitrdp" ]]; then
    exec_path="$app_dir/rabbitrdp"
elif [[ -f "$app_dir/RabbitRDP.Avalonia" ]]; then
    chmod +x "$app_dir/RabbitRDP.Avalonia"
    exec_path="$app_dir/RabbitRDP.Avalonia"
else
    echo "ERROR: RabbitRDP.Avalonia was not found in $app_dir" >&2
    exit 1
fi

# Prefer the icon shipped with the package; fall back to the repository asset.
mkdir -p "$icon_dir" "$desktop_dir" "$(dirname "$desktop_file")"
if [[ -f "$app_dir/rabbitrdp.png" ]]; then
    cp -f "$app_dir/rabbitrdp.png" "$icon_file"
elif [[ -f "$app_dir/RabbitRDP.Avalonia.png" ]]; then
    cp -f "$app_dir/RabbitRDP.Avalonia.png" "$icon_file"
elif [[ -f "$root/rabbitrdp/Assets/favicon.png" ]]; then
    cp -f "$root/rabbitrdp/Assets/favicon.png" "$icon_file"
else
    echo "WARN: icon not found, the shortcut will use a generic icon" >&2
fi

write_desktop_file() {
    local path="$1"
    cat > "$path" <<EOF
[Desktop Entry]
Type=Application
Version=1.0
Name=RabbitRDP
GenericName=Remote Desktop
Comment=Every remote monitor in its own window
Exec="$exec_path" %U
Icon=$icon_file
Terminal=false
Categories=Network;RemoteAccess;
StartupWMClass=RabbitRDP.Avalonia
EOF
    chmod +x "$path"
}

write_desktop_file "$menu_file"
write_desktop_file "$desktop_file"

# GNOME-based desktops require the launcher to be marked as trusted.
if command -v gio >/dev/null 2>&1; then
    gio set "$desktop_file" metadata::trusted true >/dev/null 2>&1 || true
fi

if command -v update-desktop-database >/dev/null 2>&1; then
    update-desktop-database "$desktop_dir" >/dev/null 2>&1 || true
fi

echo "Shortcut installed:"
echo "  application menu: $menu_file"
echo "  desktop:          $desktop_file"
echo "  executable:       $exec_path"
