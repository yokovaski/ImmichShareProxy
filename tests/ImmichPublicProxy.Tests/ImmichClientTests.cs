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

    private const string AlbumLink =
        """
        {
          "key": "abc", "type": "ALBUM", "assets": [], "expiresAt": null,
          "album": { "id": "album-1", "albumName": "Trip", "order": "asc" }
        }
        """;

    [Fact]
    public async Task GetSharedLink_ListsAlbumAssetsFromTimeline()
    {
        var handler = new StubHttpMessageHandler(req =>
        {
            var url = req.RequestUri!;
            if (url.AbsolutePath.EndsWith("/shared-links/me"))
                return StubHttpMessageHandler.Json(HttpStatusCode.OK, AlbumLink);
            if (url.AbsolutePath.EndsWith("/timeline/buckets"))
                return StubHttpMessageHandler.Json(HttpStatusCode.OK,
                    """[{ "timeBucket": "2026-06-01", "count": 2 }, { "timeBucket": "2026-05-01", "count": 2 }]""");
            return StubHttpMessageHandler.Json(HttpStatusCode.OK, url.Query.Contains("2026-06-01T00")
                ? """
                  { "id": ["c", "x"], "isImage": [false, true], "isTrashed": [false, true], "ratio": [1.5, 1],
                    "fileCreatedAt": ["2026-06-02T10:00:00", "2026-06-03T10:00:00"], "visibility": ["timeline", "timeline"] }
                  """
                : """
                  { "id": ["b", "a"], "isImage": [true, true], "isTrashed": [false, false], "ratio": [0.75, 1.333],
                    "fileCreatedAt": ["2026-05-31T10:00:00", "2026-05-30T10:00:00"], "visibility": ["timeline", "timeline"] }
                  """);
        });

        var result = await BuildClient(handler).GetSharedLinkAsync("abc", password: null);

        Assert.Equal(["a", "b", "c"], result.Link.Assets.Select(a => a.Id));
        Assert.Equal(AssetType.Video, result.Link.Assets[2].Type);
        Assert.Equal((3024, 4032), (result.Link.Assets[1].ExifInfo!.ImageWidth, result.Link.Assets[1].ExifInfo!.ImageHeight));
        Assert.All(handler.Requests.Skip(1), r => Assert.Contains("albumId=album-1", r.RequestUri!.Query));
    }

    [Fact]
    public async Task GetSharedLink_Fails_WhenPartOfTheAlbumCannotBeListed()
    {
        var handler = new StubHttpMessageHandler(req =>
            req.RequestUri!.AbsolutePath.EndsWith("/shared-links/me") ? StubHttpMessageHandler.Json(HttpStatusCode.OK, AlbumLink)
            : req.RequestUri.AbsolutePath.EndsWith("/timeline/buckets") ? StubHttpMessageHandler.Json(HttpStatusCode.OK, """[{ "timeBucket": "2026-06-01" }]""")
            : StubHttpMessageHandler.Json(HttpStatusCode.InternalServerError, "{}"));

        await Assert.ThrowsAsync<ImmichUnavailableException>(() =>
            BuildClient(handler).GetSharedLinkAsync("abc", password: null));
    }

    [Fact]
    public async Task GetSharedLink_SkipsAlbumListing_WhenNotAsked()
    {
        var handler = new StubHttpMessageHandler(_ => StubHttpMessageHandler.Json(HttpStatusCode.OK, AlbumLink));

        await BuildClient(handler).GetSharedLinkAsync("abc", password: null, includeAlbumAssets: false);

        Assert.Single(handler.Requests);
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
    public async Task GetSharedLink_LogsInWithPassword_AndSendsTheCookieOn()
    {
        string? loginBody = null;
        var handler = new StubHttpMessageHandler(req =>
        {
            var url = req.RequestUri!.AbsolutePath;
            if (url.EndsWith("/shared-links/login"))
            {
                loginBody = req.Content!.ReadAsStringAsync().Result;
                var res = StubHttpMessageHandler.Json(HttpStatusCode.Created, "{}");
                res.Headers.Add("Set-Cookie", "immich_shared_link_token=tok; Path=/; HttpOnly; SameSite=Lax");
                return res;
            }
            return StubHttpMessageHandler.Json(HttpStatusCode.OK,
                url.EndsWith("/shared-links/me") ? AlbumLink : "[]");
        });

        var result = await BuildClient(handler).GetSharedLinkAsync("abc", password: "hunter2");

        Assert.Equal("""{"password":"hunter2"}""", loginBody);
        Assert.Equal(3, handler.Requests.Count);
        Assert.All(handler.Requests, r => Assert.DoesNotContain("hunter2", r.RequestUri!.ToString()));
        Assert.All(handler.Requests.Skip(1), r =>
            Assert.Equal("immich_shared_link_token=tok", Assert.Single(r.Headers.GetValues("Cookie"))));
        Assert.Equal("immich_shared_link_token=tok", result.AuthCookie);
    }

    [Fact]
    public async Task GetSharedLink_IgnoresOldPassword_WhenShareNoLongerHasOne()
    {
        var handler = new StubHttpMessageHandler(req => req.RequestUri!.AbsolutePath.EndsWith("/login")
            ? StubHttpMessageHandler.Json(HttpStatusCode.BadRequest, """{ "message": "Shared link is not password protected" }""")
            : StubHttpMessageHandler.Json(HttpStatusCode.OK, """{ "key": "abc", "type": "INDIVIDUAL", "assets": [] }"""));

        var result = await BuildClient(handler).GetSharedLinkAsync("abc", password: "old");

        Assert.Null(result.AuthCookie);
    }

    [Fact]
    public async Task GetAssetMeta_Throws_WhenAssetIsNotInTheShare()
    {
        var handler = new StubHttpMessageHandler(_ => StubHttpMessageHandler.Json(HttpStatusCode.BadRequest, "{}"));

        await Assert.ThrowsAsync<AssetNotAvailableException>(() => BuildClient(handler)
            .GetAssetMetaAsync("11111111-1111-1111-1111-111111111111", "abc", KeyType.Key));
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
