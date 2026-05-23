using System.Text.Json.Serialization;

namespace ImmichPublicProxy.Server.Models;

public sealed class ExifInfoDto
{
    [JsonPropertyName("description")]
    public string? Description { get; set; }

    [JsonPropertyName("exifImageWidth")]
    public int? ImageWidth { get; set; }

    [JsonPropertyName("exifImageHeight")]
    public int? ImageHeight { get; set; }

    [JsonPropertyName("orientation")]
    public string? Orientation { get; set; }
}

public sealed class AssetDto
{
    [JsonPropertyName("id")]
    public string Id { get; set; } = string.Empty;

    [JsonPropertyName("originalFileName")]
    public string? OriginalFileName { get; set; }

    [JsonPropertyName("originalMimeType")]
    public string? OriginalMimeType { get; set; }

    [JsonPropertyName("fileCreatedAt")]
    public string? FileCreatedAt { get; set; }

    [JsonPropertyName("type")]
    public AssetType Type { get; set; }

    [JsonPropertyName("isTrashed")]
    public bool IsTrashed { get; set; }

    [JsonPropertyName("visibility")]
    public string? Visibility { get; set; }

    [JsonPropertyName("exifInfo")]
    public ExifInfoDto? ExifInfo { get; set; }
}

public sealed class AlbumDto
{
    [JsonPropertyName("id")]
    public string Id { get; set; } = string.Empty;

    [JsonPropertyName("albumName")]
    public string? AlbumName { get; set; }

    [JsonPropertyName("description")]
    public string? Description { get; set; }

    [JsonPropertyName("order")]
    public string? Order { get; set; }

    [JsonPropertyName("assets")]
    public List<AssetDto> Assets { get; set; } = new();
}

public sealed class SharedLinkAlbumDto
{
    [JsonPropertyName("id")]
    public string Id { get; set; } = string.Empty;

    [JsonPropertyName("albumName")]
    public string? AlbumName { get; set; }

    [JsonPropertyName("order")]
    public string? Order { get; set; }

    [JsonPropertyName("description")]
    public string? Description { get; set; }
}

public sealed class SharedLinkDto
{
    [JsonPropertyName("key")]
    public string Key { get; set; } = string.Empty;

    [JsonPropertyName("type")]
    public AlbumType Type { get; set; }

    [JsonPropertyName("description")]
    public string? Description { get; set; }

    [JsonPropertyName("assets")]
    public List<AssetDto> Assets { get; set; } = new();

    [JsonPropertyName("allowDownload")]
    public bool? AllowDownload { get; set; }

    [JsonPropertyName("album")]
    public SharedLinkAlbumDto? Album { get; set; }

    [JsonPropertyName("expiresAt")]
    public string? ExpiresAt { get; set; }
}

public sealed class ImmichErrorDto
{
    [JsonPropertyName("message")]
    public string? Message { get; set; }

    [JsonPropertyName("statusCode")]
    public int? StatusCode { get; set; }
}
