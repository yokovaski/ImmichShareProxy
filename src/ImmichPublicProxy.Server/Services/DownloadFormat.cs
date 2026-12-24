namespace ImmichPublicProxy.Server.Services;

/// <summary>The query with which a visitor asks for the files as uploaded, without HEIC becoming JPEG.</summary>
public static class DownloadFormat
{
    public const string OriginalQuery = "format=original";

    public static bool WantsOriginal(HttpRequest request) =>
        string.Equals(request.Query["format"], "original", StringComparison.OrdinalIgnoreCase);
}
