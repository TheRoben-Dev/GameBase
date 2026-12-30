#!/usr/bin/env bash
# Builds everything a release consists of into artifacts/:
#
#   artifacts/release/   the Windows installer, the update package and the release list (made by Velopack's vpk)
#   artifacts/demo/      the simulator demo for macOS (Apple Silicon) and Linux (x64), as zip files
#
# Runs on Linux and macOS. Needs the .NET SDK, Godot 4 (.NET) with its export templates, zip, zstd, and vpk
# (dotnet tool install -g vpk). Set GODOT to the Godot program if it is not called "godot".
#
#   tools/package.sh                 the version in Directory.Build.props
#   tools/package.sh 0.1.1           the same code as another version (the update test uses this)
#   tools/package.sh 0.1.1 windows   only the Windows part ("demo" for only the other)
#   OUT=/some/folder tools/package.sh   write there instead of artifacts/. Earlier Windows packages in its release
#                                    folder are kept, and a small update package from the newest of them is added.
set -euo pipefail
cd "$(dirname "$0")/.."

product=$(sed -n 's:.*<ProductName>\(.*\)</ProductName>.*:\1:p' Directory.Build.props)
channel=$(sed -n 's:.*<UpdateChannel>\(.*\)</UpdateChannel>.*:\1:p' Directory.Build.props)
version=${1:-$(sed -n 's:.*<Version>\([0-9][^<]*\)</Version>.*:\1:p' Directory.Build.props | head -1)}
only=${2:-all}
godot=${GODOT:-godot}
vpk=${VPK:-vpk}
# MSBuild reads this, in our own builds and in the one Godot starts.
export PRODUCT_BUILD_VERSION=$version
export DOTNET_CLI_TELEMETRY_OPTOUT=1 DOTNET_NOLOGO=1

out=${OUT:-$PWD/artifacts}
work=$out/work
rm -rf "$work" && mkdir -p "$work" "$out/release" "$out/demo"
echo "Packaging $product $version"

# Godot reports a failed export only in its text, so the result is checked by what is on disk.
export_ui() { # preset, file
  mkdir -p "$(dirname "$2")"
  "$godot" --headless --path src/Ui --export-release "$1" "$2" > "$work/export-$1.log" 2>&1 || true
  if [ ! -s "$2" ] || grep -q "Failed to build project" "$work/export-$1.log"; then
    echo "The UI export for $1 failed:"; tail -40 "$work/export-$1.log"; exit 1
  fi
}

# Every program in the package brings its own .NET, so nothing has to be installed first.
publish() { # project, framework, runtime, folder, extra...
  local project=$1 framework=$2 runtime=$3 folder=$4; shift 4
  dotnet publish "$project" -c Release -f "$framework" -r "$runtime" --self-contained true \
    -p:DebugType=none -p:DebugSymbols=false -o "$folder" "$@" > "$work/publish.log" 2>&1 || { tail -40 "$work/publish.log"; exit 1; }
}

self_contained() { # folder: fails if a program in it would need an installed .NET
  for config in "$1"/*.runtimeconfig.json; do
    grep -q '"includedFrameworks"' "$config" || { echo "$config needs an installed .NET"; exit 1; }
  done
}

notices() { cp THIRD_PARTY_NOTICES.md "$1/" && cp -r licenses "$1/licenses"; }

windows_tfm=$(sed -n 's:.*<WindowsTfm>\(.*\)</WindowsTfm>.*:\1:p' Directory.Build.props)

if [ "$only" = all ] || [ "$only" = windows ]; then
  app=$work/windows
  publish src/Host "$windows_tfm" win-x64 "$app" -p:InstalledBuild=true
  publish src/Watchdog "$windows_tfm" win-x64 "$app"
  # The focus helper only works signed and under Program Files. A per-user installation can't offer that.
  rm -f "$app/$product.FocusHelper".*
  self_contained "$app"
  export_ui Windows "$app/ui/$product.Ui.exe"
  notices "$app"
  # vpk keeps earlier packages in the output folder to make small update packages from them.
  "$vpk" "[win]" pack --packId "$product.App" --packVersion "$version" --packDir "$app" --mainExe "$product.Host.exe" \
    --packTitle "$product" --packAuthors "$product" --icon assets/icon.ico --shortcuts StartMenuRoot \
    --runtime win-x64 --channel "$channel" --noPortable --outputDir "$out/release"
fi

demo() { # name, runtime, Godot preset, UI file inside ui/
  local name=$1 runtime=$2 preset=$3 ui=$4 app=$work/$1/$product-demo
  publish src/Host net10.0 "$runtime" "$app"
  self_contained "$app"
  export_ui "$preset" "$app/ui/$ui"
  if [ "$preset" = macOS ]; then (cd "$app/ui" && unzip -q "$ui" && rm "$ui"); fi
  notices "$app"
  printf '#!/bin/sh\n# Opens the demo: made-up games in a simulated Windows. Nothing real is started or changed.\ncd "$(dirname "$0")" && exec ./%s.Host --demo "$@"\n' "$product" > "$app/run-demo.sh"
  chmod +x "$app/run-demo.sh" "$app/$product.Host"
  (cd "$work/$name" && rm -f "$out/demo/$product-demo-$name-$version.zip" && zip -qry "$out/demo/$product-demo-$name-$version.zip" "$product-demo")
}

if [ "$only" = all ] || [ "$only" = demo ]; then
  demo linux-x64 linux-x64 Linux "$product.Ui.x86_64"
  demo macos-arm64 osx-arm64 macOS "$product.Ui.zip"
fi

rm -rf "$work"
echo "Done:"; ls -la "$out/release" "$out/demo" 2>/dev/null
