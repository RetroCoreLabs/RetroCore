#!/bin/bash
# Builds RetroCore as one file on Linux and macOS. "build.sh --help" shows how to use it.
# The Windows script beside it, build.ps1, takes the same words: change both together.
set -euo pipefail

ROOT="$(cd "$(dirname "$0")" && pwd)"
DESKTOP="$ROOT/src/Apps/RetroCore.Desktop"
SYSTEM="$(uname -s)"

show_help() {
    cat <<'HELP'
Builds RetroCore as one file that needs no .NET on the computer that runs it.

  ./build.sh                build for this computer
  ./build.sh --install      build, then put RetroCore in the program menu with its logo
  ./build.sh --pin          the same as --install, and put it on the toolbar (GNOME) or Dock (macOS)
  ./build.sh --uninstall    remove the installed program, its icon and its menu entry
  ./build.sh linux-arm64    build for another system: linux-x64, linux-arm64, osx-x64, osx-arm64,
                            win-x64, win-arm64
  ./build.sh --help         show this text

Run --install again to update. Your machines, setups and disks are never touched.

The program is built to     publish/<system>/RetroCore
Linux installs it to        ~/.local/share/RetroCore/app/RetroCore
macOS installs it to        ~/Applications/RetroCore.app

Needed:
  .NET SDK, the version in src/global.json: https://dotnet.microsoft.com/download
  A GitHub login that may read the RetroIO and RetroFrame packages. With the GitHub program:
      gh auth login --scopes read:packages
      gh auth refresh --scopes read:packages      (when you are logged in already)
  or set RETROCORE_NUGET_USER and RETROCORE_NUGET_TOKEN.
HELP
}

fail() { echo "build.sh: $*" >&2; exit 1; }

INSTALL=no; PIN=no; UNINSTALL=no; RID=
for word in "$@"; do
    case "$word" in
        --help|-h)    show_help; exit 0 ;;
        --install)    INSTALL=yes ;;
        --pin)        INSTALL=yes; PIN=yes ;;
        --uninstall)  UNINSTALL=yes ;;
        linux-x64|linux-arm64|osx-x64|osx-arm64|win-x64|win-arm64)
                      [ -z "$RID" ] || fail "name one system only"
                      RID="$word" ;;
        *)            fail "unknown word '$word'. See ./build.sh --help" ;;
    esac
done

case "$SYSTEM" in Darwin) OWN=osx ;; Linux) OWN=linux ;; *) fail "for Linux and macOS. On Windows use build.ps1" ;; esac
case "$(uname -m)" in arm64|aarch64) OWN="$OWN-arm64" ;; *) OWN="$OWN-x64" ;; esac
RID="${RID:-$OWN}"
if [ "$UNINSTALL" = yes ] && [ "$INSTALL" = yes ]; then fail "--install and --uninstall do not go together"; fi
if [ "$INSTALL" = yes ] && [ "$RID" != "$OWN" ]; then fail "only $OWN can be installed on this computer"; fi

# Where the program goes. Only these places are written or removed.
DATA="${XDG_DATA_HOME:-$HOME/.local/share}"
LINUX_APP="$DATA/RetroCore/app"
MENU_ENTRY="$DATA/applications/retrocore.desktop"
ICONS="$DATA/icons/hicolor"
MAC_APP="$HOME/Applications/RetroCore.app"

refresh_menu() {
    if command -v update-desktop-database >/dev/null; then update-desktop-database -q "$DATA/applications" || true; fi
    if command -v gtk-update-icon-cache >/dev/null; then gtk-update-icon-cache -q -t "$ICONS" 2>/dev/null || true; fi
}

# The GNOME toolbar is a list of menu entries. Prints it, or nothing on another desktop.
gnome_toolbar() { gsettings get org.gnome.shell favorite-apps 2>/dev/null || true; }

uninstall_linux() {
    local list; list="$(gnome_toolbar)"
    case "$list" in *"'retrocore.desktop'"*)
        list="$(printf '%s' "$list" | sed "s/, 'retrocore.desktop'//; s/'retrocore.desktop', //; s/^\['retrocore.desktop'\]$/@as []/")"
        gsettings set org.gnome.shell favorite-apps "$list" ;;
    esac
    rm -f "$LINUX_APP/RetroCore" "$MENU_ENTRY"
    rmdir "$LINUX_APP" 2>/dev/null || true
    rm -f "$ICONS"/*/apps/retrocore.png "$ICONS/scalable/apps/retrocore.svg"
    refresh_menu
}

install_linux() {
    mkdir -p "$LINUX_APP" "$DATA/applications" "$ICONS/512x512/apps" "$ICONS/scalable/apps"
    # The new file takes the old one's place in one step, so a running RetroCore is not disturbed.
    cp "$PROGRAM" "$LINUX_APP/RetroCore.new"
    mv -f "$LINUX_APP/RetroCore.new" "$LINUX_APP/RetroCore"
    cp "$DESKTOP/Assets/RetroCore-512.png" "$ICONS/512x512/apps/retrocore.png"
    cp "$DESKTOP/Assets/RetroCore.svg" "$ICONS/scalable/apps/retrocore.svg"
    cat > "$MENU_ENTRY" <<ENTRY
[Desktop Entry]
Type=Application
Name=RetroCore
GenericName=Emulator
Comment=Emulator of old computers
Exec="$LINUX_APP/RetroCore"
Icon=retrocore
Terminal=false
StartupWMClass=RetroCore
Categories=System;Emulator;
ENTRY
    refresh_menu
    echo "Installed: $LINUX_APP/RetroCore"
}

pin_linux() {
    local list; list="$(gnome_toolbar)"
    case "$list" in
        "")                        echo "Not pinned: this desktop is not GNOME. Pin RetroCore from the program menu." ;;
        *"'retrocore.desktop'"*)   echo "RetroCore is on the toolbar already." ;;
        "@as []"|"[]")             gsettings set org.gnome.shell favorite-apps "['retrocore.desktop']"; echo "Pinned to the toolbar." ;;
        *)                         gsettings set org.gnome.shell favorite-apps "${list%]}, 'retrocore.desktop']"; echo "Pinned to the toolbar." ;;
    esac
}

install_mac() {
    local new="$MAC_APP.new" icons
    rm -rf "$new"
    mkdir -p "$new/Contents/MacOS" "$new/Contents/Resources"
    cp "$PROGRAM" "$new/Contents/MacOS/RetroCore"
    icons="$(mktemp -d)/RetroCore.iconset"
    mkdir "$icons"
    for size in 16 32 128 256 512; do
        sips -z $size $size "$DESKTOP/Assets/RetroCore-512.png" --out "$icons/icon_${size}x${size}.png" >/dev/null
    done
    iconutil -c icns -o "$new/Contents/Resources/RetroCore.icns" "$icons"
    rm -rf "$(dirname "$icons")"
    cat > "$new/Contents/Info.plist" <<'PLIST'
<?xml version="1.0" encoding="UTF-8"?>
<!DOCTYPE plist PUBLIC "-//Apple//DTD PLIST 1.0//EN" "http://www.apple.com/DTDs/PropertyList-1.0.dtd">
<plist version="1.0">
<dict>
  <key>CFBundleName</key><string>RetroCore</string>
  <key>CFBundleIdentifier</key><string>org.retrocorelabs.retrocore</string>
  <key>CFBundleExecutable</key><string>RetroCore</string>
  <key>CFBundleIconFile</key><string>RetroCore</string>
  <key>CFBundlePackageType</key><string>APPL</string>
  <key>NSHighResolutionCapable</key><true/>
</dict>
</plist>
PLIST
    # "-" signs for this computer only, without an Apple developer account.
    codesign --force --sign - "$new"
    rm -rf "$MAC_APP"
    mv "$new" "$MAC_APP"
    echo "Installed: $MAC_APP"
}

pin_mac() {
    if defaults read com.apple.dock persistent-apps 2>/dev/null | grep -q 'RetroCore\.app'; then
        echo "RetroCore is in the Dock already."
        return
    fi
    defaults write com.apple.dock persistent-apps -array-add "<dict><key>tile-data</key><dict><key>file-data</key><dict><key>_CFURLString</key><string>$MAC_APP</string><key>_CFURLStringType</key><integer>0</integer></dict></dict></dict>"
    killall Dock    # The Dock reads its list only when it starts; macOS starts it again by itself.
    echo "Added to the Dock."
}

if [ "$UNINSTALL" = yes ]; then
    if [ "$SYSTEM" = Darwin ]; then
        rm -rf "$MAC_APP"
        echo "RetroCore is removed. If it is in the Dock, drag it out."
    else
        uninstall_linux
        echo "RetroCore is removed."
    fi
    echo "Your machines, setups and disks are still there."
    exit 0
fi

DOTNET=dotnet
if [ -n "${DOTNET_ROOT:-}" ] && [ -x "$DOTNET_ROOT/dotnet" ]; then DOTNET="$DOTNET_ROOT/dotnet"; fi
command -v "$DOTNET" >/dev/null || fail "the .NET SDK is missing. Get it from https://dotnet.microsoft.com/download"
cd "$ROOT/src"      # src/global.json names the SDK version, src/nuget.config the package sources
"$DOTNET" --version >/dev/null || fail "the .NET SDK named in src/global.json is missing. Get it from https://dotnet.microsoft.com/download"

if [ -z "${RETROCORE_NUGET_TOKEN:-}" ] && command -v gh >/dev/null && gh auth token >/dev/null 2>&1; then
    RETROCORE_NUGET_USER="$(gh api user -q .login)" || fail "GitHub did not accept the login of gh. Run: gh auth login --scopes read:packages"
    RETROCORE_NUGET_TOKEN="$(gh auth token)"
    export RETROCORE_NUGET_USER RETROCORE_NUGET_TOKEN
fi

OUT="$ROOT/publish/$RID"
rm -rf "$OUT"
echo "Building RetroCore as one file for $RID. This takes some minutes the first time."
# nodeReuse:false: otherwise the build leaves idle .NET processes behind that hold files open.
if ! "$DOTNET" publish "$DESKTOP/RetroCore.Desktop.csproj" -c Release -r "$RID" -p:PublishProfile=SingleFile \
        -nodeReuse:false -v quiet -clp:ErrorsOnly -o "$OUT"; then
    fail "the build failed. If the lines above say 401, 403 or NU1301, the GitHub login is missing: see ./build.sh --help"
fi

case "$RID" in win-*) PROGRAM="$OUT/RetroCore.exe" ;; *) PROGRAM="$OUT/RetroCore" ;; esac
if [ "$(find "$OUT" -type f)" != "$PROGRAM" ]; then
    ls "$OUT" >&2
    fail "expected only $PROGRAM"
fi
echo "Built: $PROGRAM"

if [ "$INSTALL" = yes ]; then
    if [ "$SYSTEM" = Darwin ]; then install_mac; else install_linux; fi
fi
if [ "$PIN" = yes ]; then
    if [ "$SYSTEM" = Darwin ]; then pin_mac; else pin_linux; fi
fi
