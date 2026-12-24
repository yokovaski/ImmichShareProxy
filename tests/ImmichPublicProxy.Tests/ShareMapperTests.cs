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
