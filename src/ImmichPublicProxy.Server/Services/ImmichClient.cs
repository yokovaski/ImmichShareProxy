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

    public async Task<SharedLinkResult> GetSharedLinkAsync(
        string key,
        string? password,
        KeyType keyType = KeyType.Key,
        CancellationToken ct = default)
    {
        if (!IsValidShareKey(key)) throw new ShareNotFoundException(key);

        var url = BuildPath("shared-links/me", BaseParams(keyType, key, password));

        HttpResponseMessage res;
        try
        {
            res = await _http.GetAsync(url, ct);
        }
        catch (HttpRequestException ex)
        {
            throw new ImmichUnavailableException(_options.Url, ex);
        }

        using (res)
        {
            var contentType = res.Content.Headers.ContentType?.MediaType ?? string.Empty;
            if (!contentType.Contains("application/json", StringComparison.OrdinalIgnoreCase))
            {
                _logger.LogWarning("Unexpected Immich response {Status} for share {Key}", (int)res.StatusCode, key);
                throw new ShareNotFoundException(key);
            }

            if (res.StatusCode == HttpStatusCode.Unauthorized)
            {
                var err = await res.Content.ReadFromJsonAsync<ImmichErrorDto>(Json, ct);
                if (err?.Message is "Invalid share key" or "Invalid share slug")
                {
                    throw new ShareNotFoundException(key);
                }
                if (!string.IsNullOrEmpty(password))
                {
                    throw new InvalidPasswordException(key);
                }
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

            if (link.Type == AlbumType.Album && link.Album is not null)
            {
                var album = await GetAlbumAsync(link.Album.Id, key, password, keyType, ct);
                link.Assets = album.Assets;
            }

            link.Assets = link.Assets.Where(a => !a.IsTrashed).ToList();

            var sortOrder = link.Album?.Order;
            if (sortOrder == "asc")
            {
                link.Assets.Sort((a, b) => string.CompareOrdinal(a.FileCreatedAt, b.FileCreatedAt));
            }
            else if (sortOrder == "desc")
            {
                link.Assets.Sort((a, b) => string.CompareOrdinal(b.FileCreatedAt, a.FileCreatedAt));
            }

            return new SharedLinkResult(link, keyType);
        }
    }

    public async Task<AlbumDto> GetAlbumAsync(
        string albumId,
        string key,
        string? password,
        KeyType keyType,
        CancellationToken ct = default)
    {
        var url = BuildPath($"albums/{Uri.EscapeDataString(albumId)}", BaseParams(keyType, key, password));
        using var res = await _http.GetAsync(url, ct);
        if (!res.IsSuccessStatusCode)
        {
            throw new ImmichException($"Failed to load album {albumId} (status {(int)res.StatusCode})");
        }

        var album = await res.Content.ReadFromJsonAsync<AlbumDto>(Json, ct);
        if (album is null || string.IsNullOrEmpty(album.Id))
        {
            throw new ImmichException($"Invalid album response for {albumId}");
        }
        return album;
    }

    public async Task<AssetDto> GetAssetMetaAsync(
        string assetId,
        string key,
        KeyType keyType,
        CancellationToken ct = default)
    {
        if (!IsValidAssetId(assetId)) throw new AssetNotAvailableException(assetId, "invalid id format");

        var url = BuildPath($"assets/{Uri.EscapeDataString(assetId)}", new (string Key, string? Value)[]
        {
            (keyType.ToQueryParam(), key),
        });

        using var res = await _http.GetAsync(url, ct);
        if (!res.IsSuccessStatusCode)
        {
            throw new AssetNotAvailableException(assetId, $"Immich status {(int)res.StatusCode}");
        }

        var meta = await res.Content.ReadFromJsonAsync<AssetDto>(Json, ct);
        if (meta is null) throw new AssetNotAvailableException(assetId, "empty response");
        if (meta.IsTrashed || string.Equals(meta.Visibility, "locked", StringComparison.OrdinalIgnoreCase))
        {
            throw new AssetNotAvailableException(assetId, "trashed or locked");
        }
        return meta;
    }

    public async Task<AssetStreamResult> StreamAssetAsync(
        AssetDto asset,
        string key,
        KeyType keyType,
        string? password,
        ImageSize size,
        string? range,
        bool downloadOriginalPhoto,
        CancellationToken ct = default)
    {
        var (subpath, sizeQuery) = ResolveAssetPath(asset, size, downloadOriginalPhoto);

        var query = new List<(string, string?)>
        {
            (keyType.ToQueryParam(), key),
            ("password", password),
        };
        if (sizeQuery is not null) query.Add(("size", sizeQuery));

        var url = BuildPath($"assets/{Uri.EscapeDataString(asset.Id)}{subpath}", query);

        var req = new HttpRequestMessage(HttpMethod.Get, url);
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

    private static IEnumerable<(string Key, string? Value)> BaseParams(KeyType keyType, string key, string? password) =>
        new[]
        {
            (keyType.ToQueryParam(), (string?)key),
            ("password", password),
        };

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

public sealed record SharedLinkResult(SharedLinkDto Link, KeyType KeyType);
