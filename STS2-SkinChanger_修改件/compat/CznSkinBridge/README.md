# CZN × Skin Changer 独立兼容补丁 1.1.2

用于皮肤切换器和 Pelleas 的 CZN 系列。支持蕾伊（Rei）及沿用相同注册方式的新角色皮肤。补丁不包含皮肤、音乐、CznCore 或游戏文件。

## 安装

1. 安装皮肤切换器、CznCore 和需要的皮肤。蕾伊至少需要 CznCore 2.4.4，建议使用已验证的 2.5.5 或更新的兼容版本。Mei Lin 需要 Watcher，Nine、Olga、Tiphera 需要 RitsuLib，Hilde 需要包含愚者的游戏版本。
2. 本地安装时先退出游戏，把 WhiteCat.CznSkinBridge 整个目录放入游戏的 mods 文件夹。更新时将旧文件夹移到 mods 外再替换。已订阅本补丁时只保留一种安装方式，不要单独安装 Source。
3. 先启用皮肤切换器和 CznCore，再启用本补丁，最后启用所需的 CZN 系列包。保存顺序，完全退出并重新启动游戏。

若日志出现 `[CznSkinBridge] Detected 0 skins`，请检查对应角色包是否启用，搜索该包的 ID 和 `disabled in settings`。只开启核心和补丁无法提供角色皮肤。两个作者做的同名皮肤应按模组 ID 区分，排查时只保留目标包。若仍有问题，请切换到出错的角色并截图，退出后保留这次的 godot.log。

## 1.1.2 选人界面

- 修正 Narja 和 Rei 预览过小、残留原版蓝火、跟随角色时出现原版骨手的问题。人物、材质和随从按当前角色包读取，手动指定奥斯提时保留手动选择。
- 修正 Arabella 叠加 Harmony 标记导致的选人视频缺失，仅在启用该包时处理。
- 修正 Veronica 复制选人面板时隐藏当前模型的问题。避免切换预览时重复释放事件。

建议使用皮肤切换器 1.0.48 和 CznCore 2.5.5。旧版切换器若只内置早期适配接口，仍沿用其内置逻辑。这里的改动只作用于选人页。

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

补丁从已启用的 CZN 角色外观包读取角色和模型信息。包需沿用 CznCore 的注册接口、命名规则、同名 DLL 和 PCK，且能明确识别角色本体。遇到多个无法区分的身体模型会跳过该包并记录提示。独立玩法角色、敌人包、主菜单和界面包不作为角色皮肤登记。

## Installation

Version 1.1.2 fixes undersized Narja and Rei previews, leftover blue flames and the vanilla hand in follow mode. Explicit companion selections take priority. It also supports the private Arabella and Veronica preview actors. Use Skin Changer 1.0.48 and CznCore 2.5.5 for these menu changes. Both RitsuLib packs require game 0.115.0 or later.

Install Skin Changer, CznCore and the desired CZN packs separately. Rei requires CznCore 2.4.4 or later. This build was tested with 2.5.5. Keep one copy of this patch. Load Skin Changer and CznCore first, then this patch, then the individual CZN packs. Restart after changing the load order. Select Rei under Necrobinder. Follow mode previews Coco for Rei and Elysion for Narja.

New CZN character skins using the same bootstrap, naming and body resource conventions are detected automatically. If a skin is missing, check the [CznSkinBridge] entries in godot.log.