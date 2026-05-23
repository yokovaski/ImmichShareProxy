# Immich Public Proxy — .NET 10 + Vue/Tailwind Clone

## Context

User runs Immich and uses Immich Public Proxy (IPP, https://github.com/alangrainger/immich-public-proxy) to share albums publicly without exposing the Immich API. IPP is Node/TypeScript with EJS templates + lightGallery. User wants a feature-equivalent reimplementation on .NET 10 (ASP.NET Core MVC) with a Vue 3 + Tailwind SPA frontend, primarily because the upstream's bulk-download (`allowDownloadAll: 2`, issue #195) is broken for them. Goal: drop-in route compatibility (existing share URLs keep working), modern frontend, working downloads.

**Target dir:** `C:/Users/erwin/Projects/ImmichPublicProxy`
**Stack decisions (locked):**
- Backend: ASP.NET Core MVC on .NET 10, controllers
- Frontend: Vite + Vue 3 + Tailwind, built static, served from `wwwroot` by ASP.NET
- Lightbox: PhotoSwipe v5 + `photoswipe-video-plugin` (single-item download via custom `registerElement` anchor)
- Config: `appsettings.json` + env vars (`__` nesting), `IOptions<T>` binding
- Routes: 1:1 match with IPP (`/share/:key`, `/s/:key`, `/share/photo/:key/:id/:size`, `/share/video/:key/:id/:size`, `/share/unlock`, `/share/:key/download`, `/healthcheck`)
- Session: encrypted cookie (AES-GCM via `IDataProtector`), 1h TTL, HttpOnly/SameSite=Strict
- Docker: multi-stage Dockerfile + `docker-compose.yml` example
- Priority bug: #195 bulk download must work end-to-end

**Out of scope (defer):** Live Photos (#200), corrupt transcoded video downloads (#184), service-worker (#209) — note only.

---

## Architecture

```
ImmichPublicProxy/
├── src/
│   ├── ImmichPublicProxy.Server/        # ASP.NET Core MVC
│   │   ├── Controllers/
│   │   │   ├── ShareController.cs       # /share/:key, /s/:key, /share/:key/download
│   │   │   ├── AssetController.cs       # /share/photo|video/:key/:id/:size
│   │   │   ├── UnlockController.cs      # POST /share/unlock
│   │   │   └── HealthController.cs      # /healthcheck
│   │   ├── Services/
│   │   │   ├── ImmichClient.cs          # Typed HttpClient — share lookup, asset stream
│   │   │   ├── SharePasswordStore.cs    # Cookie encrypt/decrypt
│   │   │   ├── ZipStreamer.cs           # Bulk-download streaming ZIP (#195 fix)
│   │   │   └── FilenameSanitizer.cs     # Port of IPP sanitize.js
│   │   ├── Models/                      # SharedLink, Asset, AlbumInfo DTOs
│   │   ├── Options/                     # IppOptions, ImmichOptions
│   │   ├── Program.cs
│   │   ├── appsettings.json
│   │   └── wwwroot/                     # Vue build output drops here
│   └── ImmichPublicProxy.Client/        # Vite + Vue 3 + Tailwind
│       ├── src/
│       │   ├── pages/
│       │   │   ├── Gallery.vue
│       │   │   ├── Password.vue
│       │   │   └── Home.vue
│       │   ├── components/
│       │   │   ├── PhotoSwipeGallery.vue
│       │   │   └── DownloadAllButton.vue
│       │   ├── composables/
│       │   │   ├── useShare.ts
│       │   │   └── useInfiniteScroll.ts
│       │   ├── api/client.ts            # fetch wrappers
│       │   ├── router.ts
│       │   ├── main.ts
│       │   └── style.css                # @tailwind directives
│       ├── index.html
│       ├── vite.config.ts               # build.outDir → ../ImmichPublicProxy.Server/wwwroot
│       ├── tailwind.config.ts
│       ├── postcss.config.js
│       ├── tsconfig.json
│       └── package.json
├── tests/
│   └── ImmichPublicProxy.Tests/         # xUnit — encryption, sanitizer, share lookup
├── Dockerfile                           # multi-stage: node build → dotnet build → runtime
├── docker-compose.yml
├── ImmichPublicProxy.sln
├── .gitignore                           # .NET + Node
├── .dockerignore
└── README.md
```

**Request flow (share view):**
1. Browser → `GET /share/:key` → ASP.NET serves `wwwroot/index.html` (SPA shell, SSR not needed)
2. SPA calls `GET /api/share/:key` → `ShareController` calls Immich `/api/shared-links/me?key=…`
3. If 401 (password required) → SPA shows `Password.vue`, posts `/share/unlock`
4. Gallery loads, PhotoSwipe renders, thumbnails fetched via `/share/photo/:key/:id/thumbnail`
5. Bulk download: SPA hits `/share/:key/download` → server streams a single ZIP from Immich

**Note on routes:** IPP serves both server-rendered HTML *and* asset endpoints at the same `/share/...` paths. Clone splits cleanly: `/share/:key` returns SPA shell (catch-all rewrite), `/api/share/:key` returns JSON, asset endpoints unchanged. Backward-compat preserved at the user-visible URL level.

---

## Phases

Each phase is a discrete, independently distributable agent task. Phases 0→4 must be sequential. Phase 5 starts in parallel with 1. Phases 6→8 parallelizable after 5. Phases 9→11 final.

### Phase 0 — Repo bootstrap *(sequential, foundation)*
**Agent task:** Create solution + project skeleton at `C:/Users/erwin/Projects/ImmichPublicProxy`.
- Copy this plan file to `C:/Users/erwin/Projects/ImmichPublicProxy/PLAN.md` as the in-repo build guide
- `dotnet new sln -n ImmichPublicProxy`
- `dotnet new webapi --use-controllers -n ImmichPublicProxy.Server -o src/ImmichPublicProxy.Server -f net10.0`
- `dotnet new xunit -n ImmichPublicProxy.Tests -o tests/ImmichPublicProxy.Tests -f net10.0`
- Add projects to sln
- `npm create vite@latest` in `src/ImmichPublicProxy.Client` (vue-ts template), then install `tailwindcss`, `@tailwindcss/postcss`, `postcss`, `autoprefixer`, `photoswipe`, `photoswipe-video-plugin`, `vue-router`
- Configure Vite `build.outDir` to `../ImmichPublicProxy.Server/wwwroot`, `emptyOutDir: true`
- Add `.gitignore` (dotnet + node), `.dockerignore`, empty `Dockerfile`, `docker-compose.yml`, `README.md`
- Configure Tailwind v4 via `@tailwindcss/postcss`

### Phase 1 — Immich API client *(parallel with Phase 5)*
**Agent task:** Implement typed Immich HTTP client.
- `Services/ImmichClient.cs` — registered via `AddHttpClient<ImmichClient>` with base address from `ImmichOptions.Url`
- Methods: `GetSharedLinkAsync(key, password?)`, `GetAlbumAsync(albumId)`, `StreamAssetAsync(key, assetId, size, password?, range?)`, `CheckVideoPlaybackAsync(assetId)`, `PingAsync()`
- DTOs in `Models/`: `SharedLinkDto`, `AssetDto`, `AlbumDto` matching Immich JSON schema (use `System.Text.Json` with `JsonPropertyName`)
- Password header: forward password via Immich's expected query/header (verify against IPP `app/src/immich.ts`)
- Returns `Result<T>` or throws typed exceptions (`ShareNotFoundException`, `PasswordRequiredException`, `InvalidPasswordException`)
- Cancellation token plumbed throughout

### Phase 2 — Controllers + routing *(after Phase 1)*
**Agent task:** Wire controllers matching IPP routes.
- `ShareController`:
  - `GET /share/{key}` and `GET /s/{key}` — return SPA `index.html` (or rely on SPA fallback middleware); JSON API at `GET /api/share/{key}` returns `{title, description, items[], requiresPassword, ...}`
  - `GET /share/{key}/download` — proxies to `ZipStreamer` (Phase 4)
  - `POST /share/{key}` — 308 redirect to GET (form-compat)
- `AssetController`:
  - `GET /share/photo/{key}/{id}/{size}` — `size ∈ {thumbnail, preview, original}`
  - `GET /share/video/{key}/{id}/{size}`
  - Honor `Range` header → return 206 Partial Content (use `FileStreamResult` with `EnableRangeProcessing`)
- `UnlockController`: `POST /share/unlock` — body `{key, password}` → validate via Immich → set encrypted cookie → 200/401
- `HealthController`: `GET /healthcheck`, `GET /share/healthcheck`
- SPA fallback in `Program.cs`: `app.MapFallbackToFile("index.html")` so client routing works
- Apply config-driven response headers from `IppOptions.ResponseHeaders` via middleware

### Phase 3 — Session + password encryption *(after Phase 2)*
**Agent task:** Cookie-based encrypted password session.
- `Services/SharePasswordStore.cs`:
  - `Store(key, password)` → encrypt with `IDataProtector` (purpose `"ipp.share-password.v1"`) → set cookie `ipp_session` (HttpOnly, SameSite=Strict, Secure when HTTPS, 1h sliding)
  - `TryGet(key)` → decrypt cookie → return password or null
- Replace IPP's raw AES-256-CBC with ASP.NET Data Protection (key rotation built-in, persisted to `/data/keys` for Docker)
- Register `services.AddDataProtection().PersistKeysToFileSystem(...).SetApplicationName("ipp")`
- Pass stored password automatically to `ImmichClient` calls when present

### Phase 4 — Asset streaming + bulk ZIP (#195 fix) *(after Phase 3 — critical path)*
**Agent task:** Streaming proxy + working bulk download.
- Asset streaming: `ImmichClient.StreamAssetAsync` returns `(Stream, contentType, contentLength, etag)` — controller writes headers and copies to `Response.Body` with `Response.RegisterForDisposeAsync`
- `Services/ZipStreamer.cs`:
  - Use `System.IO.Compression.ZipArchive` in `ZipArchiveMode.Create` over `Response.Body` directly (no temp file, no buffer)
  - Iterate all share assets, for each: open Immich asset stream, copy into zip entry, dispose
  - Set `Content-Disposition: attachment; filename="<sanitized-title>.zip"`
  - Use `Response.Headers.ContentType = "application/zip"`
  - **Critical:** `Response.BufferingEnabled = false`; flush after each entry so large zips don't OOM
- `Services/FilenameSanitizer.cs` — port `app/src/includes/sanitize.js` (strip control chars, Windows reserved names, 254-char limit)
- `allowDownloadAll` enforcement: `disabled | perImmich | always` (mirror IPP enum)
- Verify against real Immich: download a 5GB+ album, confirm streaming behavior (no OOM, progressive client download)

### Phase 5 — Frontend foundation *(parallel with Phase 1)*
**Agent task:** Vite + Vue 3 + Tailwind + router scaffold.
- `vite.config.ts`: dev proxy `/share`, `/api`, `/healthcheck` → `http://localhost:5000`; build outputs to `../ImmichPublicProxy.Server/wwwroot`
- `tailwind.config.ts`: dark mode `class`, content globs
- `router.ts`: routes for `/share/:key`, `/s/:key`, `/share/:key/download` (triggers download), `/`
- `api/client.ts`: fetch wrapper, JSON helpers, error types matching backend
- `composables/useShare.ts`: load share metadata, handle 401 → password mode
- Minimal `App.vue` shell with `<RouterView />`, dark Tailwind theme matching IPP (`#191919` bg, white text)

### Phase 6 — Gallery + PhotoSwipe *(after Phase 5, parallel with Phase 7)*
**Agent task:** Reproduce IPP gallery UX with PhotoSwipe v5.
- `components/PhotoSwipeGallery.vue`:
  - Initialize `PhotoSwipeLightbox` in `onMounted`, destroy in `onUnmounted`
  - Register video plugin (`photoswipe-video-plugin`)
  - Register custom `download-button` UI element (anchor with `download` attr, `pswp.on('change', ...)` updates href to original-size URL)
  - Per-item: `data-pswp-src`, `data-pswp-width`, `data-pswp-height`, `data-pswp-type` (`image` or `video`)
- `pages/Gallery.vue`:
  - Tailwind grid: `grid grid-cols-3 md:grid-cols-[repeat(auto-fill,250px)] gap-1`
  - Lazy `<img loading="lazy">` for thumbnails
  - `composables/useInfiniteScroll.ts`: `IntersectionObserver` on sentinel → fetch next 50
  - Title + description above grid (config-gated)
  - Optional download-all button in header (only when `allowDownloadAll` permits) — links to `/share/:key/download`
- Address #215 implicitly: PhotoSwipe loads all data from initial array, so eager-load full asset list once user enters fullscreen — fetch remaining pages on first lightbox open if not already loaded

### Phase 7 — Password flow *(after Phase 5, parallel with Phase 6)*
**Agent task:** Password unlock UX in Vue.
- `pages/Password.vue`: centered Tailwind card, single password input (`autofocus`, `type=password`), submit button with lock-open SVG, inline error
- On submit: `POST /share/unlock` with `{key, password}` → on 200 navigate to gallery → on 401 show error
- Hook into `Gallery.vue`: when backend returns `requiresPassword: true`, render `<Password />` instead

### Phase 8 — Downloads (verify #195) *(after Phases 4, 6)*
**Agent task:** End-to-end download verification.
- Single-item: confirm PhotoSwipe download button serves original via `/share/photo/:key/:id/original` with correct `Content-Disposition` filename (use Immich asset original filename, sanitized)
- Bulk ZIP: hit `/share/:key/download` on real Immich share, confirm:
  - Streams progressively (browser shows growing download)
  - Files inside zip play/open correctly
  - Filename collisions handled (suffix `-1`, `-2`)
  - Respects `allowDownloadAll` config and per-share Immich setting (`perImmich` mode)
- Document the fix vs. IPP #195 in README

### Phase 9 — Config + options binding *(after Phase 8)*
**Agent task:** Wire `appsettings.json` to `IOptions<T>`.
- `Options/ImmichOptions.cs`: `Url`, optional `mTlsCert` path
- `Options/IppOptions.cs`: full schema mirror —
  ```
  Ipp:
    PublicBaseUrl, Port, ResponseHeaders (Dict),
    SingleImageGallery, SingleItemAutoOpen,
    DownloadOriginalPhoto, DownloadedFilename,
    AllowDownloadAll (enum), AllowSlugLinks,
    ShowHomePage, ShowGalleryTitle, ShowGalleryDescription,
    ShowMetadata: { Description },
    CustomInvalidResponse (int | string | null)
  LightGallery: <kept for parity, mostly ignored — PhotoSwipe driven via own keys>
  ```
- Env-var overrides documented: `Immich__Url`, `Ipp__AllowDownloadAll`, etc.
- Expose subset to SPA at `GET /api/config` (only client-relevant flags)

### Phase 10 — Docker *(after Phase 9)*
**Agent task:** Multi-stage Dockerfile + compose.
- Stage 1 (`node:lts-alpine`): copy `src/ImmichPublicProxy.Client`, `npm ci`, `npm run build` → `wwwroot/`
- Stage 2 (`mcr.microsoft.com/dotnet/sdk:10.0`): copy server + built wwwroot, `dotnet publish -c Release -o /app`
- Stage 3 (`mcr.microsoft.com/dotnet/aspnet:10.0-alpine`): copy `/app`, `EXPOSE 3000`, `ENTRYPOINT dotnet ImmichPublicProxy.Server.dll`
- `docker-compose.yml`: service `ipp` with `IMMICH_URL`, `IPP__PORT`, volume for data-protection keys (`/data/keys`)
- README section on deploying alongside Immich (shared network, env vars, reverse proxy notes — Cloudflare cache-bypass for `/share/video/*`)

### Phase 11 — Verification *(after all)*
**Agent task:** Validate against real Immich instance + README polish.
- Manual test plan (run in browser, capture screenshots):
  1. Public album share — grid renders, infinite scroll works
  2. Password-protected share — prompt → unlock → gallery
  3. Single-photo download via PhotoSwipe button — file plays/opens
  4. Bulk download (#195) — ZIP streams, contents valid
  5. Video share — playback works in PhotoSwipe
  6. Slug URL (`/s/:slug`) — resolves
  7. Healthcheck — 200
  8. Invalid key — `customInvalidResponse` behavior honored
  9. Range requests — verify with `curl -r 0-1000` on `/share/photo/.../original`
  10. Mobile viewport (DevTools) — 3-col grid, lightbox usable
- Unit tests (xUnit) for `FilenameSanitizer`, `SharePasswordStore` encrypt/decrypt round-trip, `ImmichClient` against mocked `HttpMessageHandler`
- README: install, configure, deploy, migration-from-IPP notes

---

## Critical existing files (upstream IPP, reference only — not modified)

- `app/src/index.ts` — route handlers, definitive route list
- `app/src/immich.ts` — Immich API call shapes (port to `ImmichClient`)
- `app/src/encrypt.ts` — encryption purpose (replace with Data Protection)
- `app/src/render.ts` — gallery item HTML generation (port to Vue render)
- `app/src/includes/sanitize.js` — port verbatim to `FilenameSanitizer`
- `app/config.json` — config schema source of truth
- `app/views/gallery.ejs`, `password.ejs`, `home.ejs` — UX reference

## Verification (end-to-end)

1. Run Immich locally (or point at user's instance via `IMMICH_URL`)
2. `docker compose up --build` — server on `:3000`
3. Create a public share in Immich UI → open `http://localhost:3000/share/<key>` → gallery loads
4. Click any image → PhotoSwipe opens → click download button → file downloads
5. Click download-all → ZIP streams → unzip → contents intact (this is the #195 fix)
6. Repeat with password-protected share
7. Test with 1000+ asset album — infinite scroll, no OOM, fullscreen pagination not broken

## Distribution to agents

| Phase | Suggested agent | Depends on |
|-------|-----------------|------------|
| 0 | feature-dev:code-architect | — |
| 1 | general-purpose | 0 |
| 2 | general-purpose | 1 |
| 3 | general-purpose | 2 |
| 4 | general-purpose | 3 |
| 5 | frontend-design | 0 (parallel with 1) |
| 6 | frontend-design | 5 |
| 7 | frontend-design | 5 (parallel with 6) |
| 8 | feature-dev:code-reviewer | 4, 6 |
| 9 | general-purpose | 8 |
| 10 | general-purpose | 9 |
| 11 | verify skill + manual | all |
