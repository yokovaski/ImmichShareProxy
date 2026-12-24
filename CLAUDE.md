# CLAUDE.md

Guide for AI agents working on this repo. Read first before edits.

## What this is

Re-implementation of [Immich Public Proxy](https://github.com/alangrainger/immich-public-proxy) (IPP) on .NET 10 + Vue 3 + Tailwind v4. Primary motivation: fix upstream bulk-download bug (issue #195) via streaming `ZipArchive` over `Response.Body`. Drop-in route compatibility — existing IPP share URLs keep working.

Owner: erwin.lenting@q-free.com. Plan source of truth: `PLAN.md`.

## Stack

- ASP.NET Core 10 (`net10.0`), Web SDK, controllers, OpenAPI scaffold (`MapOpenApi` dev only).
- Vite + Vue 3 + TypeScript + Tailwind v4 (`@tailwindcss/postcss`).
- PhotoSwipe v5 + `photoswipe-video-plugin` (no lightGallery — IPP's choice rejected).
- `IDataProtector` (AES-GCM, key rotation) replaces IPP's raw AES-256-CBC.
- xUnit for tests.
- Solution file is **`.slnx`** (not `.sln`) — use `dotnet build ImmichPublicProxy.slnx`.

## Layout

```
src/ImmichPublicProxy.Server/
  Controllers/        ShareController, AssetController, UnlockController, HealthController
  Services/           ImmichClient, ShareMapper, ZipStreamer, SharePasswordStore,
                      FilenameSanitizer, AssetStreamResult, ImmichExceptions
  Models/             Enums (AssetType, KeyType, AlbumType, ImageSize, DownloadAll),
                      ImmichDtos (server → Immich shape), ShareResponse (server → SPA shape)
  Options/            ImmichOptions, IppOptions
  Middleware/         ResponseHeadersMiddleware (config-driven static headers)
  Program.cs          DI wiring + pipeline
  appsettings.json    Bound to ImmichOptions + IppOptions (NOTE: Immich.Url is user-local)
  wwwroot/            Vue build output, served as static + SPA fallback

src/ImmichPublicProxy.Client/
  src/api/            client.ts, types.ts (ApiError, ShareItem, ShareResponse)
  src/composables/    useShare, useInfiniteScroll
  src/components/     PhotoSwipeGallery.vue
  src/pages/          Gallery.vue, Password.vue, Home.vue, NotFound.vue
  src/router.ts       Vue Router 4
  src/style.css       @import "tailwindcss"; + dark theme tokens
  src/shims.d.ts      Ambient decl for photoswipe-video-plugin (no upstream types)
  vite.config.ts      Builds into ../ImmichPublicProxy.Server/wwwroot, dev proxies to :5080

tests/ImmichPublicProxy.Tests/
  FilenameSanitizerTests, SharePasswordStoreTests, ImmichClientTests, StubHttpMessageHandler

Dockerfile           Multi-stage: node:lts-alpine → sdk:10.0 → aspnet:10.0-alpine
docker-compose.yml   Service ipp, ipp-keys volume for data-protection keys at /data/keys
PLAN.md              Per-phase build plan (still authoritative for design intent)
```

## Build / run / test

Dev:
```pwsh
dotnet run --project src/ImmichPublicProxy.Server   # http://localhost:5080
cd src/ImmichPublicProxy.Client; npm run dev        # http://localhost:5173 (proxies /share /api /healthcheck → 5080)
```

Prod build:
```pwsh
cd src/ImmichPublicProxy.Client; npm ci; npm run build   # outputs into ../ImmichPublicProxy.Server/wwwroot
dotnet publish src/ImmichPublicProxy.Server -c Release -o publish
```

Tests:
```pwsh
dotnet test ImmichPublicProxy.slnx
```

Docker: `docker compose up --build`.

## Routes (1:1 with IPP at user-facing level)

| Route | Handler | Notes |
|---|---|---|
| `GET /share/{key}` | SPA fallback (`MapFallbackToFile`) | NOT a controller — index.html renders Vue Gallery page |
| `GET /s/{key}` | SPA fallback | slug variant |
| `POST /share/{key}` | `ShareController.RedirectPostToGet` | 308 to GET (form-compat) |
| `GET /share/{key}/download` | `ShareController.DownloadAll` → `ZipStreamer` | the #195 fix |
| `GET /s/{key}/download` | slug variant | gated by `Ipp:AllowSlugLinks` |
| `GET /share/photo/{key}/{id}[/{size}]` | `AssetController.Photo` | size ∈ thumbnail/preview/original |
| `GET /share/video/{key}/{id}[/{size}]` | `AssetController.Video` | Range header → 206 |
| `GET /share/photo/s/{key}/{id}[/{size}]`, `GET /share/video/s/{key}/{id}[/{size}]` | slug variants | `ShareMapper` must use these for slug shares |
| `POST /share/unlock` | `UnlockController` | body `{key, password, keyType}` → 200 + cookie / 401 |
| `GET /api/share/{key}` | `ShareController.GetByKey` | JSON for SPA |
| `GET /api/s/{key}` | slug variant | |
| `GET /healthcheck`, `GET /share/healthcheck` | `HealthController` | pings Immich |

**Gotcha:** `/share/{key}` returns SPA shell from fallback; `/api/share/{key}` returns JSON. Don't merge them.

## Key service contracts

- `ImmichClient` (typed `HttpClient`): exposes `PingAsync`, `GetSharedLinkAsync`, `GetAssetMetaAsync`, `StreamAssetAsync`. Throws `ShareNotFoundException`, `ShareExpiredException`, `PasswordRequiredException`, `InvalidPasswordException`, `AssetNotAvailableException`, `ImmichUnavailableException`. Written for Immich 3 and 4: an album's assets come from `/timeline/buckets` + `/timeline/bucket` (no file name; `GetAssetMetaAsync` has it), and the password goes to `POST /shared-links/login`, whose cookie (`SharedLinkResult.AuthCookie`) is sent with later requests. Immich checks the password only on `/shared-links/me`, NOT on asset endpoints, so always call `GetSharedLinkAsync` before serving an asset. The HTTP handler has `UseCookies = false`: a shared cookie jar would leak one visitor's login to all. Key/slug is `key=` or `slug=` per `KeyType`. Static helpers `IsValidShareKey`/`IsValidAssetId` use upstream regexes.
- `ShareMapper`: Immich `SharedLinkDto` → SPA `ShareResponse`. Applies `Ipp:ShowGalleryTitle/Description/ShowMetadata`, computes effective `AllowDownloadAll` from `DownloadAll` enum + Immich's per-share `allowDownload`. Builds asset URLs (`/share/photo/{key}/{id}/{size}`). Resolves width/height from `exifInfo.exifImageWidth/Height` w/ orientation swap, defaults `4032x3024` (image) or `1920x1080` (video).
- `ZipStreamer.StreamAsync`: `DisableBuffering` → `StartAsync` → `ZipArchive(Response.Body, Create, leaveOpen: true)` → per-asset `CompressionLevel.NoCompression` → flush after each entry. Filename collisions: `FilenameSanitizer.EnsureUnique` appends `-1`, `-2`. **Critical**: keep `leaveOpen: true` and `NoCompression` (photos/videos are already compressed; CPU savings outweigh size).
- Downloads (`ImmichClient.StreamDownloadAsync`, used by the zip and the single download): HEIC becomes Immich's full-size JPEG when `Ipp:HeicAsJpeg`, unless the request has `?format=original` (`DownloadFormat`). `ShareMapper` offers that only where it can differ; album photos have no type, so there for every photo. Immich redirects to the small preview when it has no full-size file, so the final URL is checked, and the original is sent instead. Immich counts the full-size JPEG as viewing, not downloading, so it is only used when the share allows downloads. The name follows the content type (`FilenameSanitizer.MatchExtension`), so decide it after opening the source. Immich's JPEGs have no EXIF: when the share has `showMetadata`, `ExifWriter` builds an APP1 segment (date, camera, GPS) and `SplicedStream` puts it after the first two bytes. Range requests are then cut in the proxy, and the ETag gets a suffix, because the file differs from Immich's.
- `SharePasswordStore`: cookie `ipp_s_{shareKey}`, value = `IDataProtector.Protect(base64(utf8(password)))`, `HttpOnly` + `SameSite=Strict` + `Secure` when HTTPS, `Path=/`, `MaxAge=1h`. Purpose string `ipp.share-password.v1` — don't change without a migration story. Keys persisted at `Ipp:DataProtectionKeysPath` (default `{baseDir}/data/keys`; Docker volume `/data/keys`).
- `FilenameSanitizer`: strips `[\x00-\x1f\x7f<>:"/\\|?*]`, trims `. `, appends `_` for Windows reserved names (CON/PRN/...), 254-char cap. Falls back to `"file"` if result is empty or all underscores.

## Config schema

`appsettings.json`:
```jsonc
{
  "Immich": { "Url": "http://...:2283", "MTlsCert": null, "RequestTimeout": "00:00:30" },
  "Ipp": {
    "Port": 3000,
    "PublicBaseUrl": null,
    "AllowDownloadAll": "perImmich",   // disabled | perImmich | always
    "ShowHomePage": true,
    "ShowGalleryTitle": true,
    "ShowGalleryDescription": true,
    "SingleImageGallery": false,
    "SingleItemAutoOpen": true,
    "DownloadOriginalPhoto": true,
    "HeicAsJpeg": true,               // HEIC downloads become Immich's full-size JPEG
    "DownloadedFilename": "title",
    "AllowSlugLinks": true,
    "ResponseHeaders": { },
    "ShowMetadata": { "Description": true },
    "CustomInvalidResponse": null,
    "DataProtectionKeysPath": null
  }
}
```
Env override: `Immich__Url`, `Ipp__AllowDownloadAll`, etc. (`__` is the section separator).

## Frontend notes

- Vue Router `createWebHistory` (HTML5 mode) — SPA fallback at server makes deep links work.
- `useShare.ts` watches `useRoute()` so `/share/:key` → `/s/:key` swaps re-fetch.
- `PhotoSwipeGallery.vue`: builds `dataSource` from `props.items`, registers custom `download-button` element via `lightbox.on('uiRegister')`. Updates `href` + `download` attrs on `pswp.on('change')`. Video items use `type: 'video'` + `videoSrc` for the plugin. **Each item needs width/height** — defaults come from server, don't pass 0/undefined or PhotoSwipe layout breaks.
- `tsconfig.app.json` has `erasableSyntaxOnly: true` → no TS parameter-property shorthand (`constructor(public x)` is illegal). Write fields explicitly.
- `photoswipe-video-plugin` has no upstream types — ambient declaration in `src/shims.d.ts`.

## Tests

Run: `dotnet test ImmichPublicProxy.slnx`. Three suites:
- `FilenameSanitizerTests` — character stripping, reserved names, truncation, collision suffixes.
- `SharePasswordStoreTests` — `IDataProtector` round-trip via `DefaultHttpContext`.
- `ImmichClientTests` — uses `StubHttpMessageHandler` to assert 200/401/album-expansion/trash-filter/query-param plumbing.

No frontend tests yet.

CI (`.github/workflows/ci.yml`) runs on every pull request and on `main`: server tests, client type check and build, and a Docker image that must build and start.

## Pending / known gaps

- **Live verification (Phase 8 in PLAN.md)**: bulk download (#195) is wired but only proven by code review; needs a real Immich share to confirm streaming + integrity.
- `index.html` `<title>` still says default Vite scaffold text.
- `Ipp:CustomInvalidResponse` only honors `StatusCode`/`Body`/`RedirectUrl`; IPP also allows passing integer/string directly — schema simplified.
- `IppOptions.PublicBaseUrl` is bound but not yet used; intended for absolute-URL generation (e.g., share-card meta tags).
- No service-worker (`IPP #209` deferred).
- Live Photos (`IPP #200`) deferred.
- `wwwroot` is git-ignored; do not commit build output.

## Gotchas

- Tailwind v4 uses CSS-first config — there is no `tailwind.config.ts`. Content scanning is automatic from imports in `style.css`.
- `dotnet build` on `ImmichPublicProxy.sln` fails — file is `.slnx`. Use that exact extension.
- `Microsoft.AspNetCore.DataProtection` namespace is required for `PersistKeysToFileSystem` (otherwise CS1061 on `IDataProtectionBuilder`).
- Cookie path is `/`: the gallery loads from `/api/share` and `/api/s`, and slug downloads are under `/s`. All of these are reads, and the cookie is `SameSite=Strict`.
- Immich's 401 response is ambiguous (`Password required` vs `Invalid share key`/`Invalid share slug`); `ImmichClient` distinguishes by `message` field. Don't simplify this branch.
- For video Range, `ImmichClient` defaults to 2.5 MB chunks when client sends no Range — matches IPP behavior, keeps Immich responsive for big files.
- `ZipStreamer` keeps `leaveOpen: true` so disposing the archive flushes the central directory but doesn't close `Response.Body` (Kestrel still needs to write trailers).
- When adding a new share metadata field, mirror it across `SharedLinkDto` → `ShareMapper` → `ShareResponse`/`ShareItemDto` → `api/types.ts`.

## Reference

Plan: `PLAN.md` (per-phase build breakdown, distribution to agents).
Upstream IPP (read-only reference): https://github.com/alangrainger/immich-public-proxy
- `app/src/immich.ts` — API call shapes (ported to `ImmichClient`)
- `app/src/render.ts` — asset path/range logic (ported to `ImmichClient.StreamAssetAsync` + `AssetController`)
- `app/src/includes/sanitize.js` — port reference for `FilenameSanitizer`
