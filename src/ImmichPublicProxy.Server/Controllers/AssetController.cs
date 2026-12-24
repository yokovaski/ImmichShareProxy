using ImmichPublicProxy.Server.Models;
using ImmichPublicProxy.Server.Options;
using ImmichPublicProxy.Server.Services;
using Microsoft.AspNetCore.Mvc;
using Microsoft.Extensions.Options;

namespace ImmichPublicProxy.Server.Controllers;

[ApiController]
public sealed class AssetController(
    ImmichClient immich,
    ISharePasswordStore passwordStore,
    IOptionsSnapshot<IppOptions> ippOptions,
    FilenameSanitizer sanitizer,
    ILogger<AssetController> logger) : ControllerBase
{
    private readonly IppOptions _ipp = ippOptions.Value;

    [HttpGet("/share/photo/{key}/{id}")]
    [HttpGet("/share/photo/{key}/{id}/{size}")]
    public Task<IActionResult> Photo(string key, string id, string? size, CancellationToken ct) =>
        StreamAsset(key, id, size, KeyType.Key, AssetType.Image, ct);

    [HttpGet("/share/video/{key}/{id}")]
    [HttpGet("/share/video/{key}/{id}/{size}")]
    public Task<IActionResult> Video(string key, string id, string? size, CancellationToken ct) =>
        StreamAsset(key, id, size, KeyType.Key, AssetType.Video, ct);

    [HttpGet("/share/photo/s/{key}/{id}")]
    [HttpGet("/share/photo/s/{key}/{id}/{size}")]
    public Task<IActionResult> PhotoBySlug(string key, string id, string? size, CancellationToken ct) =>
        StreamAsset(key, id, size, KeyType.Slug, AssetType.Image, ct);

    [HttpGet("/share/video/s/{key}/{id}")]
    [HttpGet("/share/video/s/{key}/{id}/{size}")]
    public Task<IActionResult> VideoBySlug(string key, string id, string? size, CancellationToken ct) =>
        StreamAsset(key, id, size, KeyType.Slug, AssetType.Video, ct);

    private async Task<IActionResult> StreamAsset(
        string key,
        string id,
        string? sizeRaw,
        KeyType keyType,
        AssetType routeType,
        CancellationToken ct)
    {
        if (!ImmichClient.IsValidShareKey(key)) return NotFound();
        if (!ImmichClient.IsValidAssetId(id)) return NotFound();
        if (!_ipp.AllowSlugLinks && keyType == KeyType.Slug) return NotFound();

        var size = ParseSize(sizeRaw);
        var password = passwordStore.TryGet(Request, key);

        // Re-validate that this asset belongs to the share — share lookup also exposes password gating.
        SharedLinkResult share;
        try
        {
            share = await immich.GetSharedLinkAsync(key, password, keyType, includeAlbumAssets: false, ct);
        }
        catch (PasswordRequiredException) { return Unauthorized(); }
        catch (InvalidPasswordException) { return Unauthorized(); }
        catch (ShareNotFoundException) { return NotFound(); }
        catch (ShareExpiredException) { return NotFound(); }
        catch (ImmichUnavailableException ex)
        {
            logger.LogError(ex, "Immich unreachable while streaming asset {AssetId}", id);
            return StatusCode(StatusCodes.Status502BadGateway);
        }

        AssetDto? asset;
        try
        {
            // Immich answers only for assets that belong to the share.
            asset = share.Link.Type == AlbumType.Album
                ? await immich.GetAssetMetaAsync(id, key, keyType, share.AuthCookie, ct)
                : share.Link.Assets.FirstOrDefault(a => a.Id == id);
        }
        catch (AssetNotAvailableException) { return NotFound(); }
        catch (ImmichUnavailableException ex)
        {
            logger.LogError(ex, "Immich unreachable while looking up asset {AssetId}", id);
            return StatusCode(StatusCodes.Status502BadGateway);
        }
        if (asset is null) return NotFound();

        // /share/video route: only video assets. /share/photo route: any asset — Immich serves
        // image thumbnail/preview for videos too, and original on a video asset streams the video binary.
        if (routeType == AssetType.Video && asset.Type != AssetType.Video) return NotFound();

        var isDownload = size == ImageSize.Original && _ipp.DownloadOriginalPhoto && routeType == AssetType.Image;
        AssetStreamResult stream;
        try
        {
            // Photo route + original size = download, also for a video. The other cases show it in the gallery.
            var range = Request.Headers.Range.ToString();
            stream = isDownload
                ? await immich.StreamDownloadAsync(asset, key, share,
                    _ipp.HeicAsJpeg && !DownloadFormat.WantsOriginal(Request), range,
                    Request.Headers.IfRange.ToString(), ct)
                : await immich.StreamAssetAsync(
                    asset, key, keyType, share.AuthCookie, size, range, _ipp.DownloadOriginalPhoto, ct);
        }
        catch (AssetNotAvailableException ex)
        {
            logger.LogWarning(ex, "Asset {AssetId} unavailable", id);
            return NotFound();
        }

        Response.RegisterForDisposeAsync(stream);

        Response.StatusCode = stream.StatusCode;
        Response.ContentType = stream.ContentType;
        if (stream.ContentLength is long len) Response.ContentLength = len;
        if (stream.ETag is { Length: > 0 } etag) Response.Headers.ETag = etag;
        if (stream.LastModified is { Length: > 0 } lm) Response.Headers.LastModified = lm;
        if (stream.AcceptRanges is { Length: > 0 } ar) Response.Headers.AcceptRanges = ar;
        else if (asset.Type == AssetType.Video) Response.Headers.AcceptRanges = "bytes";
        if (stream.ContentRange is { Length: > 0 } cr) Response.Headers.ContentRange = cr;
        if (stream.CacheControl is { Length: > 0 } cc) Response.Headers.CacheControl = cc;

        if (isDownload)
        {
            var name = sanitizer.SanitizeFilename(asset.OriginalFileName ?? asset.Id);
            Response.Headers.ContentDisposition =
                FilenameSanitizer.AttachmentHeader(FilenameSanitizer.MatchExtension(name, stream.ContentType));
        }

        await stream.Stream.CopyToAsync(Response.Body, 64 * 1024, ct);
        return new EmptyResult();
    }

    private static ImageSize ParseSize(string? raw) => raw?.ToLowerInvariant() switch
    {
        "thumbnail" => ImageSize.Thumbnail,
        "original" => ImageSize.Original,
        "playback" => ImageSize.Original, // video playback path
        _ => ImageSize.Preview,
    };
}
