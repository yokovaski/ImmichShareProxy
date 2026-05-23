using System.Net;
using ImmichPublicProxy.Server.Models;
using ImmichPublicProxy.Server.Options;
using ImmichPublicProxy.Server.Services;
using Microsoft.Extensions.Logging.Abstractions;
using Microsoft.Extensions.Options;

namespace ImmichPublicProxy.Tests;

public class ImmichClientTests
{
    private static ImmichClient BuildClient(StubHttpMessageHandler handler)
    {
        var http = new HttpClient(handler);
        var options = Options.Create(new ImmichOptions { Url = "http://immich.test" });
        return new ImmichClient(http, options, NullLogger<ImmichClient>.Instance);
    }

    [Fact]
    public async Task GetSharedLink_ReturnsLink_WhenImmichReturns200()
    {
        var handler = new StubHttpMessageHandler(_ => StubHttpMessageHandler.Json(HttpStatusCode.OK,
            """
            {
              "key": "abc",
              "type": "INDIVIDUAL",
              "description": "demo",
              "assets": [
                { "id": "11111111-1111-1111-1111-111111111111", "type": "IMAGE", "isTrashed": false }
              ],
              "allowDownload": true,
              "expiresAt": null
            }
            """));

        var client = BuildClient(handler);
        var result = await client.GetSharedLinkAsync("abc", password: null);

        Assert.NotNull(result);
        Assert.Equal("abc", result.Link.Key);
        Assert.Single(result.Link.Assets);
        Assert.True(result.Link.AllowDownload);
    }

    [Fact]
    public async Task GetSharedLink_ThrowsPasswordRequired_When401AndNoPassword()
    {
        var handler = new StubHttpMessageHandler(_ => StubHttpMessageHandler.Json(HttpStatusCode.Unauthorized,
            """{ "message": "Password required" }"""));

        var client = BuildClient(handler);

        await Assert.ThrowsAsync<PasswordRequiredException>(() =>
            client.GetSharedLinkAsync("abc", password: null));
    }

    [Fact]
    public async Task GetSharedLink_ThrowsInvalidPassword_When401AndPasswordSupplied()
    {
        var handler = new StubHttpMessageHandler(_ => StubHttpMessageHandler.Json(HttpStatusCode.Unauthorized,
            """{ "message": "Password required" }"""));

        var client = BuildClient(handler);

        await Assert.ThrowsAsync<InvalidPasswordException>(() =>
            client.GetSharedLinkAsync("abc", password: "wrong"));
    }

    [Fact]
    public async Task GetSharedLink_ThrowsNotFound_When401WithInvalidKeyMessage()
    {
        var handler = new StubHttpMessageHandler(_ => StubHttpMessageHandler.Json(HttpStatusCode.Unauthorized,
            """{ "message": "Invalid share key" }"""));

        var client = BuildClient(handler);

        await Assert.ThrowsAsync<ShareNotFoundException>(() =>
            client.GetSharedLinkAsync("abc", password: null));
    }

    [Fact]
    public async Task GetSharedLink_PopulatesAssetsFromAlbum_WhenLinkTypeIsAlbum()
    {
        var handler = new StubHttpMessageHandler(req =>
        {
            if (req.RequestUri!.AbsolutePath.EndsWith("/shared-links/me"))
            {
                return StubHttpMessageHandler.Json(HttpStatusCode.OK,
                    """
                    {
                      "key": "abc",
                      "type": "ALBUM",
                      "assets": [],
                      "expiresAt": null,
                      "album": { "id": "album-1", "albumName": "Trip" }
                    }
                    """);
            }
            return StubHttpMessageHandler.Json(HttpStatusCode.OK,
                """
                {
                  "id": "album-1",
                  "albumName": "Trip",
                  "assets": [
                    { "id": "22222222-2222-2222-2222-222222222222", "type": "VIDEO", "isTrashed": false }
                  ]
                }
                """);
        });

        var client = BuildClient(handler);
        var result = await client.GetSharedLinkAsync("abc", password: null);

        Assert.Single(result.Link.Assets);
        Assert.Equal(AssetType.Video, result.Link.Assets[0].Type);
    }

    [Fact]
    public async Task GetSharedLink_FiltersTrashedAssets()
    {
        var handler = new StubHttpMessageHandler(_ => StubHttpMessageHandler.Json(HttpStatusCode.OK,
            """
            {
              "key": "abc",
              "type": "INDIVIDUAL",
              "assets": [
                { "id": "11111111-1111-1111-1111-111111111111", "type": "IMAGE", "isTrashed": false },
                { "id": "22222222-2222-2222-2222-222222222222", "type": "IMAGE", "isTrashed": true }
              ],
              "expiresAt": null
            }
            """));

        var client = BuildClient(handler);
        var result = await client.GetSharedLinkAsync("abc", password: null);

        Assert.Single(result.Link.Assets);
    }

    [Fact]
    public async Task GetSharedLink_PassesPasswordAsQueryParam()
    {
        var handler = new StubHttpMessageHandler(_ => StubHttpMessageHandler.Json(HttpStatusCode.OK,
            """{ "key": "abc", "type": "INDIVIDUAL", "assets": [], "expiresAt": null }"""));

        var client = BuildClient(handler);
        await client.GetSharedLinkAsync("abc", password: "hunter2");

        var url = handler.Requests[0].RequestUri!.ToString();
        Assert.Contains("password=hunter2", url);
        Assert.Contains("key=abc", url);
    }

    [Theory]
    [InlineData("abc123")]
    [InlineData("with-dash_and_word")]
    public void IsValidShareKey_AcceptsExpectedFormats(string key) =>
        Assert.True(ImmichClient.IsValidShareKey(key));

    [Theory]
    [InlineData("has space")]
    [InlineData("a/b")]
    [InlineData("")]
    public void IsValidShareKey_RejectsBadInputs(string key) =>
        Assert.False(ImmichClient.IsValidShareKey(key));
}
