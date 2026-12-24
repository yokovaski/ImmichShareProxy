namespace ImmichPublicProxy.Server.Models;

public sealed class ShareResponse
{
    public required string Key { get; init; }
    public required string KeyType { get; init; }
    public string? Title { get; init; }
    public string? Description { get; init; }
    public bool RequiresPassword { get; init; }
    public bool AllowDownload { get; init; }
    public bool AllowDownloadAll { get; init; }

    /// <summary>"Download all" can convert photos, so offer the unconverted files as well.</summary>
    public bool OfferOriginals { get; init; }
    public IReadOnlyList<ShareItemDto> Items { get; init; } = Array.Empty<ShareItemDto>();
}

public sealed class ShareItemDto
{
    public required string Id { get; init; }
    public required string Type { get; init; }
    public string? Mime { get; init; }
    public string? OriginalFileName { get; init; }
    public string? Description { get; init; }
    public int Width { get; init; }
    public int Height { get; init; }
    public required string ThumbnailUrl { get; init; }
    public required string PreviewUrl { get; init; }
    public required string OriginalUrl { get; init; }

    /// <summary>The file as uploaded. Null when <see cref="OriginalUrl"/> gives that already.</summary>
    public string? UnconvertedUrl { get; init; }
    public string? VideoUrl { get; init; }
}
