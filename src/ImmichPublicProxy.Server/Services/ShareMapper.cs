using ImmichPublicProxy.Server.Models;
using ImmichPublicProxy.Server.Options;
using Microsoft.Extensions.Options;

namespace ImmichPublicProxy.Server.Services;

public sealed class ShareMapper(IOptionsSnapshot<IppOptions> ippOptions)
{
    private readonly IppOptions _ipp = ippOptions.Value;

    public ShareResponse Build(SharedLinkResult result, string requestedKey)
    {
        var link = result.Link;
        var keyForUrl = requestedKey;

        var allowDownloadAll = _ipp.AllowDownloadAll switch
        {
            DownloadAll.Disabled => false,
            DownloadAll.Always => true,
            DownloadAll.PerImmich => link.AllowDownload ?? false,
            _ => false,
        };

        return new ShareResponse
        {
            Key = keyForUrl,
            KeyType = result.KeyType.ToQueryParam(),
            Title = _ipp.ShowGalleryTitle ? link.Album?.AlbumName : null,
            Description = _ipp.ShowGalleryDescription
                ? link.Album?.Description ?? link.Description
                : null,
            RequiresPassword = false,
            AllowDownload = link.AllowDownload ?? false,
            AllowDownloadAll = allowDownloadAll,
            Items = link.Assets.Select(a => Map(a, keyForUrl, result.KeyType)).ToList(),
        };
    }

    private ShareItemDto Map(AssetDto asset, string key, KeyType keyType)
    {
        // The asset routes must know whether to look the share up by key or by slug.
        var share = keyType == KeyType.Slug ? $"s/{key}" : key;
        var basePhoto = $"/share/photo/{share}/{asset.Id}";
        var baseVideo = $"/share/video/{share}/{asset.Id}";
        var description = _ipp.ShowMetadata.Description ? asset.ExifInfo?.Description : null;

        var (width, height) = ResolveDimensions(asset);

        return new ShareItemDto
        {
            Id = asset.Id,
            Type = asset.Type == AssetType.Video ? "video" : "image",
            Mime = asset.OriginalMimeType,
            OriginalFileName = asset.OriginalFileName,
            Description = description,
            Width = width,
            Height = height,
            ThumbnailUrl = $"{basePhoto}/thumbnail",
            PreviewUrl = $"{basePhoto}/preview",
            OriginalUrl = $"{basePhoto}/original",
            VideoUrl = asset.Type == AssetType.Video ? $"{baseVideo}/playback" : null,
        };
    }

    private static (int width, int height) ResolveDimensions(AssetDto asset)
    {
        var exif = asset.ExifInfo;
        var width = exif?.ImageWidth ?? 0;
        var height = exif?.ImageHeight ?? 0;

        if (RotatedByExif(exif?.Orientation))
        {
            (width, height) = (height, width);
        }

        if (width <= 0 || height <= 0)
        {
            return asset.Type == AssetType.Video ? (1920, 1080) : (4032, 3024);
        }
        return (width, height);
    }

    private static bool RotatedByExif(string? orientation) =>
        orientation is "5" or "6" or "7" or "8";
}
