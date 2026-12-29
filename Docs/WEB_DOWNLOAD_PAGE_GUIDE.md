# XONIT Retail POS — Web Download Page Guide

Build a **self-updating download page** on `xonitspace.com` (Next.js / React) that reads directly from the live update server manifest. Whenever a new POS version is published, your website updates automatically — no redeploys needed.

---

## 1. Live Update Endpoints

| Resource | URL | Caching |
|---|---|---|
| **Stable Manifest (JSON)** | `https://updates.xonitspace.com/stable/manifest.json` | `no-store, no-cache` |
| **Beta Manifest (JSON)** | `https://updates.xonitspace.com/beta/manifest.json` | `no-store, no-cache` |
| **Release ZIP Package** | `manifest.packageUrl` (e.g. `.../releases/5.4.4/package.zip`) | `public, immutable` |

### Manifest JSON Schema
```json
{
  "product": "XONIT-RETAIL-POS",
  "channel": "stable",
  "latestVersion": "5.4.4",
  "minimumVersion": "5.0.0",
  "releaseNotes": "Fixes Device Code changing after Windows restart...",
  "packageUrl": "https://updates.xonitspace.com/stable/releases/5.4.4/package.zip",
  "sha256": "b25b82e711fd2c8b3735ff4510288275fe2ce765d6452ff3a7a1318a82e200a4",
  "signature": "<RSA-SHA256 base64 signature>"
}
```

---

## 2. Option A (Recommended): Next.js App Router Server Component

Fetching on the server avoids browser CORS issues completely and gives instant SEO-friendly rendering.

**File:** `src/app/download/page.tsx`

```tsx
import Link from "next/link";

interface UpdateManifest {
  product: string;
  channel: string;
  latestVersion: string;
  minimumVersion: string;
  releaseNotes: string;
  packageUrl: string;
  sha256: string;
}

const MANIFEST_URL = "https://updates.xonitspace.com/stable/manifest.json";

async function getLatestRelease(): Promise<UpdateManifest | null> {
  try {
    const res = await fetch(MANIFEST_URL, {
      next: { revalidate: 300 }, // refresh every 5 minutes
    });
    if (!res.ok) return null;
    return (await res.json()) as UpdateManifest;
  } catch {
    return null;
  }
}

export default async function DownloadPage() {
  const release = await getLatestRelease();

  return (
    <main className="mx-auto max-w-4xl px-6 py-16">
      <div className="rounded-2xl border border-zinc-200 bg-white p-8 shadow-sm">
        <span className="inline-flex items-center rounded-full bg-blue-50 px-3 py-1 text-xs font-semibold text-blue-700">
          Windows 10 / 11 (64-bit) · Offline-First POS
        </span>

        <h1 className="mt-4 text-3xl font-bold tracking-tight text-zinc-900">
          Download XONIT Retail POS
        </h1>
        <p className="mt-2 text-zinc-600">
          Lightweight supermarket &amp; retail POS designed to run smoothly on
          4 GB RAM Windows PCs with thermal receipt &amp; TSC barcode printers.
        </p>

        {release ? (
          <div className="mt-8 space-y-6">
            <div className="flex flex-wrap items-center gap-4">
              <a
                href={release.packageUrl}
                className="inline-flex items-center justify-center rounded-lg bg-blue-600 px-6 py-3 text-sm font-semibold text-white transition hover:bg-blue-700"
              >
                Download v{release.latestVersion} (Windows x64 · ~99 MB)
              </a>
              <span className="text-sm text-zinc-500">
                Channel: <strong className="text-zinc-800">{release.channel}</strong>
                {" · "}
                Min. upgrade version: <strong className="text-zinc-800">v{release.minimumVersion}</strong>
              </span>
            </div>

            <div className="rounded-xl bg-zinc-50 p-5">
              <h2 className="text-sm font-semibold text-zinc-900">
                What&apos;s New in v{release.latestVersion}
              </h2>
              <p className="mt-2 text-sm text-zinc-700 leading-relaxed">
                {release.releaseNotes}
              </p>
            </div>

            <div className="rounded-xl border border-zinc-200 p-4">
              <div className="text-xs font-semibold uppercase tracking-wide text-zinc-500">
                SHA-256 Checksum (Verify Integrity)
              </div>
              <code className="mt-2 block break-all rounded bg-zinc-100 px-3 py-2 font-mono text-xs text-zinc-800">
                {release.sha256}
              </code>
            </div>
          </div>
        ) : (
          <p className="mt-6 text-sm text-red-600">
            Unable to load the latest release right now. Please try again shortly
            or contact support.
          </p>
        )}
      </div>

      {/* System Requirements & Install Steps */}
      <div className="mt-8 grid gap-6 md:grid-cols-2">
        <section className="rounded-2xl border border-zinc-200 bg-white p-6">
          <h2 className="text-lg font-semibold text-zinc-900">
            System Requirements
          </h2>
          <ul className="mt-3 space-y-2 text-sm text-zinc-600">
            <li>• Windows 10 or Windows 11 (64-bit)</li>
            <li>• Intel i3 (2nd Gen+) or equivalent</li>
            <li>• 4 GB RAM minimum (8 GB recommended)</li>
            <li>• 500 MB free disk space</li>
            <li>• USB/Network thermal receipt printer (58mm / 80mm)</li>
            <li>• Optional: TSC TE244 (203 DPI) barcode label printer</li>
          </ul>
        </section>

        <section className="rounded-2xl border border-zinc-200 bg-white p-6">
          <h2 className="text-lg font-semibold text-zinc-900">
            Installation &amp; Upgrade Steps
          </h2>
          <ol className="mt-3 list-decimal space-y-2 pl-5 text-sm text-zinc-600">
            <li>Download the latest <code>package.zip</code> above.</li>
            <li>
              Extract into <code>C:\Program Files\XONIT\POS</code> (run as
              Administrator if replacing an existing install).
            </li>
            <li>
              Launch <code>XONIT.RetailPOS.exe</code> — all database data and
              licenses stay safe in <code>C:\ProgramData\XONIT\RetailPOS\</code>.
            </li>
            <li>
              Existing customers can also update automatically inside the app:
              <strong> Settings → License &amp; Updates → Check for Updates</strong>.
            </li>
          </ol>
        </section>
      </div>

      <p className="mt-8 text-center text-xs text-zinc-500">
        Need a lifetime activation key or help setting up?{" "}
        <Link href="/contact" className="font-medium text-blue-600 hover:underline">
          Contact XONIT Support
        </Link>
      </p>
    </main>
  );
}
```

---

## 3. Option B: API Route Proxy (If Using Client-Side Fetch)

If your website fetches from the browser (or is a React SPA), add a tiny backend proxy so you never hit CORS errors:

**File:** `src/app/api/pos-release/route.ts`

```ts
import { NextResponse } from "next/server";

export async function GET() {
  const res = await fetch("https://updates.xonitspace.com/stable/manifest.json", {
    cache: "no-store",
  });
  if (!res.ok) {
    return NextResponse.json({ error: "Release server unavailable" }, { status: 502 });
  }
  const data = await res.json();
  return NextResponse.json({
    latestVersion: data.latestVersion,
    minimumVersion: data.minimumVersion,
    releaseNotes: data.releaseNotes,
    packageUrl: data.packageUrl,
    sha256: data.sha256,
  });
}
```

*(Note: omit `signature` from public summary if you want a minimal payload; the POS client still verifies the full manifest directly.)*

---

## 4. Optional: Enable CORS on Nginx (Only Needed for Direct Browser `fetch`)

If you fetch `manifest.json` directly from `https://xonitspace.com` in client-side JS without a proxy, add these headers inside the `location ~* /manifest\.json$` block on the VPS (`updates.xonitspace.com`):

```nginx
location ~* /manifest\.json$ {
    add_header Cache-Control "no-store, no-cache, must-revalidate, max-age=0" always;
    add_header Access-Control-Allow-Origin "https://xonitspace.com" always;
    default_type application/json;
}
```

Then reload nginx:
```bash
nginx -t && systemctl reload nginx
```

---

## 5. Recommended Page Features to Add Later
- **Verify SHA-256 tab**: show the PowerShell one-liner:
  ```powershell
  Get-FileHash .\package.zip -Algorithm SHA256
  ```
- **Channel toggle**: switch between `stable` and `beta` manifests (only if you publish beta builds).
- **Release Archive**: list previous versions (`5.4.3`, `5.4.2`, etc.) from GitHub Releases tags.
- **License Info**: clearly note that each terminal requires a hardware-bound lifetime activation code issued by XONIT.
- **Analytics**: track download clicks (e.g. Plausible / GA event `pos_download_click` with `version`).

---

## 6. Security Notes
- Never expose your private signing key (`update_private_key.pem`) or VPS credentials in web code.
- Always link to **`https://`** URLs under `updates.xonitspace.com`.
- Nginx already blocks `*.pem`, `*.key`, `*.pfx`, `*.snk`, and directory listing (`autoindex off`).
