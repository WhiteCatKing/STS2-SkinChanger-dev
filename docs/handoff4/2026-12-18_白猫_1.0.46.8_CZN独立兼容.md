# CZN 独立兼容补丁 1.0.0 · 皮肤切换器 1.0.46.8

## 交付状态

Pelleas 系列适配已从切换器移至可选补丁。[工坊条目 3858157447](https://steamcommunity.com/sharedfiles/filedetails/?id=3858157447) 已提交，官方状态服务尚无记录，未确认其他账号可下载。本地已安装两个包，只更新了独立补丁的工坊条目。

## 分支与提交

分支 `fix/czn-standalone-20261218` 已推送，提交 [cdb65a72](https://github.com/WhiteCatKing/STS2-SkinChanger-dev/commit/cdb65a72c1903586c4e262aa88e422ac0d83f78a)，基于 `76e07140`。内测版本 1.0.46.8，公开清单 1.0.46，程序集接口号 1.0.44.0。主包未更新至创意工坊。

## 改动须知

- 主包移除 CznCore 专用扫描、选角和模型预览、商店归属、卡图、Style UI 遗物图鉴及能量控件、旧 Hilde 先古对话适配。主包不再监听这些程序集或载入独立补丁。其他作者的 TipheraSkin 以及可供不同模组使用的通用怪物、背景和角色处理保留。
- SkinPresentationApi 供可选扩展登记外观及交给游戏原生处理的包。ManagedSkinModLoader 只更新登记范围内的缓存。开局房间尚未创建时，暂缓读取房间类型，避免首次刷新地图音乐报错。
- 外置代码在 STS2-SkinChanger_修改件/compat/CznSkinBridge。Bridge 登记八款皮肤与原生包。AppearanceRouting 在 CznCore 的角色选择和玩家局内选择两处同步当前外观。LegacyDeclaration 补上工坊 1.0.46.4 漏识别的 Rin，复用其现有适配。RoomPresentation 仅接受角色自己的隔离骨架，处理未选中 Hilde 的对话及其他角色在商店跳过处理后的空返回值。没有改写 CZN 文件。
- 移除专用适配不等于屏蔽作者。没有独立补丁时，通用扫描仍会发现卡图等资源，不保证两套外观系统能共存。卸载独立包后重启即可停用专用兼容。
- 本地安装路径为游戏 mods/WhiteCat.CznSkinBridge，切换器和 CznCore 在前，补丁在中间，角色、敌人、主菜单和界面包在后。用户设置只新增一个本地补丁位置，原顺序、其他开关和游戏进度保持原样。临时增加的 7 个作者条目和 1 个补丁订阅均已取消。比对 15 个条目的订阅和禁用标记，与测试前一致。不要同时启用本地版和订阅版。
- 工坊页面、原始封面和项目编号保存在补丁工程的 Workshop 子目录。发布内容取交付 ZIP 解压后的完整目录，不要把开发工程或主包交给工坊。后续更新沿用 3858157447，切勿使用主包发布器的默认工坊编号。

## 验证

- Windows 游戏 v0.115.0 public-beta，隔离存档。Steam 账号 76561198259173943 发布的游戏条目共 15 个。8 款皮肤先后选中、切回原版，逐个核对预览节点和模型资源。铁甲战士从两个菜单交叉切换 Rin 与 Chizuru。Rin 走过商店、营地和战斗，Hilde、Chizuru 与三名玩法角色另行进商店和战斗。核对敌人模型、战场、主菜单、界面和前置。下表按实际检查范围记录。
- 正式和测试版引用构建均通过，共 75 组门禁。另用实物包在两套引用下验证 8 款角色资源、UI 排除、200 次嵌套归属切换和 HUD 绑定。外置与内嵌源代码分别构建。实机分别运行本地外置、内嵌、当前工坊版切换器以及订阅版补丁。工坊下载 14 个文件和本地发布目录完全一致。最后一轮禁用本地副本，从工坊目录加载补丁，在 Chizuru 实战中核实身体资源和 ChizuruCombatIdleEffects 节点。Chizuru 包内有原版路径的铁甲商店骨架，运行时使用该路径的隔离副本。15 种标题与描述已回读，两个必需前置已回读。
- 复测路线为选角菜单连续选择 Rin、Chizuru、Rin、原版，然后从 CZN 菜单反向选择。预期头像、预览、商店、营地和战斗只出现当前外观。再任选一个独立角色开始游戏，预期保留其原有角色机制。首次进入营地需关掉教程再进入战斗。
- 早期脚本在营地教程仍显示时强制跳房，战斗教程无法添加。改为确认弹窗关闭后复测，战斗处于进行中，战斗教程正常出现。日志还记录了无关旧模组 Chaos_XC_necrobinder01 的分支限制，以及测试退出时引擎的资源清理提示。部分场次在游戏 Common 预加载期间出现引擎 Invalid Task ID，随后 843 项预加载完成，未中断开局或战斗。未判定与补丁有因果关系。

## 上游变化的影响

无需修改 Pelleas 的模组。若 CznCore 再次更改角色标识、外观接口或骨架路径，优先在独立补丁的登记表和接口检测处复核。主包作者可独立安排主包更新。

## 未完成、待确认

官方状态服务尚无记录，未确认其他账号可下载。实机使用本机已安装的测试分支。正式分支只做了构建、门禁和真实模组文件检查。未进行真人联机、全流程通关、逐个敌人或所有服装的画面验收。103 是敌人外观分组的识别数量。Nine 战斗中的骨架未返回静态资源路径，验证依据为实际角色节点、怒气条和商店骨架。

## 后续安排

本次没有待定的兼容范围。需要发布主包时另行安排，不用重复上传独立条目。

## 逐项检测

| 已安装版本 | Steam 条目 | 检查内容 |
|---|---|---|
| CznIroncladRinSkin 1.1.0 | [3855415628](https://steamcommunity.com/sharedfiles/filedetails/?id=3855415628) | 选中、预览骨架、切回原版、双菜单互切、商店、营地、战斗 |
| CznOlgaCharacter 2.4.0 | [3843262230](https://steamcommunity.com/sharedfiles/filedetails/?id=3843262230) | 保留独立角色，单独开局、商店、战斗 |
| CznFoolHildeSkin 2.4.0 | [3840027648](https://steamcommunity.com/sharedfiles/filedetails/?id=3840027648) | 选中、预览骨架、切回原版、内嵌版开局、先古对话、商店和战斗 |
| CznRegentHeidemarieSkin 2.4.0 | [3826012249](https://steamcommunity.com/sharedfiles/filedetails/?id=3826012249) | 选中、预览骨架、切回原版 |
| CznSilentTressaSkin 2.4.0 | [3826012071](https://steamcommunity.com/sharedfiles/filedetails/?id=3826012071) | 选中、预览骨架、切回原版 |
| CznIroncladChizuruSkin 2.4.0 | [3826011833](https://steamcommunity.com/sharedfiles/filedetails/?id=3826011833) | 选中、预览骨架、切回原版、双菜单互切、工坊订阅版开局 |
| CznCore 2.4.0 | [3826011578](https://steamcommunity.com/sharedfiles/filedetails/?id=3826011578) | 2.4 外观选择、局内读取与原版回退 |
| CznNineCharacter 3.4.0 | [3815657213](https://steamcommunity.com/sharedfiles/filedetails/?id=3815657213) | 保留独立角色，单独开局、商店、战斗 |
| CznTipheraCharacter 3.4.0 | [3799519206](https://steamcommunity.com/sharedfiles/filedetails/?id=3799519206) | 保留独立角色，单独开局、商店、战斗 |
| CznWatcherMeirinSkin 2.4.0 | [3789216478](https://steamcommunity.com/sharedfiles/filedetails/?id=3789216478) | 选中、预览骨架、切回原版 |
| CznEnemySkin 3.6.0 | [3783041069](https://steamcommunity.com/sharedfiles/filedetails/?id=3783041069) | 103 个分组、实战敌人和战场模型、地图和战斗音乐 |
| CznMainMenu 1.6.0 | [3774940754](https://steamcommunity.com/sharedfiles/filedetails/?id=3774940754) | 主菜单背景宿主及操作区 |
| CznNecrobinderNarjaSkin 2.4.0 | [3771061301](https://steamcommunity.com/sharedfiles/filedetails/?id=3771061301) | 选中、预览骨架、切回原版 |
| CznStyleUI 3.9.0 | [3771060891](https://steamcommunity.com/sharedfiles/filedetails/?id=3771060891) | 菜单控件、商店手部、战斗 HUD 和两个图鉴入口 |
| CznDefectSerenielSkin 2.4.0 | [3761681399](https://steamcommunity.com/sharedfiles/filedetails/?id=3761681399) | 选中、预览骨架、切回原版 |

## 文件校验

- Gurio.SkinChanger.dll SHA-256 `8135abf7ca24acc5e83e62e735715e37906b9fc3c05872628e8c59a423e6c0bb`
- WhiteCat.CznSkinBridge.dll SHA-256 `43f669638c6803d6547442dd62170090f5eb7f551fa1f130f3810e3d709bdf43`
- WhiteCat.CznSkinBridge-1.0.0.zip SHA-256 `4b4786cdab30fa3debdb1e179470639f6f8c9c2da04cdbdd0c92b690c040b583`
