using ImmichPublicProxy.Server.Middleware;
using ImmichPublicProxy.Server.Options;
using ImmichPublicProxy.Server.Services;
using Microsoft.AspNetCore.DataProtection;

var builder = WebApplication.CreateBuilder(args);

builder.Services.AddControllers();
builder.Services.AddOpenApi();

builder.Services
    .AddOptions<ImmichOptions>()
    .Bind(builder.Configuration.GetSection(ImmichOptions.SectionName))
    .ValidateOnStart();

builder.Services
    .AddOptions<IppOptions>()
    .Bind(builder.Configuration.GetSection(IppOptions.SectionName));

builder.Services
    .AddHttpClient<ImmichClient>(ImmichClient.HttpClientName)
    // No cookie jar: it is shared by all requests, so one visitor's share login would unlock the share for everyone.
    .ConfigurePrimaryHttpMessageHandler(() => new SocketsHttpHandler { UseCookies = false });

builder.Services.AddScoped<ShareMapper>();
builder.Services.AddScoped<ZipStreamer>();
builder.Services.AddSingleton<FilenameSanitizer>();
builder.Services.AddSingleton<ISharePasswordStore, SharePasswordStore>();

var keyRingPath = builder.Configuration.GetValue<string>("Ipp:DataProtectionKeysPath")
    ?? Path.Combine(AppContext.BaseDirectory, "data", "keys");
Directory.CreateDirectory(keyRingPath);

builder.Services
    .AddDataProtection()
    .PersistKeysToFileSystem(new DirectoryInfo(keyRingPath))
    .SetApplicationName("ipp");

var app = builder.Build();

if (app.Environment.IsDevelopment())
{
    app.MapOpenApi();
}

app.UseMiddleware<ResponseHeadersMiddleware>();

app.UseDefaultFiles();
app.UseStaticFiles();

app.UseRouting();
app.UseAuthorization();

app.MapControllers();
app.MapFallbackToFile("index.html");

app.Run();

public partial class Program { }
