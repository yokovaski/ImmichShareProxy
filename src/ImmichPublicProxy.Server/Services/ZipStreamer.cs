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

            var name = sanitizer.SanitizeFilename(await GetFileNameAsync(asset, share, requestedKey, ct));
            name = sanitizer.EnsureUnique(name, usedNames);

            var entry = new ZipEntry(name)
            {
                CompressionMethod = CompressionMethod.Stored,
                DateTime = DateTime.UtcNow,
            };

            try
            {
                zip.PutNextEntry(entry);
            }
            catch (Exception ex)
            {
                logger.LogWarning(ex, "Failed to create zip entry for asset {AssetId}", asset.Id);
                continue;
            }

            try
            {
                await using var stream = await immich.StreamAssetAsync(
                    asset, requestedKey, share.KeyType, share.AuthCookie,
                    ImageSize.Original,
                    range: null,
                    downloadOriginalPhoto: true,
                    ct);

                await stream.Stream.CopyToAsync(zip, 64 * 1024, ct);
                zip.CloseEntry();
            }
            catch (OperationCanceledException)
            {
                throw;
            }
            catch (Exception ex)
            {
                logger.LogWarning(ex, "Failed to write asset {AssetId} to zip", asset.Id);
                continue;
            }

            await response.Body.FlushAsync(ct);
        }

        zip.Finish();
    }

    // The assets of an album share come without a file name.
    private async Task<string> GetFileNameAsync(
        AssetDto asset, SharedLinkResult share, string requestedKey, CancellationToken ct)
    {
        if (asset.OriginalFileName is { Length: > 0 } known) return known;
        try
        {
            var meta = await immich.GetAssetMetaAsync(asset.Id, requestedKey, share.KeyType, share.AuthCookie, ct);
            return meta.OriginalFileName ?? asset.Id;
        }
        catch (ImmichException ex)
        {
            logger.LogWarning(ex, "No file name for asset {AssetId}", asset.Id);
            return asset.Id;
        }
    }

    private static string BuildArchiveName(SharedLinkDto link, string requestedKey)
    {
        if (!string.IsNullOrWhiteSpace(link.Album?.AlbumName)) return link.Album!.AlbumName!;
        if (!string.IsNullOrWhiteSpace(link.Description)) return link.Description!;
        return requestedKey;
    }
}
