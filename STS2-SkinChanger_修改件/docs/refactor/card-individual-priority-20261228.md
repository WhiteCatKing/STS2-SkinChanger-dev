# 单卡优先级移植记录

[S1nnerfps 的 PR #3](https://github.com/WhiteCatKing/STS2-SkinChanger-dev/pull/3) 的弹窗与服务基于 1.0.44。1.0.48.2 把外部异画按包归类，普通卡面还可能带配套异画。只移植旧版的普通卡选择逻辑，启用异画库时会绕过单卡顺序。

- `CardSkinControls.cs` 保留原图鉴分类箭头、开关、工坊入口和刷新诊断。为模板另设入口。单卡预览与下拉框共用 PreviewSelection，在临时作用域内完整刷新。无静态图的外部来源可能没有缩略图，悬停仍走大卡预览。
- `CardIndividualPriorityPolicy.cs` 与 `SkinService.CardIndividualPriority.cs` 负责排序、持久化、锁定及批量复制。选中原版、显式选包、其他分类、无覆盖、重复卡和锁定卡不会被批量覆盖。
- `SkinService.cs`、`SkinService.ExternalCardSignatures.cs` 通过 GetOrderedCardEntriesLocked 对当前分类条目排序，沿用原有仲裁。按包排序和具体图预览分开。保留先古牌跨分类的先后次序。
- `SkinConfig.cs`、`SkinService.CharacterSkinBundles.cs` 处理排序、锁定、模板和预设。配置保存失败时回滚。模板不随分类预设切换。
- `CardIndividualPriorityPolicyTests`、`IndividualCardPriorityTests.cs`、`SignatureCardCompatTests`、`TinkerCardArtTests` 覆盖旧记录、异画库开关、预设往返、模板与真实资源选图。
- 界面文字在 `ModLocalization.CardIndividualPriority.cs`，共 15 个语言键。原作者为 S1nnerfps，原始提交 `fe2458de50f7cb43c69cde5a573ec25e5cf2204e`。

## 验证

正式版 Release 和测试版 ReleaseBeta 均为 0 警告、0 错误，逻辑、完整运行时及各 20 项独立测试均通过。合并统计 75 项，69 项 PASS，6 项 PASS+EXT，无失败、跳过或缺口。PASS+EXT 表示还有外部包检查，未穷尽所有第三方包。

两套引用均另测储君 90 张配套异画、麻薯 2.3 的三种形态与九分支测试包、Solovey 和徐芸的内嵌接口、十字军与贞德两种实包。本机测试目录、两个安装包和工坊暂存目录已与正式版构建核对。主 DLL SHA-256 为 `3551D353F9CDEAD537C53A35BAB1CED02BEAE930E6C6A669117A196257FB71F8`。未启动游戏。

## 实机检查

1. 启用两个覆盖同一张卡的卡包。用图鉴分类箭头和勾选框调整顺序，确认未设置单卡排序的卡牌立即跟随。
2. 打开卡牌详情，悬停不同来源的缩略图，核对大卡、移出恢复和切换下一张时的显示。手动给一张卡排序，确认同分类其他卡不变。关闭排序第一的来源，应顺延到下一项，重新打开后恢复。
3. 分别准备锁定卡、指定原版的卡、手动指定包的卡、跟随分类的卡和筛选外的卡。编辑批量模板，确认点击应用前不改变显示。应用后只有筛选范围内未锁定且未手动指定的卡采用模板。检查“仅看已锁定”和锁头角标。
4. 保存预设、更改顺序并解锁，重启后应用预设，核对单卡顺序和锁定。对“太阳打击”切换异画，检查“疯狂科学”的三种形态与效果分支。
