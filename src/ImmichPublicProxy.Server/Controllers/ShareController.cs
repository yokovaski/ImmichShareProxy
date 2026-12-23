using ImmichPublicProxy.Server.Models;
using ImmichPublicProxy.Server.Options;
using ImmichPublicProxy.Server.Services;
using Microsoft.AspNetCore.Mvc;
using Microsoft.Extensions.Options;

namespace ImmichPublicProxy.Server.Controllers;

[ApiController]
public sealed class ShareController(
    ImmichClient immich,
    ShareMapper mapper,
    ISharePasswordStore passwordStore,
    ZipStreamer zipStreamer,
    IOptionsSnapshot<IppOptions> ippOptions,
    ILogger<ShareController> logger) : ControllerBase
{
    private readonly IppOptions _ipp = ippOptions.Value;

    [HttpGet("/api/share/{key}")]
    public Task<IActionResult> GetByKey(string key, CancellationToken ct) =>
        GetInternal(key, KeyType.Key, ct);

    [HttpGet("/api/s/{key}")]
    public Task<IActionResult> GetBySlug(string key, CancellationToken ct)
    {
        if (!_ipp.AllowSlugLinks)
        {
            return Task.FromResult<IActionResult>(NotFound());
        }
        return GetInternal(key, KeyType.Slug, ct);
    }

    [HttpPost("/share/{key}")]
    public IActionResult RedirectPostToGet(string key) =>
        base.RedirectPermanentPreserveMethod($"/share/{key}");

    [HttpGet("/share/{key}/download")]
    public Task<IActionResult> DownloadAll(string key, CancellationToken ct) =>
        DownloadAllInternal(key, KeyType.Key, ct);

    [HttpGet("/s/{key}/download")]
    public Task<IActionResult> DownloadAllBySlug(string key, CancellationToken ct) =>
        _ipp.AllowSlugLinks
            ? DownloadAllInternal(key, KeyType.Slug, ct)
            : Task.FromResult<IActionResult>(NotFound());

    private async Task<IActionResult> DownloadAllInternal(string key, KeyType keyType, CancellationToken ct)
    {
        if (!ImmichClient.IsValidShareKey(key)) return NotFound();

        var stored = passwordStore.TryGet(Request, key);

        SharedLinkResult share;
        try
        {
            share = await immich.GetSharedLinkAsync(key, stored, keyType, ct: ct);
        }
        catch (PasswordRequiredException) { return Unauthorized(); }
        catch (InvalidPasswordException) { return Unauthorized(); }
        catch (ShareNotFoundException) { return NotFound(); }
        catch (ShareExpiredException) { return NotFound(); }
        catch (ImmichUnavailableException ex)
        {
            logger.LogError(ex, "Immich unreachable while preparing zip for {Key}", key);
            return StatusCode(StatusCodes.Status502BadGateway);
        }

        if (!zipStreamer.IsDownloadAllAllowed(share.Link))
        {
            return StatusCode(StatusCodes.Status403Forbidden, new { error = "download_all_disabled" });
        }

        await zipStreamer.StreamAsync(HttpContext, share, key, ct);
        return new EmptyResult();
    }

    private async Task<IActionResult> GetInternal(string key, KeyType keyType, CancellationToken ct)
    {
        if (!ImmichClient.IsValidShareKey(key)) return InvalidShareResponse();

        var stored = passwordStore.TryGet(Request, key);

        try
        {
            var result = await immich.GetSharedLinkAsync(key, stored, keyType, ct: ct);
            return Ok(mapper.Build(result, key));
        }
        catch (PasswordRequiredException)
        {
            Response.Headers.CacheControl = "no-store, no-cache, must-revalidate, proxy-revalidate";
            Response.Headers.Pragma = "no-cache";
            Response.Headers.Expires = "0";
            return Ok(new ShareResponse
            {
                Key = key,
                KeyType = keyType.ToQueryParam(),
                RequiresPassword = true,
            });
        }
        catch (InvalidPasswordException)
        {
            passwordStore.Clear(Response, key);
            return Unauthorized(new ShareResponse
            {
                Key = key,
                KeyType = keyType.ToQueryParam(),
                RequiresPassword = true,
            });
        }
        catch (ShareNotFoundException)
        {
            return InvalidShareResponse();
        }
        catch (ShareExpiredException)
        {
            return InvalidShareResponse();
        }
        catch (ImmichUnavailableException ex)
        {
            logger.LogError(ex, "Immich unreachable while loading share {Key}", key);
            return StatusCode(StatusCodes.Status502BadGateway, new { error = "immich_unreachable" });
        }
    }

    private IActionResult InvalidShareResponse()
    {
        var custom = _ipp.CustomInvalidResponse;
        if (custom is not null)
        {
            if (!string.IsNullOrEmpty(custom.RedirectUrl))
            {
                return Redirect(custom.RedirectUrl);
            }
            return StatusCode(custom.StatusCode ?? 404, custom.Body ?? "Not Found");
        }
        return NotFound(new { error = "share_not_found" });
    }

}
