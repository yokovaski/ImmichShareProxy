using System.Reflection;
using ImmichPublicProxy.Server.Controllers;
using ImmichPublicProxy.Server.Models;
using ImmichPublicProxy.Server.Options;
using ImmichPublicProxy.Server.Services;
using Microsoft.AspNetCore.Mvc.Routing;
using Microsoft.Extensions.Options;

namespace ImmichPublicProxy.Tests;

public class ShareMapperTests
{
    private const string Id = "11111111-1111-1111-1111-111111111111";

    private sealed class Snapshot(IppOptions value) : IOptionsSnapshot<IppOptions>
    {
        public IppOptions Value => value;
        public IppOptions Get(string? name) => value;
    }

    [Theory]
    [InlineData(KeyType.Key, "kitchen")]
    [InlineData(KeyType.Slug, "s/kitchen")]
    public void Asset_urls_match_the_kind_of_link(KeyType keyType, string share)
    {
        var link = new SharedLinkDto { Assets = [new AssetDto { Id = Id, Type = AssetType.Video }] };

        var item = new ShareMapper(new Snapshot(new IppOptions()))
            .Build(new SharedLinkResult(link, keyType), "kitchen").Items.Single();

        Assert.Equal($"/share/photo/{share}/{Id}/thumbnail", item.ThumbnailUrl);
        Assert.Equal($"/share/photo/{share}/{Id}/preview", item.PreviewUrl);
        Assert.Equal($"/share/photo/{share}/{Id}/original", item.OriginalUrl);
        Assert.Equal($"/share/video/{share}/{Id}/playback", item.VideoUrl);
    }

    [Theory]
    [InlineData("image/heic", AssetType.Image, true, true, true)]
    [InlineData(null, AssetType.Image, true, true, true)] // album: type unknown
    [InlineData("image/jpeg", AssetType.Image, true, true, false)]
    [InlineData(null, AssetType.Video, true, true, false)]
    [InlineData("image/heic", AssetType.Image, false, true, false)]
    [InlineData("image/heic", AssetType.Image, true, false, false)]
    public void Offers_originals_only_where_a_download_can_differ(
        string? mime, AssetType type, bool allowDownload, bool heicAsJpeg, bool offered)
    {
        var link = new SharedLinkDto
        {
            AllowDownload = allowDownload,
            Assets = [new AssetDto { Id = Id, Type = type, OriginalMimeType = mime }],
        };

        var response = new ShareMapper(new Snapshot(new IppOptions { HeicAsJpeg = heicAsJpeg }))
            .Build(new SharedLinkResult(link, KeyType.Slug), "kitchen");

        Assert.Equal(offered, response.OfferOriginals);
        Assert.Equal(offered ? $"/share/photo/s/kitchen/{Id}/original?format=original" : null,
            response.Items.Single().UnconvertedUrl);
    }

    [Theory]
    [InlineData("/share/photo/{key}/{id}/{size}")]
    [InlineData("/share/video/{key}/{id}/{size}")]
    [InlineData("/share/photo/s/{key}/{id}/{size}")]
    [InlineData("/share/video/s/{key}/{id}/{size}")]
    public void Every_kind_of_asset_url_has_a_route(string template)
    {
        var routes = typeof(AssetController).GetMethods()
            .SelectMany(m => m.GetCustomAttributes<HttpMethodAttribute>()).Select(a => a.Template);

        Assert.Contains(template, routes);
    }
}
