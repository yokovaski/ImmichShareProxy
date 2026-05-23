using ImmichPublicProxy.Server.Services;
using Microsoft.AspNetCore.Mvc;

namespace ImmichPublicProxy.Server.Controllers;

[ApiController]
public sealed class HealthController(ImmichClient immich) : ControllerBase
{
    [HttpGet("/healthcheck")]
    [HttpGet("/share/healthcheck")]
    public async Task<IActionResult> Get(CancellationToken ct)
    {
        var reachable = await immich.PingAsync(ct);
        return Ok(new
        {
            status = "ok",
            immich = reachable ? "reachable" : "unreachable",
        });
    }
}
