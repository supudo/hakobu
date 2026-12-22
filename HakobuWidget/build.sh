#!/bin/bash
# Builds the Hakobu widget extension on the Mac and saves the entitlements it was signed with (the MAUI build
# re-signs the extension and needs them, or the App Group is lost).
#
#   ./build.sh            App Store (Release) and development (Debug)
#   ./build.sh dev        development only (for the test iPhone)
#   ./build.sh release    App Store only
#
# Output, where github/Hakobu/Hakobu.csproj looks for it:
#   out/build/Release-iphoneos/HakobuWidgetExtension.appex     + out/HakobuWidgetExtension.entitlements
#   out/dev/build/Debug-iphoneos/HakobuWidgetExtension.appex   + out/dev/HakobuWidgetExtension.entitlements
# The version and build come from the app's project (../Hakobu/Hakobu.csproj: ApplicationDisplayVersion /
# ApplicationVersion), so the extension always matches the app (App Store Connect rejects a mismatch). Set
# HAKOBU_CSPROJ_DIR when the csproj is elsewhere; when this folder was copied alone, they come from
# Config/HakobuWidget.xcconfig (MARKETING_VERSION / CURRENT_PROJECT_VERSION): keep those in step with the csproj then.
set -euo pipefail
cd "$(dirname "$0")"

KINDS="${1:-all}"
[ "$KINDS" = all ] && KINDS="release dev"
CSPROJ="${HAKOBU_CSPROJ_DIR:-../Hakobu}/Hakobu.csproj"
TEAM=LG4UH4M6Y9

csproj_value() { # name: the value with the ios condition if there is one, else the plain one
    local v
    v=$(sed -n "s/.*<$1 Condition=.*'ios'.*>\(.*\)<\/$1>.*/\1/p" "$CSPROJ" | head -1)
    [ -n "$v" ] || v=$(sed -n "s/.*<$1>\(.*\)<\/$1>.*/\1/p" "$CSPROJ" | head -1)
    echo "$v"
}

xcconfig_value() { # name
    sed -n "s/^$1 *= *\(.*\)$/\1/p" Config/HakobuWidget.xcconfig | head -1
}

if [ -f "$CSPROJ" ]; then
    echo "Versions from $CSPROJ"
    version=$(csproj_value ApplicationDisplayVersion)
    build=$(csproj_value ApplicationVersion)
else
    echo "No $CSPROJ: versions from Config/HakobuWidget.xcconfig (set HAKOBU_CSPROJ_DIR=<folder of Hakobu.csproj> to use it)"
    version=$(xcconfig_value MARKETING_VERSION)
    build=$(xcconfig_value CURRENT_PROJECT_VERSION)
fi
if [ -z "$version" ] || [ -z "$build" ]; then
    echo "No version / build found"; exit 1
fi

for kind in $KINDS; do
    case $kind in
        release) config=Release; identity="Apple Distribution"; profile="Hakobu Widget"; dir="out" ;;
        dev) config=Debug; identity="Apple Development"; profile="Hakobu Widget DEV"; dir="out/dev" ;;
        *) echo "Unknown kind '$kind' (release or dev)"; exit 1 ;;
    esac
    echo "== $config (version $version, build $build), profile '$profile'"
    xcodebuild -project HakobuWidget.xcodeproj -target HakobuWidgetExtension \
        -configuration $config -sdk iphoneos -xcconfig Config/HakobuWidget.xcconfig \
        DEVELOPMENT_TEAM=$TEAM CODE_SIGN_STYLE=Manual \
        CODE_SIGN_IDENTITY="$identity" PROVISIONING_PROFILE_SPECIFIER="$profile" \
        MARKETING_VERSION="$version" CURRENT_PROJECT_VERSION="$build" \
        OBJROOT="$PWD/out/obj/$config" SYMROOT="$PWD/$dir/build" \
        CONFIGURATION_BUILD_DIR="$PWD/$dir/build/$config-iphoneos"
    appex="$dir/build/$config-iphoneos/HakobuWidgetExtension.appex"
    codesign -d --entitlements - --xml "$appex" > "$dir/HakobuWidgetExtension.entitlements"
    # Check: the fonts, the bundle id and the App Group
    echo "   fonts: $(cd "$appex" && ls *.ttf 2>/dev/null | tr '\n' ' ')"
    echo "   id:    $(/usr/libexec/PlistBuddy -c 'Print :CFBundleIdentifier' "$appex/Info.plist")"
    grep -o 'group\.[A-Za-z.]*' "$dir/HakobuWidgetExtension.entitlements" | sed 's/^/   group: /'
done
