using ImmichPublicProxy.Server.Services;
using Microsoft.AspNetCore.DataProtection;
using Microsoft.AspNetCore.Http;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Logging.Abstractions;

namespace ImmichPublicProxy.Tests;

public class SharePasswordStoreTests
{
    private static SharePasswordStore BuildStore()
    {
        var services = new ServiceCollection();
        services.AddDataProtection().SetApplicationName("ipp-tests");
        var provider = services.BuildServiceProvider().GetRequiredService<IDataProtectionProvider>();
        return new SharePasswordStore(provider, NullLogger<SharePasswordStore>.Instance);
    }

    [Fact]
    public void Store_RoundTripsPasswordThroughCookie()
    {
        var sut = BuildStore();
        const string shareKey = "abc123";
        const string password = "sup3r-secret!";

        var responseCtx = new DefaultHttpContext();
        sut.Store(responseCtx.Response, shareKey, password);

        var setCookie = responseCtx.Response.Headers.SetCookie.ToString();
        Assert.NotEmpty(setCookie);
        Assert.Contains(SharePasswordStore.CookiePrefix + shareKey, setCookie);
        Assert.Contains("path=/;", setCookie); // also covers /api/share, where the gallery gets its data

        var cookieValue = setCookie.Split(';')[0].Split('=', 2)[1];

        var requestCtx = new DefaultHttpContext();
        requestCtx.Request.Headers.Cookie = $"{SharePasswordStore.CookiePrefix}{shareKey}={cookieValue}";

        Assert.Equal(password, sut.TryGet(requestCtx.Request, shareKey));
    }

    [Fact]
    public void TryGet_ReturnsNullWhenCookieMissing()
    {
        var sut = BuildStore();
        var ctx = new DefaultHttpContext();
        Assert.Null(sut.TryGet(ctx.Request, "abc"));
    }

    [Fact]
    public void TryGet_ReturnsNullForTamperedCookie()
    {
        var sut = BuildStore();
        var ctx = new DefaultHttpContext();
        ctx.Request.Headers.Cookie = $"{SharePasswordStore.CookiePrefix}abc=not-a-real-token";
        Assert.Null(sut.TryGet(ctx.Request, "abc"));
    }
}
