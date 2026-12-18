# 未完工事项 · AncientWaifus 静态背景

**归属 hy，暂缓处理。** 白猫本次只留分析，未改先古分组、原作者补丁、场景布局或缩放。字体问题独立验收。

## 玩家反馈与证据

玩家描述第二幕第一次进商店和第二幕转第三幕时发现显示异常，未提供先古画面的截图。涉及 [AncientWaifus](https://steamcommunity.com/sharedfiles/filedetails/?id=3748235030) 0.3.7、皮肤切换器 1.0.46.4 和游戏 v0.115.0。

- 玩家日志 `godot (17).log` 第 4636 行，独立场景 `072/scenes/events/background_scenes/tanx.tscn` 通知外部资源 UID 不匹配，降级使用路径。
- 第 4682 行记录 Tanx 场景及贴图共 2 项，6 个文件。第 4691 行显示配置、实际生效与下拉选中项都是 AncientWaifus。没有证据证明图片读取失败或选错皮肤。
- 商店触发了独立的字体问题。先古布局差异在未进入商店的离线场景中也能出现，目前不能据此判断商店引起先古显示异常。

## 已定位的风险

作者对静态背景安装 `AbsoluteLayoutEnforcer`，按视口重新布局。由切换器直接实例化资源时可能跳过这一步。`Core/Features/Ancient/AncientCompendium.cs` 内 `ManagedAncientStaticBackground.Fit` 的已有补偿检查 `/waifu_assets/neow/animations/backgrounds/neow/neow_background.png`，只覆盖 Neow。Tanx 已有可选分组，问题可能在场景实例化后。

在 1920 × 1080 视口模拟 Tanx 时，原布局的背景上沿约为 99.4，宽约 2278.4。套用作者布局后上沿为 0，宽为 2560。该结果是模拟值，尚未与玩家画面核对。

| 类型 | 范围 | 当前判断 |
| --- | --- | --- |
| 静态，已有补偿 | Neow | 作为回归对照 |
| 静态，有模拟数据 | Tanx | 优先核实上沿留空、裁切或偏移 |
| 静态，结构相似 | Pael、Darv、Nonupeipe、Vakuu | 待逐个核实，不能直接判定复现 |
| Spine 动画 | Orobas、Tezcatara | 分开核查，避免套用静态布局 |

## 后续可复核的步骤

1. 先拿到玩家截图、窗口模式、分辨率和先古名称。用相同先古对比作者独立加载和切换器选中该皮肤两种情况。
2. 不进商店直接触发 Tanx，再重走第二幕商店到下一幕的路径，记录贴图矩形、锚点、裁切与校正节点是否存在。
3. 如确认属于静态布局，核对窗口缩放、宽屏、图鉴、切回原版、重复进出和已安装作者校正节点时是否重复校正。保留 Neow 以及两名动画先古的原有表现。

未向工坊发布，未直接联系第三方作者。
