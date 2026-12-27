# XONIT Update Server Deployment (`updates.xonitspace.com`)

## Security Architecture
- **The VPS only serves static files** (`manifest.json` and versioned `package.zip`).
- **Your RSA-2048 private signing key NEVER leaves your Mac** (`~/Library/Application Support/XONIT/ReleaseSigning/update_private_key.pem`).
- Every POS terminal verifies both **SHA-256** and the **RSA signature** against the embedded `UpdatePublicKey.Pem` before applying any update.

## 1. One-Time VPS Setup (Ubuntu / Debian)
1. Point DNS `A` record for `updates.xonitspace.com` to your VPS IP.
2. Create the web root:
   ```bash
   sudo mkdir -p /var/www/updates.xonitspace.com/stable/releases
   sudo mkdir -p /var/www/updates.xonitspace.com/beta/releases
   ```
3. Copy [nginx-updates.xonitspace.com.conf](nginx-updates.xonitspace.com.conf) to `/etc/nginx/sites-available/updates.xonitspace.com`, enable it, and issue TLS:
   ```bash
   sudo ln -s /etc/nginx/sites-available/updates.xonitspace.com /etc/nginx/sites-enabled/
   sudo nginx -t && sudo systemctl reload nginx
   sudo certbot --nginx -d updates.xonitspace.com
   ```
   *(Or run [Caddyfile](Caddyfile) for zero-config automatic HTTPS.)*

## 2. Publish & Deploy a New Release (from your Mac)
```bash
./deploy/update-server/deploy-to-vps.sh \
  release/XONIT-RetailPOS-v5.1.0-win-x64 \
  5.1.0 \
  root@updates.xonitspace.com \
  stable \
  "Initial v5.1.0 release with SQLite Error 8 fix and Settings UI fix"
```
This script:
1. Zips and signs `package.zip` locally with your Mac's private key.
2. Uploads `package.zip` first (so clients never see a broken link).
3. Uploads `manifest.json` last (atomic rollout).

## 3. Verify Live Endpoint
```bash
curl -s https://updates.xonitspace.com/stable/manifest.json
```
