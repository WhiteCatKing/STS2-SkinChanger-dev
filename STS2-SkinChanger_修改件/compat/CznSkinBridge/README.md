# CZN × Skin Changer 独立兼容补丁 1.1.7

用于皮肤切换器和多位作者制作的《卡厄思梦境》（Chaos Zero Nightmare）角色皮肤。补丁不包含皮肤、音乐、CznCore 或游戏文件。

## 安装

1. 安装皮肤切换器、CznCore 和需要的皮肤。使用新版角色包时请配套更新 CznCore，Rin 1.3.0 和 Rei 1.1.1 要求核心至少为 3.0.2。Mei Lin 需要 Watcher，Nine、Olga、Tiphera 需要 RitsuLib，Hilde 需要包含愚者的游戏版本。
2. 本地安装时先退出游戏，把 WhiteCat.CznSkinBridge 整个目录放入游戏的 mods 文件夹。更新时将旧文件夹移到 mods 外再替换。已订阅本补丁时只保留一种安装方式，不要单独安装 Source。
3. 先启用皮肤切换器和 CznCore，再启用本补丁，最后启用所需的 CZN 系列包。保存顺序，完全退出并重新启动游戏。

日志中的 `Detected` 统计 CznCore 角色皮肤，`Independent candidates` 列出识别到的独立包。若缺少某款皮肤，请搜索该包的 ID 和 `disabled in settings`。两个作者做的同名皮肤应按模组 ID 区分。若仍有问题，请切换到出错的角色并截图，退出后保留这次的 godot.log。

## 1.1.7 界面设置

如果 CZN - Style UI 在本补丁之前被皮肤切换器识别成卡面包，补丁会在启动期间把该实例交回游戏加载，恢复 CZN Mod 设置中的界面设置页。无需改动切换器、CznCore 或作者包。此修复需要切换器提供原生包注册接口。

更新后重启游戏。出现 `Restored isolated CznStyleUI` 表示已补载。正常顺序下无需补载。若仍缺少设置，请确认只启用一份补丁和一份 Style UI，并将本补丁移至 Style UI 之前，重启后查看日志。已禁用、加载失败或无法确认归属的包不会被强制启用。

## 1.1.6 选人预览和房间换装

- 赛雷妮尔在选人页左下角切换服装后，中间的模型预览会重新读取当前服装的骨架。切回默认装时恢复基础模型。无需在上方重新选择皮肤包。
- 商店和火堆允许 CznCore 在房间专用模型上应用所选服装。动作、比例和隐藏部件仍由作者的房间设置控制。
- 同样支持通过 CznCore 提供独立换装骨架、使用切换器标准角色预览的皮肤。独立作者自建的换装按钮和模型需要另行验证。

复测时请在选人页切换“默认 → 夏装 → 默认 → 夏装”，确认左下角和中间的小人服装一致。选定夏装后新开一局，观察商店和火堆，再退出并继续游戏检查存档。两处小人的动作和朝向可以不同。排查时可在 godot.log 中搜索 `[CznSkinBridge] Preview outfit`。

## 1.1.5 火堆随从和多作者支持

- 使用皮肤切换器 1.0.48，选择 Rei，将奥斯提设为“跟随角色皮肤”。火堆会复用包内 Coco 的 `idle_loop`。手动指定“游戏默认”或其他随从时，保留手动选择。Coco 无法加载或播放时保留奥斯提。
- CznCore 皮肤可以使用自己的包名。补丁会检查注册接口、目标角色和本体骨架。火堆特效也能按同名的骨架和图集配对读取。
- 独立包沿用切换器的角色列表。商店骨架缺少 `relaxed_loop` 时，补丁会检查场景指定的待机动作是否可用。阿拉贝拉指定了 `idle`，独立版蒂菲拉指定了 `stop`。
- 建议复测火堆里跟随、手动默认、其他随从、重新跟随的切换过程，再切换角色皮肤。联机时请确认左右两侧的随从位置、朝向和蓝火。旧版切换器的内置兼容分支没有这些新增功能。

## 1.1.4 商店和火堆

- 阿拉贝拉 1.2.2 的商店场景复用角色骨架。原版待机动作 `relaxed_loop` 不存在时，按作者的设置播放 `idle`，保留其他动作。
- Rei 的火堆模型支持原版场景中的 `Necro` 节点。角色换好后隐藏原版头部蓝火。
- 千鹤的火堆前后景特效可直接读取包内已导入的骨架资源。

安装后可先用阿拉贝拉进入商店，再切回默认并重选阿拉贝拉，确认两次都能循环待机。火堆中从 Rei 切到 Narja、默认，再切回 Rei，确认人物和蓝火随选择更新，休息和锻造按钮可用。

## 1.1.3 兼容 CznCore 3

- 增加对新版 Rin 注册方式的识别。铁甲战士的列表可同时显示 Rin、千鹤和 Arabella。
- 保留 CznCore 的商店事件，让 Hilde 和 Rei 能换上对应模型，Tressa、Heidemarie 和 Narja 按各自的商店比例显示。Narja 和 Rei 的模型生效后隐藏原版蓝火。
- 在战斗外败北时，若切换器已装好角色骨架，继续由 CznCore 设置比例和败北动画。

建议将模型缩放保留在 100% 复测。先在选人页切换铁甲皮肤，再在商店依次切换 Narja、Rei、游戏默认和 Narja。默认骨妹应恢复蓝火。另检查在事件中败北时的模型大小。

若铁甲皮肤仍缺失，选中铁甲并切换一次皮肤，查看本次 godot.log 中的 `[CznSkinBridge] Menu ironclad`。每组首次刷新时记录一次。`visible` 表示已列出，`hidden` 表示已收录但未显示，请检查皮肤合并或皮肤包中的隐藏来源设置。`missing` 表示角色目录里没有对应的包。反馈时请保留同次启动的日志和截图。

## 1.1.2 选人界面

- 修正 Narja 和 Rei 预览过小、残留原版蓝火、跟随角色时出现原版骨手的问题。人物、材质和随从按当前角色包读取，手动指定奥斯提时保留手动选择。
- 修正 Arabella 叠加 Harmony 标记导致的选人视频缺失，仅在启用该包时处理。
- 修正 Veronica 复制选人面板时隐藏当前模型的问题。避免切换预览时重复释放事件。

旧版切换器若只内置早期适配接口，仍沿用其内置逻辑。以下为选人页检查步骤。

- 在 CznCore 设置中开启语音，依次选择千鹤、Tressa、Heidemarie、Narja、Sereniel、Hilde 和 Mei Lin。每次等待该套背景自带的语音播完。快速切人只应留下最后一人的声音。关闭语音后应保持静音。
- 选择 Narja，奥斯提设为跟随角色，检查人物和 Elysion 各占一个预览框。改成游戏默认或其他随从，确认手动选择优先。切回 Rei 或原版时检查是否有残留。
- 在 Narja 动态背景点按人物，移动两个预览框，切换分辨率，检查对话框、尾巴和文字位置。
- 装有对应角色包和所需 RitsuLib 时，在铁甲战士下选择 Arabella，再选择独立角色 Veronica，预览应播放各自的待机动作。两包均要求游戏 0.115.0 或以上。

## 验收蕾伊

- 在亡灵契约师的角色皮肤列表中选择 Rei，确认角色预览随选择变化。进入战斗召唤奥斯提，检查是否出现 Coco。
- 选择 Narja 或游戏默认，确认预览、进场模型和随从恢复为该选择对应的外观。再切回 Rei 检查是否正常。
- 有其他随从皮肤时，奥斯提下拉框中选择“跟随角色皮肤”即可预览 Coco。没有其他随从选项时默认跟随。本补丁没有额外创建独立的 Coco 皮肤选项。
- 若列表缺少蕾伊，请先确认已安装并启用 Rei，检查加载顺序及重复安装。可在 godot.log 中搜索 [CznSkinBridge] 和 CznNecrobinderReiSkin。反馈时请附当次日志及各模组版本。

## 自动识别范围

补丁只处理启用的纯外观包。CznCore 路线需要同名 DLL 和 PCK、可识别的注册接口及唯一角色本体。独立包通过清单中的 CZN 标识和包内角色资源识别，角色列表仍需切换器本身支持。商店适配需要可读取的场景、明确的私有骨架和可用的待机动作。自定义脚本、多义资源、缺少随从资源的包无法保证自动适配。独立玩法角色、敌人包、主菜单和界面包不作为角色皮肤登记。

## Installation

Version 1.1.6 refreshes the center model preview when a CznCore outfit changes. It also lets Core apply the selected body to private shop and rest-site models. Test Sereniel by switching between her default and summer outfits, then start a run and check both rooms.

Version 1.1.5 adds Coco to Rei's rest site in follow mode on Skin Changer 1.0.48. Manual choices take priority. It recognizes additional CznCore naming conventions and reads supported shop idle animations from independent CZN skins. These packs must already be selectable in Skin Changer. CznCore remains required for this patch.

Version 1.1.3 detects the new Rin registration, preserves CznCore shop events and lets Core finish scaling bodies already loaded on the standalone defeat screen. Check Narja and Rei in the shop at 100% scale. The blue flame should return only when switching back to the default Necrobinder. If an Ironclad skin is missing, switch once and look for `[CznSkinBridge] Menu ironclad` in godot.log. A hidden entry can be a source hidden by a merged skin or a bundle.

Install Skin Changer, CznCore and the desired CZN packs separately. Use Skin Changer 1.0.48 and match Core to the skin versions. Rin 1.3.0 and Rei 1.1.1 require CznCore 3.0.2 or later. Keep one copy of this patch. Load Skin Changer and CznCore first, then this patch, then the individual CZN packs. Restart after changing the load order. Follow mode previews Coco for Rei and Elysion for Narja. Manual companion choices take priority.

New CZN character skins using the same bootstrap, naming and body resource conventions are detected automatically. If a skin is missing, check the [CznSkinBridge] entries in godot.log.
