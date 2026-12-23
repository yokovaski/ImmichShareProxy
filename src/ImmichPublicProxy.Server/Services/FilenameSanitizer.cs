using System.Text.RegularExpressions;

namespace ImmichPublicProxy.Server.Services;

public sealed partial class FilenameSanitizer
{
    private const int MaxLength = 254;

    private static readonly HashSet<string> ReservedNames = new(StringComparer.OrdinalIgnoreCase)
    {
        "CON", "PRN", "AUX", "NUL",
        "COM1", "COM2", "COM3", "COM4", "COM5", "COM6", "COM7", "COM8", "COM9",
        "LPT1", "LPT2", "LPT3", "LPT4", "LPT5", "LPT6", "LPT7", "LPT8", "LPT9",
    };

    [GeneratedRegex(@"[\x00-\x1f\x7f<>:""/\\|?*]")]
    private static partial Regex IllegalCharsRegex();

    [GeneratedRegex(@"\s+")]
    private static partial Regex CollapseWhitespaceRegex();

    public string SanitizeFilename(string raw)
    {
        if (string.IsNullOrWhiteSpace(raw)) return "file";

        var clean = IllegalCharsRegex().Replace(raw, "_");
        clean = CollapseWhitespaceRegex().Replace(clean, " ").Trim();
        clean = clean.Trim('.', ' ');

        if (string.IsNullOrEmpty(clean) || clean.All(c => c == '_')) clean = "file";

        var ext = Path.GetExtension(clean);
        var stem = Path.GetFileNameWithoutExtension(clean);

        if (ReservedNames.Contains(stem))
        {
            stem += "_";
        }

        var combined = stem + ext;
        if (combined.Length > MaxLength)
        {
            var available = MaxLength - ext.Length;
            if (available < 1) available = 1;
            combined = stem[..Math.Min(stem.Length, available)] + ext;
        }
        return combined;
    }

    /// <summary>
    /// Returns a unique filename within the given set by appending "-1", "-2", ... before the extension.
    /// Adds the chosen name to <paramref name="usedNames"/>.
    /// </summary>
    public string EnsureUnique(string filename, HashSet<string> usedNames)
    {
        if (usedNames.Add(filename)) return filename;

        var ext = Path.GetExtension(filename);
        var stem = Path.GetFileNameWithoutExtension(filename);
        for (var i = 1; i < int.MaxValue; i++)
        {
            var candidate = $"{stem}-{i}{ext}";
            if (usedNames.Add(candidate)) return candidate;
        }
        throw new InvalidOperationException("Unable to generate unique filename");
    }

    /// <summary>
    /// Gives a file the extension of what is really sent: a HEIC photo can go out as JPEG, and a video as the MP4
    /// that Immich made of it.
    /// </summary>
    public static string MatchExtension(string fileName, string contentType)
    {
        var (extension, alsoFine) = contentType.Split(';', 2)[0].Trim().ToLowerInvariant() switch
        {
            "image/jpeg" => (".jpg", new[] { ".jpeg", ".jpe", ".jfif", ".insp" }),
            "video/mp4" => (".mp4", new[] { ".m4v", ".insv" }),
            _ => (null, []),
        };
        var current = Path.GetExtension(fileName);
        if (extension is null
            || current.Equals(extension, StringComparison.OrdinalIgnoreCase)
            || alsoFine.Contains(current, StringComparer.OrdinalIgnoreCase))
        {
            return fileName;
        }
        return Path.GetFileNameWithoutExtension(fileName) + extension;
    }

    /// <summary>
    /// Content-Disposition for a download. Headers are ASCII only, so a name with accents or emoji also needs the
    /// encoded <c>filename*</c> form; sent as is, it makes Kestrel fail the whole response.
    /// </summary>
    public static string AttachmentHeader(string fileName)
    {
        var header = new Microsoft.Net.Http.Headers.ContentDispositionHeaderValue("attachment");
        header.SetHttpFileName(fileName);
        return header.ToString();
    }
}
