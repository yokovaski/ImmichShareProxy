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

    [JsonPropertyName("make")]
    public string? Make { get; set; }

    [JsonPropertyName("model")]
    public string? Model { get; set; }

    [JsonPropertyName("lensModel")]
    public string? LensModel { get; set; }

    [JsonPropertyName("dateTimeOriginal")]
    public string? DateTimeOriginal { get; set; }

    [JsonPropertyName("timeZone")]
    public string? TimeZone { get; set; }

    [JsonPropertyName("exposureTime")]
    public string? ExposureTime { get; set; }

    [JsonPropertyName("fNumber")]
    public double? FNumber { get; set; }

    [JsonPropertyName("focalLength")]
    public double? FocalLength { get; set; }

    [JsonPropertyName("iso")]
    public double? Iso { get; set; }

    [JsonPropertyName("latitude")]
    public double? Latitude { get; set; }

    [JsonPropertyName("longitude")]
    public double? Longitude { get; set; }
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

    /// <summary>The photographer's wall clock; the "Z" it ends in is nominal.</summary>
    [JsonPropertyName("localDateTime")]
    public string? LocalDateTime { get; set; }

    [JsonPropertyName("type")]
    public AssetType Type { get; set; }

    [JsonPropertyName("isTrashed")]
    public bool IsTrashed { get; set; }

    [JsonPropertyName("visibility")]
    public string? Visibility { get; set; }

    [JsonPropertyName("exifInfo")]
    public ExifInfoDto? ExifInfo { get; set; }
}

/// <summary>One month of an album, from <c>GET /timeline/buckets</c>.</summary>
public sealed class TimeBucketDto
{
    [JsonPropertyName("timeBucket")]
    public string TimeBucket { get; set; } = string.Empty;
}

/// <summary>The assets of one bucket, from <c>GET /timeline/bucket</c>: one array per field, all in the same order.</summary>
public sealed class TimeBucketAssetsDto
{
    [JsonPropertyName("id")]
    public List<string> Ids { get; set; } = new();

    [JsonPropertyName("isImage")]
    public List<bool> IsImage { get; set; } = new();

    [JsonPropertyName("isTrashed")]
    public List<bool> IsTrashed { get; set; } = new();

    [JsonPropertyName("fileCreatedAt")]
    public List<string> FileCreatedAt { get; set; } = new();

    [JsonPropertyName("visibility")]
    public List<string> Visibility { get; set; } = new();

    /// <summary>Width / height as displayed, so with the EXIF rotation applied.</summary>
    [JsonPropertyName("ratio")]
    public List<double> Ratio { get; set; } = new();

    public IEnumerable<AssetDto> ToAssets() => Ids.Select((id, i) =>
    {
        var type = IsImage.ElementAtOrDefault(i) ? AssetType.Image : AssetType.Video;
        return new AssetDto
        {
            Id = id,
            Type = type,
            IsTrashed = IsTrashed.ElementAtOrDefault(i),
            FileCreatedAt = FileCreatedAt.ElementAtOrDefault(i),
            Visibility = Visibility.ElementAtOrDefault(i),
            ExifInfo = Dimensions(Ratio.ElementAtOrDefault(i), type),
        };
    });

    // The gallery needs a size for its layout and zoom, but the timeline only has the ratio.
    private static ExifInfoDto? Dimensions(double ratio, AssetType type)
    {
        if (!double.IsFinite(ratio) || ratio <= 0) return null;
        var longEdge = type == AssetType.Video ? 1920 : 4032;
        var shortEdge = Math.Max(1, (int)Math.Round(longEdge * Math.Min(ratio, 1 / ratio)));
        return ratio >= 1
            ? new ExifInfoDto { ImageWidth = longEdge, ImageHeight = shortEdge }
            : new ExifInfoDto { ImageWidth = shortEdge, ImageHeight = longEdge };
    }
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

    [JsonPropertyName("showMetadata")]
    public bool? ShowMetadata { get; set; }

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
