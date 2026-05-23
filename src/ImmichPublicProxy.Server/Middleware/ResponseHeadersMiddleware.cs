using ImmichPublicProxy.Server.Options;
using Microsoft.Extensions.Options;

namespace ImmichPublicProxy.Server.Middleware;

public sealed class ResponseHeadersMiddleware(RequestDelegate next, IOptionsMonitor<IppOptions> options)
{
    public Task InvokeAsync(HttpContext context)
    {
        var headers = options.CurrentValue.ResponseHeaders;
        if (headers.Count > 0)
        {
            context.Response.OnStarting(state =>
            {
                var ctx = (HttpContext)state;
                foreach (var (name, value) in headers)
                {
                    if (!ctx.Response.Headers.ContainsKey(name))
                    {
                        ctx.Response.Headers[name] = value;
                    }
                }
                return Task.CompletedTask;
            }, context);
        }
        return next(context);
    }
}
