# 皮肤切换器兼容指南（给 Mod 作者和你的 AI）

适用于《杀戮尖塔 2》皮肤切换器 1.0.47（`Gurio.SkinChanger`）。核对游戏正式版 v0.111.1 和测试版 v0.115.0 时，请用各自的原版资源和方法签名。常规资源包可以独立发布，无需引用切换器 DLL。

## 0. 给 AI 的说明

1. 先看清单、PCK、DLL 和图片，再用第 2 节判断包的类型与加载方式。按包的类型查第 3–5 节。
2. 静态核对 DLL 的实际补丁目标、参数、资源路径和节点归属。联机区分观察端本机、实际目标玩家、随从主人；别把包已加载当成目标正在用它。
3. 按第 9 节逐项输出「符合 / 不符合 / 不适用」。对不符合项给出文件、方法或路径，以及最小改法。仅靠静态检查无法确认的行为，标为待实测，并给出第 7 节的复现步骤。

## 1. 切换器对你的包做了什么

切换器应排在需要隔离的皮肤包之前。对符合条件、被整包接管的包，它接过游戏原有的 PCK 挂载和 DLL 激活，按选择提供资源与行为。识别 DLL 时读静态元数据与 IL，激活才执行作者代码。内容 Mod、框架和工具可继续由游戏加载；部分原生加载的包也能提供独立可选部件。

**联机外观在每台机器上独立决定。** 1.0.47 不广播皮肤选择或传输皮肤资源。观察端可在局内单独替队友选外观。队友本体优先用观察端的手选，其次用该端入局时的快照，最后回退原版。选择存于本地，并可在继续同一联机存档时恢复。你的包可能因队友需要而激活，即使观察端本机角色没选它。按目标对象解析归属，见 5.5、5.7。

## 2. 怎样才会被认成皮肤

### 2.1 清单

用游戏能识别的清单。用可作文件名的非空 `id`，避免空格、路径分隔符和保留名称；`name` 用于显示。纯外观包显式写 `affects_gameplay: false`，照实填写 `has_pck`、`has_dll` 和依赖。推荐把 `<id>.pck`、`<id>.dll` 与清单放在同一目录。版本要求见 6.8。

### 2.2 什么时候会被认成皮肤

已有对象的规范资源、可匹配的卡图，以及受支持的声明式资源都可以提供识别证据。带 DLL 的整包角色皮肤也可通过显式的 `CharacterModel.CreateVisuals` 补丁识别；没有规范资源时，需要能从 DLL 静态定位目标角色。另一种可识别的写法是同时提供规范角色资源、战斗呈现回调（`NCreature._Ready` 或 `SetAnimationTrigger`）和选人回调（`NCharacterSelectScreen.SelectCharacter` 或 `NCharacterSelectButton.Init`）。只加一个通用生命周期补丁并不足以表明包替换了角色外观。

### 2.3 可能不被隔离的情况

玩法包、定义新卡牌或角色等游戏内容的 DLL、被其他 Mod 当成必需依赖的包，以及缺失必需依赖或已先于切换器加载的包，可能交由游戏原生加载。只改全局资源加载管线、或只改骨架路径但缺少可识别外观的 DLL 也不宜依赖托管隔离。PCK 读取器支持格式 2–4；加密、稀疏或损坏的包不作为有效识别依据。无清单的 Card Art Editor 包见 4.3。

## 3. 资源放在哪里（纯 PCK 就能做的皮肤）

按目标版本的实际 `res://` 路径覆盖已有对象。导出时保留 `.import`、`.remap` 及其引用的 `.godot/imported/`、`.godot/exported/` 产物。下文 `<id>` 指已有对象的 ID。

### 3.1 角色

| 内容 | 示例规范路径 |
| --- | --- |
| 战斗模型、骨骼 | `res://scenes/creature_visuals/<id>.tscn`、`res://animations/characters/<id>/` |
| 选人背景 | `res://scenes/screens/char_select/char_select_bg_<id>.tscn` |
| 火堆 | `res://scenes/rest_site/characters/<id>_rest_site.tscn` 或游戏使用的 `res://scenes/rest_site/characters/templates/<id>_rest_site_template.tscn` |
| 商店里的角色 | `res://scenes/merchant/characters/<id>_merchant.tscn` |
| 选人头像、锁定头像 | `res://images/packed/character_select/char_select_<id>.png`、`char_select_<id>_locked.png` |
| 局内头像、描边 | `res://images/ui/top_panel/character_icon_<id>.png`、`character_icon_<id>_outline.png` |
| 地图标记 | `res://images/packed/map/icons/map_marker_<id>.png` |

纯资源整包应有战斗、选人背景、火堆或商店中的角色场景或动画作为识别锚点。头像和地图标记也可作为补充外观。让纯资源动画沿用目标版本的原版动画名。

### 3.2 怪物与独立生物

常见路径是 `res://scenes/creature_visuals/<id>.tscn` 和 `res://animations/monsters/<id>/`。共用动画的怪物可能成组切换。内容 Mod 的怪物应以它实际的 `MonsterModel.AssetPaths` 为准。

### 3.3 同伴与独立生物

奥斯提用 `osty`。异鸟宝宝等生物也使用对应的场景或动画路径；可在「其他图鉴」核对实际识别的对象。奥斯提还可用包内唯一一个以 `/osty/osty.tscn` 结尾的私有场景，附齐依赖。预览动画能播放并不能证明实战触发器都能命中；用原版动作名实测战斗，归属见 5.5。

### 3.4 先古

可提供 `res://scenes/events/background_scenes/<id>.tscn`、`res://animations/backgrounds/<id>/` 的背景，或 `res://images/ancients/<id>.png` 等图片。散图识别可用先古 ID 作目录名或图片名。散图目录里只放需要供玩家选择的立绘。

### 3.5 商人

商贩和进商店的玩家是不同对象。商贩资源可见于 `res://animations/backgrounds/merchant_room/` 等目录；只换手部的包可以只提供该部件。假商人还有自己的事件资源和 `res://scenes/creature_visuals/fake_merchant_monster.tscn`。玩家站位上的外观用 3.1 的商店角色场景，DLL 回调见 5.7。

### 3.6 事件

普通事件的图片、场景、特效、动画和音频应在游戏对应目录，文件或子目录由事件 ID 标识。例如 `res://images/events/<事件 ID>.png`。只有 `localization/<语言>/events.json` 的事件文案差异时，可作为仅文本选项。

### 3.7 战斗背景

分层场景可用 `res://scenes/backgrounds/<名称>/<名称>_background.tscn` 加同目录 `layers/`，也可提供背景目录里的单张图片。把战斗背景与事件、商店和 UI 资源分开。

### 3.8 遗物

单图可放在 `res://images/relics/<id>.png`，也可提供 `relic_atlas.sprites` 或 `relic_outline_atlas.sprites` 下的单项 `.tres`。纯资源遗物图通常随包里已有外观生效，别把整页图集当成一个遗物图。声明式用法见 5.3。

## 4. 卡图

### 4.1 放在 PCK 里

推荐 `res://images/packed/card_portraits/<卡池>/<卡名>.png`。为卡图目录加一层分类子目录，既保留扫描线索，也方便区分跨卡池同名卡。

### 4.2 散图文件夹

对已启用、带清单的纯散图包，扫描要求同一文件夹至少 20 张可对应卡牌的图，匹配率至少 80%，单张不超过 32 MiB。用 PNG、WebP 或 JPEG。扫描只选一个符合条件的目录，不合并平级目录；同包有 PCK 或 `.cardartpack.json` 时，用对应的打包方式。

### 4.3 Card Art Editor 卡图包（`*.cardartpack.json`）

每个包用独立目录。无清单时，把目录放在已启用 Mod 的同级。文件开头 4096 个字符内需有 `"card_art_bundle"` 标识；`overrides` 每项用 `source_path` 指向 `res://` 卡图，并提供 `edit_source_png_base64`（优先）或 `png_base64`。用 PNG 和不换行的 Base64。包 ID 用字母或下划线开头，其余只用字母、数字和下划线。

### 4.4 卡名怎么对应

用卡牌 C# 类名或该卡池的原版卡图名。跨池同名卡加卡池目录。无法匹配的图片可能被忽略，先核对 ID 和目录再补图。

“疯狂科学”可以在 PCK 的 `card_replacements.json` 或 `framed_card_project.json` 中用 `MegaCrit.Sts2.Core.Models.Cards.MadScience|tinker=Attack` 作为 `cardId`。攻击、技能、能力分别填 `Attack`、`Skill`、`Power`。若每个效果单独配图，按事件选项顺序在末尾加 `|branch=1`、`|branch=2` 或 `|branch=3`。每一层先找选中包内的效果分支，再找同形态共用图，最后找这张卡的通用图。尚未选择效果时，预览跳过分支。

### 4.5 全画幅

散图和 Card Art Editor 包的竖向 PNG 可自动用扩展画面，横图或方图沿用普通窗口。PCK 普通卡图可用受支持的 `frame_replacements.json` 或 `framed_card_project.json` 声明自定义牌框；`card_replacements.json` 可声明卡图与受支持的布局。

### 4.6 异画库（SignatureLib）

识别到 SignatureLib 的注册图后，切换器按完整卡牌 ID 把可用图列为可选项。玩家可单卡指定原版、普通卡图或某套异画；可用的单卡指定优先。没有单卡覆盖时，按分类优先级找覆盖该卡的启用项，遇到明确全关就使用原版。默认未勾选的异画项和仅重排行的操作都不会把分类设成明确全关。

- **跟随异画库**是切换器未为该卡挑定外观时的结果。库开着且有当前异画时，用库当前的异画。此时检视大图的箭头由库决定。
- **指定外观**包括明确原版、普通卡图和指定异画。检视大图会收起库的切图箭头，悬停预览也按当前结果判断。若库关闭，指定的异画暂用原版显示，保留选择。切换器按当前卡片绘制所选图，不改库的当前异画或启用设置。


## 5. 带代码（DLL）的皮肤

### 为 Mod 新角色制作独立皮肤

若角色本体使用私有场景路径，制作 PCK 外观时请保留 `affects_gameplay=false`，在 `dependencies` 中声明角色模组，并提供 `res://scenes/creature_visuals/{id}.tscn`。使用游戏实际注册的角色 ID，转为小写并保留连字符。这里可以直接放真实场景，也可以引用包内其他目录的场景。从 1.0.47 起，已加载的依赖中角色归属唯一时，切换器可补齐缺失分组，无需锚点包、标记文件或占位 DLL。切回默认时由角色模组提供原有外观。

只带 DLL 的皮肤包可以进入新角色自己的下拉框。将 `affects_gameplay` 和 `has_pck` 设为 `false`，并在 `dependencies` 里声明角色内容包。为 `CharacterModel.CreateVisuals` 写静态 Harmony 后置，明确检查角色类型全名。内容包只有一个角色、且类型全名包含内容包 ID 时，也可以检查该 ID。若具体角色类型自己声明了该方法，也可以直接绑定该类型。让后置只改返回的 `__result` 节点，切回默认时，新建模型就会恢复角色原样。

选人立绘和头像可作为独立 PNG 放在 `assets`，文件名须在 DLL 中被引用。立绘文件名应包含 `portrait`，且角色原背景场景里须有唯一的 `CharArt` 贴图节点。未锁定头像使用唯一以 `_icon_small.png` 结尾的文件。切换器按目标玩家的选项调用对应的模型后置；同样条件下，也把每次 `NCreature.SetAnimationTrigger` 转发给包内对该方法的静态后置（参数只能是 `NCreature __instance` 和原方法的 `string trigger`），只转发游戏实际发出的 trigger（受击、攻击、施法等）。游戏只在原生 Spine 模型死亡时才发出 `"Dead"`；模型不是原生 Spine（例如 `Sprite2D`）的新角色收不到它，要做死亡动画请先和我们约定入口。后置找不到自己的节点时应直接返回。商店和火堆会借用模型后置在战斗模型上新增的、唯一一个未设置 Godot `Owner` 的 `Node2D` 根节点作待机外观（辅助节点请放在它下面）；找到的不是恰好一个时不借用，房间保留原样。这套接入只执行上述两类后置，不调用包初始化、全界面补丁或定时器。

### 5.1 生命周期

普通托管皮肤的初始化器通常在行为首次激活时运行，之后重新启用可复用已捕获的补丁。启动时可能分批激活，进入画面后按需要收窄；框架声明和单卡提供者也可能走专门流程。把设置注册放在初始化阶段，把画面挂载和清理放在具体对象的生命周期里。接管范围内的补丁被停用时，你自己订阅的普通事件或安排的延后工作仍需由你管理。

继续存档时，切换器在首房预载前检查本机角色的有效选择及其规范资源，必要时补挂失配的角色资源，并按需准备本局所需的角色提供者，包括联机时给队友选中的角色提供者。对 DLL 作者而言，首次激活可能发生在房间节点创建前。初始化器可以注册脚本和准备私有依赖，房间节点上的工作请等目标节点就绪。选人回调在继续存档时未必运行，联机读档大厅的展示也是独立入口。

### 5.2 你的 Harmony 补丁会怎样

切换器可能卸下已接管的全局资源接管补丁，以及它负责调度的画面回调。典型入口包括 `AssetCache` / `ResourceLoader`、卡图路径 getter、视觉创建和一些选人或房间 `_Ready` 回调。可识别的表现回调可能在对应节点上重放。回调最好可重复执行，只安装自己的一份表现；把必要的设置和注册留在初始化器。

头像优先提供选中包的规范 PNG。代码头像可使用 `CharacterModel.CharacterSelectIcon`、`CharacterSelectLockedIcon`、`IconTexture`、`IconOutlineTexture` 的同步 Harmony getter 回调。用 `ref Texture2D __result`；若需要原对象，用 `__instance`。选人按钮也可用 `NCharacterSelectButton.Init` 后置，参数用 `NCharacterSelectButton __instance`；锁定态用专属 getter 或规范贴图。局内状态栏、投票头像和描边按目标玩家解析。切换器只锁定确认有归属的图，兜底原版不锁。

### 5.3 用代码声明外观（资源放在私有路径时）

- **thunninoiSkinManager**：让声明类型直接继承 `CharacterSkin<TCharacter>`，在本类的 getter 中返回 `res://` 字面路径。需要随角色声明 `OrbSkin<TOrb>`、`RelicSkin<TRelic>` 时，一个 DLL 只声明一个目标角色。声明引用的资源都要可解析。
- **RitsuLib**：用 `CharacterAssetReplacement` 或 `RegisterCharacterAssetReplacement` 声明一个已有角色，角色 ID 和资源路径用可静态读取的字面量。传给受支持的 `CharacterSceneAssetSet`、`CharacterUiAssetSet`、`CharacterSpineAssetSet`、`CharacterMultiplayerAssetSet` 的路径用字面量或 `null`；也可使用受支持的路径属性。全局注册不能代替按角色声明。

### 5.4 外观变体

可以把 `<id>_<变体>.tscn` 放在规范战斗场景旁，并按需提供对应的火堆和商店变体。某些 DLL 的枚举或带标签的整数外观设置也能被识别为变体。用设置做变体时，请实测启动恢复和局中切换。按血量换装的动画和阶段判定由作者实现。

### 5.5 随从跟随与独立选择

奥斯提默认跟随主人当前有效的本体外观，也能显式使用游戏默认或独立选择。联机队友的随从选择按「主人 + 随从分组」在观察端保存。不要用主机、本机全局设置或主人的职业来推断另一只奥斯提的归属。

对可识别的战斗回调，切换器按**实际目标生物和生效行为提供者**门控。覆盖的入口包括视觉创建、`NCreature._Ready`、`StartReviveAnim`、`SetAnimationTrigger`、`AnimShake` 和 `GetOstyOffsetFromPlayer`；单机的这项归属判断限定在显式独立的随从。仅在随从分组选用某包，也不会因此启用整套本体行为。

在隐藏身体、挂载演员、受击、吞掉抖动、调整偏移或订阅血量变化前，确认目标随从节点确实是你的表现。主人 `_Ready` 里顺手操作随从会跨节点，切换器对其受管重放有保护，作者仍应在自己的挂载入口核对随从。用节点级归属跟踪你创建的对象；切走时清理自己的节点、显隐与订阅。

### 5.6 选人界面的角色预览

切换器的模型预览不是正常战斗中的 `NCreature`。只写战斗节点 `_Ready` 的外观不一定能进入预览。优先提供规范场景，或使用针对具体视觉节点的创建回调。单独提供预览演员时，核对当前预览角色和选项，把演员挂在会随预览一起清理的节点下。

### 5.7 联机房间表现

- **真商店**。原版先把各窗口自己的本机玩家排到首位，再按这一顺序生成 `NMerchantRoom.PlayerVisuals`。客机自己的窗口里，首项也是客机自己。它不能用来定位一个任意队友。
- **假商人**。玩家形象在 `%CharacterContainer` 下，原版按玩家顺序创建视觉，再把每个新节点移到前面。子节点顺序和真商店的列表不同。
- **火堆**。用目标玩家找对应节点，例如 `NRestSiteRoom.GetCharacterForPlayer(player)`。

对静态识别为只画本机商店槽位的 `NRun.SetCurrentRoom` 后置回调，切换器会在联机真商店按该槽位归属过滤。因此包只被队友选中时，这个回调可能跳过，只有该入口的皮肤也可能让队友在商店暂用原版基座。建议把按玩家定位与绘制分开，用可接收真实目标节点的表现函数。只修改自己的目标节点和子节点。别通过全局资源路径、`LocalContext.GetMe` 或整个房间的单个去重键来代替每位玩家的视觉归属。

### 5.8 对外反射接口

以下五个静态方法保留精确类型名、方法名、参数顺序和返回类型，每个名字只有一个对应方法。类型位于 `STS2SkinChanger.Core`，可以反射使用，不必在编译期引用切换器。用精确参数类型查找，允许非公有成员；切换器缺席或绑定失败时，走你自己的普通路径。

| 方法 | 用途与边界 |
| --- | --- |
| `MultiplayerSkinSync.BeginPlayerSelectionScope(ulong playerNetId)` → `IDisposable?` | 用实际目标玩家的 `NetId` 建立作用域，供作用域内同步执行的外观选择查询使用。可能返回 `null`，用 `using` 或 `finally` 释放非空句柄。它只投影视觉选择；不改变联机身份，也不为你挂资源。不要跨 `await` 或线程保留作用域。 |
| `MultiplayerSkinSync.TryGetPlayerSelectedRuntimeProvider(Player? player, string groupId, out string? providerId)` → `bool` | 严格按具体 `Player` 与角色分组查询选中的运行时视觉提供者 ID。仅在目标选择明确建立时返回 `true`（仅当角色/身份已确认为本机玩家时才会读取本机选择并遮蔽外层嵌套作用域；联机队友需先验证当前大厅或对局席位及角色归属再读取手选或快照，`groupId` 须匹配该玩家角色；选中原版或纯资源皮肤时 `providerId` 为 `null`）。服务未就绪且身份未确认、目标为空、预览占位玩家、过期或未验证的席位、角色与分组不匹配时一律返回 `false` 且 `providerId = null`，且不创建快照记录，绝不回落本机配置或泄漏外层作用域。 |
| `SkinService.TryGetControlledReplayRuntimeProvider(string groupId, out string? providerId)` → `bool` | 严格查询当前线程栈顶是否处于由切换器发起、且已明确核实目标（如核实玩家席位后的 `Creature.CreateVisuals` / 战斗重建、明确本机选人小模型预览、受控头像重放）之后的同步回调窗口内，并核对栈顶 `groupId` 与提供者 ID；其他裸调用或外层仅有普通作用域时一律返回 `false` 且 `providerId = null`。仅保证同线程栈顶 `group` / `provider` 在同步回调期内匹配，不拦截作者回调内部自行再裸读另一个同职业对象。 |
| `SkinService.GetSelectedRuntimeProvider(string groupId)` → `string?` | 返回当前选择上下文中该分组的运行时视觉提供者 ID。未匹配时返回 `null`，包括纯资源选择等情况。返回值不能证明 DLL 已激活，也不能用于判断随从是否跟随。 |
| `SkinService.IsDirectCharacterRuntimeProviderSelected(string providerId, string characterTypeName)` → `bool` | 已知角色分组上检查指定提供者是否为直连角色运行时提供者，并与当前有效选择相符。目录未就绪或识别不了角色时放行，因此 `true` 不能单独作为拥有目标节点的证据。 |

只反射你所需的方法。其它内部类型、配置字段、节点名和方法签名会随实现变化；尤其不要从 `SkinService.Config` 推断队友或其随从的选择。

## 6. 风险与兼容边界

### 6.1 共享游戏资源

只提供你需要的单张卡图或图标。整页图集及其导入产物会覆盖无关内容；切换器可剔除或拒绝托管包中的受保护写入。已经原生挂载的覆盖需要调整加载顺序后重启。

### 6.2 全局卡面补丁

避免从 `NCard` 生命周期或 `CardModel` 卡图 getter 无条件重绘所有卡。用第 4 节的资源、声明或异画注册入口。有特殊呈现时只处理你的卡，并恢复被你改动的图层。

### 6.3 程序集名

独立 Mod 用唯一的程序集简单名，改 DLL 文件名不会改程序集身份。来自同源包的视觉资源和实际执行行为的程序集可以不同。检查运行时归属时，避免用文件名或包名猜测行为来源。

### 6.4 独立目录

每个 Mod 放在自己的目录。混放会让独立卡图包和其他资源的来源难以区分。本地与工坊有重复副本时，复现前核对实际加载来源。

### 6.5 加载顺序

要被启动隔离的外观包放在切换器之后。提前原生挂入的 PCK 可能在切回原版时仍影响呈现。改顺序后重启再测。

### 6.6 玩法标记

纯外观才填 `affects_gameplay: false`。包含玩法或新游戏内容的包应按实际用途声明；不要以调整标记作为隔离办法。

### 6.7 代码健壮性

- 按入口处理绑定失败。缓存按对象和外观来源区分；换肤或节点退出时清理节点、缓存、信号和延后回调。给 Godot 脚本用独立的 `res://` 路径，并带齐 Spine 图集页及导入产物。
- 短 Harmony 补丁回调可能被 Release JIT 内联进目标包装，使后来给回调本身装的门控失效。切换器在安装相关战斗和商店门控后会重建目标方法的 Harmony 包装。作者可选给这类小回调加 `[MethodImpl(MethodImplOptions.NoInlining)]`，帮助其它兼容层从回调边界拦截。

### 6.8 `min_game_version`

按你实测的游戏版本声明。符合隔离条件时，部分纯资源包仍可被识别；对可比较且低于声明版本的 DLL，切换器可先做可检查方法的兼容核验。通过核验仍需在对应游戏版本实测。

### 6.9 私有依赖

把私有托管依赖按程序集名放在请求它的 Mod DLL 同级。避免和游戏程序集重名。需要原生库时，验证你自己的加载路径。不要假定所有玩家都有全局安装的依赖。

### 6.10 界面类 Mod

保持游戏控件的名称、父节点和几何，即使要把它藏起来。尤其留意图鉴入口、选人 `InfoPanel/NinePatchRect`、卡牌图鉴 `Sidebar/MarginContainer/TopVBox` 和检视界面的 `Card`。隐藏底板用 `Visible = false`，保留调制色及贴图供预览读取。卡框改绘放在刷新边界，给它留开关。若你的 UI 不负责异画箭头，把它的显隐留给异画库和切换器。

## 7. 自查

### 7.1 看日志

在游戏日志里搜索你的 Mod 名或清单 ID。先区分整包隔离、部件接管、原生加载和未识别，再查提供者激活、缺失资源或覆盖被拦截的原因。读档模型异常时，对照首房前的资源就绪检查与首次模型的来源。反馈时附相关片段，去掉本机路径、玩家 ID 等信息。

### 7.2 常见症状

| 症状 | 先查 |
| --- | --- |
| 找不到选项或切回原版还有残留 | 清单、锚点、PCK 读取、加载顺序、共享图集 |
| 只有名字或头像变了 | 对应界面的资源和回调；继续存档时的首房资源及行为是否就绪 |
| 本机与队友叠图、随从消失 | 逐窗确认观察端的选择、目标节点及随从主人，分别测同职业不同皮肤、跟随和显式独立 |
| 检视大图异画箭头消失 | 查单卡选择、分类全原版意图及异画库启用状态 |

### 7.3 诊断开关

排查卡牌图鉴的内存问题时，可用环境变量 `STS2SC_PROF=1` 记录打开、翻页、换图和关闭时的内存变化。用同一套卡图重现后再比较。

## 8. 发布

可照常发布到 Steam 创意工坊；若要进入切换器的游戏内工坊目录，用它的投稿入口。GitHub 发布用仓库 Topic `sts2-sc-mod` 与正式 Release 的 ZIP；在切换器里扫描后，把生成的信息码保存为仓库根目录的 `sc.info`。

## 9. 检查清单（给 AI 逐项核对）

- [ ] 清单、依赖、程序集名和目录正确，游戏能发现包。
- [ ] 规范路径或私有资源声明能匹配实际对象，依赖和 Spine 图集页完整，未覆盖共享整页图集。
- [ ] 卡图能匹配正确卡池，原版、普通包、指定异画和跟随异画库的表现符合选择。
- [ ] 初始化与表现分开，重放、节点退出或热切可清理自己的效果。
- [ ] 联机同职业两人分别选自己的皮肤，观察端给队友手选后，商店、火堆、头像与描边都按该目标解析。
- [ ] 奥斯提跟随、游戏默认和独立选择都测过，包括受击、复活、重新召唤和继续存档。
- [ ] 可选反射只用第 5.8 节的签名；切换器缺席、单机以及指定游戏版本均验证过。
