using System.Globalization;
using ICSharpCode.SharpZipLib.Zip;
using ImmichPublicProxy.Server.Models;
using ImmichPublicProxy.Server.Options;
using Microsoft.AspNetCore.Http.Features;
using Microsoft.Extensions.Options;

namespace ImmichPublicProxy.Server.Services;

public sealed class ZipStreamer(
    ImmichClient immich,
    FilenameSanitizer sanitizer,
    IOptionsSnapshot<IppOptions> ippOptions,
    ILogger<ZipStreamer> logger)
{
    private readonly IppOptions _ipp = ippOptions.Value;

    public bool IsDownloadAllAllowed(SharedLinkDto link) => _ipp.AllowDownloadAll switch
    {
        DownloadAll.Disabled => false,
        DownloadAll.Always => true,
        DownloadAll.PerImmich => link.AllowDownload ?? false,
        _ => false,
    };

    public async Task StreamAsync(
        HttpContext context,
        SharedLinkResult share,
        string requestedKey,
        CancellationToken ct)
    {
        var link = share.Link;
        var heicAsJpeg = _ipp.HeicAsJpeg && !DownloadFormat.WantsOriginal(context.Request);

        var bufferingFeature = context.Features.Get<IHttpResponseBodyFeature>();
        bufferingFeature?.DisableBuffering();

        // SharpZipLib's ZipOutputStream (and System.IO.Compression.ZipArchive) write the local
        // file header and the zip data descriptor via synchronous Stream.Write. Kestrel rejects
        // sync IO with InvalidOperationException by default. ZipArchive silently swallowed the
        // failure on descriptor writes, leaving central directory offsets 16 bytes off per entry
        // (the original "missing 1040 bytes" symptom on 65-entry albums). Opt in for this scope.
        var bodyControl = context.Features.Get<IHttpBodyControlFeature>();
        if (bodyControl is not null) bodyControl.AllowSynchronousIO = true;

        var archiveName = sanitizer.SanitizeFilename(BuildArchiveName(link, requestedKey)) + ".zip";

        var response = context.Response;
        response.StatusCode = StatusCodes.Status200OK;
        response.ContentType = "application/zip";
        response.Headers.ContentDisposition = FilenameSanitizer.AttachmentHeader(archiveName);
        response.Headers.CacheControl = "no-store";

        await response.StartAsync(ct);

        // SharpZipLib instead of System.IO.Compression.ZipArchive: the BCL writer advances its
        // internal position counter for data descriptors on non-seekable streams (Kestrel response
        // body) but skips actually writing the 16-byte descriptor, producing central directory
        // offsets off by +16 per preceding entry. Repros via real Immich albums; not via plain
        // MemoryStream/PipeWriter wrappers.
        using var zip = new ZipOutputStream(response.Body) { IsStreamOwner = false };
        zip.SetLevel(0); // store, no compression
        zip.UseZip64 = UseZip64.Dynamic;

        var usedNames = new HashSet<string>(StringComparer.OrdinalIgnoreCase);

        foreach (var asset in link.Assets)
        {
            ct.ThrowIfCancellationRequested();

            // Open the source before adding the entry: what Immich sends decides the name, and a photo that cannot be
            // fetched should not leave an empty file in the zip.
            AssetDto details;
            AssetStreamResult source;
            try
            {
                details = await GetDetailsAsync(asset, share, requestedKey, ct);
                source = await immich.StreamDownloadAsync(
                    details, requestedKey, share, heicAsJpeg, ct: ct);
            }
            catch (Exception ex) when (ex is ImmichException or HttpRequestException
                || (ex is OperationCanceledException && !ct.IsCancellationRequested)) // Immich timed out
            {
                logger.LogWarning(ex, "Asset {AssetId} left out of the zip", asset.Id);
                continue;
            }

            await using (source)
            {
                var name = sanitizer.SanitizeFilename(details.OriginalFileName ?? details.Id);
                name = sanitizer.EnsureUnique(FilenameSanitizer.MatchExtension(name, source.ContentType), usedNames);

                zip.PutNextEntry(new ZipEntry(name)
                {
                    CompressionMethod = CompressionMethod.Stored,
                    DateTime = TakenAt(details),
                });
                // A failure from here on ends the download: carrying on would deliver a damaged photo as if it were fine.
                await source.Stream.CopyToAsync(zip, 64 * 1024, ct);
                zip.CloseEntry();
            }

            await response.Body.FlushAsync(ct);
        }

        zip.Finish();
    }

    // The assets of an album share come without a file name and type.
    private async Task<AssetDto> GetDetailsAsync(
        AssetDto asset, SharedLinkResult share, string requestedKey, CancellationToken ct) =>
        asset.OriginalMimeType is { Length: > 0 }
            ? asset
            : await immich.GetAssetMetaAsync(asset.Id, requestedKey, share.KeyType, share.AuthCookie, ct);

    // Immich's JPEGs carry no date, so the date of the file is the only one the receiver gets.
    private static DateTime TakenAt(AssetDto asset) =>
        DateTimeOffset.TryParse(asset.LocalDateTime ?? asset.FileCreatedAt, CultureInfo.InvariantCulture,
            DateTimeStyles.AssumeUniversal, out var taken) && taken.Year is >= 1980 and <= 2107 // what a zip can hold
            ? taken.DateTime
            : DateTime.UtcNow;

    private static string BuildArchiveName(SharedLinkDto link, string requestedKey)
    {
        if (!string.IsNullOrWhiteSpace(link.Album?.AlbumName)) return link.Album!.AlbumName!;
        if (!string.IsNullOrWhiteSpace(link.Description)) return link.Description!;
        return requestedKey;
    }
}
