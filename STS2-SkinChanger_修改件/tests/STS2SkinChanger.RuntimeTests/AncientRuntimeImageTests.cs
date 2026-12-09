using System.Buffers.Binary;
using System.Text;
using STS2SkinChanger.Catalog;
using STS2SkinChanger.Pck;

internal static class AncientRuntimeImageTests
{
    internal static void Run()
    {
        var silence = AuditLogSilencer.Install();
        var tempDir = Directory.CreateTempSubdirectory("sc-ancient-runtime-image-");
        try
        {
            var gamePack = Path.Combine(tempDir.FullName, "game.pck");
            PckArchive.Write(gamePack, new Dictionary<string, byte[]>(StringComparer.OrdinalIgnoreCase)
            {
                ["res://scenes/events/background_scenes/neow.tscn"] =
                    Encoding.UTF8.GetBytes("[gd_scene format=3]\n[node name=\"Neow\" type=\"Control\"]\n"),
                ["res://scenes/events/background_scenes/tezcatara.tscn"] =
                    Encoding.UTF8.GetBytes("[gd_scene format=3]\n[node name=\"Tezcatara\" type=\"Control\"]\n"),
                ["res://scenes/events/background_scenes/darv.tscn"] =
                    Encoding.UTF8.GetBytes("[gd_scene format=3]\n[node name=\"Darv\" type=\"Control\"]\n"),
                ["res://scenes/events/background_scenes/pael.tscn"] =
                    Encoding.UTF8.GetBytes("[gd_scene format=3]\n[node name=\"Pael\" type=\"Control\"]\n"),
                ["res://scenes/events/background_scenes/tanx.tscn"] =
                    Encoding.UTF8.GetBytes("[gd_scene format=3]\n[node name=\"Tanx\" type=\"Control\"]\n")
            });

            var modRoot = Path.Combine(tempDir.FullName, "LooseAncientMod");
            Directory.CreateDirectory(modRoot);

            // 1. 复现 2560x1200 立绘与 88x88 小头像共存（头像文件夹名以 'a' 开头）
            WritePng(Path.Combine(modRoot, "images", "neow.png"), 2560, 1200);
            WritePng(Path.Combine(modRoot, "images", "avatars", "neow.png"), 88, 88);
            WritePng(Path.Combine(modRoot, "images", "tezcatara.png"), 2560, 1200);
            WritePng(Path.Combine(modRoot, "images", "avatars", "tezcatara.png"), 88, 88);

            // 2. 不得误伤放在 portraits/ 目录下的正常大立绘（不能按目录名关键字过滤）
            WritePng(Path.Combine(modRoot, "portraits", "darv.png"), 1920, 1080);

            // 3. 同组多张合格立绘重名且位于不同子目录时，显示名必须带相对目录区分
            WritePng(Path.Combine(modRoot, "sfw", "pael.png"), 1920, 1080);
            WritePng(Path.Combine(modRoot, "nsfw", "pael.png"), 1920, 1080);

            // 4. 无法读出尺寸的文件头不得跳过，仍按原逻辑接入
            var unknownTanx = Path.Combine(modRoot, "unknown", "tanx.png");
            Directory.CreateDirectory(Path.GetDirectoryName(unknownTanx)!);
            File.WriteAllBytes(unknownTanx, [0x01, 0x02, 0x03, 0x04]);

            var mod = new SkinModDescriptor(
                "TestAncientPack",
                "TestAncientPack",
                "",
                false,
                modRoot,
                false);

            using var catalog = SkinCatalog.Build(gamePack, [mod]);

            foreach (var ancientId in new[] { "neow", "tezcatara" })
            {
                var group = catalog.Groups.FirstOrDefault(g =>
                    g.Id.Equals(ancientId, StringComparison.OrdinalIgnoreCase)) ??
                    throw new InvalidOperationException($"缺少 {ancientId} 分组。");
                if (group.Options.Count != 1)
                {
                    throw new InvalidOperationException(
                        $"{ancientId} 应只剩 1 个选项，实际为 {group.Options.Count}。");
                }

                var option = group.Options[0];
                if (!option.Id.Equals("TestAncientPack", StringComparison.Ordinal) ||
                    !option.Name.Equals("TestAncientPack", StringComparison.Ordinal) ||
                    option.RuntimeImagePath == null ||
                    !option.RuntimeImagePath.Replace('\\', '/').EndsWith(
                        $"/images/{ancientId}.png",
                        StringComparison.OrdinalIgnoreCase))
                {
                    throw new InvalidOperationException(
                        $"{ancientId} 必须指向 2560x1200 的 images/{ancientId}.png，实际：{option.Id} / {option.Name} / {option.RuntimeImagePath}");
                }
            }

            var darvGroup = catalog.Groups.FirstOrDefault(g =>
                g.Id.Equals("darv", StringComparison.OrdinalIgnoreCase)) ??
                throw new InvalidOperationException("portraits/darv.png 正常大立绘不得被目录名关键字误伤。");
            if (darvGroup.Options.Count != 1 ||
                darvGroup.Options[0].RuntimeImagePath?.Replace('\\', '/')
                    .EndsWith("/portraits/darv.png", StringComparison.OrdinalIgnoreCase) != true)
            {
                throw new InvalidOperationException(
                    $"portraits/darv.png 必须被保留为唯一选项，实际数量={darvGroup.Options.Count}");
            }

            var paelGroup = catalog.Groups.FirstOrDefault(g =>
                g.Id.Equals("pael", StringComparison.OrdinalIgnoreCase)) ??
                throw new InvalidOperationException("缺少 pael 分组。");
            if (paelGroup.Options.Count != 2 ||
                paelGroup.Options.Select(o => o.Name).Distinct(StringComparer.Ordinal).Count() != 2 ||
                !paelGroup.Options.Any(o => o.Name.Contains("sfw/pael", StringComparison.OrdinalIgnoreCase)) ||
                !paelGroup.Options.Any(o => o.Name.Contains("nsfw/pael", StringComparison.OrdinalIgnoreCase)))
            {
                throw new InvalidOperationException(
                    $"pael 同名多立绘显示名必须附带相对目录且互不重复，实际：[{string.Join(", ", paelGroup.Options.Select(o => o.Name))}]");
            }

            var tanxGroup = catalog.Groups.FirstOrDefault(g =>
                g.Id.Equals("tanx", StringComparison.OrdinalIgnoreCase)) ??
                throw new InvalidOperationException("读不出尺寸的图片不应跳过，缺少 tanx 分组。");
            if (tanxGroup.Options.Count != 1 ||
                tanxGroup.Options[0].RuntimeImagePath?.Replace('\\', '/')
                    .EndsWith("/unknown/tanx.png", StringComparison.OrdinalIgnoreCase) != true)
            {
                throw new InvalidOperationException(
                    $"tanx 未读出尺寸的散图应被保留，实际数量={tanxGroup.Options.Count}");
            }

            Console.WriteLine("Ancient runtime image guardrail tests passed.");
        }
        finally
        {
            silence.UnpatchAll(silence.Id);
            try
            {
                Directory.Delete(tempDir.FullName, recursive: true);
            }
            catch
            {
            }
        }
    }

    private static void WritePng(string path, int width, int height)
    {
        Directory.CreateDirectory(Path.GetDirectoryName(path)!);
        var bytes = new byte[24];
        new byte[] { 0x89, (byte)'P', (byte)'N', (byte)'G', 0x0D, 0x0A, 0x1A, 0x0A }.CopyTo(bytes, 0);
        BinaryPrimitives.WriteUInt32BigEndian(bytes.AsSpan(8), 13);
        "IHDR"u8.CopyTo(bytes.AsSpan(12));
        BinaryPrimitives.WriteUInt32BigEndian(bytes.AsSpan(16), (uint)width);
        BinaryPrimitives.WriteUInt32BigEndian(bytes.AsSpan(20), (uint)height);
        File.WriteAllBytes(path, bytes);
    }
}
