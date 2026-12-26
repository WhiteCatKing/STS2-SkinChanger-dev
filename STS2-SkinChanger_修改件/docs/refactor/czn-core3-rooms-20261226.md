# CZN 独立兼容补丁 1.1.3

## 玩家反馈与定位

切换器 1.0.48、补丁 1.1.2、CznCore 3.0.0。日志第 1508–1509 行显示八套角色包中跳过了 Rin 1.2.0。第 1516–1517 行中，千鹤和 Rin 预检视觉组都为 0，Rei 也为 0，但第 3163–3164 行已成功应用 Rei 战斗模型。预检早于补丁注册，不能单凭该计数判断最终下拉框。第 671 行 Arabella 被禁用，截图中却已选中，日志和截图至少有部分来自不同配置。

第 1827 行中，切换器移除了 CznCore 的 NMerchantCharacter._Ready 和 NFakeMerchant.AfterRoomIsLoaded 两个回调。商店无法收到皮肤绑定或缩放事件。战斗外败北另有一条路径，StandaloneDefeatPresentation.Apply 仅在 BodyAppearanceResources.Apply 返回成功时处理缩放和动画。切换器先装好骨架后，核心可能因无需再次替换而跳过这一步。

## 实现范围

- SkinDiscovery.Read 兼容 SkinPresentation 和原有 CharacterSkinModBootstrap。保留包名、依赖、玩法属性、角色类型及唯一骨架路径校验。旧 DLL 在本机 Rin 1.3.0 上复现跳过，更新后可识别。
- CznPresentationBridge.ReapplySelection 在各组首次刷新时用 MenuStatus 对照原始和可见选项。日志区分 visible、hidden、missing，保留合并和皮肤包的隐藏来源设置。
- RoomPresentation.PreserveShopEvents 仅保留 CznCore 的两个事件发布方法。玩家归属、皮肤启用和普通商人补丁的清理仍走原有判断。
- FinishRoomBody 仅对当前玩家生效的角色处理。Narja、Rei 在商店隐藏 HeadBoneNode/SteppedFireMix_dark。原版 NNecrobinderVfx.UpdateFlameVisibility 会在切换动画时重新显示父节点。战斗外败北只对匹配的骨架和结算界面放行核心的后续步骤。未新增缩放倍数。

## 离线结果

- run-gates.ps1 双引用通过。两边均构建成功、逻辑测试和完整运行时通过，各 20 组分项通过。合并 69 PASS、6 PASS+EXT，失败、未跑和缺口均为 0。PASS+EXT 只覆盖内置部分，未逐一运行其他模组的外部样本。
- CznCompatibilityTests 使用同一正式版构建的补丁 DLL。两套游戏程序集各配 CznCore 2.5.5 和 3.0.2，共四轮。游戏资源使用本机 0.115.0 的 PCK。九套角色、Arabella 和 Veronica 均通过。混装时铁甲可见 Arabella、千鹤和 Rin。验证商店事件在清理后保留，其他商人回调仍受原规则限制，检查私有路径、原版路径、跨角色拒绝及玩家归属。两套引用的战斗 HUD 专项通过。
- 两套游戏引用、两套核心、切换器 1.0.46.4、1.0.46.8 和 1.0.48.0 各跑外置与内嵌，共 24 组重复初始化和三款角色声明检查通过。旧版内置适配仍由切换器处理。
- 补丁 DLL SHA-256 为 `8EA2F7C9CCE076EACBAF59DD10A8ABAD66CE482953AF65121480066B5BF6B33A`。

## 实机待验

未启动游戏。未取得反馈中完全一致的 CznCore 3.0.0、Rin 1.2.0 和 Rei 1.1.0，千鹤单独缺席没有复现。未改切换器本体、作者包或玩家配置。

1. 使用切换器 1.0.48、CznCore 3.0.2 和配套新皮肤。铁甲选人页切换千鹤、Rin、Arabella、默认，再切回 Rin。核对立绘、小模型、重启选择和日志中的 Menu ironclad。
2. 商店缩放 100%，依次检查 Hilde、Heidemarie、Tressa、Narja、Rei。后两者来回切换并等动画循环，蓝火应消失，换回原版后应恢复。核对假商人、多人同角色不同皮肤和手动缩放。
3. 分别在事件和战斗中败北。事件页模型应正常缩放并播放败北动作，战斗页不得二次放大。
