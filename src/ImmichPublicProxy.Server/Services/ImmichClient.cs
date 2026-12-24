using System.Net;
using System.Net.Http.Headers;
using System.Text.Json;
using System.Text.RegularExpressions;
using ImmichPublicProxy.Server.Models;
using ImmichPublicProxy.Server.Options;
using Microsoft.Extensions.Options;

namespace ImmichPublicProxy.Server.Services;

public sealed partial class ImmichClient
{
    public const string HttpClientName = "Immich";

    private static readonly JsonSerializerOptions Json = new(JsonSerializerDefaults.Web);

    private readonly HttpClient _http;
    private readonly ImmichOptions _options;
    private readonly ILogger<ImmichClient> _logger;

    public ImmichClient(HttpClient http, IOptions<ImmichOptions> options, ILogger<ImmichClient> logger)
    {
        _http = http;
        _options = options.Value;
        _logger = logger;

        if (string.IsNullOrWhiteSpace(_options.Url))
        {
            throw new InvalidOperationException("Immich:Url must be configured");
        }

        _http.BaseAddress = new Uri(ApiBase(_options.Url) + "/", UriKind.Absolute);
        _http.Timeout = _options.RequestTimeout;
    }

    private static string ApiBase(string url) =>
        url.TrimEnd('/') + "/api";

    [GeneratedRegex(@"^[0-9a-f]{8}-[0-9a-f]{4}-[0-9a-f]{4}-[0-9a-f]{4}-[0-9a-f]{12}$")]
    private static partial Regex AssetIdRegex();

    [GeneratedRegex(@"^[\w-]+$")]
    private static partial Regex ShareKeyRegex();

    public static bool IsValidAssetId(string? id) =>
        !string.IsNullOrEmpty(id) && AssetIdRegex().IsMatch(id);

    public static bool IsValidShareKey(string? key) =>
        !string.IsNullOrEmpty(key) && ShareKeyRegex().IsMatch(key);

    public async Task<bool> PingAsync(CancellationToken ct = default)
    {
        try
        {
            using var res = await _http.GetAsync("server/ping", ct);
            return res.IsSuccessStatusCode;
        }
        catch (Exception ex)
        {
            _logger.LogWarning(ex, "Immich ping failed at {Url}", _options.Url);
            return false;
        }
    }

    /// <summary>
    /// Looks up a share and checks its password. Immich itself enforces the password only on this lookup, not on the
    /// asset endpoints, so every request for an asset must go through here first.
    /// </summary>
    /// <param name="includeAlbumAssets">
    /// List the assets of an album share (one request per month of photos). Not needed to serve a single asset:
    /// use <see cref="GetAssetMetaAsync"/> for that, which Immich limits to the assets of the share.
    /// </param>
    public async Task<SharedLinkResult> GetSharedLinkAsync(
        string key,
        string? password,
        KeyType keyType = KeyType.Key,
        bool includeAlbumAssets = true,
        CancellationToken ct = default)
    {
        if (!IsValidShareKey(key)) throw new ShareNotFoundException(key);

        var authCookie = string.IsNullOrEmpty(password) ? null : await LoginAsync(key, password, keyType, ct);

        using var res = await SendAsync(HttpMethod.Get, BuildPath("shared-links/me", ShareParams(keyType, key)), authCookie, ct);

        var contentType = res.Content.Headers.ContentType?.MediaType ?? string.Empty;
        if (!contentType.Contains("application/json", StringComparison.OrdinalIgnoreCase))
        {
            _logger.LogWarning("Unexpected Immich response {Status} for share {Key}", (int)res.StatusCode, key);
            throw new ShareNotFoundException(key);
        }

        if (res.StatusCode == HttpStatusCode.Unauthorized)
        {
            if (await IsUnknownShareAsync(res, ct)) throw new ShareNotFoundException(key);
            if (!string.IsNullOrEmpty(password)) throw new InvalidPasswordException(key);
            throw new PasswordRequiredException(key);
        }

        if (!res.IsSuccessStatusCode)
        {
            _logger.LogWarning("Immich returned {Status} for share {Key}", (int)res.StatusCode, key);
            throw new ShareNotFoundException(key);
        }

        var link = await res.Content.ReadFromJsonAsync<SharedLinkDto>(Json, ct);
        if (link is null) throw new ShareNotFoundException(key);

        if (TryParseExpiry(link.ExpiresAt, out var expires) && expires < DateTimeOffset.UtcNow)
        {
            throw new ShareExpiredException(key);
        }

        if (includeAlbumAssets && link.Type == AlbumType.Album && link.Album is not null)
        {
            link.Assets = await GetAlbumAssetsAsync(link.Album.Id, key, keyType, authCookie, ct);
        }

        link.Assets = link.Assets.Where(a => !a.IsTrashed && !IsLocked(a)).ToList();

        var sortOrder = link.Album?.Order;
        if (sortOrder == "asc")
        {
            link.Assets.Sort((a, b) => string.CompareOrdinal(a.FileCreatedAt, b.FileCreatedAt));
        }
        else if (sortOrder == "desc")
        {
            link.Assets.Sort((a, b) => string.CompareOrdinal(b.FileCreatedAt, a.FileCreatedAt));
        }

        return new SharedLinkResult(link, keyType, authCookie);
    }

    /// <summary>
    /// Exchanges the share password for Immich's shared-link cookie (Immich 3 dropped the password query parameter).
    /// Returns null when the share has no password (any more).
    /// </summary>
    private async Task<string?> LoginAsync(string key, string password, KeyType keyType, CancellationToken ct)
    {
        using var res = await SendAsync(HttpMethod.Post, BuildPath("shared-links/login", ShareParams(keyType, key)),
            authCookie: null, ct, JsonContent.Create(new { password }));

        if (res.StatusCode == HttpStatusCode.Unauthorized)
        {
            if (await IsUnknownShareAsync(res, ct)) throw new ShareNotFoundException(key);
            throw new InvalidPasswordException(key);
        }

        // 400: "Shared link is not password protected". The lookup that follows decides.
        if (!res.IsSuccessStatusCode) return null;

        if (!res.Headers.TryGetValues("Set-Cookie", out var cookies)) return null;
        return string.Join("; ", cookies.Select(c => c.Split(';', 2)[0]));
    }

    /// <summary>
    /// Lists an album's assets through the timeline endpoints, as Immich's own web app does for shared albums
    /// (Immich 3 dropped <c>assets</c> from the album response). These carry no file name, mime type or description:
    /// use <see cref="GetAssetMetaAsync"/> when those are needed. Fails as a whole rather than return part of an album.
    /// </summary>
    private async Task<List<AssetDto>> GetAlbumAssetsAsync(
        string albumId, string key, KeyType keyType, string? authCookie, CancellationToken ct)
    {
        var album = ShareParams(keyType, key).Append(("albumId", albumId)).ToArray();
        var buckets = await GetJsonAsync<List<TimeBucketDto>>(BuildPath("timeline/buckets", album), authCookie, ct);

        var assets = new List<AssetDto>();
        foreach (var bucket in buckets)
        {
            // The explicit UTC form: a bare date is read in the database's time zone, which can select another month.
            var timeBucket = bucket.TimeBucket.Length == 10 ? bucket.TimeBucket + "T00:00:00.000Z" : bucket.TimeBucket;
            var page = await GetJsonAsync<TimeBucketAssetsDto>(
                BuildPath("timeline/bucket", album.Append(("timeBucket", timeBucket))), authCookie, ct);
            assets.AddRange(page.ToAssets());
        }
        return assets;
    }

    public async Task<AssetDto> GetAssetMetaAsync(
        string assetId,
        string key,
        KeyType keyType,
        string? authCookie = null,
        CancellationToken ct = default)
    {
        if (!IsValidAssetId(assetId)) throw new AssetNotAvailableException(assetId, "invalid id format");

        using var res = await SendAsync(HttpMethod.Get,
            BuildPath($"assets/{Uri.EscapeDataString(assetId)}", ShareParams(keyType, key)), authCookie, ct);
        if (!res.IsSuccessStatusCode)
        {
            throw new AssetNotAvailableException(assetId, $"Immich status {(int)res.StatusCode}");
        }

        var meta = await res.Content.ReadFromJsonAsync<AssetDto>(Json, ct);
        if (meta is null) throw new AssetNotAvailableException(assetId, "empty response");
        if (meta.IsTrashed || IsLocked(meta))
        {
            throw new AssetNotAvailableException(assetId, "trashed or locked");
        }
        return meta;
    }

    private static bool IsLocked(AssetDto asset) =>
        string.Equals(asset.Visibility, "locked", StringComparison.OrdinalIgnoreCase);

    private static async Task<bool> IsUnknownShareAsync(HttpResponseMessage res, CancellationToken ct)
    {
        try
        {
            var err = await res.Content.ReadFromJsonAsync<ImmichErrorDto>(Json, ct);
            return err?.Message is "Invalid share key" or "Invalid share slug";
        }
        catch (JsonException)
        {
            return false;
        }
    }

    private async Task<HttpResponseMessage> SendAsync(
        HttpMethod method, string url, string? authCookie, CancellationToken ct, HttpContent? content = null)
    {
        using var req = new HttpRequestMessage(method, url) { Content = content };
        AddAuthCookie(req, authCookie);
        try
        {
            return await _http.SendAsync(req, ct);
        }
        catch (HttpRequestException ex)
        {
            throw new ImmichUnavailableException(_options.Url, ex);
        }
    }

    private async Task<T> GetJsonAsync<T>(string url, string? authCookie, CancellationToken ct)
    {
        using var res = await SendAsync(HttpMethod.Get, url, authCookie, ct);
        try
        {
            res.EnsureSuccessStatusCode();
            return await res.Content.ReadFromJsonAsync<T>(Json, ct) ?? throw new JsonException("empty response");
        }
        catch (Exception ex) when (ex is HttpRequestException or JsonException)
        {
            throw new ImmichUnavailableException(_options.Url, ex);
        }
    }

    private static void AddAuthCookie(HttpRequestMessage req, string? authCookie)
    {
        if (!string.IsNullOrEmpty(authCookie)) req.Headers.TryAddWithoutValidation("Cookie", authCookie);
    }

    public async Task<AssetStreamResult> StreamAssetAsync(
        AssetDto asset,
        string key,
        KeyType keyType,
        string? authCookie,
        ImageSize size,
        string? range,
        bool downloadOriginalPhoto,
        CancellationToken ct = default)
    {
        var (subpath, sizeQuery) = ResolveAssetPath(asset, size, downloadOriginalPhoto);

        var query = new List<(string, string?)>
        {
            (keyType.ToQueryParam(), key),
        };
        if (sizeQuery is not null) query.Add(("size", sizeQuery));

        var url = BuildPath($"assets/{Uri.EscapeDataString(asset.Id)}{subpath}", query);

        using var req = new HttpRequestMessage(HttpMethod.Get, url);
        AddAuthCookie(req, authCookie);
        var servingVideoPlayback = subpath == "/video/playback";
        if (servingVideoPlayback)
        {
            // null range = whole file (zip download path).
            // empty string = client sent no Range header on playback; apply IPP's 2.5 MB default chunk.
            if (range is not null)
            {
                var (start, end) = ParseRange(range);
                req.Headers.Range = new RangeHeaderValue(start, end);
            }
        }
        else if (!string.IsNullOrEmpty(range))
        {
            if (RangeHeaderValue.TryParse(range, out var rh)) req.Headers.Range = rh;
        }

        var res = await _http.SendAsync(req, HttpCompletionOption.ResponseHeadersRead, ct);
        if (!res.IsSuccessStatusCode)
        {
            res.Dispose();
            throw new AssetNotAvailableException(asset.Id, $"Immich status {(int)res.StatusCode}");
        }

        var stream = await res.Content.ReadAsStreamAsync(ct);
        return AssetStreamResult.FromResponse(res, stream);
    }

    /// <summary>
    /// Streams an asset for download: the original, or for HEIC/HEIF the full-size JPEG when asked for and available.
    /// Needs an asset with its details (<see cref="GetAssetMetaAsync"/>). The response's content type tells which it is.
    /// </summary>
    public async Task<AssetStreamResult> StreamDownloadAsync(
        AssetDto asset, string key, SharedLinkResult share, bool heicAsJpeg, string? range = null,
        string? ifRange = null, CancellationToken ct = default)
    {
        // Immich refuses the original when a share has downloads off, but would still serve the full-size JPEG:
        // it counts that as viewing. So only take the JPEG when downloads are allowed.
        if (heicAsJpeg && share.Link.AllowDownload == true && IsHeic(asset))
        {
            var exif = share.Link.ShowMetadata == true ? await TryBuildExifAsync(asset, key, share, ct) : null;
            // With EXIF the positions in the file shift, so then the range is cut here instead of by Immich.
            var jpeg = await TryStreamFullSizeJpegAsync(
                asset, key, share.KeyType, share.AuthCookie, exif is null ? range : null, ct);
            if (jpeg is not null) return exif is null ? jpeg : await InsertExifAsync(jpeg, exif, range, ifRange, ct);
            _logger.LogWarning("No full-size JPEG for asset {AssetId}, sending the original HEIC. " +
                "Immich's Generate Thumbnails job (Missing) creates it.", asset.Id);
        }

        return await StreamAssetAsync(asset, key, share.KeyType, share.AuthCookie, ImageSize.Original, range,
            downloadOriginalPhoto: true, ct);
    }

    private async Task<AssetStreamResult?> TryStreamFullSizeJpegAsync(
        AssetDto asset, string key, KeyType keyType, string? authCookie, string? range, CancellationToken ct)
    {
        using var req = new HttpRequestMessage(HttpMethod.Get, BuildPath(
            $"assets/{Uri.EscapeDataString(asset.Id)}/thumbnail", ShareParams(keyType, key).Append(("size", "fullsize"))));
        AddAuthCookie(req, authCookie);
        if (!string.IsNullOrEmpty(range)) req.Headers.TryAddWithoutValidation("Range", range);

        var res = await _http.SendAsync(req, HttpCompletionOption.ResponseHeadersRead, ct);

        // Without a full-size file Immich redirects to the preview: also a JPEG, but a small one. The final URL tells.
        var isFullSize = res.RequestMessage?.RequestUri?.Query.Contains("size=fullsize", StringComparison.Ordinal) == true;
        if (!res.IsSuccessStatusCode || !isFullSize || res.Content.Headers.ContentType?.MediaType != "image/jpeg")
        {
            res.Dispose();
            return null;
        }
        return AssetStreamResult.FromResponse(res, await res.Content.ReadAsStreamAsync(ct));
    }

    /// <summary>EXIF is an extra: without it the photo is still worth sending.</summary>
    private async Task<byte[]?> TryBuildExifAsync(AssetDto asset, string key, SharedLinkResult share, CancellationToken ct)
    {
        try
        {
            // The photos in a share of single assets can come without these details.
            if (asset.ExifInfo?.DateTimeOriginal is null)
                asset = await GetAssetMetaAsync(asset.Id, key, share.KeyType, share.AuthCookie, ct);
            return ExifWriter.Build(asset);
        }
        catch (Exception ex) when (!ct.IsCancellationRequested)
        {
            _logger.LogWarning(ex, "No EXIF for asset {AssetId}, sending the JPEG without it", asset.Id);
            return null;
        }
    }

    private static async Task<AssetStreamResult> InsertExifAsync(
        AssetStreamResult jpeg, byte[] exif, string? range, string? ifRange, CancellationToken ct)
    {
        try
        {
            // EXIF belongs right after the two bytes that start a JPEG.
            var start = new byte[2];
            await jpeg.Stream.ReadExactlyAsync(start, ct);
            byte[] head = start is [0xFF, 0xD8] ? [.. start, .. exif] : start;

            var total = jpeg.ContentLength + head.Length - start.Length;
            var hash = Convert.ToHexString(System.Security.Cryptography.SHA256.HashData(exif), 0, 8);
            var etag = jpeg.ETag is { Length: > 0 } original ? $"{original.TrimEnd('"')}-{hash}\"" : null;

            // If-Range: resume only when the client's first part came from this same version of the file.
            var part = ifRange is not { Length: > 0 } || ifRange == etag ? ParseSingleRange(range, total) : null;
            return new AssetStreamResult
            {
                Response = jpeg.Response,
                Stream = part is var (from, to)
                    ? new SplicedStream(head, jpeg.Stream, from, to - from + 1)
                    : new SplicedStream(head, jpeg.Stream),
                ContentType = jpeg.ContentType,
                ContentLength = part is var (a, b) ? b - a + 1 : total,
                ContentRange = part is var (c, d) ? $"bytes {c}-{d}/{total}" : null,
                AcceptRanges = "bytes",
                ETag = etag,
                CacheControl = jpeg.CacheControl,
                StatusCode = part is null ? 200 : 206,
            };
        }
        catch
        {
            await jpeg.DisposeAsync();
            throw;
        }
    }

    /// <summary>Null for no range or one that cannot be met: then the whole file is sent, which HTTP allows.</summary>
    private static (long From, long To)? ParseSingleRange(string? range, long? total)
    {
        if (total is not > 0 || !RangeHeaderValue.TryParse(range, out var header) || header.Unit != "bytes"
            || header.Ranges.Count != 1) return null;
        var asked = header.Ranges.First();
        var from = asked.From ?? Math.Max(0, total.Value - (asked.To ?? 0));
        var to = asked.From is null ? total.Value - 1 : Math.Min(asked.To ?? long.MaxValue, total.Value - 1);
        return from <= to ? (from, to) : null;
    }

    internal static bool IsHeic(AssetDto asset) =>
        asset.OriginalMimeType?.ToLowerInvariant() is "image/heic" or "image/heif"
        || Path.GetExtension(asset.OriginalFileName)?.ToLowerInvariant() is ".heic" or ".heif" or ".hif";

    private static (string subpath, string? sizeQuery) ResolveAssetPath(AssetDto asset, ImageSize size, bool downloadOriginalPhoto)
    {
        if (asset.Type == AssetType.Video)
        {
            // Image-style sizes for videos: Immich serves a still thumbnail/preview frame.
            if (size == ImageSize.Thumbnail) return ("/thumbnail", null);
            if (size == ImageSize.Preview) return ("/thumbnail", "preview");
            return ("/video/playback", null);
        }

        if (size == ImageSize.Original && downloadOriginalPhoto) return ("/original", null);
        if (size == ImageSize.Preview || size == ImageSize.Original) return ("/thumbnail", "preview");
        return ("/thumbnail", null);
    }

    private static (long start, long? end) ParseRange(string? range)
    {
        const long defaultChunk = 2_500_000L;
        if (string.IsNullOrEmpty(range)) return (0, defaultChunk - 1);

        var stripped = range.Replace("bytes=", string.Empty, StringComparison.OrdinalIgnoreCase);
        var parts = stripped.Split('-', 2);
        long.TryParse(parts.ElementAtOrDefault(0), out var start);
        long? end = null;
        if (parts.Length > 1 && long.TryParse(parts[1], out var parsedEnd) && parsedEnd > 0)
        {
            end = parsedEnd;
        }
        else
        {
            end = start + defaultChunk - 1;
        }
        return (start, end);
    }

    private static (string Key, string? Value)[] ShareParams(KeyType keyType, string key) =>
        [(keyType.ToQueryParam(), key)];

    private static string BuildPath(string path, IEnumerable<(string Key, string? Value)> parameters)
    {
        var query = string.Join('&',
            parameters
                .Where(p => !string.IsNullOrEmpty(p.Value))
                .Select(p => $"{Uri.EscapeDataString(p.Key)}={Uri.EscapeDataString(p.Value!)}"));
        return string.IsNullOrEmpty(query) ? path : $"{path}?{query}";
    }

    private static bool TryParseExpiry(string? value, out DateTimeOffset result)
    {
        if (string.IsNullOrEmpty(value))
        {
            result = default;
            return false;
        }
        return DateTimeOffset.TryParse(value, System.Globalization.CultureInfo.InvariantCulture,
            System.Globalization.DateTimeStyles.AssumeUniversal | System.Globalization.DateTimeStyles.AdjustToUniversal,
            out result);
    }
}

/// <param name="AuthCookie">Immich's cookie for a share with a password: never send it to the visitor.</param>
public sealed record SharedLinkResult(SharedLinkDto Link, KeyType KeyType, string? AuthCookie = null);
