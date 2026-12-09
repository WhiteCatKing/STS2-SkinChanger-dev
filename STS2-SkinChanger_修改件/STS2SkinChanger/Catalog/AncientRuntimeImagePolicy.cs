using System.Buffers.Binary;

namespace STS2SkinChanger.Catalog;

/// <summary>
/// Filters and orders external loose Ancient background images using header dimensions and
/// directory hierarchy rather than folder-name blacklists.
/// </summary>
internal static class AncientRuntimeImagePolicy
{
    internal const int MinimumIllustrationEdgePixels = 512;

    private const int MaxJpegSegmentsToScan = 256;
    private const int MaxJpegHeaderBytesToScan = 512 * 1024;

    internal static bool IsEligibleIllustrationSize(int width, int height, bool hasDimensions) =>
        !hasDimensions || Math.Max(width, height) >= MinimumIllustrationEdgePixels;

    internal static bool TryReadImageHeaderSize(string filePath, out int width, out int height)
    {
        width = 0;
        height = 0;
        if (string.IsNullOrWhiteSpace(filePath) || !File.Exists(filePath))
        {
            return false;
        }

        try
        {
            using var stream = new FileStream(
                filePath,
                FileMode.Open,
                FileAccess.Read,
                FileShare.ReadWrite);
            return TryReadImageHeaderSize(stream, out width, out height);
        }
        catch
        {
            width = 0;
            height = 0;
            return false;
        }
    }

    internal static bool TryReadImageHeaderSize(Stream stream, out int width, out int height)
    {
        width = 0;
        height = 0;
        if (stream == null || !stream.CanRead)
        {
            return false;
        }

        Span<byte> header = stackalloc byte[32];
        var bytesRead = ReadUpTo(stream, header);
        if (bytesRead < 2)
        {
            return false;
        }

        var span = header[..bytesRead];
        if (TryReadPngSize(span, out width, out height))
        {
            return true;
        }

        if (TryReadWebPSize(span, out width, out height))
        {
            return true;
        }

        if (span[0] == 0xFF && span[1] == 0xD8)
        {
            return TryReadJpegSize(stream, span, out width, out height);
        }

        return false;
    }

    internal static int GetRelativeDirectoryDepth(string relativePath)
    {
        if (string.IsNullOrEmpty(relativePath))
        {
            return 0;
        }

        var depth = 0;
        foreach (var ch in relativePath)
        {
            if (ch == '/' || ch == '\\')
            {
                depth++;
            }
        }

        return depth;
    }

    internal static IReadOnlyList<T> OrderGroupImages<T>(
        IEnumerable<T> images,
        Func<T, string> getName,
        Func<T, string> getRelativePath,
        Func<T, long> getPixelArea) =>
        images
            .OrderByDescending(image =>
                getName(image).Equals("default", StringComparison.OrdinalIgnoreCase))
            .ThenBy(image => GetRelativeDirectoryDepth(getRelativePath(image)))
            .ThenByDescending(getPixelArea)
            .ThenBy(image => getName(image), StringComparer.CurrentCultureIgnoreCase)
            .ThenBy(image => getRelativePath(image), StringComparer.OrdinalIgnoreCase)
            .ToArray();

    internal static string BuildOptionDisplayName<T>(
        string modName,
        T image,
        IReadOnlyList<T> groupImages,
        Func<T, string> getName,
        Func<T, string> getRelativePath)
    {
        if (groupImages.Count <= 1)
        {
            return modName;
        }

        var name = getName(image);
        var prettyName = name.Replace('_', ' ');
        var duplicateCount = 0;
        foreach (var candidate in groupImages)
        {
            if (getName(candidate).Equals(name, StringComparison.OrdinalIgnoreCase))
            {
                duplicateCount++;
                if (duplicateCount > 1)
                {
                    break;
                }
            }
        }

        if (duplicateCount <= 1)
        {
            return $"{modName} · {prettyName}";
        }

        var normalized = getRelativePath(image).Replace('\\', '/');
        var lastSlash = normalized.LastIndexOf('/');
        if (lastSlash > 0)
        {
            var relativeDir = normalized[..lastSlash];
            return $"{modName} · {relativeDir}/{prettyName}";
        }

        return $"{modName} · {prettyName}";
    }

    private static readonly byte[] PngSignature = [0x89, (byte)'P', (byte)'N', (byte)'G', 0x0D, 0x0A, 0x1A, 0x0A];

    private static bool TryReadPngSize(ReadOnlySpan<byte> header, out int width, out int height)
    {
        width = 0;
        height = 0;
        if (header.Length < 24 ||
            !header[..8].SequenceEqual(PngSignature) ||
            !header.Slice(12, 4).SequenceEqual("IHDR"u8))
        {
            return false;
        }

        var w = BinaryPrimitives.ReadUInt32BigEndian(header.Slice(16, 4));
        var h = BinaryPrimitives.ReadUInt32BigEndian(header.Slice(20, 4));
        if (w == 0 || h == 0 || w > int.MaxValue || h > int.MaxValue)
        {
            return false;
        }

        width = (int)w;
        height = (int)h;
        return true;
    }

    private static bool TryReadWebPSize(ReadOnlySpan<byte> header, out int width, out int height)
    {
        width = 0;
        height = 0;
        if (header.Length < 16 ||
            !header[..4].SequenceEqual("RIFF"u8) ||
            !header.Slice(8, 4).SequenceEqual("WEBP"u8))
        {
            return false;
        }

        var chunk = header.Slice(12, 4);
        if (chunk.SequenceEqual("VP8X"u8) && header.Length >= 30)
        {
            var w = 1 + (header[24] | (header[25] << 8) | (header[26] << 16));
            var h = 1 + (header[27] | (header[28] << 8) | (header[29] << 16));
            if (w > 0 && h > 0)
            {
                width = w;
                height = h;
                return true;
            }

            return false;
        }

        if (chunk.SequenceEqual("VP8L"u8) && header.Length >= 25 && header[20] == 0x2F)
        {
            var bits = BinaryPrimitives.ReadUInt32LittleEndian(header.Slice(21, 4));
            var w = (int)(bits & 0x3FFF) + 1;
            var h = (int)((bits >> 14) & 0x3FFF) + 1;
            if (w > 0 && h > 0)
            {
                width = w;
                height = h;
                return true;
            }

            return false;
        }

        if (chunk.SequenceEqual("VP8 "u8) &&
            header.Length >= 30 &&
            (header[20] & 0x01) == 0 &&
            header[23] == 0x9D &&
            header[24] == 0x01 &&
            header[25] == 0x2A)
        {
            var w = BinaryPrimitives.ReadUInt16LittleEndian(header.Slice(26, 2)) & 0x3FFF;
            var h = BinaryPrimitives.ReadUInt16LittleEndian(header.Slice(28, 2)) & 0x3FFF;
            if (w > 0 && h > 0)
            {
                width = w;
                height = h;
                return true;
            }
        }

        return false;
    }

    private static bool TryReadJpegSize(
        Stream stream,
        ReadOnlySpan<byte> initialHeader,
        out int width,
        out int height)
    {
        width = 0;
        height = 0;
        var reader = new JpegStreamCursor(stream, initialHeader, offset: 2);
        Span<byte> lenBuf = stackalloc byte[2];
        Span<byte> sofBuf = stackalloc byte[5];

        for (var segment = 0; segment < MaxJpegSegmentsToScan && reader.BytesConsumed < MaxJpegHeaderBytesToScan; segment++)
        {
            int next;
            do
            {
                next = reader.ReadByte();
                if (next < 0)
                {
                    return false;
                }
            }
            while (next != 0xFF);

            int marker;
            do
            {
                marker = reader.ReadByte();
                if (marker < 0)
                {
                    return false;
                }
            }
            while (marker == 0xFF);

            if (marker == 0x00 || marker == 0xD9 || marker == 0xDA)
            {
                return false;
            }

            if (marker == 0xD8 || marker == 0x01 || (marker >= 0xD0 && marker <= 0xD7))
            {
                continue;
            }

            if (!reader.ReadExact(lenBuf))
            {
                return false;
            }

            var segmentLength = BinaryPrimitives.ReadUInt16BigEndian(lenBuf);
            if (segmentLength < 2)
            {
                return false;
            }

            if (IsJpegSofMarker((byte)marker))
            {
                if (segmentLength < 7 || !reader.ReadExact(sofBuf))
                {
                    return false;
                }

                var h = BinaryPrimitives.ReadUInt16BigEndian(sofBuf.Slice(1, 2));
                var w = BinaryPrimitives.ReadUInt16BigEndian(sofBuf.Slice(3, 2));
                if (w == 0 || h == 0)
                {
                    return false;
                }

                width = w;
                height = h;
                return true;
            }

            if (!reader.Skip(segmentLength - 2))
            {
                return false;
            }
        }

        return false;
    }

    private static bool IsJpegSofMarker(byte marker) =>
        marker is 0xC0 or 0xC1 or 0xC2 or 0xC3
            or 0xC5 or 0xC6 or 0xC7
            or 0xC9 or 0xCA or 0xCB
            or 0xCD or 0xCE or 0xCF;

    private static int ReadUpTo(Stream stream, Span<byte> buffer)
    {
        var total = 0;
        while (total < buffer.Length)
        {
            var read = stream.Read(buffer[total..]);
            if (read <= 0)
            {
                break;
            }

            total += read;
        }

        return total;
    }

    private ref struct JpegStreamCursor(Stream stream, ReadOnlySpan<byte> prefix, int offset)
    {
        private readonly Stream _stream = stream;
        private readonly ReadOnlySpan<byte> _prefix = prefix;
        private int _prefixOffset = offset;
        public int BytesConsumed { get; private set; } = offset;

        public int ReadByte()
        {
            if (_prefixOffset < _prefix.Length)
            {
                BytesConsumed++;
                return _prefix[_prefixOffset++];
            }

            var value = _stream.ReadByte();
            if (value >= 0)
            {
                BytesConsumed++;
            }

            return value;
        }

        public bool ReadExact(scoped Span<byte> target)
        {
            var written = 0;
            if (_prefixOffset < _prefix.Length)
            {
                var available = Math.Min(target.Length, _prefix.Length - _prefixOffset);
                _prefix.Slice(_prefixOffset, available).CopyTo(target);
                _prefixOffset += available;
                BytesConsumed += available;
                written += available;
            }

            while (written < target.Length)
            {
                var read = _stream.Read(target[written..]);
                if (read <= 0)
                {
                    return false;
                }

                written += read;
                BytesConsumed += read;
            }

            return true;
        }

        public bool Skip(int count)
        {
            if (count <= 0)
            {
                return true;
            }

            var remaining = count;
            if (_prefixOffset < _prefix.Length)
            {
                var consumeFromPrefix = Math.Min(remaining, _prefix.Length - _prefixOffset);
                _prefixOffset += consumeFromPrefix;
                BytesConsumed += consumeFromPrefix;
                remaining -= consumeFromPrefix;
            }

            if (remaining <= 0)
            {
                return true;
            }

            if (_stream.CanSeek)
            {
                var target = _stream.Position + remaining;
                if (target > _stream.Length)
                {
                    return false;
                }

                _stream.Seek(remaining, SeekOrigin.Current);
                BytesConsumed += remaining;
                return true;
            }

            Span<byte> scratch = stackalloc byte[256];
            while (remaining > 0)
            {
                var toRead = Math.Min(remaining, scratch.Length);
                var read = _stream.Read(scratch[..toRead]);
                if (read <= 0)
                {
                    return false;
                }

                remaining -= read;
                BytesConsumed += read;
            }

            return true;
        }
    }
}
