namespace ImmichPublicProxy.Server.Options;

public sealed class ImmichOptions
{
    public const string SectionName = "Immich";

    public string Url { get; set; } = string.Empty;

    public string? MTlsCert { get; set; }

    public string? MTlsCertPassword { get; set; }

    public TimeSpan RequestTimeout { get; set; } = TimeSpan.FromSeconds(30);
}
