using System.Text;
using Microsoft.AspNetCore.DataProtection;

namespace ImmichPublicProxy.Server.Services;

public interface ISharePasswordStore
{
    string? TryGet(HttpRequest request, string shareKey);
    void Store(HttpResponse response, string shareKey, string password);
    void Clear(HttpResponse response, string shareKey);
}

public sealed class NullSharePasswordStore : ISharePasswordStore
{
    public string? TryGet(HttpRequest request, string shareKey) => null;
    public void Store(HttpResponse response, string shareKey, string password) { }
    public void Clear(HttpResponse response, string shareKey) { }
}

public sealed class SharePasswordStore : ISharePasswordStore
{
    public const string CookiePrefix = "ipp_s_";
    // The gallery loads its data from /api/share and /api/s, and slug downloads are under /s, so "/share" is too narrow.
    public const string CookiePath = "/";
    public const string DataProtectionPurpose = "ipp.share-password.v1";
    public static readonly TimeSpan SessionLifetime = TimeSpan.FromHours(1);

    private readonly IDataProtector _protector;
    private readonly ILogger<SharePasswordStore> _logger;

    public SharePasswordStore(IDataProtectionProvider provider, ILogger<SharePasswordStore> logger)
    {
        _protector = provider.CreateProtector(DataProtectionPurpose);
        _logger = logger;
    }

    public string? TryGet(HttpRequest request, string shareKey)
    {
        var cookieName = CookieName(shareKey);
        if (!request.Cookies.TryGetValue(cookieName, out var cookie) || string.IsNullOrEmpty(cookie))
        {
            return null;
        }

        try
        {
            var raw = _protector.Unprotect(cookie);
            return Encoding.UTF8.GetString(Convert.FromBase64String(raw));
        }
        catch (Exception ex)
        {
            _logger.LogDebug(ex, "Failed to decrypt share password cookie for {ShareKey}", shareKey);
            return null;
        }
    }

    public void Store(HttpResponse response, string shareKey, string password)
    {
        var payload = Convert.ToBase64String(Encoding.UTF8.GetBytes(password));
        var protectedValue = _protector.Protect(payload);

        response.Cookies.Append(CookieName(shareKey), protectedValue, BuildOptions(response.HttpContext));
    }

    public void Clear(HttpResponse response, string shareKey)
    {
        response.Cookies.Delete(CookieName(shareKey), new CookieOptions
        {
            HttpOnly = true,
            SameSite = SameSiteMode.Strict,
            Path = CookiePath,
        });
    }

    private static string CookieName(string shareKey) => CookiePrefix + shareKey;

    private static CookieOptions BuildOptions(HttpContext context) => new()
    {
        HttpOnly = true,
        Secure = context.Request.IsHttps,
        SameSite = SameSiteMode.Strict,
        Path = CookiePath,
        MaxAge = SessionLifetime,
        Expires = DateTimeOffset.UtcNow.Add(SessionLifetime),
    };
}
