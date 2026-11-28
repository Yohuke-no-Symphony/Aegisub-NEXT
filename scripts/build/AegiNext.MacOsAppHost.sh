#!/bin/sh
set -eu

source_host=$1
prepared_host=$2
build_info=$(/usr/bin/xcrun vtool -show-build "$source_host")
minimum_os=$(printf '%s\n' "$build_info" | awk '$1 == "minos" || $1 == "version" { print $2; exit }')
sdk_version=$(printf '%s\n' "$build_info" | awk '$1 == "sdk" { print $2; exit }')
if [ -z "$minimum_os" ] || [ -z "$sdk_version" ]; then
    printf 'Cannot read the macOS minimum version and SDK from %s\n' "$source_host" >&2
    exit 1
fi

staging=$(mktemp -d "$prepared_host.XXXXXX")
trap 'rm -f "$staging/unsigned" "$staging/apphost"; rmdir "$staging"' EXIT

# AppKit chooses its window chrome from the process SDK. Avalonia.Native already uses the modern SDK.
# Keep the .NET host's deployment target. The SDK embeds the managed entry point and signs the final host.
if [ "${sdk_version%%.*}" -lt 26 ]; then
    cp "$source_host" "$staging/unsigned"
    /usr/bin/codesign --remove-signature "$staging/unsigned"
    /usr/bin/xcrun vtool -set-build-version macos "$minimum_os" 26.0 -replace -output "$staging/apphost" "$staging/unsigned"
else
    cp "$source_host" "$staging/apphost"
fi

mv "$staging/apphost" "$prepared_host"
