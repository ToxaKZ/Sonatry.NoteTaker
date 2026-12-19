#!/bin/bash
set -euo pipefail

usage() {
  cat <<'USAGE'
Usage: build-macos.sh --output /new/Sonatry.NoteTaker.app \
  --core /native/libsonatry_core.dylib --data /native/libsonatry_data.dylib \
  --capture-helper '/native/Sonatry Capture.app' [--rid osx-arm64|osx-x64] \
  [--notices /generated/license-inventory]

Builds a self-contained, ad-hoc signed local bundle. The output must not exist.
Models, recordings, configuration and credentials are not included.
USAGE
}

output=""; core=""; data=""; helper=""; rid=""; notices=""
while [[ $# -gt 0 ]]; do
  case "$1" in
    --help) usage; exit 0 ;;
    --output|--core|--data|--capture-helper|--rid|--notices)
      if [[ $# -lt 2 ]]; then usage >&2; exit 2; fi
      case "$1" in
        --output) output="$2" ;; --core) core="$2" ;; --data) data="$2" ;;
        --capture-helper) helper="$2" ;; --rid) rid="$2" ;; --notices) notices="$2" ;;
      esac
      shift 2 ;;
    *) usage >&2; exit 2 ;;
  esac
done
if [[ "$(uname -s)" != Darwin || -z "$output" || -z "$core" || -z "$data" || -z "$helper" ]]; then
  usage >&2; exit 2
fi
if [[ -z "$rid" ]]; then
  case "$(uname -m)" in arm64) rid=osx-arm64 ;; x86_64) rid=osx-x64 ;; *) exit 2 ;; esac
fi
case "$rid" in osx-arm64) architecture=arm64 ;; osx-x64) architecture=x86_64 ;; *) usage >&2; exit 2 ;; esac
for command in dotnet xcrun codesign ditto file lipo plutil; do command -v "$command" >/dev/null; done
for library in "$core" "$data"; do
  if [[ ! -f "$library" ]]; then echo "Native library not found: $library" >&2; exit 2; fi
  lipo -verify_arch "$architecture" "$library"
done
if [[ ! -x "$helper/Contents/MacOS/Sonatry.Capture.MacOS" || ! -f "$helper/Contents/Info.plist" ]]; then
  echo "Provide the complete Sonatry Capture.app bundle." >&2; exit 2
fi
lipo -verify_arch "$architecture" "$helper/Contents/MacOS/Sonatry.Capture.MacOS"
if [[ -n "$notices" && ! -f "$notices/inventory.json" ]]; then
  echo "The notices directory must contain a generated inventory.json." >&2; exit 2
fi
if [[ "$output" != *.app || -e "$output" || -L "$output" ]]; then
  echo "Choose a new .app output path; existing output is never overwritten." >&2; exit 2
fi

script_dir="$(cd "$(dirname "$0")" && pwd)"
repository="$(cd "$script_dir/.." && pwd)"
core="$(cd "$(dirname "$core")" && pwd)/$(basename "$core")"
data="$(cd "$(dirname "$data")" && pwd)/$(basename "$data")"
helper="$(cd "$helper" && pwd)"
mkdir -p "$(dirname "$output")"
output="$(cd "$(dirname "$output")" && pwd)/$(basename "$output")"
mkdir "$output"
work=""
complete=false
cleanup() {
  [[ -z "$work" ]] || rm -rf "$work"
  if [[ "$complete" != true ]]; then rm -rf "$output"; fi
}
trap cleanup EXIT
work="$(mktemp -d "$(dirname "$output")/.sonatry-bundle-build.XXXXXX")"
mkdir -p "$output/Contents/MacOS" "$output/Contents/Resources/app" "$output/Contents/Helpers" "$output/Contents/Frameworks"

dotnet publish "$repository/src/Sonatry.NoteTaker/Sonatry.NoteTaker.csproj" \
  --configuration Release --runtime "$rid" --self-contained true \
  --artifacts-path "$work/artifacts" --output "$work/publish" \
  -p:UseAppHost=true -p:PublishTrimmed=false -p:PublishSingleFile=false \
  -p:DebugType=None -p:DebugSymbols=false \
  "-p:CustomAfterMicrosoftCommonTargets=$repository/packaging/macos/BundleBuild.targets" \
  "-p:SonatryCoreNativePath=$core" "-p:SonatryDataNativePath=$data" "-p:SonatryNativeRid=$rid"

# macOS treats files under MacOS as native code. Keep managed PE assemblies in Resources.
for asset in "$work/publish"/*; do
  name="$(basename "$asset")"
  if [[ "$name" == Sonatry.NoteTaker ]]; then
    mv "$asset" "$output/Contents/MacOS/$name"
  elif [[ -f "$asset" && "$name" == *.dylib ]]; then
    mv "$asset" "$output/Contents/Frameworks/$name"
    ln -s "../Frameworks/$name" "$output/Contents/MacOS/$name"
    ln -s "../../Frameworks/$name" "$output/Contents/Resources/app/$name"
  elif [[ -f "$asset" && "$(file -b "$asset")" == Mach-O* ]]; then
    mv "$asset" "$output/Contents/Helpers/$name"
    ln -s "../Helpers/$name" "$output/Contents/MacOS/$name"
    ln -s "../../Helpers/$name" "$output/Contents/Resources/app/$name"
  else
    mv "$asset" "$output/Contents/Resources/app/$name"
    ln -s "../Resources/app/$name" "$output/Contents/MacOS/$name"
  fi
done

cp "$repository/packaging/macos/Info.plist" "$output/Contents/Info.plist"
ditto "$helper" "$output/Contents/Helpers/Sonatry Capture.app"
if [[ -n "$notices" ]]; then ditto "$notices" "$output/Contents/Resources/licenses"; fi
if [[ -f "$repository/LICENSE" ]]; then cp "$repository/LICENSE" "$output/Contents/Resources/LICENSE"; fi
chmod +x "$output/Contents/MacOS/Sonatry.NoteTaker"

# Sign individual native files before sealing their containing bundles.
while IFS= read -r -d '' binary; do
  case "$(file -b "$binary")" in
    Mach-O*) codesign --force --sign - "$binary" ;;
  esac
done < <(find "$output/Contents/MacOS" "$output/Contents/Frameworks" -type f -print0)
if [[ -f "$output/Contents/Helpers/createdump" ]]; then codesign --force --sign - "$output/Contents/Helpers/createdump"; fi
codesign --force --sign - --preserve-metadata=identifier,entitlements,flags \
  "$output/Contents/Helpers/Sonatry Capture.app"
codesign --force --sign - "$output"
plutil -lint "$output/Contents/Info.plist"
codesign --verify --deep --strict "$output"
complete=true
echo "$output"
