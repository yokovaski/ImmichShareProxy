using System.Text.Json.Serialization;

namespace ImmichPublicProxy.Server.Models;

[JsonConverter(typeof(JsonStringEnumConverter))]
public enum AssetType
{
    [JsonStringEnumMemberName("IMAGE")] Image,
    [JsonStringEnumMemberName("VIDEO")] Video,
    [JsonStringEnumMemberName("OTHER")] Other,
}

public enum KeyType
{
    Key,
    Slug,
}

[JsonConverter(typeof(JsonStringEnumConverter))]
public enum AlbumType
{
    [JsonStringEnumMemberName("ALBUM")] Album,
    [JsonStringEnumMemberName("INDIVIDUAL")] Individual,
}

public enum ImageSize
{
    Thumbnail,
    Preview,
    Original,
}

public enum DownloadAll
{
    Disabled,
    PerImmich,
    Always,
}

public static class KeyTypeExtensions
{
    public static string ToQueryParam(this KeyType keyType) => keyType switch
    {
        KeyType.Slug => "slug",
        _ => "key",
    };
}
