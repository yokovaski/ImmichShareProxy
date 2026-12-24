# Immich Public Proxy (.NET 10 + Vue)

Feature-equivalent reimplementation of [Immich Public Proxy](https://github.com/alangrainger/immich-public-proxy) on ASP.NET Core 10 with a Vite + Vue 3 + Tailwind v4 SPA frontend. Built primarily to fix the upstream bulk-download bug (issue #195) via streaming `ZipArchive` over the response body.

> **Status:** under construction. See `PLAN.md` for the full build plan and phase breakdown.

## Layout

```
src/ImmichPublicProxy.Server/   ASP.NET Core MVC, serves SPA + API
src/ImmichPublicProxy.Client/   Vite + Vue 3 + Tailwind SPA
tests/ImmichPublicProxy.Tests/  xUnit
```

The Vue build writes into `src/ImmichPublicProxy.Server/wwwroot/`, which the server serves as static files with SPA fallback to `index.html`.

## Local dev

Prereqs: .NET 10 SDK, Node LTS.

```pwsh
# Backend (port 5080)
dotnet run --project src/ImmichPublicProxy.Server

# Frontend (port 5173, proxies /share /api /healthcheck to 5080)
cd src/ImmichPublicProxy.Client
npm install
npm run dev
```

## Production build

```pwsh
cd src/ImmichPublicProxy.Client
npm ci
npm run build         # outputs into ../ImmichPublicProxy.Server/wwwroot

cd ..
dotnet publish src/ImmichPublicProxy.Server -c Release -o publish
```

## Docker

```pwsh
docker compose up --build
```

Configure your Immich URL via `Immich__Url`. Data Protection keys persist on the `ipp-keys` volume so encrypted session cookies survive restarts.

## Config

`appsettings.json` keys (full schema arrives in Phase 9):

| Key | Purpose |
|---|---|
| `Immich:Url` | Base URL of your Immich server |
| `Ipp:Port` | Listen port (default 3000) |
| `Ipp:AllowDownloadAll` | `disabled` / `perImmich` / `always` |
| `Ipp:HeicAsJpeg` | Download HEIC photos as full-size JPEG (default `true`). Needs full-size images enabled in Immich, with JPEG as the format; photos without one are downloaded as HEIC. Visitors can still get the files as uploaded, with "Download originals" or "Original" in the viewer (`?format=original`). When the share shows metadata, the JPEG gets EXIF with the date, camera and location |
| `Ipp:PublicBaseUrl` | Used to build absolute share links |
| `Ipp:ResponseHeaders` | Extra static response headers |

Override any key via env var with `__` as the separator (e.g. `Ipp__AllowDownloadAll=always`).

## Differences from upstream IPP

- Streaming ZIP bulk download (fixes IPP #195) — no temp file, no buffering, progressive client download.
- ASP.NET Data Protection (AES-GCM, key rotation) replaces raw AES-256-CBC for password session cookies.
- Vue 3 SPA + PhotoSwipe v5 replaces EJS + lightGallery.
- Routes preserved 1:1 at the user-visible URL level (`/share/:key`, `/s/:key`, `/share/photo|video/:key/:id/:size`, `/share/unlock`, `/share/:key/download`, `/healthcheck`).
