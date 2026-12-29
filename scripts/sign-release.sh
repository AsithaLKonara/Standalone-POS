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

# Generate & RSA-SHA256-sign integrity.manifest.json inside PUBLISH_DIR so startup
# BinaryIntegrityChecker.VerifySignedManifest succeeds (and overwrites any old unsigned manifest).
echo "Generating signed integrity.manifest.json in $PUBLISH_DIR"
python3 - "$PUBLISH_DIR" "$PRIVATE_KEY" << 'PYEOF'
import base64, hashlib, json, os, subprocess, sys, tempfile

pub_dir, priv_key = sys.argv[1], sys.argv[2]
targets = [
    "XONIT.RetailPOS.exe",
    "XONIT.RetailPOS.dll",
    "RetailPOS.Core.dll",
    "RetailPOS.Application.dll",
    "RetailPOS.Infrastructure.dll",
]
entries = []
for name in sorted(targets):
    full = os.path.join(pub_dir, name)
    if os.path.isfile(full):
        h = hashlib.sha256()
        with open(full, "rb") as f:
            for chunk in iter(lambda: f.read(65536), b""):
                h.update(chunk)
        entries.append({"FileName": name, "Sha256Hex": h.hexdigest().lower()})

# Match System.Text.Json default compact serialization of List<FileIntegrityEntry>
canonical = json.dumps(entries, separators=(",", ":")).encode("utf-8")
with tempfile.NamedTemporaryFile(delete=False) as tf:
    tf.write(canonical)
    tmp_in = tf.name

try:
    sig_raw = subprocess.check_output(
        ["openssl", "dgst", "-sha256", "-sign", priv_key, tmp_in]
    )
    sig_b64 = base64.b64encode(sig_raw).decode("ascii")
finally:
    os.remove(tmp_in)

manifest_path = os.path.join(pub_dir, "integrity.manifest.json")
with open(manifest_path, "w", encoding="utf-8") as out:
    json.dump({"Entries": entries, "SignatureBase64": sig_b64}, out, indent=2)

# Self-verify signature before zipping
with tempfile.NamedTemporaryFile(delete=False) as tf_pub, \
     tempfile.NamedTemporaryFile(delete=False) as tf_can, \
     tempfile.NamedTemporaryFile(delete=False) as tf_sig:
    pub_pem = subprocess.check_output(["openssl", "pkey", "-in", priv_key, "-pubout"])
    tf_pub.write(pub_pem)
    tf_can.write(canonical)
    tf_sig.write(sig_raw)
    p_pub, p_can, p_sig = tf_pub.name, tf_can.name, tf_sig.name
try:
    subprocess.check_call(["openssl", "dgst", "-sha256", "-verify", p_pub, "-signature", p_sig, p_can])
finally:
    for p in (p_pub, p_can, p_sig):
        os.remove(p)

print(f"  Signed & verified {len(entries)} core file(s) -> {manifest_path}")
PYEOF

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
