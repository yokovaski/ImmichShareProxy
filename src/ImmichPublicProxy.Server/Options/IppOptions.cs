using ImmichPublicProxy.Server.Models;

namespace ImmichPublicProxy.Server.Options;

public sealed class IppOptions
{
    public const string SectionName = "Ipp";

    public int Port { get; set; } = 3000;

    public string? PublicBaseUrl { get; set; }

    public DownloadAll AllowDownloadAll { get; set; } = DownloadAll.PerImmich;

    public bool ShowHomePage { get; set; } = true;

    public bool ShowGalleryTitle { get; set; } = true;

    public bool ShowGalleryDescription { get; set; } = true;

    public bool SingleImageGallery { get; set; } = false;

    public bool SingleItemAutoOpen { get; set; } = true;

    public bool DownloadOriginalPhoto { get; set; } = true;

    /// <summary>
    /// Download HEIC/HEIF photos as the full-size JPEG that Immich generates (Image Settings > full-size image).
    /// A photo without one is downloaded as the original.
    /// </summary>
    public bool HeicAsJpeg { get; set; } = true;

    public string DownloadedFilename { get; set; } = "title";

    public bool AllowSlugLinks { get; set; } = true;

    public Dictionary<string, string> ResponseHeaders { get; set; } = new();

    public ShowMetadataOptions ShowMetadata { get; set; } = new();

    public CustomInvalidResponseOptions? CustomInvalidResponse { get; set; }
}

public sealed class ShowMetadataOptions
{
    public bool Description { get; set; } = true;
}

public sealed class CustomInvalidResponseOptions
{
    public int? StatusCode { get; set; }

    public string? Body { get; set; }

    public string? RedirectUrl { get; set; }
}
