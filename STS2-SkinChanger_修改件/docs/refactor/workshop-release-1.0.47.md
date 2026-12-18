# 皮肤切换器 1.0.47 发布核对

上次主包工坊内容为 `2e96b193` 对应的 1.0.46.4。发布器读取的旧内容大小为 4,661,401 字节。当前源码基线 `298e9da3`，四轮修复的详细验收分别见 docs/handoff3 和 docs/handoff4。

## 定版差异

- STS2SkinChanger.csproj、Entry.InternalTestVersion、SkinChanger.json 及 workshop/workshop.json 同步 1.0.47 和 1.0.47.0。保留 AssemblyVersion 1.0.44.0。主包没有新增运行时回调。
- Announcements/announcement.zh.md 与 announcement.en.md 把本轮内测条目汇总到新页，保留 1.0.46 及其补充更新记录。AnnouncementPolicyTests.cs 检查七页标题、顺序、日期和中英条数。中英作者指南补充 PCK 外观依赖、准确角色 ID 和默认回退。
- workshop/localizations.json 与 workshop/workshop.json 只替换版本、当期简介要点和中英更新日志。CZN 专属支持指向 3858157447，未将该补丁加入主包内容或强制依赖。

## 发布核对

使用 SDK 9.0.318，在源码树执行 tools/run-gates.ps1。正式 v0.111.1 与测试 v0.115.0 引用的 Release、ReleaseBeta 构建和对应测试通过。合计 69 PASS、6 PASS+EXT。发布用正式引用 Release 产物。核对两份安装目录、工坊暂存目录与本地游戏 mods 中的五个文件，逐个一致。

Steam WorkshopPublisher 于 2026-12-18 22:33（UTC+8）更新 3787302680，返回成功，无需接受新协议。客户端内容清单 1017491645504250739，条目回读 4,664,030 字节，和本机文件总数值一致。主 DLL 的 SHA-256 为 `59b98449b5cd8222ae7a0fdcb41cac13c50e3d12e3365a35f95d1fff61a4b071`。15 种语言标题与描述已验证。未重新订阅下载或启动游戏。

复查游戏时，在更新公告首个标签确认 1.0.47。选中商人皮肤进店打开商品，退回主菜单核对字体。使用 AncientWaifus 进入 Tanx 事件检查静态背景。联用 CZN 时另开独立补丁，在两套菜单切换 Rin 与 Chizuru。蕾克两款原包不装锚点，互切再选默认，预期选角、商店和战斗回到角色本体。
