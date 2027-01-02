using System.Buffers.Binary;
using System.Text.RegularExpressions;
using Microsoft.Extensions.Options;
using WebBlog.Api.Modules.Services;

namespace WebBlog.Api.Modules.Blog.Services;

/// <summary>
/// Kiểm tra nội dung thực và giới hạn kích thước giải mã của ảnh JPEG/PNG/WebP (tối đa 3 MiB),
/// lưu với tên ngẫu nhiên tại Storage__MediaRoot ngoài thư mục thực thi. Từ chối SVG và file giả mạo.
/// </summary>
public sealed partial class BlogImageService(IOptions<StorageOptions> storage, IWebHostEnvironment environment)
{
    public const int MaxFileBytes = 3 * 1024 * 1024;
    public const int MaxDimension = 8192;
    public const long MaxPixels = 25_000_000;

    [GeneratedRegex(@"^[a-f0-9]{32}\.(jpg|png|webp)$", RegexOptions.CultureInvariant)]
    private static partial Regex SafeImageIdRegex();

    public sealed record ValidatedImage(string Extension, string ContentType, int Width, int Height);
    public sealed record StoredImage(string Id, string Url);

    public string MediaRoot
    {
        get
        {
            var configured = storage.Value.MediaRoot;
            return string.IsNullOrWhiteSpace(configured)
                ? Path.Combine(environment.ContentRootPath, "App_Data", "media")
                : configured;
        }
    }

    public async Task<(StoredImage? Image, string? Error)> SaveAsync(IFormFile? file, CancellationToken ct)
    {
        if (file is null || file.Length == 0)
            return (null, "Vui lòng chọn tệp ảnh.");
        if (file.Length > MaxFileBytes)
            return (null, "Kích thước ảnh vượt quá giới hạn 3 MiB.");

        using var ms = new MemoryStream((int)Math.Min(file.Length, MaxFileBytes));
        await file.CopyToAsync(ms, ct);
        var bytes = ms.ToArray();
        if (bytes.Length > MaxFileBytes)
            return (null, "Kích thước ảnh vượt quá giới hạn 3 MiB.");

        var validated = InspectImage(bytes);
        if (validated is null)
            return (null, "Chỉ chấp nhận ảnh JPEG, PNG hoặc WebP hợp lệ trong giới hạn kích thước cho phép.");

        var id = $"{Guid.NewGuid():N}{validated.Extension}";
        Directory.CreateDirectory(MediaRoot);
        var path = Path.Combine(MediaRoot, id);
        await File.WriteAllBytesAsync(path, bytes, ct);
        return (new StoredImage(id, $"/api/media/images/{id}"), null);
    }

    public (string FullPath, string ContentType)? ResolveForRead(string id)
    {
        if (!SafeImageIdRegex().IsMatch(id)) return null;
        var rootFull = Path.GetFullPath(MediaRoot);
        var fileFull = Path.GetFullPath(Path.Combine(rootFull, id));
        if (!fileFull.StartsWith(rootFull + Path.DirectorySeparatorChar, StringComparison.Ordinal)
            && !fileFull.StartsWith(rootFull + Path.AltDirectorySeparatorChar, StringComparison.Ordinal))
            return null;
        if (!File.Exists(fileFull)) return null;

        var contentType = Path.GetExtension(id) switch
        {
            ".jpg" => "image/jpeg",
            ".png" => "image/png",
            ".webp" => "image/webp",
            _ => null
        };
        return contentType is null ? null : (fileFull, contentType);
    }

    internal static ValidatedImage? InspectImage(ReadOnlySpan<byte> data)
    {
        if (TryInspectPng(data, out var w, out var h) && ValidDimensions(w, h))
            return new(".png", "image/png", w, h);
        if (TryInspectJpeg(data, out w, out h) && ValidDimensions(w, h))
            return new(".jpg", "image/jpeg", w, h);
        if (TryInspectWebP(data, out w, out h) && ValidDimensions(w, h))
            return new(".webp", "image/webp", w, h);
        return null;
    }

    private static bool ValidDimensions(int width, int height) =>
        width > 0 && height > 0 && width <= MaxDimension && height <= MaxDimension &&
        (long)width * height <= MaxPixels;

    private static bool TryInspectPng(ReadOnlySpan<byte> data, out int width, out int height)
    {
        width = 0; height = 0;
        if (data.Length < 24) return false;
        ReadOnlySpan<byte> sig = [0x89, 0x50, 0x4E, 0x47, 0x0D, 0x0A, 0x1A, 0x0A];
        if (!data[..8].SequenceEqual(sig)) return false;
        if (data[12] != (byte)'I' || data[13] != (byte)'H' || data[14] != (byte)'D' || data[15] != (byte)'R')
            return false;
        width = BinaryPrimitives.ReadInt32BigEndian(data.Slice(16, 4));
        height = BinaryPrimitives.ReadInt32BigEndian(data.Slice(20, 4));
        return true;
    }

    private static bool TryInspectJpeg(ReadOnlySpan<byte> data, out int width, out int height)
    {
        width = 0; height = 0;
        if (data.Length < 4 || data[0] != 0xFF || data[1] != 0xD8) return false;
        var i = 2;
        while (i + 3 < data.Length)
        {
            if (data[i] != 0xFF) return false;
            while (i < data.Length && data[i] == 0xFF) i++;
            if (i >= data.Length) return false;
            var marker = data[i++];
            if (marker is 0x00 or 0x01 or (>= 0xD0 and <= 0xD7)) continue;
            if (marker is 0xD8 or 0xD9 or 0xDA) break;
            if (i + 2 > data.Length) return false;
            var length = BinaryPrimitives.ReadUInt16BigEndian(data.Slice(i, 2));
            if (length < 2 || i + length > data.Length) return false;
            if (marker is >= 0xC0 and <= 0xCF && marker is not (0xC4 or 0xC8 or 0xCC))
            {
                if (length < 7) return false;
                height = BinaryPrimitives.ReadUInt16BigEndian(data.Slice(i + 3, 2));
                width = BinaryPrimitives.ReadUInt16BigEndian(data.Slice(i + 5, 2));
                return true;
            }
            i += length;
        }
        return false;
    }

    private static bool TryInspectWebP(ReadOnlySpan<byte> data, out int width, out int height)
    {
        width = 0; height = 0;
        if (data.Length < 30) return false;
        if (data[0] != 'R' || data[1] != 'I' || data[2] != 'F' || data[3] != 'F') return false;
        if (data[8] != 'W' || data[9] != 'E' || data[10] != 'B' || data[11] != 'P') return false;

        // VP8 (lossy)
        if (data[12] == 'V' && data[13] == 'P' && data[14] == '8' && data[15] == ' ')
        {
            if (data[23] != 0x9D || data[24] != 0x01 || data[25] != 0x2A) return false;
            width = BinaryPrimitives.ReadUInt16LittleEndian(data.Slice(26, 2)) & 0x3FFF;
            height = BinaryPrimitives.ReadUInt16LittleEndian(data.Slice(28, 2)) & 0x3FFF;
            return true;
        }

        // VP8L (lossless)
        if (data[12] == 'V' && data[13] == 'P' && data[14] == '8' && data[15] == 'L')
        {
            if (data[20] != 0x2F) return false;
            var bits = BinaryPrimitives.ReadUInt32LittleEndian(data.Slice(21, 4));
            width = (int)(bits & 0x3FFF) + 1;
            height = (int)((bits >> 14) & 0x3FFF) + 1;
            return true;
        }

        // VP8X (extended)
        if (data[12] == 'V' && data[13] == 'P' && data[14] == '8' && data[15] == 'X')
        {
            width = 1 + (data[24] | (data[25] << 8) | (data[26] << 16));
            height = 1 + (data[27] | (data[28] << 8) | (data[29] << 16));
            return true;
        }

        return false;
    }
}
