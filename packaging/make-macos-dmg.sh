#!/bin/bash
# Builds Simitone.app (self-contained, macOS) and packages it as a .dmg.
#
#   ./packaging/make-macos-dmg.sh [--with-game-data "<The Sims path>"] [--version X.Y.Z]
#
# --with-game-data copies a The Sims 1 installation into the app and writes SimsPath.txt so the
# packaged app opens straight into that installation on first launch. Such a build is NOT
# redistributable: it contains your copy of the game.
set -euo pipefail

ROOT="$(cd "$(dirname "${BASH_SOURCE[0]}")/.." && pwd)"
CONFIG=Release
VERSION="$(git -C "$ROOT" describe --tags --abbrev=0 2>/dev/null | sed 's/^v//' || true)"
VERSION="${VERSION:-0.8.22}"
GAME_PATH=""
RID=osx-arm64
APP_NAME=Simitone
OUT="$ROOT/publish"

while [[ $# -gt 0 ]]; do
  case "$1" in
    --with-game-data) GAME_PATH="${2%/}"; shift 2 ;;
    --version) VERSION="$2"; shift 2 ;;
    --rid) RID="$2"; shift 2 ;;
    *) echo "unknown option: $1" >&2; exit 2 ;;
  esac
done

if [[ "$(uname)" != "Darwin" ]]; then
  echo "This script builds a macOS .app/.dmg and must run on macOS." >&2
  exit 1
fi

echo "==> publishing ($RID, $CONFIG, version $VERSION)"
rm -rf "$OUT/$RID"
dotnet publish "$ROOT/Client/Simitone/Simitone.Desktop/Simitone.Desktop.csproj" \
  -c "$CONFIG" -r "$RID" --self-contained true \
  -o "$OUT/$RID" \
  /p:TreatWarningsAsErrors=false /p:WarningsAsErrors="" \
  /p:UseMonoGameNative=false

SRC_APP="$OUT/$RID/Simitone.Desktop.app"
if [[ ! -d "$SRC_APP" ]]; then
  echo "expected app bundle not found: $SRC_APP" >&2
  exit 1
fi

STAGE="$OUT/dmg"
rm -rf "$STAGE"
mkdir -p "$STAGE"
APP="$STAGE/$APP_NAME.app"
cp -R "$SRC_APP" "$APP"

BUNDLE_MACOS="$APP/Contents/MacOS"

# MonoGame resolves content from <exe>/../Resources on macOS; the flat publish output lives next
# to the executable, so mirror it into the bundle the same way the build does.
rsync -a --exclude 'Simitone.Desktop.app' --exclude 'Monogame' --exclude 'Resources' \
      "$OUT/$RID/" "$BUNDLE_MACOS/"
( cd "$BUNDLE_MACOS" && ln -sfn libSDL2-2.0.0.dylib libSDL2.dylib && rm -rf Resources && ln -sfn . Resources )
if [[ -d "$OUT/$RID/Monogame/MacOS" ]]; then
  mkdir -p "$BUNDLE_MACOS/Monogame/MacOS"
  cp -R "$OUT/$RID/Monogame/MacOS/." "$BUNDLE_MACOS/Monogame/MacOS/"
fi

# Eto names the bundle Simitone.Desktop; present it as Simitone.
PLIST="$APP/Contents/Info.plist"
/usr/libexec/PlistBuddy -c "Set :CFBundleName $APP_NAME" "$PLIST" 2>/dev/null || true
/usr/libexec/PlistBuddy -c "Set :CFBundleIdentifier com.mdonaberger.simitone" "$PLIST" 2>/dev/null || true
/usr/libexec/PlistBuddy -c "Set :CFBundleShortVersionString $VERSION" "$PLIST" 2>/dev/null || true
/usr/libexec/PlistBuddy -c "Set :CFBundleVersion $VERSION" "$PLIST" 2>/dev/null || true

if [[ -n "$GAME_PATH" ]]; then
  if [[ ! -f "$GAME_PATH/GameData/Behavior.iff" ]]; then
    echo "'$GAME_PATH' does not look like The Sims 1 (missing GameData/Behavior.iff)" >&2
    exit 1
  fi
  echo "==> bundling game data from $GAME_PATH"
  mkdir -p "$APP/Contents/Resources/Game"
  rsync -a --exclude 'UserData*' --exclude '.git' --exclude '.DS_Store' \
        "$GAME_PATH/" "$APP/Contents/Resources/Game/"
  # Relative to the executable so the app works from /Applications, a mounted .dmg, or anywhere else.
  printf '../Resources/Game/\n' > "$BUNDLE_MACOS/SimsPath.txt"
fi

# Ad-hoc sign so Gatekeeper accepts the bundle structure once quarantine is cleared.
codesign --force --sign - "$APP" >/dev/null 2>&1 || \
  echo "warning: ad-hoc code signing failed; run 'xattr -dr com.apple.quarantine Simitone.app' after copying" >&2

echo "==> building dmg"
DMG="$OUT/$APP_NAME-$VERSION-$RID.dmg"
rm -f "$DMG"
ln -sfn /Applications "$STAGE/Applications"
hdiutil create -volname "$APP_NAME" -srcfolder "$STAGE" -ov -format UDZO -quiet "$DMG"

echo "==> done"
ls -lh "$DMG"
