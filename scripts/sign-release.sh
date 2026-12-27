#!/bin/bash
set -euo pipefail

# XONIT Retail POS — Release Package Signer & Manifest Generator
# Usage:
#   ./scripts/sign-release.sh <publish_dir> <version> [channel: stable|beta] [private_key.pem] [release_notes]
#
# Output:
#   releases/<version>/package.zip
#   releases/<version>/manifest.json

if [ "$#" -lt 2 ]; then
    echo "Usage: $0 <publish_dir> <version> [stable|beta] [private_key.pem] [release_notes]"
    exit 1
fi

PUBLISH_DIR="$1"
VERSION="$2"
CHANNEL="${3:-stable}"
PRIVATE_KEY="${4:-$HOME/Library/Application Support/XONIT/ReleaseSigning/update_private_key.pem}"
RELEASE_NOTES="${5:-Performance improvements and bug fixes}"
BASE_URL="${XONIT_UPDATE_BASE_URL:-https://updates.xonitspace.com}"

if [ ! -d "$PUBLISH_DIR" ]; then
    echo "ERROR: Publish directory not found: $PUBLISH_DIR" >&2
    exit 2
fi
if [ ! -f "$PRIVATE_KEY" ]; then
    echo "ERROR: Private signing key not found: $PRIVATE_KEY" >&2
    exit 3
fi

OUT_DIR="releases/$VERSION"
rm -rf "$OUT_DIR"
mkdir -p "$OUT_DIR"

ZIP_PATH="$OUT_DIR/package.zip"
echo "Zipping $PUBLISH_DIR -> $ZIP_PATH"
(cd "$PUBLISH_DIR" && zip -qr "$(cd "$OLDPWD" && pwd)/$ZIP_PATH" .)

SHA256="$(shasum -a 256 "$ZIP_PATH" | awk '{print $1}')"
SIG_B64="$(openssl dgst -sha256 -sign "$PRIVATE_KEY" "$ZIP_PATH" | base64 | tr -d '\n')"
PKG_URL="$BASE_URL/$CHANNEL/releases/$VERSION/package.zip"

cat > "$OUT_DIR/manifest.json" << EOF
{
  "product": "XONIT-RETAIL-POS",
  "channel": "$CHANNEL",
  "latestVersion": "$VERSION",
  "minimumVersion": "5.0.0",
  "releaseNotes": "$RELEASE_NOTES",
  "packageUrl": "$PKG_URL",
  "sha256": "$SHA256",
  "signature": "$SIG_B64"
}
EOF

echo "DONE:"
echo "  Package:  $ZIP_PATH"
echo "  Manifest: $OUT_DIR/manifest.json"
echo "  SHA-256:  $SHA256"
echo "Upload both files to $BASE_URL/$CHANNEL/"
