#!/bin/bash
set -euo pipefail

# XONIT Retail POS — Sign locally on Mac & Deploy to VPS Update Server
# Private RSA key NEVER leaves your Mac!
#
# Usage:
#   ./deploy/update-server/deploy-to-vps.sh <publish_dir> <version> <ssh_target> [channel: stable|beta] [release_notes]
#
# Example:
#   ./deploy/update-server/deploy-to-vps.sh release/XONIT-RetailPOS-v5.1.0-win-x64 5.1.0 root@updates.xonitspace.com stable "Initial v5.1.0 release"

if [ "$#" -lt 3 ]; then
    echo "Usage: $0 <publish_dir> <version> <user@vps-host> [stable|beta] [release_notes]"
    exit 1
fi

PUBLISH_DIR="$1"
VERSION="$2"
SSH_TARGET="$3"
CHANNEL="${4:-stable}"
RELEASE_NOTES="${5:-Performance improvements and bug fixes}"
REMOTE_ROOT="${XONIT_REMOTE_ROOT:-/var/www/updates.xonitspace.com}"

REPO_ROOT="$(cd "$(dirname "$0")/../.." && pwd)"
cd "$REPO_ROOT"

# 1. Sign package locally (generates releases/<version>/package.zip + manifest.json)
./scripts/sign-release.sh "$PUBLISH_DIR" "$VERSION" "$CHANNEL" \
    "$HOME/Library/Application Support/XONIT/ReleaseSigning/update_private_key.pem" \
    "$RELEASE_NOTES"

# 2. Ensure remote directory structure exists
echo "Preparing remote folders on $SSH_TARGET..."
ssh "$SSH_TARGET" "mkdir -p '$REMOTE_ROOT/$CHANNEL/releases/$VERSION'"

# 3. Upload package.zip FIRST (so manifest never points to a missing zip!)
echo "Uploading package.zip..."
scp "releases/$VERSION/package.zip" "$SSH_TARGET:$REMOTE_ROOT/$CHANNEL/releases/$VERSION/package.zip"

# 4. Upload manifest.json LAST (atomic switchover to new version)
echo "Uploading manifest.json..."
scp "releases/$VERSION/manifest.json" "$SSH_TARGET:$REMOTE_ROOT/$CHANNEL/manifest.json"

echo "DONE! Verify live endpoint:"
echo "  curl -s https://updates.xonitspace.com/$CHANNEL/manifest.json"
