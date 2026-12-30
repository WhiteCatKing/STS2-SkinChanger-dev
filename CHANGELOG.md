## 1.0.50（2026-12-31）

### 修复

- 修复 CZN - Style UI 比 CZN 兼容补丁先加载时，“CZN Mod 设置”中缺少“界面设置”页的问题。保留原来的模组顺序，重启游戏即可。
- 界面模组自行加载所需的图标、卡框和设置。切换器不再将这些界面资源列为卡面包，角色皮肤仍可照常切换。

## 1.0.49（2026-12-30）

### 新增

- 感谢 S1nnerfps 贡献单卡排序、预览、锁定筛选和批量复制功能。
- 在卡牌详情中点击“优先级”，悬停缩略图可预览大卡。用上下箭头调整这张卡的卡面顺序，也可恢复分类默认。
- 图鉴新增“仅看已锁定”筛选和锁头标记。单卡排序和锁定状态会随预设保存。
- 在图鉴中用“批量复制”编辑排序模板，确认后只应用到当前分类中符合筛选条件的卡牌。已锁定、手动指定卡面或指定游戏原版的卡牌都会跳过。分类开关仍控制整套卡包。
- 在支持加载本模组的移动端启动器中自动启用兼容模式，识别改名或分目录存放的游戏主包和可用缓存目录。

### 调整

- 移动端按需加载卡图和场景，启动时复用资源索引，减少重复读取。内存充足时多保留最近使用的模型，收到系统内存警告时释放闲置缓存。
- 手机端反复切换大型皮肤时，可复用部分动画补丁。首次加载仍需初始化，桌面端继续使用原有加载方式。

### 修复

- 修复部分卡包中“疯狂科学”显示原图的问题。卡图会跟随攻击、技能、能力形态及所选效果变化。
- 同一卡包提供普通卡图和配套异画时，勾选“启用异画”显示配套异画，取消勾选恢复该包的普通卡图。
- 图鉴侧栏、单卡排序、锁定筛选、批量复制和预设窗口适配俄语等较长文案。按钮会调整字号，截断的文字可悬停查看。
- 移动端无法读取可用内存时，常规换肤不再被误拦。修正了启动期间安装内存警告监听的时机，保留大资源和存储空间检查。
- 改善手机端战斗中换肤后的充能球位置，为原版充能球加上图标底图，减少球体短暂消失、只剩数字的情况。皮肤自带的球体场景保持原样。

## 1.0.48（2026-12-19）

### 新增

- 选择随机角色开局时，抽中角色的揭晓画面会使用已选皮肤的选角大图。抽中猎手并使用徐芸皮肤时，也会显示当前造型的动态立绘。

### 调整

- 选中问号时隐藏皮肤下拉菜单、模型预览、皮肤包管理和皮肤合并按钮。点回具体角色后，恢复该角色的皮肤控件。
- 揭晓画面只在开局过渡期间显示，不会更改其他角色的皮肤选择。

### 修复

- 修复点击随机角色时，尝试加载问号的战斗模型可能导致的闪退。
- 修复随机开局后返回选角时，初始遗物图标失效可能打断界面刷新，造成大图和模型不一致的问题。
- 重新进入模式时，如果默认选中问号，其他角色的头像会直接显示当前皮肤，无需再点一次角色。

## 1.0.47（2026-12-18）

### 新增

- 自定义角色使用自己的场景目录时，符合条件的独立外观也能出现在选角下拉菜单里。蕾克的「小红帽」和「梦中的她」可直接互切，使用本版时可停用锚点包。

### 调整

- 同时使用皮肤切换器与 Pelleas 的 CZN 系列时，请另装「CZN × Skin Changer — 独立兼容补丁」。其他玩家无需安装。
- 先加载皮肤切换器和 CznCore，再加载补丁，最后加载 CZN 系列皮肤、角色及界面包。调整顺序后重启游戏。两套菜单的外观同步由补丁负责。

### 修复

- 修复部分商人皮肤使商品价格、商店界面和返回主菜单后的字体恢复原版的问题。保留其他模组设置的共享字体、文字样式、界面主题和标题背景。
- 修复 AncientWaifus 的 Tanx、Pael、Darv、Nonupeipe 和 Vakuu 静态背景缩小、偏移或顶部留空的问题。原版、彩蛋和动画背景保留原有布局。
- 切回游戏默认时恢复自定义角色原有的选角背景和模型，修复部分自定义角色以默认外观进入商店时出错的问题。
- 修复开局房间尚未创建时，首次刷新地图音乐可能发生的错误。

### 发布记录

- 2026-12-18 22:33（UTC+8）已更新[主条目 3787302680](https://steamcommunity.com/sharedfiles/filedetails/?id=3787302680)，[中英改动说明](https://steamcommunity.com/sharedfiles/filedetails/changelog/3787302680)。相对工坊 1.0.46.4 收入 1.0.46.5 至 1.0.46.9 的最终改动，内测标记 1.0.47.0，程序集接口仍为 1.0.44.0。
- 两套引用构建及 75 项离线检查通过。实机验收见各内测版交接。本次定版未改动换肤逻辑，未重跑游戏。
- 主包 5 个文件共 4,664,030 字节，Steam 内容清单 1017491645504250739。主 DLL SHA-256 为 `59b98449b5cd8222ae7a0fdcb41cac13c50e3d12e3365a35f95d1fff61a4b071`。同步 12 张附加预览，15 种语言标题及简介已从 Steam 回读核对。

## 1.0.46（工坊正式版：Claude 按云的要求于 2026-12-13 23:49(+08) 上传；游戏内公告标题日期写作 2026-12-14）
汇总 1.0.45 上线后的全部内测（1.0.45.1–1.0.45.2）；玩家可见改动见游戏内公告 `STS2SkinChanger/Announcements/announcement.zh.md` / `.en.md` 的 1.0.46 一节，工坊改动说明（中英）在 `workshop/workshop.json` 的 `changeNote`（本次 15 种语言 `featureUpdate` 同步更新为 1.0.46）。
- 1.0.45.1（云，`7bcea60`）：异画库（SignatureLib）按所属异画包拆分为优先级列表独立条目，支持整包排序/开关与单卡指定；接入异画库后检视大图全局隐藏异画切换箭头；旧配置自动迁移、新异画包置顶默认启用；修复按路径替换卡图时可能命中未启用或不包含该卡的卡包。
- 1.0.45.2（云，`daa1546`）：停用含卡牌注入行为补丁的提供者后（如空崎日奈），丢弃空闲 `NodePool<NCard>` 节点、清理树上与检视卡残留子节点并恢复 `NCard._Ready` 采集的干净基线后重刷仍在用视觉，修复图鉴和检视大图卡框装饰残留及串卡铁甲战士。
- 版本：公开 1.0.46，内测 1.0.46.0（`STS2SkinChanger.csproj` `Version` / `FileVersion` / `InformationalVersion`、`Entry.InternalTestVersion`、`SkinChanger.json`、`workshop/workshop.json`；`AssemblyVersion` 保持 1.0.44.0）；14 语言 `localizations.json` 与英文简介同步 1.0.46 版本行及 15 种语言 `featureUpdate`（云定本次主页公告也换成当前版本），简介「注意」节的测试版号由 v0.114.0 更正为 v0.115.0；`docs/agents/maintenance-rules.md` 补「改内部方法签名前先查外部 Mod 反射」；公告新增 `1.0.46（2026-12-14）` 并归入 1.0.45.1–1.0.45.2 条目，`AnnouncementPolicyTests` 同步。
- 门禁：74 项双引用（正式版 v0.111.1、测试版 v0.115.0）全过（68 PASS、6 PASS+EXT、0 FAIL、0 NOT RUN、0 GAP，耗时 79.8s），双端 0 警告 0 错误，19 项 SEPARATE 单项双端全过。
- 实机：云在 v0.115.0 完成 1.0.45.1 与 1.0.45.2 单人实测验收（1.0.46 相对 1.0.45.2 只改版本号、文案、公告与维护规矩）。
- 工坊：WorkshopPublisher 上传到条目 3787302680，12 张附加预览同步，15 种语言简介发布并核对通过；上传目录 `STS2_Work/workshop_content_1.0.20` 含两份 DLL、`SkinChanger.json` 与中英兼容指南，共 4,666,521 B；DLL SHA-256 `60EBA4329FB2F271DC4EEF7956586E73079C5F216DE7E25B9E52E6606AC057ED`。上传前按官方 Mod 规则 1–4 与工坊版 `5af9101` 对照，无新增违规类别。
### 1.0.46 补充更新（2026-12-15，工坊小版本更新）
汇总 1.0.46（`0e302e5`）之后的白猫 1.0.46.1–1.0.46.3 与云方 1.0.46.4；游戏内公告见 `STS2SkinChanger/Announcements/announcement.zh.md` / `.en.md` `1.0.46` 节下的 `1.0.46.4`、`1.0.46.1`，工坊改动说明在 `workshop/workshop.json` 的 `changeNote`。
- 1.0.46.1–1.0.46.3（白猫，`f306dd0`、`2451a8b`，交接见 `docs/handoff2/2026-12-15_白猫_1.0.46.1_帝皇蟹与邪教徒换装隔离.md`、`docs/handoff2/2026-12-15_白猫_1.0.46.2_怪物半血换装诊断.md`、`docs/handoff2/2026-12-15_白猫_1.0.46.3_帝皇蟹半血换装维修日志.md`）：修复帝皇蟹半血换装不生效及共用 `MonsterHurtSpinePatch.Postfix(Creature)` 前置空引用异常，并将工坊「怪物娘化」帝皇蟹与双邪教徒立绘隔离到选中时各自生效。
- 1.0.46.4（云，`ad22cf7`，交接见 `docs/handoff2/2026-12-15_云_1.0.46.4_排序提示改版.md`）：加载顺序提醒改为只要有皮肤 Mod 排在切换器前面每次启动均提示（不列名单只写数量 `{0}`，完整名单写进 `godot.log`）；装有 `LoadOrderManager` 仅给「知道了」且不自动移动，未装时可一键重启并自动排序，排序或重启失败回滚并退回单个「知道了」手动调整提示。
- 版本与文案：公开版号保持 `1.0.46`，内测号升至 `1.0.46.4`（`STS2SkinChanger.csproj` `Version`/`FileVersion`/`InformationalVersion`、`Entry.InternalTestVersion`、`SkinChanger.json`、`workshop/workshop.json`；`AssemblyVersion` 保持 `1.0.44.0`）；15 种语言 `featureUpdate` 末尾补一行补充更新摘要，中英 `changeNote` 同步更新。
- 门禁：75 项双引用（正式版 v0.111.1、测试版 v0.115.0）全过（69 PASS、6 PASS+EXT、0 FAIL、0 NOT RUN、0 GAP，耗时 75.6s），双端 0 警告 0 错误，20 项 SEPARATE 单项双端全过。
- 工坊：2026-12-15 18:15(+08) 由 WorkshopPublisher 上传到条目 3787302680，12 张附加预览同步，15 种语言简介发布并核对通过；上传目录 `STS2_Work/workshop_content_1.0.20` 含两份 DLL、`SkinChanger.json` 与中英兼容指南，共 4,661,401 B；DLL SHA-256 `40A27D8EC79D01FB95CBB4003A13A9C9EC71D15A552ECEF4238A41CADC790E1E`（在 `STS2-SkinChanger_修改件` 目录下按 `global.json` 用 SDK 9 构建）。18:10 先传过一版在仓库根目录用 SDK 10 构建的 `9B4149046115…`，源码相同但编译器不同，未经门禁与实测，已被 18:15 这版覆盖。上传前按官方 Mod 规则 1–4 与工坊版 `0e302e5` 对照，无新增违规类别。
## 1.0.45（工坊正式版：Claude 按云的要求于 2026-12-11 23:53(+08) 上传；游戏内公告标题日期写作 2026-12-12，云定保持）
汇总 1.0.44 上线后的全部内测（1.0.44.1–1.0.44.9）；玩家可见改动见游戏内公告 `STS2SkinChanger/Announcements/announcement.zh.md` / `.en.md` 的 1.0.45 一节，工坊改动说明（中英）在 `workshop/workshop.json` 的 `changeNote`。
- 1.0.44.1–1.0.44.4（白猫，`44f030b`、`c54eafb`，交接见 `docs/handoff1/2026-12-08_白猫_1.0.44.3_新角色皮肤.md`、`docs/handoff1/2026-12-08_白猫_1.0.44.4_大黄蜂局内切换与动作.md`、`docs/handoff1/2026-12-08_白猫_1.0.44.4_本批维修日志.md`）：Mod 新角色独立 DLL 皮肤识别与下拉绑定（`SkinCatalog.ModCharacterSkins`、`BindModCharacterSkins`），`AssemblyVersion` 固定 1.0.44.0 恢复苏罗薇与徐芸，通用外置桥接 1.1.1 验收，修复新角色战斗切回默认场景并补回大黄蜂 `Hit` 与商店/火堆待机。
- 1.0.44.5（云，合并提交 `23daa6d`：白猫 `c54eafb` + 云方 `5937e2d`、`5beb731`）：删除 `HornetLooseSkin` 特判改用通用 `ModCharacterCreatureCallbacks` 转发动画与商店/火堆借用；先古启动登记及散图分辨率门槛与排序；极速商店（`blitz_merchant`）与普通商店归属隔离及事务换手。
- 1.0.44.6（云，`ee8b0ea`、`e52a9b9`）：在「设置 → 游戏设置」新增暂停菜单「外观 / 背景」入口开关（`SettingsScreenEntryToggles`），与暂停菜单角落及「其他图鉴」三处同步；同步更正中英《皮肤切换器兼容指南》的死亡触发与借用条件。
- 1.0.44.7（云方合线维修，`2216d90`，交接 `docs/handoff1/2026-12-11_云_1.0.44.7_合线维修.md`）：无 PCK 角色包显式入库（`DirectCharacterRuntimeTargetScanner`）、恢复 `ReplayMerchantRoomBehaviorForPlayer` 6 参签名使徐芸重新接入并补齐 LJHcX 1.1.1 15 项契约测试、苏罗薇队友头像（`CharacterStripPortraits`）、多人假商人 Transpiler 按席位隔离与三类非战斗房队友换肤、小红帽家族显式登记与苏罗薇非战斗逐席门控（`LjhcxSkinCompat`）及真商店队友热切单节点补挂、`ModAssemblyLookup` 适配 `Mod.assemblies`、兼容指南 §5.8 新增两项作者只读查询接口。
- 1.0.44.7–1.0.44.8（白猫，`c80e34c`、`4193aed`、`17dbd01`、`e93370d`，交接 `docs/handoff2/2026-12-11_白猫_1.0.44.7_游戏v0.115兼容回归.md`、`docs/handoff2/2026-12-11_白猫_1.0.44.8_全配置故障复验.md`）：适配 v0.115.0 多文件清单（`extra_dlls` / `extra_pcks`）与 `ModHelper.OpenLink`，排除禁用背景包，内存层重写旧版 `AttackCommand._singleTarget` 字段访问修复旧皮肤战斗卡死，修正假商人选项登记与图鉴商品打开。
- 1.0.44.9（云，`00fda7d`，交接 `docs/handoff2/2026-12-11_云_1.0.44.9_合并游戏v0.115分支.md`）：合并白猫 `fix/game-0.115.0`（1.0.44.7/.8）与云方 1.0.44.7，正式版 v0.111.1 与测试版 v0.115.0 双端 73 项门禁及全环境单人实测通过。
- 版本：公开 1.0.45，内测 1.0.45.0（`STS2SkinChanger.csproj` `Version` / `FileVersion` / `InformationalVersion`、`Entry.InternalTestVersion`、`SkinChanger.json`、`workshop/workshop.json`；`AssemblyVersion` 保持 1.0.44.0）；14 语言 `localizations.json` 与英文简介只改版本行；公告新增 `1.0.45（未发布）` 并归入 1.0.44.1–.9 条目，`AnnouncementPolicyTests` 同步；`featureUpdate` 未动。
- 门禁：73 项双引用（正式版 v0.111.1、测试版 v0.115.0）全过（67 PASS、6 PASS+EXT、0 FAIL、0 NOT RUN），0 警告 0 错误。
- 实机：白猫在 v0.115.0 完成 1.0.44.7/.8 双开及 253 项 Mod 复测；云在 v0.115.0 完成 1.0.44.9 单人 228 项 Mod 及 1.0.44.7 真人双机联机验收。
- 工坊：WorkshopPublisher 上传到条目 3787302680，12 张附加预览同步，15 种语言简介发布并核对通过；上传目录 `STS2_Work/workshop_content_1.0.20` 含两份 DLL、`SkinChanger.json` 与中英兼容指南，共 4,614,809 B；DLL SHA-256 `87535CF48E64B7100AC5FF34194606D575EF620E5062C57517B7280427944180`。上传前按官方 Mod 规则 1–4 与工坊版 `b048166` 对照，无新增违规类别。
## 1.0.44（2026-12-06，工坊正式版：Claude 按云的要求于 2026-12-06 20:46(+08) 上传）
汇总 1.0.43 上线后的全部内测（1.0.43.1–1.0.43.50）；玩家可见改动见游戏内公告 `STS2SkinChanger/Announcements/announcement.zh.md` / `.en.md` 的 1.0.44 一节，工坊改动说明（中英）在 `workshop/workshop.json` 的 `changeNote`。
- 1.0.43.1–1.0.43.17（白猫，`f1b4f94`、`16dbeb4`、`79fdf9e`、`4a13683`，交接见 `docs/handoff/2026-12-04_白猫_*`）：奥斯提预览与贞德变体调色、怪物娘化与工坊皮肤兼容、图鉴与局内切换、联机队友头像与提弗洛斯三模式、战败立绘清理与卡图回退版式。
- 1.0.43.21（云，`1402c42`）：骰子角标与中英更新公告面板；修复白猫兼容批的回归。
- 1.0.43.34–1.0.43.39（白猫 `b472b7c`、云 `80ff151`，交接 `docs/handoff/2026-12-05_云_回复_1.0.43.34复核与1.0.43.39修复.md`）：苏罗薇、随从预览与火堆修复。
- 1.0.43.40–1.0.43.49（云，`5166719`，交接 `docs/handoff/2026-12-06_云_1.0.43.40至49拆除同步与联机修复.md`）：拆除联机皮肤同步（`LegacySkinSyncCompat` 兼容旧版消息）、队友手选外观按席位落盘、读档资源就绪、队友头像、商店与战斗视觉归属门控（含 JIT 内联后重建包装）、异画库（SignatureLib）兼容与检视箭头时机。
- 1.0.43.50（白猫，`fd806a1`，交接 `docs/handoff/2026-12-06_白猫_回复_1.0.43.50合入3A3B与双开验收.md`）：删除三个旧联机配置字段与两个废弃类型，第 71 项门禁 `legacy-multiplayer-config-migration`；补齐 1.0.43.5–.34 公告条目；本机双开与新旧互换主客机验收。
- 文档：中英《皮肤切换器兼容指南》按 1.0.44 重写，随包放入 Mod 文件夹（`64864c4`）。
- 版本：公开 1.0.44，内测 1.0.44.0（csproj 四字段、`Entry.InternalTestVersion`、`SkinChanger.json`、`workshop.json`）；14 语言 `localizations.json` 与英文简介只改版本行；公告「1.0.44（未发布）」改为发布日期，`AnnouncementPolicyTests` 同步；`featureUpdate` 未动。
- 门禁：71 项双引用（正式版 v0.111.1、测试版 v0.114.0）全过（66 PASS、5 PASS+EXT），受保护角色两端通过。Release（正式版引用）`Gurio.SkinChanger.dll` 4,426,240 B / `69B188A1792AE455`，`thunninoiSkinManager.dll` `543B01BDA064D135`，`SkinChanger.json` `EE8B9B06E275DB57`；两份安装包、`STS2_Work/workshop_content_1.0.20` 与本机测试包四处一致。
- 实机：白猫在测试版 v0.114.0 上双开验收 1.0.43.50；云实测 1.0.43.49。1.0.44 相对 1.0.43.50 只改版本号与公告标题。
- 工坊：WorkshopPublisher 上传，12 张附加预览同步，15 种语言简介核对通过；上传目录含中英兼容指南，共 4,490,674 B。
## 1.0.43（2026-12-02，工坊正式版：云于 2026-12-02 19:52(+08) 上传）
汇总 1.0.42 上线后的全部内测（1.0.42.5–1.0.42.7）；工坊改动说明（中英）在 `workshop/workshop.json` 的 `changeNote`。
- 1.0.42.5（白猫，`0a1a22c`，交接 `docs/handoff/2026-12-01_白猫_1.0.42.5维修日志与审核交接.md`）：扩展提供者头像回放、帝皇蟹重启保留整套选择、剑客汤姆作为独立奥斯提、选人预览取景与按 ID 微调（`SelectPreviewAdjustments`）、退出清理回主线程、先古卡面 `KeepAspectCovered`。
- 12-02（白猫，`2372da6`、`e80b023`、`414b2a5`）：独立地图标记包原生加载并优先（`StandaloneMapMarkers`）、整卡底图独立图层（`BindFullFrameArtwork`）、亡灵契约师私有场景映射（`TryGetRuntimeProviderAsset`）。
- 1.0.42.7（云，`b7f5f0c`、`862e234`、`7cd7e3a`，交接 `docs/handoff/2026-12-02_云_1.0.42.7低内存与剑客汤姆.md`）：低内存时纯代码皮肤沿用原版场景、内存压力不写 30 秒熔断、奥斯提预览刷新；剑客汤姆跟随 / 读档 / 篝火 / 取景。
- 版本：公开 1.0.43，内测 1.0.43.0（csproj 四字段、`Entry.InternalTestVersion`、`SkinChanger.json`、`workshop.json`）；14 语言 `localizations.json` 与英文简介只改版本行；`featureUpdate` 未动。
- 实机：云在测试版 v0.114.0 上验收 1.0.42.7（ReleaseBeta 构建）通过。
- 工坊：WorkshopPublisher 上传并核对 15 种语言简介通过；服务器文件大小 4,213,927 B（三文件之和），简介协助开发名单加上 Claude 与 Gemini。
## 1.0.42（2026-12-01，工坊正式版：白猫已上传）
汇总 1.0.41 上线后的全部内测（1.0.41.1–1.0.41.36）。逐项说明见各内测提交与 `STS2-SkinChanger_修改件/docs/维修日志_1.0.41.21.md`、`_22`、`_23`、`_35`、`_36`；工坊改动说明（中英）在 `workshop/workshop.json` 的 `changeNote`。
- 1.0.41.1–1.0.41.16（白猫，`2833695`、`05edf34`）：假商人售货背景与图鉴购物预览、火堆与假商人局内换肤、蒂菲拉与 Orchis 选人适配、选人 UI 退场（`CharacterSelectUiScope`）与缓存重开、继续游戏头像。
- 优化阶段 1–3b 与切换优化（云，`7333052`…`1871cc1`、`a38d7b6`、`ff04fa5`、`5ee7ad8`、`88e89fb`，交接 `docs/handoff/2026-11-26_云_1.0.41.23性能与稳定性.md`）：一键双引用门禁、界面注入异常隔离（`UiInjectionGuard`）、原版资源完整性自检、全局资源写入统一入口、卡图跨切换复用、多档角色运行包保留、姊妹包行为委托、禁用卡图 Mod 不再接管、散图同名卡按卡池解析。
- 1.0.41.21–1.0.41.35（白猫，`af51f24`、`918c9f5`、`930dffb`）：独立奥斯提预览、鲸鱼娘瓦皮识别、先古卡图分组与重名卡图、愚者三模式选角背景、卡牌图鉴职业头像、小魔女单独手部、怪物图鉴小预览独立预算、李火旺地图标记。
- 1.0.41.36（云，`90b522d`，交接 `docs/handoff/2026-12-01_云_1.0.42迁移与骨手兼容.md`）：猫和老鼠等生命周期整包按角色运行时皮肤识别（`SkinCatalog.PresentsCharacterAtRuntime`）；骨手「跟随角色皮肤」与手选不被整包重画；群青的魔女母亲只在跟随时出现（`BlueWitchCompanionCompat`）；假商人回放房间回调；小红帽 SceneTree 信号归属（`ProviderSceneTreeSignals`，csproj 开 `AllowUnsafeBlocks`）；卡牌图鉴内存保护（`CardPortraitMemoryGuard`）；按钮头像认 `TargetMethods` 写法的 `Init` 补丁（`CharacterStripPortraits`）。
- 版本：公开 1.0.42，内测 1.0.42.0（csproj 四字段、`Entry.InternalTestVersion`、`SkinChanger.json`、`workshop.json`）；14 语言 `localizations.json` 与英文简介只改版本行，测试版游戏版本写成 v0.114.0；`featureUpdate` 未动。
- 门禁：45 项双引用（正式版 v0.111.1、测试版 v0.114.0）全过，受保护角色两端通过。Release（正式版引用）`Gurio.SkinChanger.dll` 4,162,560 B / `822A1B9665D9D38C`，`thunninoiSkinManager.dll` `C45944135454DFB6`，`SkinChanger.json` `A11D5A8644E487C7`；两份安装包与 `STS2_Work/workshop_content_1.0.20` 三处一致。
- 实机：云在测试版 v0.114.0 上验收 1.0.41.36（ReleaseBeta 构建）通过；Release 产物本身尚未实机，由白猫实测后上传。
## 1.0.41（2026-11-24，工坊正式版）
小红帽本体与下拉第一次进战斗不同步：下拉选了「原皮 / 女仆」，第一场战斗里本体却按皮肤包自己保存的旧档出图，要再动一次下拉才对上。
- 根因：小红帽的提供者在自己的初始化里读它保存的外观档（日志 `Loaded: skin=maid`），我们的下拉选择在首个战斗角色挂载之后才生效，于是首帧用的是它那份旧档。
- 改法：新增 `Core/RedHoodCompanionCompat.ApplyInitialLocalAppearance(string providerId)`——分组 `necrobinder`、运行时提供者确为 `RedHoodNecrobinder`、且下拉显示值与配置一致时，调 `ManualCharacterVariantBridge.ApplyLocalChoice("necrobinder")`；调用点在 `Core/ManagedSkinModLoader.cs` 的 `runEnvironmentEnabled` 之后、完整视觉会话日志之前，保证首个战斗角色挂载前已生效。之后切换仍与作者面板双向同步。
- 本版包含 1.0.40 与 1.0.39 的全部内容：1.0.40 修奥尔莱亚（奥斯提 / 魄罗）独立换肤时串出原版蓝火（`Core/Features/Character/OptionalCharacterVfx.cs`、`Core/PoroVariantBridge.cs`、`Ui/ContextualSkinControls.cs`）。这两版发布时只写了工坊改动说明、没补这里，逐项记录见 `工坊补发结果_20261124.md`。
- 门禁：Release 3,781,632 B / `A73ADFBAA875AD77`，ReleaseBeta 3,987,456 B / `03660A11`，0 警告 0 错误；LogicTests、完整 RuntimeTests（116 行）、`--test-poro-pack`、`check-dual-branch`（双端同 DLL，`Branch ABI passed: 9d417b39-1d40-4fc7-b993-28acdc29e151`）与四项受保护门禁全过；`--test-protected-characters` 因本机没有贞德两包未执行。
- 工坊：2026-11-24 00:42(+08) 上线，包 3,799,719 B（`Gurio.SkinChanger.dll` + `SkinChanger.json` + `thunninoiSkinManager.dll`），15 语言简介只同步版本字段，公告段保持删除。
## 1.0.38.12（2026-11-22，内测）
修上一版「魄罗两项又不见了」：探测资源时看错了地方。
- 根因：上一版按**磁盘目录**找提供者的 `scripts/spine_factory.gd` 与 `spine42/*`，但工坊包的资源在 `.pck` 里，没被选中的包根本不会解包出目录 → 探测恒为空 → 两项不出现，进战斗也不生效。
- 改法：改按游戏虚拟文件系统探测（PCK 启动时已挂载）：`res://<提供者>/scripts/spine_factory.gd` + `res://<提供者>/spine42/`，再挑名字带 bot/pet/poro 的目录作为随从档；提供者 id 从选项的 `ProviderId`/`EffectiveProviderId`/选项 id 前缀三处取候选并去重。
- 诊断：成功记 `魄罗外观：<提供者> 提供 N 档随从外观（<原皮目录>/<女仆目录>）`，失败记 `魄罗外观：没有找到自带随从的包，本次不提供魄罗选项。`
- 门禁：Release 3,769,856 B / `22B02D0ABCC82F49`，0 警告 0 错误；LogicTests `Skin Changer logic policy tests passed.`；完整 RuntimeTests 116 行 `EXIT=0`。
- 部署：两处 mod 目录同步（旧文件 `*.disabled_20261122o`）。
## 1.0.38.11（2026-11-22，内测）
魄罗（奥斯提）改成真正独立的皮肤选项，修掉上一版两个方向性错误。
- 错误一：上一版只判断「这块骨骼上带着提供者的标记」，结果把骨妹本体和她的预览小人一起换成了魄罗骨架。现在只认游戏自己的随从结构（有主人 + 怪物是 `Osty`），本体与预览小人完全不碰。
- 错误二：上一版要求「骨妹当前选的就是这个提供者」才出现两项。现在只要包里带着随从资源（`scripts/spine_factory.gd` + `spine42/*bot*`），两项就常驻在奥斯提下拉里，与角色皮肤互不影响。
- 实现改成不依赖提供者程序集是否激活：直接在已挂载的包资源里用作者自己的工厂取骨架，换随从视觉的骨骼数据；预览面板同一条路径（`PoroVariantBridge.TryLoadSkeleton`）。
- 改动点：`Core/PoroVariantBridge.cs`（按包资源探测 + 只作用于随从 + `Reset()`）、`Ui/OstyModelPreviewControls.cs`（预览优先按魄罗这一档取骨架）。
- 门禁：Release 3,768,832 B / `C56EB6E98803D113`，0 警告 0 错误；LogicTests `Skin Changer logic policy tests passed.`；完整 RuntimeTests 116 行 `EXIT=0`。
- 部署：两处 mod 目录同步（旧文件 `*.disabled_20261122n`）。
## 1.0.38.10（2026-11-22，内测）
魄罗（奥斯提）可以单独换形态了：随从下拉里多出「魄罗 · 原皮 / 魄罗 · 女仆」两项，与角色的原皮/女仆互不影响。
- 背景：作者的随从形态是绑在角色变体上的（`CharacterId(pet)` 直接读同一个 bool），玩家没法单挑魄罗形态。
- 做法：`Core/PoroVariantBridge.cs` 按能力形状认提供者（程序集里有 `static Resource Data(string)` + `static bool IsCompanion(Creature)`），把随从形态单独存进 `CompanionProviderVariantId`；`Creature.CreateVisuals` 收尾时按选择重设随从那套骨骼数据（走作者自己的工厂），换完从头播 `idle_loop`。
- 只有主人分组当前挂着这类提供者时才出现这两项；选「游戏默认」或改选别的随从皮肤会把单独形态清掉，交回给提供者按角色变体决定。
- 改动点：`Core/SkinConfig.cs`、`Core/SkinService.cs`（`ApplyCompanionSelection` 增分支与复位）、`Ui/OstySkinChoices.cs`、`Ui/ContextualSkinControls.cs`、`Ui/CharacterAppearanceScreen.cs`、`Core/PoroVariantBridge.cs`（新）。
- 门禁：Release 3,767,296 B / `F08996E6BC34FCCE`，0 警告 0 错误；LogicTests `Skin Changer logic policy tests passed.`；完整 RuntimeTests 116 行 `EXIT=0`。
- 部署：两处 mod 目录同步 dll 与 `SkinChanger.json`（旧文件 `*.disabled_20261122m`）。
## 1.0.38.9（2026-11-22，内测）
局内面板也跟上变体措辞：以前只有选人界面显示「原皮 / 女仆」，局内皮肤下拉仍是「· 1 / · 2」。
- 做法：`Ui/ContextualSkinControls.cs` 的 `ApplyProviderVariantLabels` 改为 `internal`，由 `Ui/CharacterAppearanceScreen.cs:794 PopulateSkinDropdown()` 在填完选项后调用（`this as Control`）——两条面板共用同一份取词与缓存逻辑，不再各写一套。
- 局内没有作者的菜单，所以直接吃 `user://skin_changer_variant_labels.txt` 里记下的词；缓存里没有时仍按编号并挂一帧重试。
- 门禁：Release 3,760,128 B / `C01D5E65B5FD2B0D`，0 警告 0 错误；LogicTests `Skin Changer logic policy tests passed.`；完整 RuntimeTests 116 行 `EXIT=0`。
- 部署：两处 mod 目录同步 dll 与 `SkinChanger.json`（旧文件 `*.disabled_20261122l`）。
## 1.0.38.8（2026-11-22，内测）
变体标签又修两处：不再出现「小红帽 · 战士外观 · 小红帽 · 原皮」的重复前缀，换到别的皮肤后也不会退回「· 1 / · 2」。
- 取词：作者菜单每项写的是完整皮肤名（「小红帽 · 原皮」），我们只要最后一个词，拼成「小红帽 · 战士外观 · 原皮」（`VariantWord`）。
- 记住：作者菜单只在自己的皮肤被选中时存在，所以读到的两项文本按「提供者 + 语言」写进 `user://skin_changer_variant_labels.txt`，下次进游戏、或切到别的皮肤再切回来，仍然是「原皮 / 女仆」，不用再等它把菜单建出来。
- 门禁：Release 3,760,128 B / `1D6EDBC1965FAA52`，0 警告 0 错误；LogicTests `Skin Changer logic policy tests passed.`；完整 RuntimeTests 116 行 `EXIT=0`。
- 部署：两处 mod 目录同步 dll 与 `SkinChanger.json`（旧文件 `*.disabled_20261122k`）。
## 1.0.38.7（2026-11-22，内测）
变体标签跟随提供者自己的措辞：原来的「小红帽 · 战士外观 · 1 / · 2」是编号占位，现在与作者面板上的「原皮 / 女仆」一字不差（骨妹那边同理）。
- 做法（`Ui/ContextualSkinControls.cs`）：`Populate` 填完角色下拉后调 `ApplyProviderVariantLabels`，按提供者 id 找到它自己的 `*Options` 面板里的两项 `OptionButton`，把两项文本读出来贴到我们的同名选项上；标签不再硬编码，作者换语言我们跟着变。
- 时序：作者的菜单是它自己的选角钩子建的，可能晚于我们的重建，所以读不到时挂一帧后重试一次（`sts2_skin_variant_label_retry` 防重入），避免冷启动停在编号上。
- 背景复核（本机日志）：`已按提供者声明的背景场景替换选角背景` 每次都执行，`[选角背景]` 显示 `NECROBINDER_bg[Control] 子=1`，而那唯一的子节点就是它场景里的 `ColorRect`；全文 `Decorate`/`RedHoodPortrait` 命中 0 次 → 它的立绘注入器在我们的挂载模式下没有运行，所以背景只能是一块深色底。
- 门禁：Release 3,759,104 B / `8863D5DB5B922A4B`，0 警告 0 错误；LogicTests `Skin Changer logic policy tests passed.`；完整 RuntimeTests 116 行 `EXIT=0`。
- 部署：两处 mod 目录同步 dll 与 `SkinChanger.json`（旧文件 `*.disabled_20261122j`）。

## 1.0.38.6（2026-11-22，内测）
小红帽两包把自己的一套外观做成「原皮 / 女仆」两个变体，开关是提供者自己的静态 bool（`RedHoodNecrobinder.Mod.<Maid>`），切换入口是它自己的 `SetAppearance(bool maid, bool effects, bool audio, bool save)`。我们原来识别不了它，所以角色下拉里只有一项。
- 识别：`Catalog/ManualCharacterVariantScanner.cs` 新增「静态 bool + 带 bool 首参的静态执行器」通道。判定链条是：bool 字段有自己的 `set_*`（字段由 `stsfld` 写入）、某个静态方法首参是 `bool` 且内部以 `ldarg.0; call set_*` 写入该字段、并且这个方法能从提供者自己的 `OptionButton.ItemSelected` 回调（直接或经一层本地函数）到达。`ManualCharacterState` 增加 `AppliesArgument` 标记。IL 取证：`set_Maid` 体只有 `ldarg.0; stsfld <Maid>k__BackingField; ret`；`SetAppearance` 体里紧跟 `ldarg.0` 调 `set_Maid`，并 `call ReleaseCombatEffects/PreloadCombatEffects/UpdatePortrait/RefreshTextures`；其下拉回调是 `<>c__DisplayClass52_0.<AddOptions>g__Apply|0`。
- 应用：`Core/ManualCharacterVariantBridge.cs` 对这类提供者不再只写标志位，而是调它自己的执行器（`InvokeApplier`）——其余参数保持提供者当前值（`effects`/`audio` 读活字段，`save` 传 `false`，不覆盖作者存档），这样它内部的骨架切换、立绘重建、贴图重刷都会照常发生。
- 双向同步：`BindScreen` 现在把执行器本身挂 Postfix，作者自己点下拉时我们跟着改选中项；我们下拉切换时走执行器。
- 背景：1.0.38.5 的替换确实执行了（日志 `已按提供者声明的背景场景替换选角背景` 16 次，`[选角背景]` 里看到 `NECROBINDER_bg[Control] 子=1`），但提供者的 `portraits/selection.tscn` 本体只是一块全屏深色 `ColorRect`，真正的立绘靠它自己 `Decorate` 往场景里注入 `RedHoodPortrait`；日志里该节点没有出现，说明注入环节没跑。
- 门禁：Release 3,757,056 B / `E624C07DAEBF28EF`，0 警告 0 错误；LogicTests `Skin Changer logic policy tests passed.`；完整 RuntimeTests 116 行 `EXIT=0` / `Workshop policy tests passed.`；受保护四项全 `EXIT=0`。
- 部署：两处 mod 目录同步 dll 与 `SkinChanger.json`（旧文件 `*.disabled_20261122i`），回读 3,757,056 B / `E624C07DAEBF28EF` / 内测 1.0.38.6。
- 已知：`[DEBUG-rh1]` 诊断行仍保留，等背景确认后再删。

## 1.0.38.5（2026-11-22，内测）
1.0.38.4 仍然没换背景，日志给了答案：整包分支也没进去，真正跑的是通用资源分支，而那里 `resources[规范路径]` **永远能解析出游戏原版场景**（`scene != null`），所以「scene == null 才补」的判断从根上就不会成立，背景每次都被原版场景替换回去。
- 改法（`Ui/ContextualSkinControls.cs` 通用分支）：先调 `TryResolveProviderDeclaredBackground`（读活的 `character.CharacterSelectBg`，不是规范路径且能加载就用提供者的场景），命中就替换并打 `已按提供者声明的背景场景替换选角背景：<路径>`；不命中才走原来的规范路径替换，并且把「规范路径取不到场景就什么都不换」的语义保留在取到场景的分支里。
- 诊断：临时加了 `[DEBUG-rh1] 选角背景来源：角色=… 声明=… 规范=… 相同=…`，用来确认提供者 getter 到底返回什么（下一个版本删除）。
- 门禁：Release 3,751,424 B / `AB535F6C20424ED8`，0 警告 0 错误；LogicTests 通过；完整 RuntimeTests 116 行 `EXIT=0`；受保护四项全 `EXIT=0`。
- 部署：两处 mod 目录（旧文件 `*.disabled_20261122h`），回读 3,751,424 B / `AB535F6C20424ED8` / 内测 1.0.38.5。
## 1.0.38.4（2026-11-22，内测）
修「1.0.38.3 说修好但背景其实没变」：上一版把修法接在了通用资源分支的空分支上，而这两个整包实际走的是 `GetSelectedFullRuntimeProvider(...) != null` 的整包运行时分支，`RebuildMountedFullRuntimeCharacterDisplay` 跑完就 `return`，永远到不了那段代码（日志里「已按提供者声明的背景场景替换」一次都没打出来，就是证据）。
- 改法（`Ui/ContextualSkinControls.cs`）：整包分支里 `ReplaceCharacterBackground(screen, character, scene, resources)` 之前先试 `TryResolveProviderDeclaredBackground(character, scenePath, ...)` —— 读活的 `character.CharacterSelectBg`，若它不是规范路径且能加载成场景，就用提供者自己的场景（`TakeOverCharacterSelectSceneCache` + 无隔离资源的 `ReplaceCharacterBackground`），日志 `已按提供者声明的背景场景替换选角背景：<路径>`；否则保持原来的规范路径替换。同一判断也接进了 `ReapplySelectedBackground`（Blitz/Dread 界面重写背景容器时用），原来是「规范路径取不到就 return」。加载/兜底逻辑抽成 `TryResolveProviderDeclaredBackground`，三条路径共用一份。
- 门禁：`Release` 3,750,912 B / `15FF8FE05B53C489`、`ReleaseBeta` 3,955,200 B / `E6057BC2B34BE4C8`，双引用 0 警告 0 错误；LogicTests `Skin Changer logic policy tests passed.`；完整 RuntimeTests 116 行 `EXIT=0` / `Workshop policy tests passed.`；受保护四项全部 `EXIT=0`。
- 部署：两处 mod 目录同步 dll 与 `SkinChanger.json`（旧文件 `*.disabled_20261122g`），回读 3,750,912 B / `15FF8FE05B53C489` / 内测版本 1.0.38.4。
- 未实机、未发工坊、未 push。
## 1.0.38.3（2026-11-22，内测）
修两处「小红帽」两个整包外观 Mod（`RedHoodIronclad` / `RedHoodNecrobinder`）的联动问题：选人界面背景不跟着换、奥斯提预览框画不出他们的魄罗。
- 背景：他们的背景不是规范资源，而是 DLL 补丁 `CharacterModel.CharacterSelectBg` getter 返回自己命名空间的 `res://<包名>/portraits/selection.tscn`。游戏只在进入选人界面时按 getter 实例化一次背景，之后换皮肤不会重跑；而我们的选角重建走的是通用分支，只读规范路径 `screens/char_select/char_select_bg_<角色>.tscn`，`scene == null` 时落进原来的空分支 **什么都不做**，界面就一直挂着游戏原版背景（日志 12 行 `[选角背景]` 全是 `IRONCLAD_bg 可见=True`，对方的 `selection.tscn` 全程只出现一次 `Asset not cached`）。
- 背景修法（`Ui/ContextualSkinControls.cs`）：把空分支改为调用新增的 `ReplaceProviderDeclaredBackground(screen, character, canonicalScenePath)` —— 读活的 `character.CharacterSelectBg`，与规范路径相同则返回，否则用 `CacheMode.IgnoreDeep` 加载（绕开游戏 AssetCache 里那条「Asset previously failed to load」记录）、`TakeOverCharacterSelectSceneCache`、再 `ReplaceCharacterBackground(screen, character, scene)`（不传隔离资源，因为提供者场景的贴图/骨骼都在它自己命名空间下）；日志 `已按提供者声明的背景场景替换选角背景：<路径>`。
- 奥斯提预览：他们的魄罗根本不是皮肤资源，而是 `Creature.CreateVisuals` 的 Prefix 里现场 `new NCreatureVisuals { Name = "Poro" }`，骨骼由包内 `scripts/spine_factory.gd` 的 `data_for("redhood_bot01")` 拼出来（`ClassDB.instantiate("SpineSkeletonDataResource")` + `.spine-json` + `.atlas`）。所以随从分组里不会有他们的选项，预览框只能画回原版奥斯提，和战斗里看到的不是同一只。
- 奥斯提修法（`Ui/OstyModelPreviewControls.cs`）：`LoadSkeletonForCurrentSelection` 先走新增的 `TryCreateProviderCompanionSkeleton` —— 拿主人分组（`SkinCatalog.CompanionOwnerGroup`）当前选中的包，若它自己带 `scripts/spine_factory.gd`（`ProviderShipsFile` 判定，只认包内文件），就用 `spine42/` 下名字带 `bot`/`pet`/`poro`/随从 id 的目录（按名字长度优先取基础版，排除 `redhood`/`redhood_maid` 两个主角目录）逐个调 `data_for(id)`，第一个能解析出骨架的交给预览复用；任何一步不成立就回退原版骨架。只影响预览显示，战斗内换装仍由提供者自己的补丁负责。
- 取舍：用户选的是「直接认他们的 `spine_factory.gd` 约定」而不是新增声明文件，代价是这条路对别家写法不通用；将来若出现第二种工厂写法，再抽成声明式契约。
- 门禁：`Release` 3,750,400 B / `491769A06CFCEBF1`、`ReleaseBeta` 3,954,688 B / `1053D438215C7896`，双引用 0 警告 0 错误；LogicTests 末行 `Skin Changer logic policy tests passed.`；完整无参数 RuntimeTests 116 行 / `EXIT=0` / 末行 `Workshop policy tests passed.`；受保护四项（runtime-safety / protected-boundaries / preview-binding / crusader-hooks）全部 0。
- 部署：Release 产物写入桌面与游戏两处 mod 目录（旧文件改名 `*.disabled_20261122f`），两处回读 3,750,400 B / `491769A06CFCEBF1` / v1.0.38.3。
- 未实机验证、未发工坊、未 push。## 1.0.38.1（2026-11-22，内测）
兼容两个「自绘 3D 角色」的整包外观 Mod：小红帽 · 战士外观（工坊 `3841824454`，`RedHoodIronclad`）与小红帽与魄罗 · 亡灵契约师外观（工坊 `3841828104`，`RedHoodNecrobinder`）。之前这两个包在皮肤切换器里连选项都没有。
- 现象与日志：`godot.log` 里两个包都被正常扫描、加载并出现在 Mod 清单，但切换器只打印「未按皮肤接管 …：其 142（144）项资源中没有可呈现的皮肤资源，但 DLL 会补丁外观入口；按皮肤隔离会让整个包失效。已交回游戏原加载器」。
- 根因：这两个包不覆盖任何游戏规范资源，而是自带 `res://<包名>/actor.tscn` + 网格动画（`data/*.meshbin.zst`）+ 自定义 shader，由 Harmony 补丁接管 `CharacterModel.CreateVisuals` 现场实例化角色，替换哪个角色写在 DLL 的静态字段里（`CharacterKey = "ironclad"` / `"necrobinder"`）。检测链路本有「整包运行时外观」（`AddDirectCharacterRuntimeProviderOptions` + `DirectCharacterRuntimeTargetScanner`）这条路，但两处口径都不认它：① `Core/DirectCharacterRuntimeTargetPolicy.IsTargetCharacterField` 只认 `CharacterId`/`CharacterEntry`/`TargetCharacter*`/`SkinCharacter*`，`CharacterKey` 不命中；② `SkinCatalog.ProbeSkinProviders` 在资源数 ≥ `SubstantialPackResourceCount`(24) 时先把整包交回游戏原加载器，根本走不到加选项那一步。
- 修法（`Catalog/SkinCatalog.cs`、`Core/DirectCharacterRuntimeTargetPolicy.cs`）：把资源数那条改为「除非静态能确认它替换的是哪个角色，否则照旧交回」；新增 `DeclaresDirectCharacterRuntimeTarget(mod, knownCharacterGroupIds)` 作为该判定（只读程序集元数据，从不加载执行，要求 `ReplacesCharacterVisualsAtRuntime` 且 `DirectCharacterRuntimeTargetScanner.Scan` 有结果），并在 `ProbeSkinProviders` 里按 `BuildGroups` 的口径算出 `knownCharacterGroupIds`；`IsTargetCharacterField` 放宽为「名字含 character 即候选」，但明确排除带 `default`/`original`/`fallback` 的兼容字段（否则完整皮肤会串进另一个角色的列表，旧用例正是这么要求的）。
- 取证：`C:\sts2ctl\rhscan2\`（编译 `DirectCharacterRuntimeTargetScanner.cs` + `DirectCharacterRuntimeTargetPolicy.cs` + `SkinPackagePaths.cs` 源码）对一个真实包目录跑 `Scan`：`3841824454 -> [ironclad]`、`3841828104 -> [necrobinder]`。
- 测试：新增 `tests/STS2SkinChanger.LogicTests/DirectCharacterRuntimeTargetPolicyTests.cs`（`CharacterKey` 命中、旧写法仍命中、`Id`/`Prefix`/`SettingsPath`/null 不命中、未知 id 不生成、`DefaultCharacterId` 不串角色），在 `Program.cs` 的 `MonsterRuntimePresentationPolicyTests.Run();` 之后注册。
- 门禁：`Release` 3,747,840 B / SHA256 `44A3B524AF339632…`、`ReleaseBeta` 3,951,616 B / `746E51859BD30A5A…`，双引用 0 警告 0 错误；LogicTests 末行 `Skin Changer logic policy tests passed.`；完整无参数 RuntimeTests 116 行 / `EXIT=0` / 末行 `Workshop policy tests passed.`；受保护四项全部 0。
- 部署：Release 产物（3,747,840 B、FileVersion 1.0.38.1、SHA256 `44A3B524AF339632…`）写入桌面与游戏两处 mod 目录，旧文件改名 `*.disabled_20261122d`；两处回读一致。**坑**：`dotnet build tests/STS2SkinChanger.RuntimeTests -c Release -p:GameAssemblyDir=<游戏目录>` 会顺带重编产品项目，把 `bin\Release\Gurio.SkinChanger.dll` 覆盖成「测试版引用」产物（同大小、不同哈希），跑完测试必须用正式版引用重编一次再部署。
- 未实机验证、未发工坊、未 push。
## 1.0.38.0（2026-11-22，已发布工坊）
- 首次正式上传：按规矩把公开版本升到 `1.0.38`、内测升到 `1.0.38.0`（csproj 四字段、`Entry.InternalTestVersion`、`SkinChanger.json`、`workshop/workshop.json` 同步），生产包用**正式版引用** `C:\sts2refs\stable`（已换成 v0.111.1 的 13 个程序集）产出的 Release 构建，不再用 ReleaseBeta 产物上台。
- 内容 = 1.0.37.4 的全部修复（图鉴「切换 / 其他图鉴」入口不再消失、对局清理不再让别人手里的卡图失效、卡牌管线第三方异常隔离、加载顺序风险提示）+ 合并进来的维护者修复。
- 门禁：`Release` 3,747,328 B / SHA256 `1CCCA4673CBC2A71`、`ReleaseBeta` 3,951,104 B / `3B9B0ABE5ABF2017`，双引用均 0 警告 0 错误；LogicTests 末行 `Skin Changer logic policy tests passed.`；完整无参数 RuntimeTests 116 行、`EXIT=0`、末行 `Workshop policy tests passed.`；受保护四项（runtime-safety / protected-boundaries / preview-binding / crusader-hooks）全部 0。`--test-protected-characters` 未跑——本机无贞德真实包（脚本必填 `-JoanSfwRoot`/`-JoanWearRoot`）。
- 部署：Release 产物（3,747,328 B、FileVersion 1.0.38.0、SHA256 `7914BB81E929BAE9`）与 `SkinChanger.json` 已写入桌面与游戏两处 mod 目录，旧文件改名 `*.disabled_20261122c`。
- 工坊：`content-only` → `desc-only` → `langs`（14 种语言全 `k_EResultOK`）→ `note-only` 四次 `k_EResultOK`；API 回读 `file_size=3765415`、`time_updated` 2026-11-22 02:52:02、简介 2,345 字（`1.0.38` 出现 2 次、无 `0.107.1` 残留、开源与投稿链接改指向 `STS2-SkinChanger-dev`）。简介的 `[h2]1.0.38[/h2]` 段与更新说明换成 1.0.38 文案，14 种语言各补一句本版修复说明并把「正式版 v0.107.1」更正为「v0.111.1」。
- 未 push 远端。

## 1.0.37.4（2026-11-22，内测）
- 修正式版 v0.111.1「怪物图鉴右上角的『切换 / 其他图鉴』入口消失」：`Core/VakuuVanillaArt.cs` 的 `VakuuVanillaArtPatch` 只在测试版存在目标方法 `Vakuu.ConfigureBackgroundScene`，正式版没有。原先靠 `TargetMethods()` 一个都不产出来「和平跳过」，但 Harmony 在补丁类最终 0 个目标时抛 `ArgumentException / Undefined target method for patch method`，于是 `FeatureRegistry` 按「整套要么全装」把 `ancient` 模块 15 个补丁类整体回滚，`BestiaryEntranceSwitcher` 提供的入口随之消失。
- 修法：补上 `private static bool Prepare() => FindTarget() is not null;`，让 Harmony 在目标缺失时整类跳过（同仓库 `SkinWorkshopService`、`ManagedSkinModLoader` 已有的写法），其余 14 个 ancient 补丁照常安装。
- 取证：用 Harmony 2.4.2 写最小复现，确认「空 TargetMethods + 无 Prepare」必抛该异常、「空 TargetMethods + Prepare=false」不抛且整类跳过；用 PE 元数据检查器核对 v0.111.1 与 v0.107.1 的 `sts2.dll`，ancient 的 15 个目标里只有 `Vakuu::ConfigureBackgroundScene` 缺失。
- 验证：双引用 0 警告 0 错误；LogicTests 与完整无参数 RuntimeTests 全绿（末行 `Workshop policy tests passed.`）；已部署两处测试版安装包（3,901,440 B，FileVersion 1.0.37.4）。未实机验证、未发工坊、未 push。

## 1.0.37.3（2026-11-21，内测）
- 合并维护者分支 `merge/1.0.37-fixes-20261121`（`450b92a`，对应 `fix/1.0.36-stability` 的 `6a8a9f6` / 1.0.36.105），四处版本号随之升到 `1.0.37.3`。
- 卡图：卡图运行包只用私有路径、不再写原版路径，原版缺图时回退同卡的 Beta 图（修 RTR 系列「回弹」被全局换图、选「游戏默认」换不回）；先古卡的说明底图与边框按实际游戏包找新旧位置，找不到就不画（修半透明 NOPE 占位）；带 `.cardartpack.json` 的素材包也隔离原 PCK，皮肤包里与本体共享图集同名的文件一律不进全局（修愚者卡面美化 v5.01、CuteFool-Cards 选「游戏默认」仍显示）。
- 新增 Mod 兼容：响木天音选角头像改用它自己包里的图（不再被贞德包改写，并删掉会把贞德原包整包挂全局的旧代码）；NonoFoolSkin 加入独立愚者皮肤名单并补选人界面预览；选中空崎日奈时只拦它改卡牌原版图路径的那一个补丁。
- 其他：正式版商人房间路径按实际游戏包里存在的场景查找（不再写死测试版拆分的场景）；卡牌图鉴左下角「皮肤优先级 / 有皮肤卡牌」挪到左侧栏搜索框上方，不再被返回箭头挡住；独立召唤 Mod 接管骨手时不再误报「应用角色外观失败：OSTY…」，其余「已保存、下次生效」改成正常提示（15 种语言）。
- 删除已无引用的 `Core/CanonicalResourceOwnershipTracker.cs`；测试夹具不再写死某台机器的绝对路径：真实 PCK 先认环境变量 `STS2_OFFICIAL_PCK` / `STS2_BETA_PCK`，再按 Steam 库探测（含 `libraryfolders.vdf`），并用包内是否拆出 `standard_merchant_room.tscn` 判定正式版/测试版。
- 验证：正式版 `C:\sts2refs\stable` 与测试版 `D:\steam\steamapps\common\Slay the Spire 2` 双引用均 0 警告 0 错误；LogicTests 与完整无参数 RuntimeTests 全绿（末行 `Workshop policy tests passed.`）。已部署两处测试版安装包（3,901,440 B）。已发布工坊公开版 `1.0.37`（2026-11-21 03:26，包 3,919,527 B），简介与更新说明同步为 1.0.37.3。未 push 远端。
## 1.0.37.2（2026-11-20，已发布工坊）
- 合并维护者分支 `fix/1.0.36-stability` 后两轮（`b3dc0da` 1.0.36.103、`a1f2a99` 1.0.36.104）：商人热切换按 MouseFilter 判定、战损档点选通用化、狐猎 `SILK_bg` 背景、奥契丝文本与奥斯提站位；联机战斗建模失败时降级原版不再抛异常；久留美卡面；卡图匹配谓词统一且不跨卡池；卡面 LRU 只负缓存真失败。
- 双端引用构建 0 警告 0 错误；LogicTests 与完整无参数 RuntimeTests 全绿（末行 `Workshop policy tests passed.`）；部署到两处测试版安装包。
- 已发布工坊公开版 `1.0.37`（2026-11-20 02:07，包 3,899,559 B），14 种语言简介同步到 1.0.37。
## 1.0.37.0（2026-11-19，内测）
- 合并维护者分支 `fix/1.0.36-stability`（`e23097a`）：完整视觉包挂载后保留路径归属，CZN 等大包不再每次切换重写 155–195 MB；隔离卡图按会话缓存并显式释放，修复领卡牌奖励崩溃；Spine 贴图页预检，铁甲恶魔等缺页图集退回原版；正式版联机大厅补丁不再绑定 `isRotatingDread` 参数名。
- 缓存总量上限 16 GB 与写包前空间检查，被拒时游戏内提示（15 语言）；同 ID 同名程序集复用；奥契丝修复包回调按玩家选择限制（未整包禁用）；遗物图跟随皮肤包选择；卡池未识别的 Mod 卡保留原图。
- 新功能：皮肤包管理新增「把怪物设置应用到所有英雄」。
- 合并维护者后续修复（`938899e`）：未选中 Fool_Waifu 时拦下它自恢复的补丁，修其他愚者皮肤头像串包与商店 Hilde 缩小；角色专属先古对话随皮肤选择；商人热切换改为入树后重放一次，修切换后点不动；纯商人包不再改写玩家商店形象；恐惧 / 极速模式选人背景重做；新增 AncientWaifus 遗物、时间线与触摸立绘支持。
- 双端引用构建 0 警告 0 错误；LogicTests 与完整 RuntimeTests 全绿，双端 SHA-256 一致；未做实机验证，未上传工坊。
## 1.0.36.2（2026-11-18，内测）

- 恢复全部假商人背景提供者收录；支持帐篷场景和独立图片，按来源隔离加载。
- 当前 RegentEventArt 不含假商人素材，后续提供标准资源会自动收录。双端及保护回归通过，已发布工坊（只换内容，标题与说明未动）。

## 1.0.36.1（2026-11-18，内测）

- 修复事件图鉴及局内事件图片继续读取前一皮肤缓存；原版和两个事件包分别读取独立图片与文本。
- 实际包重复切换、双端同 DLL 及事件专项通过；未上传工坊。

## 1.0.36（2026-11-17，已发布工坊）

- 汇总 1.0.35.1–1.0.35.2：生物图鉴新增奥斯提、异鸟成鸟、瓦皮；奥斯提共用皮肤选择及动作预览；补齐成鸟官方全屏攻击、拖尾、原声和退出清理。
- 公开 1.0.36 / 内部 1.0.36.0；同 DLL 双端、生物和原生攻击专项通过，15 语言工坊回读成功。
- 用户确认后发布；新增项目工作记录、发布记录及包含 67 份历史 ISSUE 索引的踩坑/排查注意事项。

## 1.0.35.2（内测）

- 补齐异鸟成鸟攻击中的官方全屏俯冲与拖尾场景，按原生起飞后 0.6 秒的时序播放音效与 attack_overlay，保留身体落地动作。
- 预览隔离战斗工厂；重复点击、切换条目、关闭和动画结束均清理特效与计时器。
- 同 DLL 双端、生物图鉴及原生攻击时序/实际特效资源专项通过；未做实机渲染验证。

## 1.0.35.1（内测）

- 其它图鉴的生物分类新增奥斯提、异鸟成鸟、瓦皮；旧分支缺少的生物自动隐藏。
- 奥斯提与选人界面共用皮肤选项和保存状态，复用独立展示工厂/场景/骨架预览，增加动作按钮与变更同步。
- 成鸟使用原生羽毛/眼睛组合；动作按钮按实际动画显示，兼容帧动画并隔离循环设置；新动作文字支持 15 语言。
- 同 DLL 双端、生物真实资源、逻辑与十字军/贞德保护回归通过；未进行游戏内渲染验证。

## 1.0.35（2026-11-17，已发布工坊）

- 汇总 1.0.34.1–1.0.34.4：局内切换、极速弩手点击切换、三模式背景/头像、鸡煲背景、三种商人场景与极速商人图鉴，以及未点击角色头像刷新。
- 公开版本 1.0.35，内部版本 1.0.35.0；正式版/测试版共用同一生产 DLL，双端及专项离线检查通过。
- 原工坊条目已更新，15 语言回读核验完成；补充根目录项目工作记录和发布记录。

## 1.0.34.4（内测）

- 修复未点击角色的选人头像仍显示原版：按各角色保存的皮肤读取代码提供的头像，不依赖当前聚焦角色的运行时激活。
- 统一处理头像 getter 与按钮 Init 呈现合同，同步普通/高亮两层，保留锁定和资源皮肤优先级；覆盖标准、极速、恐惧共用入口。
- 两份实际愚者 DLL 专项、同 DLL 双端、CZN/三模式与十字军/贞德完整离线回归通过；未做游戏内画面验证。

## 1.0.34.3（内测）

- 补齐鸡煲娘化在极速/恐惧选角中的作者背景场景，沿用标准模式美术与动画，保留原生模式容器。
- 商人包对应普通、假商人、极速三种场景；新增「商人极速版」图鉴入口与 15 语言标题。未制作的家族以不激活错误代码的原版回退选项呈现。
- 接入更新版 Merchant2CuteII 入树前极速骨架替换，归属其私有极速资源；旧 B 改版缺少极速合同则使用完整原版场景。
- 极速热切换保留原商品模型与剩余选择次数，重绑六个标记及原生购买事件；场景/按钮预检和回滚避免错误替换后丢失商店。图鉴隔离前进按钮的局内订阅与清理。
- 同 DLL 双端、两份真实商人包、旧鸡煲、CZN/三模式与受保护角色离线回归通过；未做实机画面验证。

## 1.0.34.2（内测）

- 统一标准、极速、恐惧的选角呈现回调识别与重放，避免新模式的作者背景在重建后退回原版。
- 接入 CznCore 原生 ModeSelectionBackground，按当前选中皮肤重放希尔德等角色背景与设置菜单；补齐愚者单图皮肤的新模式大背景。
- 头像刷新尊重代码皮肤的原生 getter，跳过无皮肤组角色的覆盖层查找，单个角色失败不再中断整列，并同步普通/高亮头像层。
- 同一 DLL 双端、实际 Waifu/单图/CznCore 合同、多角色模式派发、三种愚者包、弩手与受保护角色回归通过；未实机验证最终画面。

## 1.0.34.1（内测）

- 修复局内外观面板枚举目标与商人切换/回滚时，对测试版抽象 MerchantButton 属性发出非虚调用引起的 Bad IL format；恢复虚派发，覆盖战斗与商店入口。
- 极速商店重建使用对应 Blitz 原生场景，避免普通按钮写入 NBlitzMerchantButton 字段失败。
- 为 CrossbowFool 愚者弩手战损皮肤接入极速/恐惧选角点击，复用作者点击脚本、穿衣设置与背景布局，不接管标准模式原入口。
- 旧发布 DLL 在新增抽象调用审计中明确失败；修复后同 DLL 双端、实际弩手方法派发与受保护角色回归通过。未控制游戏实机验证。

## 1.0.34（创意工坊正式发布，内部 1.0.34.0）

- 汇总 1.0.33.1–17 的皮肤检测、模型/选人预览、战损背景、商店与 MLM 兼容修复。
- 同一 DLL 通过正式版 v0.107.1 与测试版 v0.113.1 离线回归；加入 Windows 自动崩溃诊断并补记 godot.log。
- 同步 15 种语言说明与版本，保留主图和 12 张附加预览图。

## 1.0.33.17（内测）

- 内置自动崩溃诊断：Windows 随 Mod 自动启动隐藏监视器，无需手动开启外部程序；异常退出后将退出码、系统事件、托管异常及可用转储路径追加到本次游戏日志。
- 区分疑似卡死、正常退出和既有退出看门狗收尾超时；支持日志轮换后的原文件追加、被锁日志下次启动补记、小型卡死转储及历史数量限制。
- 真实测试进程、原生日志文件 ID/轮换/锁定、MDMP 转储、双端同 DLL 和受保护角色回归通过；未操作游戏实机崩溃。

## 1.0.33.16（内测）

- 补齐正式版 v0.107.1 与测试版 v0.113.1 的同一 DLL 兼容：模型身体、预览测试局、事件文本、动画调用与 MLM 程序集枚举按运行时 API 适配。
- 瓦库新增回调按能力挂接；没有愚者的正式版不接管测试版专属愚者皮肤。
- 新增同产物双端构建/ABI/预览/商店/保护回归脚本，SHA-256 一致通过。未控制游戏实机测试。

## 1.0.33.15（内测）

- 修复奶蛙沿用原版图集时仍取得原版纹理，导致新骨架呈现原皮拉伸的问题；图集页优先解析当前皮肤的同路径资源。
- 修复愚者单图皮肤预览原版身体叠影，将替换/隐藏步骤移至模型 Ready 与呈现初始化完成后。
- 真实战斗/菜单贴图字节及默认恢复、预览调用时序和受保护角色回归通过；未实机验证画面。

## 1.0.33.14（内测）

- 新增 Fool — Waifu Mod、奶蛙 Naiwa、愚者单图皮肤的独立运行时识别，覆盖私有 PCK、.assets 资源包和 DLL 内嵌图片三种打包方式。
- 三包按愚者当前选择互斥激活，奶蛙资源挂载交给切换器，单图皮肤补齐菜单小模型待机/眨眼入口。
- 三个真实包、鸡煲兼容及受保护角色回归通过；未实机验证最终画面。

## 1.0.33.13（内测）

- 补齐鸡煲娘化的选人小模型预览：加载作者模型和待机动画，隐藏原版身体，避免执行战斗 Ready 生命周期。
- 真实 DLL 合同、预览接入边界与受保护皮肤回归通过；未实机验证画面。

## 1.0.33.12（内测）

- 修复鸡煲娘化 DefectSkinMod 在新版游戏中只有头像生效的问题：补做被旧参数补丁中断的模型/背景预载，并在选中时重放原背景回调。
- 真实 DLL 合同、商店生命周期及受保护角色回归通过；未实机验证画面。

## 1.0.33.11（内测）

- 修复含第三方角色的联机队伍进入商店时，切换器替代创建流程可能将 Node2D 强制转换为 NMerchantCharacter 的问题；混合队伍交回原生和角色作者流程，外观刷新同步避让。
- 自定义角色边界、商店生命周期及受保护角色测试通过；未复现玩家完整联机环境。

## 1.0.33.10（内测）

- 兼容狐猎血量换装 1.0.98 的选角背景点击入口：绕过旧版 SelectCharacter 参数失配，重用作者七档背景逻辑。
- 真实 DLL 调用与受保护角色回归通过；未运行游戏验证画面。

## 1.0.33.9（内测）

- 修复 CznStyleUI 3.1.4 被误识别为卡图皮肤、原始 DLL/PCK 无法正常加载的问题；同名副本也适用。
- 真实包目录回归与受保护角色检查通过；未运行游戏验证界面。

## 2026-11-17

### 1.0.33.8 —— MLM 强化排序提示与一键整理修复

- 排序错误正文直接强调正常使用必须将切换器放到 MLM 正下方第 2 位，不再埋在通用技术信息里。
- 修复忽略优先级只改内存、重启后失效的问题；通过 MLM 保存自己的标记，并在原生一键整理后校验和定位第 2 位。
- 真实 MLM 的旧行为负对照、保存重载、正文/按钮挂接、依赖及禁用边界和保护回归通过，未实机验证。详见修改件 docs/issues/ISSUE_2026-11-17_mlm_priority_persistence_and_feedback.md。

## 2026-11-17

### 1.0.33.7 —— MLM 内提前拦截错误排序并支持一键整理

- 清单声明最先加载，MLM 原生一键整理将切换器提前到本体之后。
- 加载到切换器时先检查前置皮肤及已隔离框架；错误顺序交给 MLM 自身加载错误界面，明确提示一键整理、置于第 2 位及重启。
- 不更改其他模组偏好；真实 MLM 原生排序/错误识别、原上下文专项及保护回归通过，未实机验证。详见修改件 docs/issues/ISSUE_2026-11-17_mlm_early_load_order_guard.md。

## 2026-11-17

### 1.0.33.6 —— 新版 ModLaunchManager 共享框架兼容

- 修复 MLM 将共享框架隔离到可卸载上下文后，皮肤设置注册失败及启动类型扫描中断的问题。
- 在框架实际加载前协调游戏上下文决策，覆盖预缓存/冷启动计划；保留 MLM 加载、重启移除及其他模组隔离行为。
- 实际 MLM DLL、CLR 负/正对照和保护回归通过，未实机验证；详见修改件 docs/issues/ISSUE_2026-11-17_mlm_collectible_framework_context.md。

## 2026-11-17

### 1.0.33.5 —— 极速/恐惧选人界面接入皮肤控件

- 三种官方选人界面共用皮肤下拉、包/合并、角色模型及骨妹专属奥斯提预览、头像和选择加载流程。
- 新模式联机大厅及开局应用同步；恐惧补充外观控件容器，读取原生子视口背景并保留灰度材质和模式规则。
- 真实三种界面入口专项、十字军/贞德及商人/瓦库保护回归通过；未实机验证布局，作者写死标准界面的专属面板仍需作者支持。详见修改件 docs/issues/ISSUE_2026-11-17_blitz_dread_character_select.md。

## 2026-11-17

### 1.0.33.4 —— 修复私有涅奥商人选中后仍显示原版

- 兼容作者按原始骨架路径查找商人的逻辑，使身体和手部的隔离资源可被正确识别，保留原有缓存隔离。
- 修复新版 Standard/Blitz 商店图鉴预览仍运行派生游戏初始化而报空引用的问题；真实商店初始化保持。
- 真实 DLL 匹配器、资源置换、两种房间预览门控及保护回归通过，未实机验证；详见修改件 docs/issues/ISSUE_2026-11-17_private_merchant_alias_identity.md。

## 2026-11-17

### 1.0.33.3 —— 修复一代涅奥替换商人漏识别

- 支持依靠商店房间回调创建私有 Spine 模型的商人包，雪霁改一代涅奥替换商人现归入商人皮肤。
- 保留作者身体、手和交互资源，补齐预览及局内切换的选中房间回调，不扩大其他内容包接管范围。
- 真实 DLL/PCK、商人生命周期、十字军/贞德与瓦库回归通过；未实机验证。详见修改件 docs/issues/ISSUE_2026-11-17_private_neow_merchant_discovery.md。

## 2026-11-17

### 1.0.33.2 —— 瓦库默认原图与默认彩蛋预览

- 修复其他图鉴瓦库官方预览空白，游戏默认明确显示原图，新增瓦库专属 ◈游戏默认彩蛋，沿用黄色默认样式并同步 15 语言。
- 选择保存及显式局内选择生效，跟随分类维持原生行为；内置彩蛋不进入自动优先级，外部散图修复与进度逻辑保持。
- 实际 PCK、选择/本地化及既有专项通过；未实机验证，详见修改件 docs/issues/ISSUE_2026-11-17_vakuu_vanilla_easter_egg_preview.md。

## 2026-11-16

### 1.0.33.1 —— 贞德三档战损维持所选变体配色

- 修复作者启动仅登记首档调色页后，第二/三档战损显示原色的问题；保护模块按所选包补齐缺页并继承当前调色权重，保持作者后续变体更新。
- 已有页复用，失败不发布半成品；保持无战损包能力、十字军动作和资源/退出保护。
- 增加真实作者四份权重、三档 24 次循环和各档调色 PNG 资源回归。未实机验证；详见修改件 docs/issues/ISSUE_2026-11-16_joan_missing_damage_stage_palettes.md。

## 2026-11-16

### 1.0.33 —— 创意工坊正式更新（内部 1.0.33.0）

- 将当前 .32.15 修复集合正式发布到原工坊条目 3787302680；公开三段版本与安装包同步，业务代码保持本轮修复结果。
- 汇总角色外观一致性、CZN、十字军/贞德、商店/火堆、卡图、瓦库及加载/缓存改进；更新 15 种语言说明、GitHub 链接和中英文更新日志。
- Steam 上传成功，15 语言逐一回读核验；三文件五处 SHA-256 一致，保护回归与瓦库专项通过。详见修改件 docs/issues/RELEASE_2026-11-16_workshop_1.0.33.md。

## 2026-11-16

### 1.0.32.15 —— 瓦库散图背景节点与彩蛋兼容

- 采纳玩家提供的补丁方案：先古散图场景保留 Image 显示皮肤，并加入官方 ConfigureBackgroundScene 所需的 TextureRect 空槽。
- 空槽显式隐藏、忽略纹理尺寸与鼠标输入，避免普通/彩蛋官方图覆盖皮肤或阻挡选项；不跳过原生彩蛋与进度逻辑。
- 实际游戏节点合同、新旧 DLL 正负对照和先古卡牌优先级检查通过；未实机验证。详见修改件 docs/issues/ISSUE_2026-11-16_vakuu_external_image_background_contract.md。

## 2026-11-16

### 1.0.32.14 —— 修复小预览抢占背景骨架路径的根因

- 修正 .12 引入的规范路径长期接管回归：新资源接管前保护仍被背景引用的旧资源路径，避免作者调色及战损归属判断读到空字符串。私有别名碰撞和临时恢复同样保护。
- 规范资源所有权统一通过一个入口；维持现有功能与资源预算、开局/退出保护。
- 同一新增回归对 .13 DLL 明确失败、修复版通过 200 次换主；纳入战士保护必跑，真实 13 变体及既有专项通过。未实机验证画面；详见修改件 docs/issues/ISSUE_2026-11-16_live_resource_path_takeover_regression.md。

## 2026-11-16

### 1.0.32.13 —— 贞德变体背景调色与点击战损绑定

- 可战损贞德每次重建后绑定当前包战损骨架并重施调色，持久接收层独占消费一次点击，保留作者开关。
- 三档共用稳定隔离图，移除公共缓存优先读取，防止两包共享路径串用；SFW 无战损、十字军动作及开局/退出保护保持。
- 新增真实两包全部变体战损能力、三档图复用与调色/点击边界回归；未启动游戏核验画面。详见修改件 docs/issues/ISSUE_2026-11-16_joan_variant_background_stage_binding.md。

## 2026-11-16

### 1.0.32.12 —— 角色外观绑定、预览恢复与空闲加载队列

- 显式选择的变体优先于提供者默认场景；角色外观共享有效选择标识，拒收过期结果，选人展示未完整完成则回滚选项。
- 角色预览不再被框架协作隐藏；奥斯提仅骨妹显示。保留拖动/停靠，补充窄屏布局与有界失败重试。
- 完整图按依赖优先隔离加载、同源不可变资源复用；不完整图继续深隔离，保留内存/缓存/退出保护。
- 文件预读分片调度，点击需求可插队，操作时暂停推测任务，鼠标移动不计；原生预加载同样让前台操作优先。保留 Common 超时和退出兜底。
- 真实 13 变体及十字军动作、新预览/队列/缓存归属专项与既有回归；未启动游戏验证渲染与帧耗。详见修改件 docs/issues/ISSUE_2026-11-16_character_binding_idle_loading.md。
## 2026-11-16

### 1.0.32.11 —— 战士皮肤保护、选角内存防护与有界预读

- 十字军/贞德及变体的 12 个兼容模块归拢保护目录，保留接口、原动作及停用标记；增加边界说明和一键真实包回归。
- 修复日志中原生分配/贴图加载失败后继续建立 Spine 的危险路径：解码预算、系统余量检查、失败冷却、停止重复回退，背景建立成功后再替换旧节点。
- 旧资源引用按组数/估算字节淘汰，准备包按键复用并限制会话生成量；离开对局不再删除 Godot 已挂载的联机运行包。
- 增加低开销选角文件预读和暖缓存提示，限制并发/时间/总量，UI 等待超时放行；保留 Common 超时、退出保存与防卡死兜底。
- 节点/依赖遍历、优先级计算、文件读循环增加有界检查。Release 0 警告 0 错误，真实 13 变体、十字军正式出招、安全/退出边界、逻辑/CZN/商店/卡图回归通过；未实机验证原生崩溃消除或帧耗。详见修改件 docs/issues/ISSUE_2026-11-16_postrun_native_memory_and_protected_skins.md。
## 2026-11-16

### 1.0.32.10 —— 补齐 CrusaderSkin 的正式出招钩子

- 修复局内晚加载 CrusaderSkin 只启用选牌前摇、未构造新版自定义战斗/房间订阅模型的问题；通过模型数据库补注册，重复激活保持单份监听。
- 在作者 Player/Creature 适用判断处检查实际玩家当前选择，阻止常驻钩子在切走皮肤后或同角色队友身上继续生效；保留作者动画映射和设置。
- Release 0 警告 0 错误；真实 Crusader DLL 三次补注册、正式 CardPlay/Smite、切走与队友归属检查通过，逻辑、CZN、商店回归通过。未启动游戏核验动作画面。详见修改件 docs/issues/ISSUE_2026-11-16_crusader_missing_combat_hooks.md。
## 2026-11-16

### 1.0.32.9 —— 新商店首次进入按当前皮肤重建商人

- 修复新商店仍实例化旧预加载商人、却套上当前皮肤位姿，导致原版商人缩小并偏到右下角。
- 基类/具体商店 Ready 后一次性完成独立商人外观事务，按房间弱键去重；跳过预览、原版及已离开的房间，保留商品/购买状态，不重跑房间玩法初始化。
- Release 0 警告 0 错误；逻辑、商人生命周期与新增 200 房间去重、CZN 实包及切换生命周期回归通过。未启动游戏验证画面。详见修改件 docs/issues/ISSUE_2026-11-16_initial_shop_cached_merchant.md。
## 2026-11-16

### 1.0.32.8 —— 修复局内角色皮肤被其他 CZN 模型覆盖

- 商店玩家重建明确绑定角色与节点归属，共享框架按 PlayerVisuals 引用解析，避免旧/新节点共存时用兄弟序号误判。
- 在作者事件回调和共享模型写入前双重检查所选角色皮肤，阻止 Hilde 等先行绑定自己的骨架；保留商人 NPC 修复。
- 核对战斗/火堆已有实际玩家归属检查，新增真实事件拒绝与 200 次嵌套归属恢复回归；Release 0 警告 0 错误，逻辑、CZN 实包、商人/切换生命周期、大卡专项通过。
- 作者确认上一版商人已正常；本版未启动游戏验证画面。详见修改件 docs/issues/ISSUE_2026-11-16_character_owner_presentation.md。
## 2026-11-16

### 1.0.32.7 —— 商店角色尺寸与商人首次切换

- 为商店/火堆角色恢复作者可识别的原始场景身份，底层资源继续隔离，避免场景路径检查跳过作者尺寸/姿态流程。
- 所选商人同步激活并在建节点前确保就绪，修复阿塔首次选择先建节点、后初始化的问题。
- 仅保留当前商人行为，移除按 Merchant 名称保留旧包、临时 PatchAll 和固定尺寸坐标纠偏通路；继续事务式替换外观，保留库存和购买状态，不模拟完整 SL。
- 验证：Release 0 警告 0 错误；LogicTests、商店/火堆场景身份与商人生命周期、CZN 实包、连续切换生命周期、大卡回归通过。未启动游戏，实际尺寸与连续商人切换尚未实机确认。详见修改件 docs/issues/ISSUE_2026-11-16_merchant_lifecycle_and_actor_scale.md。
## 2026-11-16

### 1.0.32.6 —— 修复连续换肤中的重复挂载与缓存包生命周期

- 作者确认 1.0.32.5 连续切换稳定原生崩溃；报告退出码 0xC0000005，Meirin 背景和预览完成后再次写出 106.9 MB 覆盖包，缺少原生转储。
- 修复本机同款预览作用域退出时无条件恢复本组、重复提权并挂载覆盖包的逻辑；保留联机不同选择与其他被影响分组的恢复。
- 固定本进程引用的 PCK 路径，禁止运行期裁剪；外部删除后改用新路径，避免旧原生目录项引用同名重建文件。新增挂载开始/完成日志。
- 验证：Release 0 警告 0 错误、LogicTests、500 次实际作用域释放和真实文件裁剪专项、CZN 实包与大卡回归通过。500 次为离线测试，未启动游戏；原生崩溃消除仍待实机确认。详见修改件 docs/issues/ISSUE_2026-11-16_repeated_switch_native_crash.md。
## 2026-11-16

### 1.0.32.5 —— CZN 系列统一兼容与切换加载安全

- 新增识别 Hilde/Heidemarie/Tressa/Chizuru/Meirin 的 CharacterSkinProfile 战斗骨架声明；Tiphera 保留玩法内容加载流程。
- 接入 CznCore 共享选择边界，解决仅卸载皮肤补丁仍残留背景/火堆/商店事件的问题；选角背景改为登记实际构造的展示对象再重放，预览入树前绑定战斗身体，关闭受管皮肤重复强制套用卡图的入口。
- 切换安全：不再全域扫描并读取第三方静态字段；后台预加载只接收不可变私有路径，避免公共资源在加载期间换归属。
- 验证：Release 0 警告 0 错误、LogicTests、五个真实包声明/探测/下拉目录、真实 CznCore Harmony 接口及选择边界、大卡与卡图契约回归通过。
- 限制：未启动游戏验证画面；本次闪退没有原生堆栈，仅移除已确认的危险路径，不能宣称所有闪退已消除。详见修改件 docs/issues/ISSUE_2026-11-16_czn_shared_presentation.md。
## 2026-11-16

### 1.0.32.4 —— 修复点开大卡后卡图与皮肤名称不一致

- 根因：游戏 UpdateCardDisplay 在 UpdateVisuals 后用 BigPortrait 覆盖皮肤卡图，原补丁仅同步下拉名称。
- 改法：在大卡显示最终后置步骤恢复所选卡图，再同步外部卡牌编辑器；适用于打开、翻卡及升级预览，不改配置和玩法。
- 验证：Release 0 警告 0 错误；LogicTests、大卡覆盖顺序回归和卡图包契约测试通过。额外布局复用测试因离线 Godot NodePath 原生调用崩溃未完成；未启动游戏验证画面。详见修改件 docs/issues/ISSUE_2026-11-16_card_inspect_portrait.md。
- 交付：三个运行文件同步四处，核对 SHA-256；按作者要求提交并推送 origin/main，不上传 Steam 工坊。
### 1.0.32.0 —— 修「启动黑屏 / 预加载死锁」

- 根因：皮肤切换器的后台预加载与游戏自身的 `IntroLogo`/`MainMenuEssentials`/`Common` 预加载并发，占满 Godot 的低优先级加载名额（线程数 × 0.3，8 线程机器只有 2 个），游戏侧资源永远排队 → 黑屏，或主菜单可见但后台加载永不完成。
- `Core/SkinPreloader.cs`：同一时间只在途 1 个请求、`LoadThreadedRequest` 关闭 sub-threads；等游戏 `Common` 预加载完成后才开始派发（`GameCommonPreloadCompletePatch` 监听 `AssetLoadingSession.Process`，60 秒超时兜底）；退出时只丢弃未派发任务，在途交给引擎收尾。
- 验收：编译 0 错误、`LogicTests` 通过；冷缓存连续 5 次启动全部正常（预加载 48 个、失败 0、无 `startup_hang.txt`）。

### 未采用（已回退到 1.0.31.99）—— 打开卡面列表后预览显示的不是所选那一张

- 现象：普通卡面包（与角色/其他卡面包无关），点开单卡皮肤下拉后，游戏里那张卡显示的是别的皮肤，既不是上方选中的，也不是切换前那张。
- 原因：`popup.IdFocused` 送来的是弹出菜单条目 ID，代码直接拿去 `popup.GetItemIndex(id)` 再当下拉行号用；弹出菜单与下拉列表在插入分组标题/跳过不可用项时行号与 ID 不是一一对应，取到的就是另一行。
- 改法：新增 `ResolvePreviewIndex(dropdown, popup, itemId)`，同时校验行号范围与「弹出项文本 == 下拉项文本」，对不上就拒绝这次预览并打 `[卡面预览]` 日志，宁可保持原样也不显示错的那张。
### 1.0.31.99 —— 正式版 v0.107.1 启动即崩（ModManifest 运算符）

- 玩家在工坊反馈：正式版 v0.107.1 上启动直接崩，`Method not found: 'Boolean MegaCrit.Sts2.Core.Modding.ModManifest.op_Inequality(ModManifest, ModManifest)'`，位置 `EssentialInitializationPatch`。
- 根因：`ManagedSkinModLoader.cs:149` 写的是 `mod.manifest != null`；DLL 编译时以 v0.113 的 `ModManifest`（重载了 `==`/`!=`）为准，绑定到了 `op_Inequality`，而正式版该类型只有普通 class 语义、没有运算符 → 运行时找不到方法。
- 改为 `mod.manifest is not null`（编译期就是引用判空），两个版本都能跑。
### 1.0.31.98 —— 游戏自己加载的程序集，切走时不再卸它的补丁

- `ManagedSkinModLoader` 新增 `AdoptedGameAssemblies`：走「复用游戏已加载程序集」这条路的包（十字军、狐猎等），其补丁是包自己的初始化器在游戏启动时装上的，不归我们管。
- `CaptureProviderPatches` 对这类程序集直接返回空集合，于是切换皮肤时的 `UnpatchProviderCallbacks` 不会再把它们卸掉——修十字军「换过一次皮肤后动作全丢」。
### 1.0.31.97 —— 修贞德点击换装失效与退出卡死兜底

- 程序集已被游戏加载过时不再重复加载：`ManagedSkinModLoader.GetOrLoadProviderAssembly` 在 `LoadFromAssemblyPath` 抛 `FileLoadException`（Assembly with same name is already loaded）时，按文件名复用 AppDomain 里已有的那一份；复用不到才退回纯资源模式。贞德「点击换装」失效就是因为它整包被回滚成资源皮肤。
- 退出兜底：`QuitCacheCleanup` 在 Quit 前缀启动看门狗，12 秒后进程仍未退出则记一条 `[退出诊断]` 并强制结束（存档在此之前已写完）。
### 1.0.31.96 —— 减少「切皮肤死锁 / 退出卡死 / 选角图标刷错误」

- 重建选人界面外观期间暂停皮肤场景预加载派发（`SkinPreloader.Paused`，由 `ContextualSkinControls.RunRefresh` 包裹）：主线程同步读资源时不再与后台线程加载并发，避免 Godot 资源加载器互等。
- 退出时先取消未派发/在途的预加载任务（`SkinPreloader.CancelAll()`，挂到 `QuitCacheCleanup` 的 Quit 前缀），避免引擎关停时等后台加载。
- `LoadCharacterSelectIcon` 先用 `ResourceLoader.Exists` 探测：v0.113 已没有 `char_select_random_character.png`，不再每进一次选角就刷十几条 `No loader found`。
### 1.0.31.92 —— 定版：十字军变体可用

- 清除临时诊断日志（`[变体诊断] 提供者后置前/后`、`[变体诊断] 场景对象`），保留 `[十字军变体] 已把场景写回变体` 一行便于日后排查。
- 保留修复本体：变体选项仍经 `ResolveVariantCombatPath` 写回变体场景，提供者 `ProviderId` 不回退为 null（保证其动画补丁保持激活）。

### 1.0.31.91 —— 场景对象诊断（未发布）
### 1.0.31.56 —— 商人位姿延迟矫正

- 换皮后包可能又把节点写回基础坐标，故在补回位姿后挂 3 个 0.05 s 的延迟检查（\GuardPoseForFrames\），发现仍停在 X < -500 就再写一次并打 \[商人] 延迟矫正商人位姿\。


## 2026-11-14

### 1.0.31.55 —— 商人位姿就地补回

- 1.0.31.53/54 的 \ApplyRememberedTransform\ 挂在 \TryRefreshMerchant\ 的换皮分支上，实际走的是更早的返回路径，日志里一次都没触发。
- 改为在 \RememberMerchantFigureProvider\ 内就地判断：量到基础坐标（X < -500）且已有记录时，立即把记录写回节点并打 \[商人] 已重放皮肤位姿\。


## 2026-11-14

### 1.0.31.54 —— 商人位姿记忆只存“像样”的值

- 切换瞬间节点常停在基础坐标（`-1122.7 / 0.4701`），原先的 `TryAdd` 把这种值当成记忆，重放等于把错误再写一遍。改为只在 `Position.X > -500` 时覆盖 `RememberedTransforms`。
- `ApplyRememberedTransform` 找不到记录时打 `[商人] 没有可重放的位姿（选择=…），保持节点原样。`，便于区分“没记住”与“记住但错”。


## 2026-11-14

### 1.0.31.53 —— 商人皮肤局内切换后重放位姿

- `Ui\MerchantRuntimeAppearance.cs`：`RememberMerchantFigureProvider` 把皮肤自己写下的商人位姿（位置/缩放）按 providerId 记进 `RememberedTransforms`；`TryRefreshMerchant` 成功换皮后调用 `ApplyRememberedTransform(refreshedVisual)` 重放，避免切换后退回基础坐标（位置 `-1122.7, -396.7`、缩放 `0.4701`）导致「模型放大并飞到左上角」。
- 不改动 1.0.31.51 的补丁摘除范围；未命中记录时保持原样。### 1.0.31.52 —— 商人骨骼变换按 source 隔离

三套商人包共用 manifest id `Merchant2CuteII`，`KeepsMerchantFigureTransform` 用
`ResolveBehaviorProviderId(selected)` 比较，把三份来源都归一到同一个 id，于是 a/b/c
互相认成"还是它"，旧骨骼变换不还原：a/b 跑到左上角，c 变原版。
现在按完整选择 id（含 `::source:`）比较，只有完全同一个来源才保留变换；
`MarkMerchantFigureProvider` 记录的也是原始选择 id 而非归一后的行为 id。
### 1.0.31.51 —— 商人包的行为补丁重新纳入摘除范围

1.0.31.31 给 `VisualPatchGuard` 加了「只摘本 Mod 接管过的程序集」前置，副作用是
Merchant2CuteII 自己的 9 个补丁（`NMerchantButton._Ready`、`NMerchantCharacter.PlayAnimation`
等）从「被摘」变成「一律保留」，和我们挂载的资源同时改商人骨骼/动画 → 商人回原版。
现在改为：受管程序集 **或** 面向商人场景的补丁都要摘。
### 1.0.31.50 —— 有场景范围时也拆分激活；慢包排到延后队列末尾

1. 1.0.31.48 的 4441 ms 真正原因是 `_runtimeProviderBehaviorScope != null` 让
   `deferNonFirstScreen` 直接为 false（全日志 `延后初始化: 0`），29 个包全同步激活。
   去掉这个前置条件：只受 `STS2SC_NO_DEFER` 控制，续档直达场景时同样拆分。
2. 延后队列按「已知慢包（AncientWaifus，实测 1.4 s）排最后」排序，主菜单先出来。
### 1.0.31.49 —— 回退 1.0.31.48 的启动期激活范围改动

1.0.31.48 实测反而把启动重建成 4441 ms（`激活行为补丁=4187ms`，延后队列为空），
比 1.0.31.47 的 1883 ms 差得多，说明"已选中优先"的判据让原本的拆分失效。
整段回退（`git checkout v1.0.31.47 -- SkinCatalog.cs SkinService.cs`），恢复 1.0.31.47 的行为。
### 1.0.31.48 —— 启动期只同步激活已选中的 provider，其余延后到选中时

1.0.31.47 的实测显示延后初始化仍是 `累计 3083 ms、最慢 1268 ms（AncientWaifus_Beta）`，
说明瓶颈是"某个包自己初始化就要 1.2 秒"，不是一帧塞太多。改成从源头少激活：
`SkinCatalog.GetSelectedRuntimeProviders(selections)` 收集当前每个分组已选中的 provider，
`ProviderActivationSchedulePolicy.Plan` 的 immediate 判据加上"或当前已选中"，其余继续走
延后队列；玩家在皮肤下拉里选中某个包时，既有的"按当前选择启用"路径会把它激活。
### 1.0.31.47 —— 清理临时诊断日志 + Info 日志预算 + 收紧延后初始化时间片

1. 删掉 `[奥斯提诊断]`、`[选角闸门]`、`[选角背景]` 全部临时日志（`DriverGateProbe.cs` 整个移除）。
2. `ModLog.Info` 加 24 MB 字符预算：超过后本会话不再输出 Info，只保留 Warn/Error 并提示一次
   （此前单份 godot.log 到过 39 MB）。
3. `DeferredProviderActivator.MaxTickMilliseconds` 45 → 12：延后初始化每个时间片只做更少
   provider，避免单帧卡顿（原累计 2989 ms、最慢 1356 ms）。
### 1.0.31.46 —— 奥斯提预览框改为面板内部判定（按日志定位）

日志证据（1.0.31.45）：
- `ShowCharacter 进入：角色=IRONCLAD` 时 `隐藏标记=False`，紧接着 `Refresh 面板存在=True 面板可见=False`，
  然后 `RebuildCharacterDisplay 分组=ironclad 隐藏标记=True` —— 标记是**画完之后**才设的，所以当帧已经显示了。
- 面板自身 `_Process` 每帧 `Visible = area != null && IsEnabled`，外部 `Visible=false` 下一帧就被改回去。

改法：`OstyModelPreviewControls.AllowedForCurrentCharacter` 静态开关，`ShowCharacter` 里按
"当前角色是否等于随从主人"直接写；面板的 `ShowOsty()` 与 `_Process` 都读它，不是骨妹就不显示。
### 1.0.31.45 —— 奥斯提预览框三处诊断日志（不改行为）

1.0.37~1.0.43 连续几版都没能让预览框稳定隐藏，先取证：在 `ShowCharacter`、
`RebuildCharacterDisplay`、`OstyModelPreviewControls.Refresh` 各打一行 `[奥斯提诊断]`，
记录进入顺序与当时的隐藏标记、面板存在/可见状态。
### 1.0.31.44 —— 回退奥斯提预览框改动，修复贞德战损切换抖动

作者实测 1.0.39~1.0.43 期间：①奥斯提预览框始终无法稳定隐藏（判定路径没被触发）；
②贞德战损切换出现"混乱画面→默认色→变体色"的循环抖动。
为避免继续扩大影响，把 `Ui\ContextualSkinControls.cs` 与 `Ui\OstyModelPreviewControls.cs`
整体退回 1.0.31.36 的状态（奥斯提只保留"非主人页面收起下拉"这一层，贞德恢复原样）。
### 1.0.31.43 —— 随从预览框的判定挪到角色切换入口

前几版把判定放在 `RebuildCharacterDisplay`，实测切角色时那条路径并不总是跑，于是状态陈旧。

这一版把 `CompanionPreviewAllowed` 的计算放进 `ShowCharacter(screen, character)`——
游戏的 `SelectCharacter` 每次点击都会进来——不是骨妹就当场收起预览框。
### 1.0.31.42 —— 奥斯提预览框改单一真源判定

作者实测：框出现后切角色仍会重现，说明 screen 上的标记被多条路径互相覆盖（`PopulateOsty` 会写、`RebuildCharacterDisplay` 也会写）。

这一版不再用 screen 标记做判定，改成 `ContextualSkinControls.CompanionPreviewAllowed` 单一静态真源：
每次 `RebuildCharacterDisplay` 按当前选中角色重算；`OstyModelPreviewControls.Refresh` 只看它，
不是骨妹就 `Hide` 并 return，任何"显示"调用都过不去。
### 1.0.31.41 —— 修奥斯提预览框"切角色后又冒出来"

1.0.40 里 `PopulateOsty` 每次都会无条件 `screen.SetMeta(CompanionHiddenMeta, false)`，
切角色时它跟着跑，把 1.0.39 设好的「隐藏」标记又擦成 false，于是随后的 `Refresh` 照样 `ShowOsty`。

这一版删掉那行无条件复位，改为：只有归属不符（非骨妹）时才置 true 并收起；骨妹页面由
`RebuildCharacterDisplay` 置 false。
### 1.0.31.40 —— 切角色时把奥斯提预览框按"刷新"处理

作者实测：框存在时只要切一下皮肤就消失了 —— 说明隐藏逻辑本身对，只是「切角色」这条路径没跑到它。

这一版在判定为隐藏时：①递归找出所有 `STS2OstyModelPreview` 节点逐个设为不可见（切角色时面板可能换了父节点）；
②再调一次 `OstyModelPreviewControls.Refresh(screen)`，让包内状态按同一套"刷新"逻辑复位。
### 1.0.31.39 —— 非骨妹页面立刻收起奥斯提预览框

1.0.37 只把"该不该显示"记在 screen 上，真正收起还是等 `Refresh`；而切角色时 `Refresh` 不一定被调用，
于是「选过骨妹再切别的角色」框会一直留着。

这一版在 `RebuildCharacterDisplay` 里判定为隐藏时直接 `Hide(screen)` 并把
`InfoPanel/STS2OstyModelPreview` 设为不可见——切换的瞬间就收掉，符合作者要求的四条：
选其他角色不显示、只有骨妹显示、每次切换都检测、销毁后回到"不显示"状态。
### 1.0.31.38 —— 退出耗时诊断（只加日志）

在 `Core\QuitExitCleanup.cs` 追加 `QuitTimingDiagnostics`：`NGame.Quit` 进入/返回各打一行，
返回时带耗时。用来区分「退出卡在我们自己的清理里」还是「日志写完后卡在引擎侧收尾」。
### 1.0.31.37 —— 奥斯提预览框与骨妹强绑定（作者要求）

1.0.31.36 的标记只在 `PopulateOsty` 里写，切到别的角色时那条路径不一定重跑，所以选过骨妹后再切别的角色，框又回来了。

这一版把判定挪到 `RebuildCharacterDisplay(screen, character, groupId)` 开头：每次重建角色展示时都按**当前选中的分组**
重写 `sts2_skin_companion_hidden`——只有 `groupId` 等于随从主人（骨妹）时才为 false。
`OstyModelPreviewControls.Refresh` 继续读这个标记，非骨妹页面直接 `Hide` 且不再 `ShowOsty`。
只作用于选人界面，局内不碰（局内其他角色仍可取到奥斯提）。
### 1.0.31.36 —— 随从预览框按页面归属彻底隐藏（作者要求）

1.0.31.35 只收了一次面板，但 `OstyModelPreviewControls.Refresh` 会无条件 `ShowOsty()`，
而且面板实际挂在 `InfoPanel/STS2OstyModelPreview` 下（1.0.31.35 查错了父路径）。

这一版：隐藏时在 screen 上打 `sts2_skin_companion_hidden` 标记，`Refresh` 开头读到就
`Hide` + 不再 `ShowOsty`；回到骨妹页面时标记被清掉，预览框照常出现。
### 1.0.31.35 —— 非骨妹页面连随从预览框一起隐藏（作者要求）

1.0.31.34 只隐藏了下拉，右侧的随从预览框还在。这一版在同一个归属判定里补上
`OstyModelPreviewControls.Hide(screen)`，并按 `OstyModelPreviewControls.PanelName`
（`STS2OstyModelPreview`）隐藏预览面板本身。
### 1.0.31.34 —— 随从下拉只在骨妹页面显示（作者要求）

作者要求：除骨妹（死灵之缚）之外的所有角色都不显示随从/手部下拉。

`Catalog\SkinCatalog.cs` 新增 `public string? CompanionOwnerGroup(string companionGroupId)`
（随从分组 → 主人分组，`CompanionGroups` 里 osty → necrobinder）。
`Ui\ContextualSkinControls.cs` 的 `PopulateOsty` 增加归属判定：选择器所在分组（`GroupMeta`）
不等于随从主人的分组时，直接把下拉隐藏并清空 `OstyGroupMeta`。
### 1.0.31.33 —— 主人页面不再列出随从专用皮肤（玩家反馈修复）

玩家在战士页选中「随从分组 osty」条目后整局卡死（1.0.31.32 已加兜底，这一版治因）。

`Catalog\SkinCatalog.cs` 新增 `public bool IsCompanionOnlyProvider(string providerId)`：不看当前选择，
只看声明——某个 provider 是否**只**被随从分组的选项引用。旧的
`IsCompanionOnlyProviderSelection(providerId, selections)` 要求选择已经落在随从分组里，
玩家在主人页选择时恒为 false，所以排除表一直为空。

`Ui\ContextualSkinControls.cs` 的选项循环（`:907`）加过滤：当前页面不是随从分组时，
跳过只服务随从分组的条目。
### 1.0.31.32 —— 随从分组不再占用主人选人槽位 + 整包重建兜底（玩家反馈修复）

玩家在战士页选中随从专用条目后整局卡死：
`NSpineAutoPlayer's parent's skeleton data must have exactly 1 animation. This has 6.`
栈为 `WithRuntimeResourcesForSelection` ← `RebuildMountedFullRuntimeCharacterDisplay` ← `RebuildCharacterDisplay`。

`Ui\ContextualSkinControls.cs:1991` 的整包运行时重建分支改为：
1. 随从分组（`SkinService.Catalog.IsCompanionGroup`）不再走整包重建，改走普通资源挂载；
2. 整段 try/catch 兜底，异常打 `[骨骼防护]` 后退回资源挂载，不再 `return` 卡死整局。
### 1.0.31.31 —— 不再摘除「我们没接管」的 provider 呈现补丁（玩家反馈修复）

`Core\VisualPatchGuard.cs` 摘补丁的判据原来是「程序集不是激活中的 provider」。对**排在本 Mod 前面、
由游戏原生加载**的皮肤包（玩家实测 Merchant2CuteII 排第 2、我们排第 51），`IsProviderAssemblyActive`
恒为 false，于是它的 8 个呈现补丁（含 `NMerchantButton._Ready`、`NMerchantCharacter.PlayAnimation`）
被我们摘掉，商人回原版。

现在加一道前提：只有**由本 Mod 加载/接管**的程序集（`ManagedSkinModLoader.IsManagedProviderAssembly`）
才可能被摘。没接管的包一律保留原样。
### 1.0.31.30 —— 外观覆盖包跨会话缓存命中（性能）

修复「每次启动都重写 587.8 MB 外观覆盖包」。原因是覆盖包签名里用了归档的**物理路径**，
而运行期生成的缓存包路径包含每会话的目录名与递增编号，同一个覆盖包每次启动都被算成新内容。

签名改用稳定归档标识：文件名去掉数字后的骨架 + 归档文件字节数 + 该资源字节数。
会话号变化不再影响命中；包内容变了仍然会失效并重写。

效果预期：`覆盖包[visual] 写盘 587.8 MB = 321 ms` 变为 `命中磁盘缓存`（<1 ms），
启动的「写包+挂载」337 ms 与 588 MB 磁盘写入一起消失。
### 1.0.31.29 —— 修「读档后商人仍显示旧皮肤」

读档进入商店时，房间在皮肤包资源挂载之前就 `_Ready` 完，之后再没有人回来补这一次刷新；只靠事件（`_Ready` / `SetCurrentRoom`）都不可靠，日志里连一行 `[商人]` 都没有。

改成在一直运行的每帧 tick（`MultiplayerSkinSync.Tick`）里看住当前 `NMerchantRoom`：每个房间实例只处理一次，最多重试 240 帧（约 4 秒），成功打 `[商人] 房间就绪后已套用当前选择：<选项>`，换房间或换选择自动重新开始跟踪。不依赖任何事件是否触发。
### 1.0.31.17 —— 一个补丁类装不上，不再拖垮整包行为补丁

`DefectSkinMod`（鸡煲娘化）的补丁类里有一个方法声明了 `characterModel` 参数，而 v0.113.0 把
`NCharacterSelectScreen.SelectCharacter` 改成只接收按钮（`SelectCharacter(NCharacterSelectButton)`），
Harmony 绑不上这个参数就抛异常；我们此前用的是整程序集 `PatchAll`，一处失败整包回滚，
于是它的局内换装、背景绘制补丁一起失效，只剩走规范路径的头像还能换。

改为 `PatchAllTolerant`：逐个补丁类走 `CreateClassProcessor(type).Patch()`，装不上的类跳过并记警告，
其余照常生效，最后汇总一行「共 N 个补丁类无法应用（游戏接口变更），其余 M 个已生效」。
### 1.0.31.16 —— 「这个包带不带规范背景」改用包自身 PCK 判定

1.0.31.15 的检查用 `ReadProviderFile`，而它会在「包没有该文件」时命中游戏本体和我方缓存覆盖包里的
同名文件 —— 而 `res://scenes/screens/char_select/char_select_bg_defect.tscn` 这类规范场景在游戏本体里
**每个角色都有**，于是判定恒为真，仍然去替换背景，鸡煲背景依旧退回原版。

新增 `SkinCatalog.ProviderShipsFile(groupId, optionId, relativePath)`：只在「不是游戏本体
`SlayTheSpire2.pck`、也不是 `cache\` 下的覆盖包」的档案里找到该路径时才算「包自带」。背景守卫改用它。
### 1.0.31.15 —— 不自带选人背景场景的皮肤包，不再用原版背景覆盖

`DefectSkinMod`（鸡煲娘化）、`succubusIroncladHpWear`（魅魔战士）这类包没有
`res://scenes/screens/char_select/char_select_bg_<角色>.tscn`，它们用自己的补丁把背景画上去
（`DefectAnimatedBg` / `AnimatedBg` 之下）。此前重建选角展示时会走「按规范路径取场景」的流程，
资源解析在覆盖包里查不到该路径就退回游戏原版场景，于是原版背景被装上去，包自己画的那套被冲掉，
表现为「选人界面只剩下方头像不一样」。

现在重建前先问一句 `ProviderShipsCanonicalBackground`：该选择是否真的带规范背景场景。
不带就跳过 `TakeOverCharacterSelectSceneCache` 与 `ReplaceCharacterBackground`，只刷新图标、
重放呈现步骤并保留包自己的背景，同时打一行
`[选角背景] 分组=… 没有规范背景场景，保留皮肤包自己的背景。`。
带规范背景的包（贞德、A 类战损等）行为完全不变。

同时把 `[选角背景]` 诊断也接到这条分支上，便于确认背景容器里到底还剩哪些节点。
### 1.0.31.14 —— 加「选角背景」诊断日志（不改任何行为）

`DefectSkinMod`（鸡煲娘化）的选人背景不由规范路径提供，而是它自己的 DLL 补丁在选人界面塞一个
`DefectAnimatedBg`（场景 `res://Scenes/DefectSelectBg.tscn`）到 `AnimatedBg` / `BgContainer` 之下；
我们的重建如果把这个节点整段换掉，背景就会退回原版。这一版只记录现状：重建之后打印
`AnimatedBg` 与 `BgContainer` 的每个子节点名、类型、`可见`、`在树可见`、子节点数，据此判断
「节点被我们删了」还是「节点还在但被隐藏」。
### 1.0.31.13 —— 加「选角点击」诊断日志（不改任何行为）

1.0.31.12 让骨妹包重新量到背景并成功挂上点击接收器（日志 `char-select toggle attached (necrobinder, stage 1/3, silenced 0 skin handler(s))`），
但点击仍无反应。这一版只在重挂之后把接收器节点本身的情况打出来，用来区分「点击没送到」还是「送到了被它自己的条件挡回」：
节点路径、尺寸、位置、自身可见性、是否在树中可见、`MouseFilter`、父节点可见性，都写进 `[选角点击]` 一行。
`DBWCharSelectClickCatcher` 若尺寸为 0 或父节点不可见，就说明点击根本不会落在它身上。
### 1.0.31.12 —— 让血量换装族皮肤包在选人界面重新量取背景

necrobinderHpWear 这一族包给选人背景挂「点击切战损」时，会先量当前背景 SpineSprite 的图集页尺寸，
只有等于自己预设尺寸才接管；量测发生在包初始化那一刻，而我们的皮肤资源包要等用户选中后才挂载，
于是它们量到原版图集、判定「没装对应皮肤」并永久放弃（日志 `atlas page 9132x5386 != 4757x4757`）。

新增 `Core\CharSelectPackRebindCompat.cs`：每次重建选角展示后，按当前选择的提供者程序集名找到它的
`TryReattachFromScreen` 并再调用一次，让它重新量一次背景；带 700ms 节流，包内部仍用自己的
`SkinSelectionGate.MenuAllowed()` 决定是否接管，未选中的包不会响应。
### 1.0.31.11 —— 加「选角闸门」诊断日志（不改任何行为）

血量换装那一族皮肤包（魅魔战士、骨妹「明前奶绿」等）在选人界面自己挂 `NCharacterSelectScreen.SelectCharacter` postfix 做点击切战损，但被它们自己的三道闸门挡住时**一行日志都不打**。这一版只加观测：

- `Core\SkinService.cs` 的 `GetSelectedRuntimeProvider(groupId)` 在返回值变化时打 `[选角闸门] 分组=… 选择=… 是运行包=… 返回=…`（皮肤包反射调这个方法判断「当前选中的是不是我」，返回 null 或名字不匹配它们就整个关掉）。
- 新增 `Core\DriverGateProbe.cs`：选角小模型刷新后，反射扫描所有 `*HpWear*` 程序集里的 `BattleWear.SkinSelectionGate.MenuAllowed()` 与 `BattleWear.WearActivation.PeekActiveDriver()`，把实测布尔值打进日志；同一分组只打一次。
- 副作用：无（只读探测 + 一次 Info 日志）。诊断完成后整个 `DriverGateProbe.cs` 与这两行日志应当删除。
### 1.0.31.10 —— 撤销 1.0.31.9（贞德变体方案暂缓）

1.0.31.9 让变体 id 回退到基础 option 查包根，实际效果是把贞德的「变体 + 战损」两条链搅在一起、点击切换更乱。整段回退，`SkinCatalog` 回到 1.0.31.8 状态。

贞德这类「一个主体既有变体又有战损」的皮肤暂不处理，先解包其他单一形态的战损皮肤，弄清它们自己的运行原理。
### 1.0.31.9 —— 修「战损变体的选人背景/头像全都一样」（真因：变体 id 查不到包根）

设置变体的选项 id 是 `<mod>::variant:<key>`，它的资产列表里只有配色文件、没有 `s1_*`，于是 `GetAssetRootDirectory` 返回 null，`ReadProviderFile` 也拿不到包内文件——`VariantPortraits` 因此读不到 `portrait_palettes/<变体>/s1_select_icon.png`，四个变体全退回规范图。

改法：`SkinCatalog` 新增 `StripVariantSuffix` 与 `FindOption`，`ReadProviderFile` / `GetAssetRootDirectory` 在按变体 id 查不到时回退到基础 option id（并不改动任何选中值）。

贞德包里确认存在 `portrait_palettes/1..3/s1_{run,select}_icon.png`，索引 0 是包自己的默认外观、本来就没有目录。
### 1.0.31.8 —— 修「战损变体的背景/头像全都一样」

1.0.31.3 为了让战损档能读到 `s2_/s3_*_data.tres`，把 `ResolvePlan` 里的 `directory` 直接改成了包根目录。`directory` 同时被拿去拼 `portrait_palettes/<变体>/s<阶段>_select_icon.png` 与配色路径，于是四个变体的选人背景、选人头像全退回到同一张默认图——**同一个变量被两件事共用**，是这次倒退的根因。

改法（做减法，不加新条件）：

- `StagePlan` 拆出 `DataDirectory`（只用于找 `s<阶段>_<角色>_data.tres`），`Directory` 恢复为「当前骨架所在目录」，供 `portrait_palettes`/配色路径使用；
- 删除 1.0.31.7 的「包自命名背景兜底」（一次都没触发，日志里背景路径始终是规范路径），`SkinCatalog`/`ContextualSkinControls` 回到 1.0.31.5 的干净版本。

战损档点击仍从包根读数据文件，变体区分恢复。### 1.0.31.7 —— 选人背景：规范路径优先 + 包自命名兜底（排除别名）

1.0.31.4 的兜底把贞德弄坏了：它选到了 `res://custom/…` 这类只在挂载期有效的别名路径，实例化失败后背景直接没了。

这一版改成两条硬约束：

- 只有该皮肤包**不带**规范 `char_select_bg_<角色>.tscn` 时才启用兜底；
- 兜底时**拒绝** `res://custom/` 与 `res://sts2_skin_runtime/` 开头的别名路径。

同时把上一版写错的诊断字段（`包内自带背景` 恒为 False，因为把包根目录拼在了路径前面）换成直接输出最终选中的背景路径。
### 1.0.31.6 —— 皮肤缓存总量兜底 + 选角诊断日志

玩家磁盘被 %APPDATA%\SlayTheSpire2\Gurio.SkinChanger\cache 撑到 63 GB：缓存按「一次游戏会话一个目录」存放，清理只在正常退出时执行，崩溃/卡死/强退会整份留下，越积越多（单目录 1–4 GB）。

- Core\SkinChangerStorage.cs：新增 TrimCacheBudget(long maxBytes)，按最后写入时间从最旧开始整目录删除，直到总量回落到预算内；正在使用的会话目录永不删除。
- Core\SkinService.cs：启动清理后追加一次 TrimCacheBudget(8 GB)，并打出删除数量、释放量、剩余量。
- Ui\ContextualSkinControls.cs：RebuildCharacterDisplay 增加一行 [选角诊断]，输出分组、当前选择、规范背景路径、以及该皮肤包是否自带这份背景资源。纯日志。
### 1.0.31.5 —— 撤销 1.0.31.4 的选人背景识别放宽

1.0.31.4 把选人背景改成「先找包里的 `*selectbg*` 场景、否则退回规范路径」，实测把贞德的选人背景也弄丢了（回退后恢复），问题也没真正解决，因此整段撤销，回到 1.0.31.3 的选人背景逻辑。

- `Catalog\SkinCatalog.cs`：删除 `FindCharacterSelectBackgroundScene`。
- `Ui\ContextualSkinControls.cs`：`RebuildCharacterDisplay` 恢复只按 `res://scenes/screens/char_select/char_select_bg_<角色>.tscn` 取背景。

结论记录：故障机器人（DefectSkinMod）的背景用的是它自己命名的 `res://Scenes/DefectSelectBg.tscn`，靠「放宽文件名匹配」这条路走不通，需要按包注册（provider contract）显式声明背景场景，另开改动。
### 1.0.31.4 —— 选人界面背景识别放宽（支持包自己的场景命名）

v0.113.0 之后，故障机器人（DefectSkinMod）这类把选人背景放在自己命名下（
es://Scenes/DefectSelectBg.tscn）的皮肤包，选人界面一直被换回原版背景：我们只认游戏的规范路径
es://scenes/screens/char_select/char_select_bg_<角色>.tscn。

- Catalog\SkinCatalog.cs：新增 FindCharacterSelectBackgroundScene(groupId, optionId, characterId)，优先用规范名，找不到时在该选项自己的资源里挑 *selectbg* / char_select_bg_* 的 .tscn（同名多份时取路径最短的一个）。
- Ui\ContextualSkinControls.cs：RebuildCharacterDisplay 里背景路径先问上面这个方法，取不到再退回规范路径；后续的资源收集、整包快照重建都沿用同一个路径。

贞德（JoanOfArcIroncladHpwear）两份资源本来就在规范路径上，走的是第一个分支，行为不变，可作回归基准。魅魔战士（succubusIroncladHpWear）包里根本没有选人背景场景，这一版不会让它凭空多出背景。
### 1.0.31.3 —— 修「商人皮肤刷新报『独立皮肤资源不是场景』」
根因：v0.113.0 把商店房间场景从 `res://scenes/rooms/merchant_room.tscn` 拆成 `res://scenes/rooms/standard_merchant_room.tscn` 与 `res://scenes/rooms/blitz_merchant_room.tscn`，旧路径在新版游戏包里已不存在。本 Mod 的 `MerchantRoomScenePath` 仍是旧路径，运行时 overlay 里取不到 PackedScene，于是在 `SkinService.InstantiateRuntimeScene` 抛 `InvalidOperationException: 独立皮肤资源不是场景：res://scenes/rooms/merchant_room.tscn`，面板里切换商人皮肤一律失败。
- `Ui\MerchantRuntimeAppearance.cs`：新增 `StandardMerchantRoomScenePath` / `BlitzMerchantRoomScenePath` 与 `ResolveMerchantRoomScenePath(NMerchantRoom?)`（按活体房间类型名选场景，`NBlitzMerchantRoom` 走 blitz，其余走 standard）；`MerchantRoomScenePath` 保留为 standard 默认值，供预览预热与无房间实例的场景使用。
- `TryCreateCurrentMerchantRoom` 改用 `ResolveMerchantRoomScenePath(preloadCreatedRoom)`，主路径与兜底路径都用同一个场景。

### 1.0.31.2 —— 修「商人皮肤无法切换」
根因：v0.113.0 把商店房间拆成 `NStandardMerchantRoom` / `NBlitzMerchantRoom`，`NMerchantRoom.MerchantButton` 变成 **abstract 属性**，真正的 `<MerchantButton>k__BackingField` 只存在于具体子类。本 Mod 仍按 `typeof(NMerchantRoom)` 取该字段 → 反射得到 null，`TryRefreshMerchant` 直接以 `merchant visual fields unavailable` 退出，面板里点商人皮肤不生效。同时两个子类都覆写 `_Ready()` 并在第一行调 `base._Ready()`，挂在基类上的作用域捕获早于子类建好自己的 `%MerchantButton` / `%Inventory`。
- `Ui\MerchantRuntimeAppearance.cs`：新增 `ResolveMerchantButtonField(object)`，按实例真实类型（含基类链）缓存解析 `<MerchantButton>k__BackingField` 或 `_merchantButton`；预览、刷新、回滚、预览原生引用四处改用它，不再依赖基类的静态字段。
- 新增 `MerchantRoomConcreteReadyPatch`：同时挂 `NStandardMerchantRoom._Ready` 与 `NBlitzMerchantRoom._Ready` 的 `Priority.Last` postfix，等具体房间完成自身初始化后再跑一次 `ScopePartTakeover`。

### 1.0.31.1 —— 让「撑在地上的鸡煲」继续可用（奥斯提皮肤包兼容层）
根因：工坊 `3820801911`（`OstyDefectImpostor`）把全部补丁塞进一次 `Harmony.PatchAll()`，只要有一个目标解析不到，它的 catch 就 `UnpatchAll()` 把自己整个停掉。v0.113.0 把 `NCreature.OstyScaleToSize(float)` 改名成 `ScaleAndPositionOsty(float, double)`，它仍按旧名打补丁 → 日志 `[OstyDefectImpostor] Patch unavailable; original visuals retained`，皮肤选项随之消失。
- `Core\OstyDefectImpostorCompat.cs`（新增）：在 `AccessTools.Method(Type, string, Type[], Type[])` 上挂 postfix，只有当查找结果为 null、且请求的正是 `NCreature.OstyScaleToSize` 时，才返回改名后的 `NCreature.ScaleAndPositionOsty`；其它任何查找原样放行。
- 定位该重载必须用 `typeof(AccessTools).GetMethod(..., [typeof(Type), typeof(string), typeof(Type[]), typeof(Type[])], null)`：`AccessTools` 有两个同名 `Method` 重载，用 `AccessTools.Method(typeof(AccessTools), ...)` 去查会二义性命中失败、静默返回 null。
- 类型判定按 `FullName + 程序集名` 比较，不用 `typeof(NCreature)` 引用比较：每个模组各有 AssemblyLoadContext，同一个游戏类型在不同 ALC 里是不同的 `Type` 实例，引用比较永远不相等、重定向不会触发。
- `Entry.cs`：在 `PengoTarotFontCompat.Install(harmony)` 之后调用 `OstyDefectImpostorCompat.Install(harmony)`，早于任何第三方模组的初始化器。

### 1.0.31.0 —— 适配游戏 v0.113.0（修「启动即致命错误」）
根因：v0.113.0 删除了 `MegaCrit.Sts2.Core.Models.SingletonModel`。本 Mod 挂在 `OneTimeInitialization.ExecuteEssential` 上的补丁体直接引用该类型，补丁方法 JIT 时抛 `TypeLoadException`，游戏一启动就进「致命错误」画面（日志栈 `OneTimeInitialization.ExecuteEssential_Patch3` ← `NGame.GameStartup`）。
- `Core\ProviderModelDiscovery.cs`：改用 `typeof(ModelDb).Assembly.GetType("MegaCrit.Sts2.Core.Models.SingletonModel", throwOnError:false)` 反射取类型；缺类型时只打一次日志并跳过「给皮肤包补注册单例模型」，改由 `ModelDb` 自身类型发现负责。补丁体不再持有该类型的编译期令牌。
- `Ui\StatefulCardCosmeticPatches.cs`：删除已消失的 `MegaCrit.Sts2.Core.Models.Singleton` 命名空间引用。
- `Ui\MerchantRuntimeAppearance.cs`：`NMerchantRoom.Create` 已删除 → 房间补丁改挂 `NMerchantRoom._Ready`（「丢弃启动预加载房间并按选择重建」随静态工厂入口一起退役，已留注释；玩家外观仍由同文件 `MerchantRoomPlayerAppearancePatch` 负责）。`MerchantInventory.AddRelicEntry` 已删除 → 假商人预览改用 `MerchantInventory.CreateForNormalMerchant(previewPlayer)`。
- `Ui\CharSelectStageCycle.cs`、`Ui\ContextualSkinControls.cs`：`NCharacterSelectScreen.SelectCharacter` 只剩 `NCharacterSelectButton` 一个参数 → 改从 `charSelectButton.Character` 取角色（游戏内部本来就这么取），补丁类恢复安装。
- `Core\MultiplayerSkinSync.cs`：`StartRunLobby.ChangeCharacter` 形参改名 `isRotatingDread`（语义为轮转恐惧），该值只用于日志措辞。
- 启动期健壮性：`Entry.GetLoadableTypes` 提为 `internal`，`ModelTypeCompatibility` 枚举 GameAssembly 类型改走它；`EssentialInitializationPatch` 的前置/后置步骤各自 try/catch 并打 Error 日志。第三方包引用已删除类型时，异常不再顺着启动流程把玩家挡在「致命错误」外。
- 新增 `Core\OstyDefectImpostorCompat.cs`：工坊 `3820801911`（撑在地上的鸡煲）仍按旧名 `NCreature.OstyScaleToSize` 打补丁，失败即 `UnpatchAll` 自己。这里给 `AccessTools.Method` 挂后置，把旧名请求重定向到 v0.113.0 的 `ScaleAndPositionOsty`；取重载用精确反射，避免同名重载二义性返回 null。
- 战损档：`Ui\CharSelectStageCycle.cs` 的 `ResolvePlan` 改用皮肤包根目录（`SkinCatalog.GetAssetRootDirectory`）拼 `s<stage>_<group>_data.tres`，修掉「点角色切战损」每次都读到 0 个资源的问题。
- 按作者要求，撤销此前为工坊 `3747527467` 做的延迟注册/作用域门闩等兼容改动（7 个文件回到 .30.200 状态），只保留本次版本适配。
- 验证：构建 0 错误（仅 3 个既有 CS8601）、LogicTests 末行 `Skin Changer logic policy tests passed.`、启动进主菜单显示 v0.113.0、日志无「补丁类安装失败」、贞德变体与战损档点击切换恢复（作者实测确认）。
---

## 2026-11-12

### 1.0.30.201 —— 撤销 .200 的完整性放宽（当时被误判）
- 背景：作者复测后报「奥斯提=Orchis 时骨妹本体也被换成 Orchis」，据此把启动完整性判定改回严格版 `IsFullRuntimeProviderFullySelected`。
- 真相（同日晚确认）：串皮与这条判定无关，是工坊 `3759170855`（STS2-OrchisNecrobinderSkinFix）被 Steam 重新下载并启用，它声明依赖 Orchis，触发"被依赖则交回原加载器"的安全阀，Orchis 因此全局 `PatchAll`。
- 代价：严格判定会让「骨妹与奥斯提不同款」的组合每次启动都把角色皮肤重置成原版。DLL 前缀 `FBB05DC56986`。

### 1.0.30.200 —— 精准修「退出重进变原皮」
- 根因：启动清理把随从分组的选择算进"完整运行时提供者是否完整"，`necrobinder=Orchis` + `osty=别的` 时 Orchis 被判不完整 → 卸载补丁 + 重置选择（日志 `已将 … 的 1 个不完整联动选择恢复为游戏原版`）。
- 改法：判定改用 `Catalog.IsFullRuntimeProviderSelectedIgnoringCompanions(providerId, Config.Selections)`（随从分组有自己的挂载事务，不参与角色提供者的完整性判定）；只动这一行判定。
- 验证：重启后配置保持、无「不完整联动选择」；骨妹 = HpWear、奥斯提 = Orchis，无串皮。DLL 前缀 `25D454CC2125`（后来按同一逻辑重编为 `0251B42C98E7`）。

### 1.0.30.199 —— 启动完整性判定（第一版）/ 选角图标缺失预检
- 就是把 .200 的判定改动 + `LoadCharacterSelectIcon` 的 `ResourceLoader.Exists` 预检一起做的那版；预检用于修 `char_select_random_character.png` 每帧报错拖到界面无响应。DLL 前缀 `007E9809680B`。

### 1.0.30.198 —— Orchis 本体头顶蓝火（局内）修好
- 节点：`Visuals/HeadBoneNode/SteppedFireMix_dark`（原版 `necrobinder.tscn` 就有；`NNecrobinderVfx` 只负责显隐）。
- 根因：`SkinService.ApplySelectedVisualPostfix` 的 `allowed` 要求"完整运行时提供者必须全组选中"，局内 osty 分给「撑在地上的鸡煲」时 Orchis 被判不完整，骨妹分组的视觉后处理整体不回放。
- 改法：① `allowed` 只看本组选择；② `TryRebuildCreatureVisuals` 在挂载后重放一次 `ApplySelectedCreatureVisualPostfix`（热重建实例不在游戏创建路径上）。
- 验证：`后置重放前后 HeadBoneNode：False → False`（修前 `True → True`），截图蓝火消失。DLL 前缀 `74E84AAE0273`。

### 1.0.30.197 —— 奥斯提坐标被 Orchis 摆位补丁带走
- 反编译 Orchis：`NCreature.OstyScaleToSize` 的 Prefix 会把宠物根节点 tween 到主人身旁，`Creature.CreateVisuals` 后置还会加 `OstyCombatPositionOffset`。
- 改法：`MonsterRuntimePresentationPolicy` 增加 `MonsterVisualCallback.OstyPositioning`；`ManagedSkinModLoader.ProviderOwnsOstyPet(providerId)` 判定；`GetSelectedCreatureProviderIds` 在宠物组自带提供者时不再重放主人的 `NCreature._Ready` 行为。
- 结论：静止 18 s 根节点恒定，结束回合波动 ≤0.7 px——此前的"漂移"是切换皮肤后重建身体的滑入缓动。DLL 前缀 `ADF4844F0F8C`。

### 1.0.30.196 —— 三项小修
- `RefreshCompanionGroup`：osty 选「游戏默认」时先 `RebuildSummonBodyForImpostor` 再返回，显示真正的原版身体。
- 局内伙伴下拉去掉「随机皮肤」项。
- 回退 .195 的「整包已在栈顶就跳过提权」——它会让分层覆盖层把整包反压下去，Orchis 的 VFX 变回原版。DLL 前缀 `B55A65605044`。

### 1.0.30.195 —— 名字守卫 + 联机重建去重
- `CompanionDisplayNameGuard`：`LocString.GetFormattedText` 的 Postfix，只处理 `OSTY.name`；osty 选 midori 时保留「坚果」，否则从游戏原包 `res://localization/<lang>/monsters.json` 读回「奥斯提」（第三方改的是本地化表原文，`GetRawText` 拿不到原名）。
- `MultiplayerSkinSync.ReconcileRemoteAppearances` 按选择签名去重（`LastAppliedSelectionSignatures`）。DLL 前缀 `1C71092D424F`。

### 1.0.30.194 —— 修「鸡煲显示原皮」
- 根因：.193 的别名兜底自己 `Instantiate` 原版身体，绕过了 `OstyDefectImpostor` 挂在 `MonsterModel.CreateVisuals` 上的 Postfix。
- 改法：别名场景只用来 `PreloadManager.Cache.SetAsset` 登记到规范路径（`ForceCanonicalSceneFromAlias`），身体仍走 `CreateVisuals`，独立 Mod 才能接管。DLL 前缀 `EE0E7DD58D83`。

### 1.0.30.193 —— 别名兜底（当时以为修好了「猫 → 鸡煲」）
- `EnsureGameSceneOnTop` + `ProbeSceneHasSpine` + 私有别名路径 `res://__skin_changer_base/{hash}/{file}.tscn`；包名每次递增，避免同名 `LoadResourcePack` 不重新压栈。DLL 前缀 `3AE9F0004A8F`。

### 1.0.30.192 —— 第三个根因：按路径的资源缓存
- 结论：`AssetCache`（`PreloadManager.Cache`）按原样路径字符串长期持有，`ResourceLoader.CacheMode.Reuse` 同理；猫形态一旦进缓存，后面压包栈/写覆盖包都没用。
- 改法基础：`EnsureGameSceneOnTop` 写 `base_scene_{hash}_{seq}.pck` + `CacheMode.Replace` + `SetAsset`；`ProbeSceneHasSpine` 判断规范路径是否已真是原版 Spine。

---

## 2026-11-11

### 1.0.30.191 —— 校正包装配顺序：选中项覆盖把提权包的猫壳写回
- 复现规律：进游戏直接选「撑在地上的鸡煲」正常；先选猫再切鸡煲显示猫；先选别的再切鸡煲正常。
- 改法：`LargeProviderMountPlan` 带 `PromotedProviderIds`；选中项覆盖之后，对"属提权包、属游戏原包、且归属分组当前没选这个提供者"的路径用 `BuildGameBaselineOverlay` 写回（日志 `[提权] 已按游戏原包还原 N 条其它分组的规范路径`）；缓存刷新条件改为 `overlayPlanRebuilt || mountedDeltaFiles > 0`。DLL 前缀 `8F72FC9168DF`。

### 1.0.30.190 —— 场景缓存是第二根因（没修好）
- 新增 `RefreshCachedCreatureVisualScenes`：对覆盖层里的 `/creature_visuals/*.tscn` 用 `CacheMode.Ignore` 重读并 `SetAsset`。
- 结果：缓存确实刷了，但刷到的还是猫（选中项覆盖写回），留给 .191。DLL 前缀 `A1B93E01E4E6`。

### 1.0.30.189 —— midori 的奥斯提：预览 + 抢占鸡煲（第一轮）
- 依赖闭包允许空格：`SkinCatalog.EmbeddedResourcePathRegex` 不再把空格当终止符，`catimage/猫召唤 2/**` 回到闭包（600 → 648 文件），修掉 `No loader found resource: …猫召唤 2_00000.png`。
- 预览框支持场景型奥斯提：`Ui/OstyModelPreviewControls.cs` 增加 `TryLoadSceneForCurrentSelection / TryShowScene / MeasureSceneBounds / FitScene`。
- 校正包只按游戏原包还原提权路径（`BuildGameBaselineOverlay` 限定 `_baselineIndexes[0]`）。DLL 前缀 `6D61E87DCB60`。

### 1.0.30.188 —— 上述三项的开发版（问题单第 18 节起点）
- 与 .189 同一批改动，.189 为对外交付版本。

### 1.0.30.187 —— 收尾清理
- 删掉临时性能探针与调试残留，保留 `[外观诊断]` 一族日志与文档。四个部署位置一致，DLL 前缀 `64FAA0383C70`。

### 1.0.30.186 —— 每切一次写 630 MB → 分层增量
- 覆盖包改成增量层（`SkinService.MountOverlayDelta`）：换肤 49–171 ms、多数情况 0 写盘，修掉连续切换时的闪退/磁盘打满。

### 1.0.30.185 —— 随从换肤比例收尾 + 两条新发现
- 9.5-2 结案：代码改了，但"换随从皮肤偏小"在当前包里无法复现。
- 新发现（未修）：局内把奥斯提切到 `midori_black` 会把场景加载炸掉。

### 1.0.30.184 —— 9.5 遗留收尾
- Yuzuki 包作废、随从换肤不再沿用旧基准缩放。

### 1.0.30.183 —— 全量重建复测
- 冷启动 2.1 s / 热缓存 106–135 ms / 换一个提供者 15 ms ⇒ 结论：热缓存有效，不做"分组产物缓存"。

### 1.0.30.182 —— 拆分批量激活
- 启动时把"立即激活"与"延后激活"拆开（`DeferredProviderActivator`），启动阻塞 6.8 s → 3.45 s。

### 1.0.30.179 / .180 / .181 —— 性能探针、预加载、依赖闭包缓存
- `.179`–`.181`：`Core/PerfTrace.cs` 性能探针、`Core/SkinPreloader.cs` 预加载、依赖闭包缓存。

### 1.0.30.178 —— 覆盖包跨会话缓存
- 新增 `Core/OverlayCacheStore.cs`，覆盖包命中缓存时不再重新组装。

### 1.0.30.177 —— 随从兼容通用化 + 加载性能 + 写盘兜底
- 新增 `Core/SummonModCompat.cs`：随从皮肤只分"资源型 / 运行时型"两种情况，统一处理。
- 加载性能优化；磁盘满时不再崩溃（写盘兜底）。

### 1.0.30.176 —— 两个包的奥斯提部分补完
- 改 `Catalog/SkinCatalog.cs`：补齐场景依赖闭包与"随从私有场景映射"，让只提供私有路径皮肤的包（Yuzuki 等）也能被 osty 分组识别。
- 工具修复：`CatalogInspect --visual-overlay` 统计口径。DLL 前缀 `DD1FA37F1A53`。

### 1.0.30.175 —— 一批"外观显示≠实际"的修复
| 问题 | 修法 |
| --- | --- |
| 骨妹被强制变成 Orchis | 环境侧禁用 `3759170855`；代码侧 `GetActiveRuntimeProviders` 排除"只在随从分组被选中"的提供者 |
| 面板数值与实际模型不符、重置没反应 | 重置时一并删 `GroupTransformMemoryKey`（`__group_default__`） |
| 换肤后面板绑定旧节点 | `CharacterAppearanceScreen.RefreshTargetCreatureReference()` |
| 面板被手牌遮挡 | 面板移入 `CanvasLayer(105)` |
| 局内奥斯提下拉项比选人界面少 | 补 `OstyImpostorBridge.Options` 与"随机皮肤" |
| 局内切奥斯提无效 | 改走 `ApplyCompanionSelection`；独立 Mod 皮肤不重建；重建后 `ReapplyCompanionImpostorSkin()` |
| 战斗中奥斯提点不到 | 「下一个目标 ▶」按钮 `SelectNextAppearanceTarget` |
| 奥斯提 Orchis 皮肤带原版火焰 | `ApplySelectedVisualPostfix` 对随从分组只看本组选择 |
| 「撑在地上的鸡煲」不显示 | `OstyImpostorCompat.OwnsSummonBody()` 两条重建路径提前 return |
| 局内 Orchis → 鸡煲不即时 | `RebuildSummonBodyForImpostor()` + `OstyImpostorBridge.RefreshLiveSummons()` |
| 选角预览里 Orchis 本体带原版火焰 | `FrameworkModelPreview` 补 `ApplySelectedCreatureVisualPostfix` |

---

## 2026-11-10

### 1.0.30.167 —— 深夜：Orchis 全局补丁真因 + 随从视觉后处理
- `OrchisNecrobinderSkinMod.dll` 在 `Init` 里 `PatchAll()`，`Creature.CreateVisuals` 后置无条件换骨；它能绕过隔离是因为 `3759170855` 的 manifest **声明依赖它**（安全阀"被依赖则交回原加载器"）→ 禁用该 Fix Mod 后日志恢复 `已隔离皮肤提供者 Orchis…原 PCK 未全局挂载`。
- `ApplySelectedVisualPostfix` 对随从分组不再要求"全部分组选中"。
- 重建召唤物后必须再 `OstyImpostorBridge.ApplyQuiet` 一次（`ReapplyCompanionImpostorSkin`），否则精灵被重建覆盖。
- 遗留：随从组选「游戏默认」时基线资源数=0。

### 1.0.30.161 —— 「重置没反应」真凶 + 随从局内可换肤
- `SetCharacterCombatTransform` 写非默认值时同时写 `__group_default__`，重置只删 `options[optionId]` ⇒ 面板显示 100% 而模型还是旧值；改为默认值分支一并删组级记忆。
- 新增 `SkinService.CanSelectCompanionSkin`（解耦后允许随从换肤），选择走 `ApplySelection("osty", …)`。

### 1.0.30.159 —— 骨妹本体被换回旧包 + 滑条不动 + 邪教徒纹理
- `BuildOverlay` 恢复无条件基线回写；新增 `RequestFullOverlayReassert`（多分组提供者被替换/降级为随从专用时，下次重建自动扩成全部分组，日志 `外观一致性保护：…`）。
- `CharacterAppearanceScreen.RefreshTargetCreatureReference()` 重新绑定活节点。
- 新增 `Core/ProviderRuntimeCacheReset.cs`：选择变化时清空提供者程序集里的静态缓存（名字含 cache/applied/hurt）。
- 新增 `[外观诊断]` 日志族。

### 1.0.30.158 —— 随从包泄漏 + 外观面板缩放/重置
- 新增 `SkinCatalog.IsCompanionOnlyProviderSelection`：只被随从分组选中的提供者做 `replaceFiles:false` 低优先级挂载、永不置顶，`BuildOverlay` 跳过它的基线回写。
- 选择框改成绕矩形中心按 `size` 缩放；`OnTransformChanged` 排队期间先存值、`OnQueuedSelectionFinished` 再应用；设置面板移入 `CanvasLayer(105)`。

### 1.0.30.157 —— 双贞德包并存 + 外观变体 + 点角色切战损
- 两个贞德包（0.3.5-S / 0.3.6）可并存：`ProviderMenuGateCompat` 放行同契约变体的门控，`VariantHotkeyPoller` 以 0.05 s 轮询接管快捷键。
- 外观变体改为"设置型变体"；局内外观同步；已知缺口：选人头像不随战损档变化。

### 1.0.30.138 —— 回退一个有副作用的优化
- 某个省 ~1 ms 的优化会导致选人背景/预览/局内模型颜色不更新，已回退。

### 1.0.30.125 / .124
- `.125` 局内左上角头像随变体（a/b）变化，实机通过。
- `.124` 爆衣：b 在 16/80 时进入第 2 档，实机通过。

---

## 2026-11-09

### 1.0.30.107 —— 战士贞德双包（0.3.5-S / 0.3.6）兼容
- 区分"外观差分快换"（包自己设置，默认 `=`）与"点角色切形态"（`CharSelectCycle`，仅 b 有），避免把后者当成前者。
- a 的快捷键本来被包自己的 `SkinSelectionGate` 关掉；用 `ProviderMenuGateCompat` 放行，`CharSelectCycle.Attach/OnInput` 前缀保证点击轮换只属于包自己。
- `Core/VariantHotkeyPoller.cs` 接管快捷键（UI 会吃掉 `_input`），只在该包的变体家族里前进一格。

### 1.0.30.102 —— 骨妹四档血量换装（necrobinderHpWear）修复 + 奥斯提独立下拉
- 骨妹四档：根因是在"运行中的" SpineSprite 上换骨架，引擎要断上千条连接（实测 1182/2554/3487）→ 原生崩溃。改为 `pristine.Duplicate()` 预建独立精灵、进树前设好骨架、换档只切 `Visible`；新增 `BattleWear/SpineWrappers.cs` 用原生 `Variant` 调用即时释放。
- 皮肤切换器：新增「奥斯提」独立下拉 + 右侧预览框，把角色皮肤与奥斯提皮肤解耦；修选人头像串图、Orchis 背景动画不播。
- 把"拦截第三方在选人界面接管外观"的补丁提取成通用件。

---

## 2026-11-07

### 1.0.27.88 —— 垫层按相机缩放反向补偿
- 帝皇蟹房 `GetCameraScaling()=0.75`，canvas 0 的垫层只盖 75%；改为"垫层树里没有 `CanvasLayer` 时才按 `1 / GetCameraScaling()` 反向缩放"，有 CanvasLayer 的包不动。其它缩放 0.85/0.9 的 Boss 一并修好。

### 1.0.27.87 —— 别抽图层，整块垫在本体之后
- `.86` 只替换 `Layer_XX` 槽位导致帝皇蟹上半身被背景盖住（CZN 战场在 `CanvasLayer -1`，天空 z_index 2400+）。
- 改为：保留选中战场的完整节点（含它自己的 CanvasLayer），插到遭遇背景第 0 位，隐藏遭遇自己的 `Layer_XX` 布景，保留本体与 `Foreground`。

### 1.0.27.86 —— 尝试只换图层（失败，被 .87 取代）

### 1.0.27.85 —— 帝皇蟹 Boss 房卡死
- 根因：「背景即本体」的 Boss（`EncounterModel.HasCustomBackground`）被背景功能当成风景 `QueueFree()`，`Crusher.AfterAddedToRoom` 撞上已释放对象，战斗初始化中断。
- 修法：遭遇自带背景一律不替换（`EncounterOwnsBackground` / `CurrentEncounter`，三处入口统一走 `CanApplyActBackground`）；`CombatCrabSkinPatch` 写钳子引用前校验节点有效性。

### 1.0.27.84 / .83 —— 两项在干净树上重做
- `.84` `RemoveStaleProviderCharacterSelectControls` 增加 `character` 参数，运行时提供者跳过"清理 CharacterSelectOptionsPanel"（CZN 背景切换工具条）。
- `.83` `ShouldDeferCharacterIconResourceToExternalRuntime` 去掉 `GetRuntimeImagePath != null` 要求，非资源型运行时提供者一律让位（CZN 选人栏/顶栏头像）。

### 1.0.27.82 / .78
- `.82` `FrameworkSelectPresentationBridge.Reapply(...)` 调用；`.78` `VariantSceneAvailable` 守卫；两者是后来重做 .83/.84 的干净基线。

---

## 怎么回退

```powershell
cd 'D:\Storage\Desktop\工作2'

git log --oneline                     # 找版本对应的提交
git show <哈希> --stat                # 看那次动了哪些文件
git revert <哈希>                     # 撤销某次提交（推荐，历史不断）
git checkout <哈希> -- <文件路径>      # 只把某个文件恢复到旧版本
git checkout v1.0.30.200              # 回到某个标签看代码（只读，改之前先回 main）
```

回退代码之后必须：重建 → `LogicTests` 通过 → 复制到 4 处部署目录 → 重启游戏确认 `godot.log` 里的 `内测版本` 与提交相符。
2026-11-12 之前的版本没有 git 标签，只有本文件与交接文档的记录；那几天要"回退"只能改代码或改用 `D:\工作2026.11.10`、`D:\工作2026.11.11` 里的历史安装包。




























