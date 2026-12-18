using STS2SkinChanger.Core;

internal static class AnnouncementPolicyTests
{
    public static void Run()
    {
        TestLanguageSelection();
        TestEmbeddedResourcesPresentAndComplete();
        TestDocumentParsing();
        TestVersionSplittingAndTabOrder();
        TestLogsFolderResolution();
        TestPanelBoundsLayout();
        Console.WriteLine("Announcement policy tests passed.");
    }

    private static void Require(bool condition, string message)
    {
        if (!condition)
        {
            throw new InvalidOperationException(message);
        }
    }

    private static void TestLanguageSelection()
    {
        string[] chineseCodes = ["zhs", "ZHS", "zht", "ZHT", "zh", "zh-CN", "zh_cn", "zh-TW", "zh_tw", "zh-Hant", " zhs "];
        foreach (var code in chineseCodes)
        {
            Require(AnnouncementPolicy.IsChineseLanguage(code), $"中文语言码 {code} 必须选择中文公告。");
            Require(
                AnnouncementPolicy.GetResourceName(code) == AnnouncementPolicy.ZhResourceName,
                $"中文语言码 {code} 必须映射到中文资源。");
            var ui = AnnouncementPolicy.GetUiStrings(code);
            Require(ui.CopyEmail == "复制邮箱" && ui.OpenLogsFolder == "打开日志文件夹",
                $"中文语言码 {code} 必须使用中文按钮文本。");
        }

        string?[] nonChineseCodes =
        [
            "eng", "ENG", "jpn", "kor", "deu", "esp", "fra", "ita", "pol", "ptb", "rus", "spa", "tha", "tur",
            "en", "en-US", "", "   ", null
        ];
        foreach (var code in nonChineseCodes)
        {
            Require(!AnnouncementPolicy.IsChineseLanguage(code), $"非中文语言码 {code ?? "<null>"} 必须回退到英文公告。");
            Require(
                AnnouncementPolicy.GetResourceName(code) == AnnouncementPolicy.EnResourceName,
                $"非中文语言码 {code ?? "<null>"} 必须映射到英文资源。");
            var ui = AnnouncementPolicy.GetUiStrings(code);
            Require(ui.CopyEmail == "Copy Email" && ui.OpenLogsFolder == "Open Logs Folder",
                $"非中文语言码 {code ?? "<null>"} 必须使用英文按钮文本。");
        }
    }

    private static void TestEmbeddedResourcesPresentAndComplete()
    {
        var assembly = typeof(AnnouncementPolicyTests).Assembly;
        var zh = AnnouncementPolicy.TryLoadForLanguage(assembly, "zhs");
        var zht = AnnouncementPolicy.TryLoadForLanguage(assembly, "zht");
        var en = AnnouncementPolicy.TryLoadForLanguage(assembly, "eng");
        var jpn = AnnouncementPolicy.TryLoadForLanguage(assembly, "jpn");

        Require(!string.IsNullOrWhiteSpace(zh), "中文更新公告嵌入资源缺失或为空。");
        Require(!string.IsNullOrWhiteSpace(en), "英文更新公告嵌入资源缺失或为空。");
        Require(zh == zht, "繁中应与简中共用中文更新公告资源。");
        Require(en == jpn, "日文等非中文语言应与英文共用英文更新公告资源。");

        string[] requiredVersions = ["1.0.47", "1.0.46", "1.0.45", "1.0.44", "1.0.43", "1.0.42", "1.0.41"];
        foreach (var (label, content) in new[] { ("中文", zh!), ("英文", en!) })
        {
            Require(content.Contains(AnnouncementPolicy.AuthorEmail, StringComparison.Ordinal),
                $"{label}公告必须包含反馈邮箱 {AnnouncementPolicy.AuthorEmail}。");
            Require(content.Contains(@"%APPDATA%\SlayTheSpire2\logs\", StringComparison.Ordinal),
                $"{label}公告必须标明游戏日志目录路径。");
            Require(content.Contains("godot*.log", StringComparison.Ordinal),
                $"{label}公告必须标明 godot*.log 日志文件名。");
            Require(content.Contains(@"%APPDATA%\SlayTheSpire2\Gurio.SkinChanger\diagnostics\", StringComparison.Ordinal),
                $"{label}公告必须标明崩溃诊断目录路径。");

            var previousPos = -1;
            foreach (var version in requiredVersions)
            {
                var pos = content.IndexOf("### " + version, StringComparison.Ordinal);
                Require(pos >= 0, $"{label}公告缺少版本标题 {version}。");
                Require(pos > previousPos, $"{label}公告版本必须按新到旧排列（{version} 顺序错误）。");
                previousPos = pos;
            }
        }
    }

    private static void TestDocumentParsing()
    {
        var assembly = typeof(AnnouncementPolicyTests).Assembly;
        var zhDoc = AnnouncementPolicy.ParseDocument(AnnouncementPolicy.TryLoadForLanguage(assembly, "zhs"));
        var enDoc = AnnouncementPolicy.ParseDocument(AnnouncementPolicy.TryLoadForLanguage(assembly, "eng"));

        Require(zhDoc.Sections.Count == 2 && enDoc.Sections.Count == 2,
            "中英文公告应解析为两节（作者的话 + 更新公告）。");
        Require(zhDoc.Sections[0].Heading == "作者的话" && zhDoc.Sections[1].Heading == "更新公告",
            "中文公告两节标题不符合预期。");
        Require(enDoc.Sections[0].Heading == "Note from the Authors" && enDoc.Sections[1].Heading == "Update Notes",
            "英文公告两节标题不符合预期。");

        var zhVersions = zhDoc.Sections[1].Elements.Where(e => e.Kind == AnnouncementElementKind.VersionHeading).ToList();
        var enVersions = enDoc.Sections[1].Elements.Where(e => e.Kind == AnnouncementElementKind.VersionHeading).ToList();
        Require(zhVersions.Count == 7 && enVersions.Count == 7,
            "中英文更新公告必须各自解析出 7 个版本标题（1.0.47、1.0.46、1.0.45、1.0.44、1.0.43、1.0.42、1.0.41）。");

        var zhBullets = zhDoc.Sections[1].Elements.Count(e => e.Kind == AnnouncementElementKind.Bullet);
        var enBullets = enDoc.Sections[1].Elements.Count(e => e.Kind == AnnouncementElementKind.Bullet);
        Require(zhBullets >= 30 && zhBullets == enBullets,
            $"中英文更新公告条目数量应完整且严格对称（zh={zhBullets}, en={enBullets}）。");
    }

    private static void TestVersionSplittingAndTabOrder()
    {
        var assembly = typeof(AnnouncementPolicyTests).Assembly;
        var zhDoc = AnnouncementPolicy.ParseDocument(AnnouncementPolicy.TryLoadForLanguage(assembly, "zhs"));
        var enDoc = AnnouncementPolicy.ParseDocument(AnnouncementPolicy.TryLoadForLanguage(assembly, "eng"));

        var zhPages = AnnouncementPolicy.SplitIntoPages(zhDoc, AnnouncementPolicy.GetUiStrings("zhs"));
        var enPages = AnnouncementPolicy.SplitIntoPages(enDoc, AnnouncementPolicy.GetUiStrings("eng"));

        // 1. 中英两份切出来的版本数一致，且每个对应版本的条目数一致。
        Require(zhPages.Versions.Count == 7 && enPages.Versions.Count == 7,
            $"中英文切出的版本数应均为 7（zh={zhPages.Versions.Count}, en={enPages.Versions.Count}）。");
        for (var i = 0; i < zhPages.Versions.Count; i++)
        {
            var zhBullets = zhPages.Versions[i].Elements.Count(e => e.Kind == AnnouncementElementKind.Bullet);
            var enBullets = enPages.Versions[i].Elements.Count(e => e.Kind == AnnouncementElementKind.Bullet);
            Require(zhBullets > 0 && zhBullets == enBullets,
                $"第 {i} 个版本的中英条目数应一致且非空（zh={zhBullets}, en={enBullets}）。");
        }

        // 2. 标签顺序跟文件顺序一致（最新在前），并保留「未发布 / Unreleased」而剥离日期括号。
        string[] expectedZhTabs = ["1.0.47", "1.0.46", "1.0.45", "1.0.44", "1.0.43", "1.0.42", "1.0.41"];
        string[] expectedEnTabs = ["1.0.47", "1.0.46", "1.0.45", "1.0.44", "1.0.43", "1.0.42", "1.0.41"];
        Require(
            zhPages.Versions.Select(v => v.TabLabel).SequenceEqual(expectedZhTabs),
            "中文版本标签顺序或文案不符合预期：" + string.Join(", ", zhPages.Versions.Select(v => v.TabLabel)));
        Require(
            enPages.Versions.Select(v => v.TabLabel).SequenceEqual(expectedEnTabs),
            "英文版本标签顺序或文案不符合预期：" + string.Join(", ", enPages.Versions.Select(v => v.TabLabel)));
        Require(
            zhPages.Versions[0].Heading == "1.0.47（2026-12-18）" &&
            enPages.Versions[0].Heading == "1.0.47 (2026-12-18)" &&
            zhPages.Versions[1].Heading == "1.0.46（2026-12-14）" &&
            enPages.Versions[1].Heading == "1.0.46 (2026-12-14)" &&
            zhPages.Versions[2].Heading == "1.0.45（2026-12-12）" &&
            enPages.Versions[2].Heading == "1.0.45 (2026-12-12)" &&
            zhPages.Versions[3].Heading == "1.0.44（2026-12-06）" &&
            enPages.Versions[3].Heading == "1.0.44 (2026-12-06)",
            "版本正文完整标题必须保留发布日期与未发布标识。");

        // 3. 作者的话固定在上方，绝不算作一个版本（即使作者的话里含三级标题也不混入版本列表）。
        Require(zhPages.AuthorHeading == "作者的话" && zhPages.AuthorElements.Count >= 2,
            "中文作者的话必须保留在固定区块中。");
        Require(enPages.AuthorHeading == "Note from the Authors" && enPages.AuthorElements.Count >= 2,
            "英文作者的话必须保留在固定区块中。");
        Require(
            zhPages.Versions.All(v => !v.Heading.Contains("作者", StringComparison.Ordinal) &&
                                      !v.TabLabel.Contains("作者", StringComparison.Ordinal)),
            "作者的话不得混入中文版本标签列表。");
        Require(
            enPages.Versions.All(v => !v.Heading.Contains("Authors", StringComparison.OrdinalIgnoreCase) &&
                                      !v.TabLabel.Contains("Authors", StringComparison.OrdinalIgnoreCase)),
            "Note from the Authors 不得混入英文版本标签列表。");

        const string synthetic = """
            ## 作者的话
            ### 不该被算作版本的说明
            第一段。

            ## 更新公告
            ### 2.0.0（2026-12-31）
            - 新版内容
            ### 1.9.0 (2026-12-01)
            - 旧版内容
            """;
        var syntheticPages = AnnouncementPolicy.SplitIntoPages(
            AnnouncementPolicy.ParseDocument(synthetic),
            AnnouncementPolicy.GetUiStrings("zhs"));
        Require(
            syntheticPages.Versions.Count == 2 &&
            syntheticPages.Versions[0].TabLabel == "2.0.0" &&
            syntheticPages.Versions[1].TabLabel == "1.9.0",
            "作者的话即使包含 ### 子标题也不能被切进版本标签，且版本必须维持文件顺序。");

        Require(AnnouncementPolicy.FormatVersionTabLabel("1.0.44（未发布）") == "1.0.44（未发布）", "非日期括号应保留。");
        Require(AnnouncementPolicy.FormatVersionTabLabel("1.0.43（2026-12-02）") == "1.0.43", "中文括号日期应剥离。");
        Require(AnnouncementPolicy.FormatVersionTabLabel("1.0.43 (2026-12-02)") == "1.0.43", "英文括号日期应剥离。");
        Require(AnnouncementPolicy.FormatVersionTabLabel("特别说明") == "特别说明", "无括号标题应原样保留。");
    }

    private static void TestLogsFolderResolution()
    {
        const string root = @"C:\Users\Test\AppData\Roaming\SlayTheSpire2";
        var expectedLogs = Path.Combine(root, "logs");

        var whenExists = AnnouncementPolicy.ResolveLogsFolder(root, path => path == expectedLogs);
        Require(whenExists == expectedLogs, "logs 目录存在时应优先打开 logs 目录。");

        var whenMissing = AnnouncementPolicy.ResolveLogsFolder(root, _ => false);
        Require(whenMissing == root, "logs 目录不存在时应回退到游戏用户数据根目录。");

        Require(AnnouncementPolicy.ResolveLogsFolder("", _ => true) == null, "空路径应返回 null。");
        Require(AnnouncementPolicy.ResolveLogsFolder(null, _ => true) == null, "null 路径应返回 null。");
    }

    private static void TestPanelBoundsLayout()
    {
        // Standard 1080p: badge sits in top-right column [1832, 1896], y = 228.
        var standard = AnnouncementPolicy.ComputePanelBounds(1920f, 1080f, badgeLeft: 1832f, badgeTop: 228f);
        Require(MathF.Abs(standard.Width - 520f) < 0.01f, "标准分辨率下面板宽度应约为 520 px。");
        Require(standard.Right <= 1832f - AnnouncementPolicy.BadgeGap + 0.01f,
            "面板必须位于右上角角标列左侧，不能盖住其他 Mod 角标。");
        Require(standard.MaxHeight <= 1080f * 0.70f + 0.01f,
            "面板最大高度不得超过视口高度的 70%。");
        Require(MathF.Abs(standard.Top - 228f) < 0.01f,
            "空间足够时面板应从角标顶边往左下方展开。");

        // Badge pushed down by many mods: panel must shift up to stay inside viewport.
        var lowBadge = AnnouncementPolicy.ComputePanelBounds(1920f, 1080f, badgeLeft: 1832f, badgeTop: 640f);
        Require(lowBadge.Bottom <= 1080f - AnnouncementPolicy.ScreenMargin + 0.01f,
            "角标偏低时面板底边不得超出屏幕底边距。");
        Require(lowBadge.Right <= 1832f - AnnouncementPolicy.BadgeGap + 0.01f,
            "角标偏低时面板仍不得盖住右上角角标列。");

        // FitHeight shrinks short content and clamps long content to MaxHeight.
        var (shortTop, shortHeight) = AnnouncementPolicy.FitHeight(standard, 228f, 340f, 1080f);
        Require(MathF.Abs(shortHeight - 340f) < 0.01f && MathF.Abs(shortTop - 228f) < 0.01f,
            "内容短于上限时面板应按实际高度收缩。");
        var (_, tallHeight) = AnnouncementPolicy.FitHeight(standard, 228f, 2400f, 1080f);
        Require(MathF.Abs(tallHeight - standard.MaxHeight) < 0.01f,
            "内容超出上限时面板高度必须锁在最大高度由滚动容器承接。");

        // Narrow viewport still stays strictly inside margins.
        var narrow = AnnouncementPolicy.ComputePanelBounds(640f, 480f, badgeLeft: 552f, badgeTop: 96f);
        Require(narrow.Left >= AnnouncementPolicy.ScreenMargin - 0.01f &&
                narrow.Right <= 552f - AnnouncementPolicy.BadgeGap + 0.01f &&
                narrow.MaxHeight <= 480f * 0.70f + 0.01f,
            "窄屏下面板必须自动收窄且不越界。");
    }
}
