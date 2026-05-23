using Microsoft.Net.Http.Headers;

namespace ImmichPublicProxy.Server.Services;

public sealed class AssetStreamResult : IAsyncDisposable
{
    public required HttpResponseMessage Response { get; init; }
    public required Stream Stream { get; init; }
    public required string ContentType { get; init; }
    public long? ContentLength { get; init; }
    public string? ContentRange { get; init; }
    public string? AcceptRanges { get; init; }
    public string? ETag { get; init; }
    public string? LastModified { get; init; }
    public string? CacheControl { get; init; }
    public int StatusCode { get; init; }

    public async ValueTask DisposeAsync()
    {
        await Stream.DisposeAsync();
        Response.Dispose();
    }

    public static AssetStreamResult FromResponse(HttpResponseMessage response, Stream stream)
    {
        var headers = response.Content.Headers;

        string? Header(string name) =>
            response.Headers.TryGetValues(name, out var v) ? string.Join(',', v) :
            response.Content.Headers.TryGetValues(name, out var v2) ? string.Join(',', v2) :
            null;

        return new AssetStreamResult
        {
            Response = response,
            Stream = stream,
            ContentType = headers.ContentType?.ToString() ?? "application/octet-stream",
            ContentLength = headers.ContentLength,
            ContentRange = headers.ContentRange?.ToString(),
            AcceptRanges = Header(HeaderNames.AcceptRanges),
            ETag = response.Headers.ETag?.ToString(),
            LastModified = headers.LastModified?.ToString("R"),
            CacheControl = response.Headers.CacheControl?.ToString(),
            StatusCode = (int)response.StatusCode,
        };
    }
}
