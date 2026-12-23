using ImmichPublicProxy.Server.Models;
using ImmichPublicProxy.Server.Services;
using Microsoft.AspNetCore.Mvc;

namespace ImmichPublicProxy.Server.Controllers;

[ApiController]
[Route("share/unlock")]
public sealed class UnlockController(
    ImmichClient immich,
    ISharePasswordStore passwordStore,
    ILogger<UnlockController> logger) : ControllerBase
{
    public sealed class UnlockRequest
    {
        public string Key { get; set; } = string.Empty;
        public string Password { get; set; } = string.Empty;
        public string KeyType { get; set; } = "key";
    }

    [HttpPost]
    public async Task<IActionResult> Post([FromBody] UnlockRequest body, CancellationToken ct)
    {
        if (body is null || string.IsNullOrEmpty(body.Key) || string.IsNullOrEmpty(body.Password))
        {
            return BadRequest(new { error = "missing_fields" });
        }

        if (!ImmichClient.IsValidShareKey(body.Key)) return NotFound();

        var keyType = string.Equals(body.KeyType, "slug", StringComparison.OrdinalIgnoreCase)
            ? Models.KeyType.Slug
            : Models.KeyType.Key;

        try
        {
            _ = await immich.GetSharedLinkAsync(body.Key, body.Password, keyType, includeAlbumAssets: false, ct);
        }
        catch (InvalidPasswordException)
        {
            passwordStore.Clear(Response, body.Key);
            return Unauthorized(new { error = "invalid_password" });
        }
        catch (PasswordRequiredException)
        {
            return Unauthorized(new { error = "invalid_password" });
        }
        catch (ShareNotFoundException)
        {
            return NotFound();
        }
        catch (ShareExpiredException)
        {
            return NotFound();
        }
        catch (ImmichUnavailableException ex)
        {
            logger.LogError(ex, "Immich unreachable during unlock");
            return StatusCode(StatusCodes.Status502BadGateway);
        }

        passwordStore.Store(Response, body.Key, body.Password);
        return Ok(new { ok = true, keyType = keyType.ToQueryParam() });
    }
}
