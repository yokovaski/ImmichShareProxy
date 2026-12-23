using System.Net;
using System.Text;
using ImmichPublicProxy.Server.Models;
using ImmichPublicProxy.Server.Options;
using ImmichPublicProxy.Server.Services;
using Microsoft.Extensions.Logging.Abstractions;

namespace ImmichPublicProxy.Tests;

public class ExifTests
{
    private const string A = "11111111-1111-1111-1111-111111111111";
    private static readonly byte[] Jpeg = [0xFF, 0xD8, 0xFF, 0xE2, .. Enumerable.Range(0, 5000).Select(i => (byte)i)];

    private static AssetDto Photo() => new()
    {
        Id = A, OriginalFileName = "IMG_1.HEIC", OriginalMimeType = "image/heic", LocalDateTime = "2026-05-31T09:10:11.699Z",
        ExifInfo = new ExifInfoDto
        {
            Make = "Apple", Model = "iPhone 17", DateTimeOriginal = "2026-05-31T07:10:11.699+00:00", TimeZone = "UTC+2",
            ExposureTime = "1/56", FNumber = 1.6, Iso = 160, FocalLength = 5.96, Latitude = -52.5, Longitude = 4.25,
        },
    };

    private static async Task<(AssetStreamResult Result, byte[] Body)> Download(
        bool showMetadata = true, string? range = null, string? ifRange = null, AssetDto? asset = null)
    {
        var client = new ImmichClient(new HttpClient(new StubHttpMessageHandler(req =>
        {
            if (!req.RequestUri!.Query.Contains("fullsize")) return StubHttpMessageHandler.Json(HttpStatusCode.InternalServerError, "{}");
            var res = new HttpResponseMessage(HttpStatusCode.OK) { Content = new ByteArrayContent(Jpeg), RequestMessage = req };
            res.Content.Headers.ContentType = new("image/jpeg");
            res.Headers.ETag = new("\"abc\"", isWeak: true);
            return res;
        })), Microsoft.Extensions.Options.Options.Create(new ImmichOptions { Url = "http://immich.test" }), NullLogger<ImmichClient>.Instance);
        var share = new SharedLinkResult(new SharedLinkDto { AllowDownload = true, ShowMetadata = showMetadata }, KeyType.Key);

        await using var result = await client.StreamDownloadAsync(asset ?? Photo(), "abc", share, true, range, ifRange);
        var body = new MemoryStream();
        await result.Stream.CopyToAsync(body);
        return (result, body.ToArray());
    }

    [Fact]
    public async Task PutsExifAfterTheStartMarker_AndKeepsTheRest()
    {
        var (result, body) = await Download();

        Assert.Equal([0xFF, 0xD8, 0xFF, 0xE1], body[..4]);
        var length = body[4] << 8 | body[5];
        Assert.Equal(Jpeg[2..], body[(4 + length)..]);
        Assert.Equal(body.Length, result.ContentLength);
        var text = Encoding.Latin1.GetString(body, 0, 4 + length);
        Assert.Contains("iPhone 17\0", text);
        Assert.Contains("2026:05:31 09:10:11\0", text);
        Assert.Contains("+02:00\0", text);
    }

    [Fact]
    public async Task LeavesTheJpegAlone_WhenTheShareHidesMetadata() =>
        Assert.Equal(Jpeg, (await Download(showMetadata: false)).Body);

    [Fact]
    public async Task SendsTheJpegWithoutExif_WhenTheDetailsCannotBeFetched() =>
        Assert.Equal(Jpeg, (await Download(asset: new AssetDto { Id = A, OriginalMimeType = "image/heic" })).Body);

    [Theory]
    [InlineData("bytes=0-0")]
    [InlineData("bytes=1-50")]
    [InlineData("bytes=100-4999")]
    [InlineData("bytes=4000-")]
    [InlineData("bytes=-10")]
    [InlineData("bytes=10-999999")]
    public async Task Ranges_MatchTheWholeFile(string range)
    {
        var whole = (await Download()).Body;
        var (result, part) = await Download(range: range);

        Assert.Equal(206, result.StatusCode);
        Assert.Equal(part.Length, result.ContentLength);
        var bounds = result.ContentRange!["bytes ".Length..].Split('-', '/').Select(int.Parse).ToArray();
        Assert.Equal(whole.Length, bounds[2]);
        Assert.Equal(whole[bounds[0]..(bounds[1] + 1)], part);
    }

    [Fact]
    public async Task IfRange_ResumesOnlyTheSameVersion()
    {
        var etag = (await Download()).Result.ETag;

        Assert.Equal(206, (await Download(range: "bytes=10-", ifRange: etag)).Result.StatusCode);
        Assert.Equal(200, (await Download(range: "bytes=10-", ifRange: "W/\"abc\"")).Result.StatusCode);
    }

    [Fact]
    public void NothingKnown_GivesNoExif() =>
        Assert.Null(ExifWriter.Build(new AssetDto { ExifInfo = new ExifInfoDto() }));
}
