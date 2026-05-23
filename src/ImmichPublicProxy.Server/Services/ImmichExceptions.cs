namespace ImmichPublicProxy.Server.Services;

public class ImmichException : Exception
{
    public ImmichException(string message) : base(message) { }
    public ImmichException(string message, Exception inner) : base(message, inner) { }
}

public sealed class ShareNotFoundException(string key)
    : ImmichException($"Share '{key}' not found");

public sealed class ShareExpiredException(string key)
    : ImmichException($"Share '{key}' has expired");

public sealed class PasswordRequiredException(string key)
    : ImmichException($"Share '{key}' requires a password");

public sealed class InvalidPasswordException(string key)
    : ImmichException($"Invalid password for share '{key}'");

public sealed class AssetNotAvailableException(string assetId, string reason)
    : ImmichException($"Asset '{assetId}' not available: {reason}");

public sealed class ImmichUnavailableException(string url, Exception inner)
    : ImmichException($"Unable to reach Immich at {url}", inner);
