using ImmichPublicProxy.Server.Services;

namespace ImmichPublicProxy.Tests;

public class FilenameSanitizerTests
{
    private readonly FilenameSanitizer _sut = new();

    [Theory]
    [InlineData("image.jpg", "image.jpg")]
    [InlineData("a/b\\c:d?e*f.png", "a_b_c_d_e_f.png")]
    [InlineData("  spaced   name.jpg  ", "spaced name.jpg")]
    [InlineData("..hidden.", "hidden")]
    public void SanitizeFilename_StripsIllegalCharacters(string input, string expected)
    {
        Assert.Equal(expected, _sut.SanitizeFilename(input));
    }

    [Theory]
    [InlineData("CON")]
    [InlineData("nul")]
    [InlineData("COM1")]
    public void SanitizeFilename_AppendsUnderscoreForReservedNames(string input)
    {
        var result = _sut.SanitizeFilename(input);
        Assert.EndsWith("_", result);
    }

    [Fact]
    public void SanitizeFilename_FallsBackToFile_WhenInputIsEmptyOrWhitespace()
    {
        Assert.Equal("file", _sut.SanitizeFilename(""));
        Assert.Equal("file", _sut.SanitizeFilename("   "));
        Assert.Equal("file", _sut.SanitizeFilename("///"));
    }

    [Fact]
    public void SanitizeFilename_TruncatesOverLongNames()
    {
        var name = new string('a', 300) + ".jpg";
        var result = _sut.SanitizeFilename(name);
        Assert.True(result.Length <= 254);
        Assert.EndsWith(".jpg", result);
    }

    [Fact]
    public void EnsureUnique_AppendsSuffixForCollisions()
    {
        var used = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        Assert.Equal("photo.jpg", _sut.EnsureUnique("photo.jpg", used));
        Assert.Equal("photo-1.jpg", _sut.EnsureUnique("photo.jpg", used));
        Assert.Equal("photo-2.jpg", _sut.EnsureUnique("photo.jpg", used));
        Assert.Equal("PHOTO-3.jpg", _sut.EnsureUnique("PHOTO.jpg", used));
    }

    [Theory]
    [InlineData("IMG_1.jpg", "filename=IMG_1.jpg")]
    [InlineData("foto één 🎉.jpg", "filename*=UTF-8''foto%20%C3%A9%C3%A9n%20%F0%9F%8E%89.jpg")]
    public void AttachmentHeader_IsAsciiAndKeepsTheName(string name, string expected)
    {
        var header = FilenameSanitizer.AttachmentHeader(name);

        Assert.StartsWith("attachment", header);
        Assert.Contains(expected, header);
        Assert.True(header.All(char.IsAscii));
    }

    [Theory]
    [InlineData("IMG_1.HEIC", "image/jpeg", "IMG_1.jpg")]
    [InlineData("IMG_1.JPG", "image/jpeg", "IMG_1.JPG")]
    [InlineData("scan.jpeg", "image/jpeg", "scan.jpeg")]
    [InlineData("IMG_1.HEIC", "image/heic", "IMG_1.HEIC")]
    [InlineData("IMG_2.MOV", "video/mp4", "IMG_2.mp4")]
    [InlineData("IMG_2.MOV", "video/quicktime", "IMG_2.MOV")]
    [InlineData("11111111-1111-1111-1111-111111111111", "image/jpeg; q=1", "11111111-1111-1111-1111-111111111111.jpg")]
    public void MatchExtension_FollowsWhatIsSent(string name, string contentType, string expected) =>
        Assert.Equal(expected, FilenameSanitizer.MatchExtension(name, contentType));
}
