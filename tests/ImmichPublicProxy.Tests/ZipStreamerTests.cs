using System.Net;
using System.Net.Http.Headers;
using ICSharpCode.SharpZipLib.Zip;
using ImmichPublicProxy.Server.Models;
using ImmichPublicProxy.Server.Options;
using ImmichPublicProxy.Server.Services;
using Microsoft.AspNetCore.Http;
using Microsoft.Extensions.Logging.Abstractions;
using Microsoft.Extensions.Options;

namespace ImmichPublicProxy.Tests;

public class ZipStreamerTests
{
    private const string A = "11111111-1111-1111-1111-111111111111";
    private const string B = "22222222-2222-2222-2222-222222222222";
    private const string C = "33333333-3333-3333-3333-333333333333";

    private sealed class Snapshot(IppOptions value) : IOptionsSnapshot<IppOptions>
    {
        public IppOptions Value => value;
        public IppOptions Get(string? name) => value;
    }

    private static HttpResponseMessage File(HttpRequestMessage req, string type, string content, string? finalUrl = null)
    {
        var res = new HttpResponseMessage(HttpStatusCode.OK)
        {
            Content = new StringContent(content),
            RequestMessage = finalUrl is null ? req : new HttpRequestMessage(HttpMethod.Get, finalUrl),
        };
        res.Content.Headers.ContentType = new MediaTypeHeaderValue(type);
        return res;
    }

    private static async Task<List<(string Name, string Content, DateTime Date)>> Zip(
        IppOptions options, List<AssetDto> assets, Func<HttpRequestMessage, HttpResponseMessage> immich,
        bool allowDownload = true, string query = "")
    {
        var client = new ImmichClient(new HttpClient(new StubHttpMessageHandler(immich)),
            Microsoft.Extensions.Options.Options.Create(new ImmichOptions { Url = "http://immich.test" }),
            NullLogger<ImmichClient>.Instance);
        var streamer = new ZipStreamer(client, new FilenameSanitizer(), new Snapshot(options), NullLogger<ZipStreamer>.Instance);
        var body = new MemoryStream();
        var context = new DefaultHttpContext { Response = { Body = body }, Request = { QueryString = new QueryString(query) } };

        await streamer.StreamAsync(context, new SharedLinkResult(new SharedLinkDto { Assets = assets, AllowDownload = allowDownload }, KeyType.Key), "abc", default);

        using var zip = new ZipFile(new MemoryStream(body.ToArray()));
        Assert.True(zip.TestArchive(testData: true));
        return zip.Cast<ZipEntry>()
            .Select(e => (e.Name, new StreamReader(zip.GetInputStream(e)).ReadToEnd(), e.DateTime)).ToList();
    }

    private static AssetDto Heic(string id, string name) => new()
    {
        Id = id, Type = AssetType.Image, OriginalFileName = name, OriginalMimeType = "image/heic",
        LocalDateTime = "2026-05-31T09:10:12.000Z",
    };

    [Fact]
    public async Task HeicBecomesJpeg_WithUniqueNameAndDateTaken()
    {
        var jpg = new AssetDto { Id = B, OriginalFileName = "IMG_1.JPG", OriginalMimeType = "image/jpeg" };

        var files = await Zip(new IppOptions(), [Heic(A, "IMG_1.HEIC"), jpg], req =>
            req.RequestUri!.Query.Contains("size=fullsize") ? File(req, "image/jpeg", "full") : File(req, "image/jpeg", "original"));

        Assert.Equal([("IMG_1.jpg", "full"), ("IMG_1-1.JPG", "original")], files.Select(f => (f.Name, f.Content)));
        Assert.Equal(new DateTime(2026, 5, 31, 9, 10, 12), files[0].Date);
    }

    [Fact]
    public async Task HeicStaysHeic_WhenImmichRedirectsToThePreview()
    {
        var files = await Zip(new IppOptions(), [Heic(A, "IMG_1.HEIC")], req =>
            req.RequestUri!.Query.Contains("size=fullsize")
                ? File(req, "image/jpeg", "small", $"http://immich.test/api/assets/{A}/thumbnail?key=abc&size=preview")
                : File(req, "image/heic", "original"));

        Assert.Equal([("IMG_1.HEIC", "original")], files.Select(f => (f.Name, f.Content)));
    }

    [Fact]
    public async Task HeicIsNotServedAsJpeg_WhenTheShareHasDownloadsOff()
    {
        var files = await Zip(new IppOptions { AllowDownloadAll = DownloadAll.Always }, [Heic(A, "IMG_1.HEIC")], req =>
        {
            Assert.DoesNotContain("fullsize", req.RequestUri!.Query);
            return StubHttpMessageHandler.Json(HttpStatusCode.BadRequest, "{}"); // Immich refuses the original
        }, allowDownload: false);

        Assert.Empty(files);
    }

    [Fact]
    public async Task HeicStaysHeic_WhenTheVisitorAsksForOriginals()
    {
        var files = await Zip(new IppOptions(), [Heic(A, "IMG_1.HEIC")], req =>
        {
            Assert.EndsWith("/original", req.RequestUri!.AbsolutePath);
            return File(req, "image/heic", "original");
        }, query: "?format=original");

        Assert.Equal([("IMG_1.HEIC", "original")], files.Select(f => (f.Name, f.Content)));
    }

    [Fact]
    public async Task HeicStaysHeic_WhenSwitchedOff()
    {
        var files = await Zip(new IppOptions { HeicAsJpeg = false }, [Heic(A, "IMG_1.HEIC")], req =>
        {
            Assert.EndsWith("/original", req.RequestUri!.AbsolutePath);
            return File(req, "image/heic", "original");
        });

        Assert.Equal("IMG_1.HEIC", Assert.Single(files).Name);
    }

    [Fact]
    public async Task LooksUpAlbumAssets_AndLeavesOutWhatCannotBeFetched()
    {
        var files = await Zip(new IppOptions(), [new AssetDto { Id = A }, new AssetDto { Id = B, Type = AssetType.Video }, new AssetDto { Id = C }], req =>
        {
            var path = req.RequestUri!.AbsolutePath;
            if (path.Contains(A)) return StubHttpMessageHandler.Json(HttpStatusCode.NotFound, "{}");
            if (path.EndsWith(B)) return StubHttpMessageHandler.Json(HttpStatusCode.OK,
                $$"""{ "id": "{{B}}", "type": "VIDEO", "originalFileName": "clip.MOV", "originalMimeType": "video/quicktime" }""");
            if (path.EndsWith(C)) return StubHttpMessageHandler.Json(HttpStatusCode.OK,
                $$"""{ "id": "{{C}}", "type": "IMAGE", "originalFileName": "b.heic", "originalMimeType": "image/heic" }""");
            return path.Contains(B) ? File(req, "video/mp4", "video") : File(req, "image/jpeg", "full");
        });

        Assert.Equal([("clip.mp4", "video"), ("b.jpg", "full")], files.Select(f => (f.Name, f.Content)));
    }
}
