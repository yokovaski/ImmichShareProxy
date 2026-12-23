using System.Buffers.Binary;
using System.Globalization;
using System.Text;
using ImmichPublicProxy.Server.Models;

namespace ImmichPublicProxy.Server.Services;

/// <summary>
/// Makes the EXIF segment for a JPEG that has none, from what Immich knows about the photo. The same photo always gives
/// the same bytes, so a resumed download fits. Orientation is left out: Immich already turned the pixels.
/// </summary>
public static class ExifWriter
{
    private const ushort Ascii = 2, Short = 3, Long = 4, Rational = 5, Undefined = 7, Byte = 1;
    private const int MaxText = 200;

    private sealed record Tag(ushort Id, ushort Type, int Count, byte[] Data);

    /// <summary>The APP1 segment, marker included, or null when there is nothing to tell.</summary>
    public static byte[]? Build(AssetDto asset)
    {
        if (asset.ExifInfo is not { } info) return null;

        var main = new List<Tag>();
        AddText(main, 0x010F, info.Make);
        AddText(main, 0x0110, info.Model);

        var exif = new List<Tag>();
        AddRational(exif, 0x829A, ParseExposure(info.ExposureTime));
        AddRational(exif, 0x829D, info.FNumber);
        if (info.Iso is >= 1 and <= ushort.MaxValue) exif.Add(new(0x8827, Short, 1, U16((ushort)info.Iso.Value)));
        AddDateTaken(exif, asset, info);
        AddRational(exif, 0x920A, info.FocalLength);
        AddText(exif, 0xA434, info.LensModel);

        var gps = new List<Tag>();
        if (info is { Latitude: >= -90 and <= 90, Longitude: >= -180 and <= 180 })
        {
            gps.Add(new(0, Byte, 4, [2, 3, 0, 0]));
            AddText(gps, 1, info.Latitude < 0 ? "S" : "N");
            gps.Add(new(2, Rational, 3, Degrees(info.Latitude.Value)));
            AddText(gps, 3, info.Longitude < 0 ? "W" : "E");
            gps.Add(new(4, Rational, 3, Degrees(info.Longitude.Value)));
        }

        if (main.Count + exif.Count + gps.Count == 0) return null;
        exif.Add(new(0x9000, Undefined, 4, "0232"u8.ToArray()));

        // TIFF: header, then the main directory, which points to the other two.
        main.Add(new(0x8769, Long, 1, new byte[4]));
        if (gps.Count > 0) main.Add(new(0x8825, Long, 1, new byte[4]));
        var exifAt = 8 + Size(main);
        var gpsAt = exifAt + Size(exif);
        SetPointer(main, 0x8769, exifAt);
        SetPointer(main, 0x8825, gpsAt);

        using var tiff = new MemoryStream();
        tiff.Write([(byte)'I', (byte)'I', 42, 0, 8, 0, 0, 0]);
        WriteDirectory(tiff, main);
        WriteDirectory(tiff, exif);
        if (gps.Count > 0) WriteDirectory(tiff, gps);

        var length = 2 + 6 + (int)tiff.Length; // the length field counts itself
        return [0xFF, 0xE1, (byte)(length >> 8), (byte)length, .. "Exif\0\0"u8, .. tiff.ToArray()];
    }

    private static void AddDateTaken(List<Tag> tags, AssetDto asset, ExifInfoDto info)
    {
        if (!TryParse(asset.LocalDateTime, out var local)) return;
        AddText(tags, 0x9003, local.ToString("yyyy:MM:dd HH:mm:ss", CultureInfo.InvariantCulture));

        // localDateTime is the wall clock written as if it were UTC, so the difference is the zone's offset.
        if (string.IsNullOrEmpty(info.TimeZone) || !TryParse(info.DateTimeOriginal, out var utc)) return;
        var offset = TimeSpan.FromMinutes(Math.Round((local - utc).TotalMinutes));
        if (offset.Duration() > TimeSpan.FromHours(14) || offset.Minutes % 15 != 0) return;
        AddText(tags, 0x9011, (offset < TimeSpan.Zero ? "-" : "+") + offset.ToString(@"hh\:mm", CultureInfo.InvariantCulture));
    }

    private static bool TryParse(string? value, out DateTimeOffset date) =>
        DateTimeOffset.TryParse(value, CultureInfo.InvariantCulture,
            DateTimeStyles.AssumeUniversal | DateTimeStyles.AdjustToUniversal, out date);

    private static double? ParseExposure(string? value)
    {
        var parts = value?.Split('/') ?? [];
        double Number(int i) => double.TryParse(parts[i], NumberStyles.Float, CultureInfo.InvariantCulture, out var n) ? n : 0;
        return parts.Length switch { 1 => Number(0), 2 => Number(0) / Number(1), _ => null };
    }

    private static void AddText(List<Tag> tags, ushort id, string? value)
    {
        var text = value?.Replace("\0", "").Trim();
        if (string.IsNullOrEmpty(text)) return;
        byte[] data = [.. Encoding.UTF8.GetBytes(text.Length > MaxText ? text[..MaxText] : text), 0];
        tags.Add(new(id, Ascii, data.Length, data));
    }

    private static void AddRational(List<Tag> tags, ushort id, double? value)
    {
        if (value is not (> 0 and < 1_000_000)) return;
        // Exposure times below a second read best as 1/x.
        var data = value < 1 ? Fraction(1_000_000, Math.Round(1_000_000 / value.Value)) : Fraction(Math.Round(value.Value * 1000), 1000);
        tags.Add(new(id, Rational, 1, data));
    }

    private static byte[] Degrees(double value)
    {
        var total = (long)Math.Round(Math.Abs(value) * 3600 * 1000); // thousandths of a second: about 3 cm
        return [.. Fraction(total / 3_600_000, 1), .. Fraction(total / 60_000 % 60, 1), .. Fraction(total % 60_000, 1000)];
    }

    private static byte[] Fraction(double numerator, double denominator) =>
        [.. U32((uint)Math.Min(numerator, uint.MaxValue)), .. U32((uint)Math.Min(denominator, uint.MaxValue))];

    private static byte[] U16(ushort value) => [(byte)value, (byte)(value >> 8)];

    private static byte[] U32(uint value)
    {
        var data = new byte[4];
        BinaryPrimitives.WriteUInt32LittleEndian(data, value);
        return data;
    }

    private static int Even(int length) => length + length % 2;

    private static int Size(List<Tag> tags) =>
        2 + tags.Count * 12 + 4 + tags.Where(t => t.Data.Length > 4).Sum(t => Even(t.Data.Length));

    private static void SetPointer(List<Tag> tags, ushort id, int offset)
    {
        var i = tags.FindIndex(t => t.Id == id);
        if (i >= 0) tags[i] = tags[i] with { Data = U32((uint)offset) };
    }

    private static void WriteDirectory(MemoryStream tiff, List<Tag> tags)
    {
        var dataAt = (int)tiff.Position + 2 + tags.Count * 12 + 4;
        using var data = new MemoryStream();
        tiff.Write(U16((ushort)tags.Count));
        foreach (var tag in tags.OrderBy(t => t.Id))
        {
            tiff.Write(U16(tag.Id));
            tiff.Write(U16(tag.Type));
            tiff.Write(U32((uint)tag.Count));
            if (tag.Data.Length <= 4)
            {
                tiff.Write(tag.Data);
                tiff.Write(new byte[4 - tag.Data.Length]);
                continue;
            }
            tiff.Write(U32((uint)(dataAt + data.Length)));
            data.Write(tag.Data);
            if (tag.Data.Length % 2 != 0) data.WriteByte(0);
        }
        tiff.Write(new byte[4]); // no next directory
        data.WriteTo(tiff);
    }
}
