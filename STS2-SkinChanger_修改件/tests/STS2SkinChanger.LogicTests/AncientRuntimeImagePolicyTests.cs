using System.Buffers.Binary;
using STS2SkinChanger.Catalog;

internal static class AncientRuntimeImagePolicyTests
{
    private sealed record Candidate(string Name, string RelativePath, long PixelArea);

    internal static void Run()
    {
        TestPngHeaderParsing();
        TestWebPHeaderParsing();
        TestJpegHeaderParsing();
        TestCorruptOrUnknownHeadersDoNotThrowAndReturnFalse();
        TestSizeEligibilityGuardrail();
        TestOrderGroupImagesPrecedence();
        TestBuildOptionDisplayName();
    }

    private static void TestPngHeaderParsing()
    {
        var icon = BuildPngHeader(88, 88);
        var thresholdBelow = BuildPngHeader(511, 511);
        var thresholdPass = BuildPngHeader(512, 128);
        var fullBg = BuildPngHeader(2560, 1200);

        RequireRead(icon, 88, 88, "PNG 88x88");
        RequireRead(thresholdBelow, 511, 511, "PNG 511x511");
        RequireRead(thresholdPass, 512, 128, "PNG 512x128");
        RequireRead(fullBg, 2560, 1200, "PNG 2560x1200");
    }

    private static void TestWebPHeaderParsing()
    {
        // VP8X (extended): flags + 3-byte LE (width - 1), (height - 1) at offsets 24..29
        var vp8x = new byte[30];
        "RIFF"u8.CopyTo(vp8x);
        "WEBPVP8X"u8.CopyTo(vp8x.AsSpan(8));
        WriteUInt24LittleEndian(vp8x.AsSpan(24), 2560 - 1);
        WriteUInt24LittleEndian(vp8x.AsSpan(27), 1200 - 1);
        RequireRead(vp8x, 2560, 1200, "WebP VP8X");

        // VP8L (lossless): byte 20 == 0x2F, 14-bit (w - 1) | ((h - 1) << 14)
        var vp8l = new byte[25];
        "RIFF"u8.CopyTo(vp8l);
        "WEBPVP8L"u8.CopyTo(vp8l.AsSpan(8));
        vp8l[20] = 0x2F;
        uint packed = ((88u - 1u) & 0x3FFFu) | (((88u - 1u) & 0x3FFFu) << 14);
        BinaryPrimitives.WriteUInt32LittleEndian(vp8l.AsSpan(21), packed);
        RequireRead(vp8l, 88, 88, "WebP VP8L");

        // VP8 (lossy keyframe): bit0 of b[20] == 0, start code 9D 01 2A at 23..25
        var vp8 = new byte[30];
        "RIFF"u8.CopyTo(vp8);
        "WEBPVP8 "u8.CopyTo(vp8.AsSpan(8));
        vp8[20] = 0x00;
        vp8[23] = 0x9D;
        vp8[24] = 0x01;
        vp8[25] = 0x2A;
        BinaryPrimitives.WriteUInt16LittleEndian(vp8.AsSpan(26), 1920);
        BinaryPrimitives.WriteUInt16LittleEndian(vp8.AsSpan(28), 1080);
        RequireRead(vp8, 1920, 1080, "WebP VP8");
    }

    private static void TestJpegHeaderParsing()
    {
        // JPEG with APP1 metadata segment (>32 bytes) followed by SOF0 (2560x1200)
        var jpegSof0 = BuildJpeg(sofMarker: 0xC0, width: 2560, height: 1200, app1PayloadLength: 64);
        RequireRead(jpegSof0, 2560, 1200, "JPEG SOF0 with APP1");

        // Progressive JPEG SOF2 (128x128)
        var jpegSof2 = BuildJpeg(sofMarker: 0xC2, width: 128, height: 128, app1PayloadLength: 10);
        RequireRead(jpegSof2, 128, 128, "JPEG SOF2");
    }

    private static void TestCorruptOrUnknownHeadersDoNotThrowAndReturnFalse()
    {
        byte[][] invalidInputs =
        [
            [],
            [0x89, (byte)'P', (byte)'N', (byte)'G'],
            [0x00, 0x01, 0x02, 0x03, 0x04, 0x05],
            [0xFF, 0xD8, 0xFF, 0xE1, 0x00, 0x01], // invalid segment length < 2
            [0xFF, 0xD8, 0xFF, 0xD9] // EOI without SOF
        ];

        foreach (var data in invalidInputs)
        {
            using var ms = new MemoryStream(data, writable: false);
            if (AncientRuntimeImagePolicy.TryReadImageHeaderSize(ms, out var w, out var h))
            {
                throw new InvalidOperationException(
                    $"损坏或未知格式图头应返回 false，却返回了 {w}x{h}。");
            }
        }
    }

    private static void TestSizeEligibilityGuardrail()
    {
        Require(!AncientRuntimeImagePolicy.IsEligibleIllustrationSize(88, 88, hasDimensions: true),
            "88x88 小头像必须被过滤。");
        Require(!AncientRuntimeImagePolicy.IsEligibleIllustrationSize(511, 511, hasDimensions: true),
            "最大边小于 512 的图标必须被过滤。");
        Require(AncientRuntimeImagePolicy.IsEligibleIllustrationSize(512, 100, hasDimensions: true),
            "最大边达到 512 时应判定为合格立绘。");
        Require(AncientRuntimeImagePolicy.IsEligibleIllustrationSize(2560, 1200, hasDimensions: true),
            "2560x1200 先古全屏背景必须保留。");
        Require(AncientRuntimeImagePolicy.IsEligibleIllustrationSize(0, 0, hasDimensions: false),
            "无法读取图像尺寸时不得跳过，必须按原逻辑保留。");
    }

    private static void TestOrderGroupImagesPrecedence()
    {
        var items = new[]
        {
            new Candidate("neow", "images/deep/neow.png", 3840L * 2160L),
            new Candidate("alt", "images/alt.png", 1920L * 1080L),
            new Candidate("neow", "images/neow.png", 2560L * 1200L),
            new Candidate("unknown", "images/unknown.png", 0L),
            new Candidate("default", "variants/sub/default.png", 1024L * 1024L)
        };

        var ordered = AncientRuntimeImagePolicy.OrderGroupImages(
            items,
            c => c.Name,
            c => c.RelativePath,
            c => c.PixelArea);

        Require(ordered[0].RelativePath == "variants/sub/default.png",
            "名为 default 的图片必须排在第一位。");
        Require(ordered[1].RelativePath == "images/neow.png",
            "次优先为相对目录深度更浅且像素面积更大的 images/neow.png（不受字母 'a'<'n' 抢占）。");
        Require(ordered[2].RelativePath == "images/alt.png",
            "同深度下像素面积更大的图应排在前面。");
        Require(ordered[3].RelativePath == "images/unknown.png",
            "同深度下未读出尺寸（面积=0）的图排在有大图面积的后面。");
        Require(ordered[4].RelativePath == "images/deep/neow.png",
            "更深层子目录图片即便像素更大也应排在更浅目录之后。");
    }

    private static void TestBuildOptionDisplayName()
    {
        var single = new[] { new Candidate("neow", "images/neow.png", 2560L * 1200L) };
        Require(
            AncientRuntimeImagePolicy.BuildOptionDisplayName(
                "MyPack",
                single[0],
                single,
                c => c.Name,
                c => c.RelativePath) == "MyPack",
            "分组仅有 1 张图时显示名应保持 Mod 原名。");

        var distinctNames = new[]
        {
            new Candidate("neow", "images/neow.png", 2560L * 1200L),
            new Candidate("neow_alt", "images/neow_alt.png", 2560L * 1200L)
        };
        Require(
            AncientRuntimeImagePolicy.BuildOptionDisplayName(
                "MyPack",
                distinctNames[1],
                distinctNames,
                c => c.Name,
                c => c.RelativePath) == "MyPack · neow alt",
            "同组不同名变体应保持 ModName · 名称 格式。");

        var duplicateNames = new[]
        {
            new Candidate("neow", "sfw/neow.png", 1920L * 1080L),
            new Candidate("neow", "nsfw/neow.png", 1920L * 1080L)
        };
        var sfwDisplay = AncientRuntimeImagePolicy.BuildOptionDisplayName(
            "MyPack",
            duplicateNames[0],
            duplicateNames,
            c => c.Name,
            c => c.RelativePath);
        var nsfwDisplay = AncientRuntimeImagePolicy.BuildOptionDisplayName(
            "MyPack",
            duplicateNames[1],
            duplicateNames,
            c => c.Name,
            c => c.RelativePath);
        Require(
            sfwDisplay == "MyPack · sfw/neow" &&
            nsfwDisplay == "MyPack · nsfw/neow" &&
            sfwDisplay != nsfwDisplay,
            "同组重名立绘位于不同子目录时必须附带相对目录名以消除下拉框重名。");
    }

    private static void RequireRead(byte[] headerBytes, int expectedW, int expectedH, string label)
    {
        using var ms = new MemoryStream(headerBytes, writable: false);
        if (!AncientRuntimeImagePolicy.TryReadImageHeaderSize(ms, out var w, out var h) ||
            w != expectedW ||
            h != expectedH)
        {
            throw new InvalidOperationException(
                $"{label} 图头尺寸读取失败：期望 {expectedW}x{expectedH}，实际 {w}x{h}。");
        }
    }

    private static byte[] BuildPngHeader(int width, int height)
    {
        var png = new byte[24];
        new byte[] { 0x89, (byte)'P', (byte)'N', (byte)'G', 0x0D, 0x0A, 0x1A, 0x0A }.CopyTo(png, 0);
        BinaryPrimitives.WriteUInt32BigEndian(png.AsSpan(8), 13);
        "IHDR"u8.CopyTo(png.AsSpan(12));
        BinaryPrimitives.WriteUInt32BigEndian(png.AsSpan(16), (uint)width);
        BinaryPrimitives.WriteUInt32BigEndian(png.AsSpan(20), (uint)height);
        return png;
    }

    private static byte[] BuildJpeg(byte sofMarker, int width, int height, int app1PayloadLength)
    {
        using var ms = new MemoryStream();
        ms.Write([0xFF, 0xD8]); // SOI
        ms.Write([0xFF, 0xE1]); // APP1
        Span<byte> len = stackalloc byte[2];
        BinaryPrimitives.WriteUInt16BigEndian(len, (ushort)(app1PayloadLength + 2));
        ms.Write(len);
        ms.Write(new byte[app1PayloadLength]);

        ms.Write([0xFF, sofMarker]);
        BinaryPrimitives.WriteUInt16BigEndian(len, 8 + 3);
        ms.Write(len);
        ms.WriteByte(8); // precision
        Span<byte> dims = stackalloc byte[4];
        BinaryPrimitives.WriteUInt16BigEndian(dims[..2], (ushort)height);
        BinaryPrimitives.WriteUInt16BigEndian(dims[2..], (ushort)width);
        ms.Write(dims);
        ms.Write([1, 1, 0x11, 0]);
        ms.Write([0xFF, 0xD9]);
        return ms.ToArray();
    }

    private static void WriteUInt24LittleEndian(Span<byte> target, int value)
    {
        target[0] = (byte)(value & 0xFF);
        target[1] = (byte)((value >> 8) & 0xFF);
        target[2] = (byte)((value >> 16) & 0xFF);
    }

    private static void Require(bool condition, string message)
    {
        if (!condition)
        {
            throw new InvalidOperationException(message);
        }
    }
}
