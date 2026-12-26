#!/bin/bash
set -euo pipefail

SCRIPT_DIR="$(cd "$(dirname "$0")" && pwd)"
APP_DIR="$SCRIPT_DIR/build/XONIT License Generator.app"
CONTENTS="$APP_DIR/Contents"
MACOS="$CONTENTS/MacOS"

rm -rf "$APP_DIR"
mkdir -p "$MACOS" "$CONTENTS/Resources"

cat > "$CONTENTS/Info.plist" << 'EOF'
<?xml version="1.0" encoding="UTF-8"?>
<!DOCTYPE plist PUBLIC "-//Apple//DTD PLIST 1.0//EN" "http://www.apple.com/DTDs/PropertyList-1.0.dtd">
<plist version="1.0">
<dict>
    <key>CFBundleName</key>
    <string>XONIT License Generator</string>
    <key>CFBundleDisplayName</key>
    <string>XONIT License Generator</string>
    <key>CFBundleIdentifier</key>
    <string>com.xonit.retailpos.licensegenerator</string>
    <key>CFBundleVersion</key>
    <string>1.0.0</string>
    <key>CFBundleShortVersionString</key>
    <string>1.0.0</string>
    <key>CFBundleExecutable</key>
    <string>XONITLicenseGenerator</string>
    <key>CFBundlePackageType</key>
    <string>APPL</string>
    <key>LSMinimumSystemVersion</key>
    <string>12.0</string>
    <key>NSHighResolutionCapable</key>
    <true/>
</dict>
</plist>
EOF

echo "Compiling XONIT License Generator for macOS 12 (x86_64)..."
swiftc \
    -target x86_64-apple-macos12.0 \
    -O \
    -framework Cocoa \
    "$SCRIPT_DIR/LicenseGenerator.swift" \
    -o "$MACOS/XONITLicenseGenerator"

echo "Built standalone app: $APP_DIR"
