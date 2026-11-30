# 皮肤切换器兼容指南（给 Mod 作者和你的 AI）

> 适用于皮肤切换器 Skin Changer 1.0.42（`Gurio.SkinChanger`），游戏正式版 v0.111.1、测试版 v0.114.0。
> 你的包是皮肤、卡图、外观类 Mod，想让玩家能在皮肤切换器里选到它、并且和别的皮肤互不干扰，就照这份文档检查。
> **不需要引用皮肤切换器的任何 DLL 或 API。**大多数皮肤只要资源放对路径、清单写对就行。

## 0. 给 AI 的说明

你会拿到一个 Mod 包（清单 `.json`、`.pck`、`.dll`、图片文件夹等）。请这样用本文档：

1. 先读第 2 节确认它会不会被认成皮肤；再按包的类型读第 3–5 节。
2. 用第 6 节逐条排查风险；改界面的 Mod 重点看 6.10。
3. 最后按第 9 节清单逐项输出：**符合 / 不符合 / 不适用**，不符合的写出具体改法（改哪个文件、改成什么）。
4. 本文覆盖常见的兼容写法，不是切换器识别规则的全部。拿不准的地方，告诉作者在对应游戏版本里用第 7 节的日志验证，不要猜。

---

## 1. 切换器对你的包做了什么

- 切换器要排在需要隔离的皮肤 Mod **前面**加载。玩家收到加载顺序提示时，按提示调整并重启即可。
- 排在它后面、被认成皮肤并由它整包接管的包，**游戏不再按原流程加载**：`.pck` 不全局挂载，`.dll` 不由游戏加载，初始化器也不由游戏执行。
- 切换器按玩家的选择提供这些皮肤的资源，并为各个界面和对象准备隔离的资源，减少皮肤之间的互相覆盖。切回"游戏默认"时，它会恢复自己接管的原版外观。
- 带 DLL 的皮肤：识别阶段只静态读取你的 DLL，不执行任何代码。真正激活时（玩家选中，或启动时恢复上次的选择），你的初始化器通常只执行一次。哪些补丁保留、什么时候停用，见第 5 节。
- 不是皮肤的 Mod（玩法、框架、工具）切换器不接管，游戏照常加载。

---

## 2. 怎样才会被认成皮肤

### 2.1 清单

| 字段 | 要求 |
| --- | --- |
| `id` | 必填，非空且能作文件名。整个 ID 不能是 `.` 或 `..`；不要用空格；不能含 `/`、`\`、`:` 或系统不允许的文件名字符。 |
| `name` | 可选，下拉里显示的名字；不写就用 `id`。 |
| `affects_gameplay` | **必须写 `false`**。写 `true` 的包被当成玩法 Mod，切换器不接管。 |
| `has_pck` / `has_dll` | 照实填写，并且**显式写出来**，不要依赖缺省值。 |
| `dependencies` | 照实声明真实依赖。 |
| `min_game_version` | 见 6.8。 |

**文件名**：清单沿用游戏能正常发现的命名和位置，先确认游戏的 Mod 管理器能列出你的包。PCK 和 DLL 命名为 `<id>.pck`、`<id>.dll`，和清单放在同一层，这是最稳的写法。

### 2.2 什么时候会被认成皮肤

对游戏已经发现的清单包，下面任一项都可以作为皮肤的识别依据；能不能在启动时被隔离，还要看 2.3 的条件。不带清单的纯素材卡图包另见 4.3。

- `.pck` 里有**放在原版同路径**、覆盖原版角色 / 怪物 / 先古 / 商人 / 同伴 / 事件等外观的资源（第 3 节）；
- 卡图（第 4 节）；
- 用代码声明的外观（第 5.3 节）；
- 带 DLL、在代码里给角色挂外观的整包，有两种形态：
  - 用 `[HarmonyPatch]` 补丁 `CharacterModel.CreateVisuals`。包里完全没有原版规范路径时，DLL 里要能静态看出目标角色；
  - 包里已有原版规范路径的资源（哪怕只有图标），并且用 `[HarmonyPatch]` 补丁了战斗角色的生命周期（`NCreature._Ready` 或 `NCreature.SetAnimationTrigger`），**同时**补丁了选人界面（`NCharacterSelectScreen.SelectCharacter` 或 `NCharacterSelectButton.Init`）。只有 `SelectCharacter` 可以改用 `TargetMethod(s)` 声明，此时 DLL 要引用 `NCharacterSelectScreen` 类型，并出现字符串 `"SelectCharacter"`。

  这两种都按整包角色皮肤处理，选中时启用你的代码；
- 散放在磁盘上的先古图片（3.4）。

### 2.3 可能不被识别、或不做整包隔离的情况

| 情况 | 说明 |
| --- | --- |
| `affects_gameplay: true` | 玩法 Mod。 |
| DLL 里定义了新的游戏内容 | 切换器静态检出 DLL 里有类型**直接继承** `CardModel`、`CardPoolModel`、`CharacterModel`、`MonsterModel`、`RelicModel`、`RelicPoolModel`、`PotionModel`、`PotionPoolModel`、`EventModel`、`ActModel`、`EncounterModel`、`OrbModel`、`EnchantmentModel`、`AfflictionModel`、`ModifierModel` 之一时，按内容 Mod 处理，**不管清单怎么写**。 |
| 被其他 Mod 依赖 | 其他 Mod 确实依赖这个包时（框架、基础库），切换器保留它的原生加载。已识别的可选框架兼容路径是例外；保留原生加载也不等于它附带的可选外观不能进下拉。 |
| 必需依赖没满足、游戏判定循环依赖 | 交回游戏原加载器处理。 |
| 资源加载管线工具 | DLL 没有提供已识别的外观时，如果它的补丁命中 `AssetLoadingSession`，或同一个补丁类型同时命中 `AssetCache` 和 `LoadAsset`，按资源工具交回游戏。 |
| 直接写角色骨架路径的角色包 | 代码直接写 `BodySkeletonDataPath` / `NonCombatBodySkeletonPaths`，又没有可识别的规范骨架资源映射（`res://animations/characters/<id>/<id>_skel_data.tres`）时，保留原生加载。 |
| 只在原版画面上附加效果的 DLL | 既没有自己的外观资源、也不替换角色呈现，例如只补丁 `NCreature._Ready` 加特效、没有补丁选人界面（对比 2.2 的整包条件），通常保留原生加载。 |
| PCK 读不了 | 加密、稀疏包、版本不受支持（只支持 PCK 格式版本 2–4）、文件损坏。读不了的 PCK 不作为识别依据。 |
| 排在切换器前面加载 | 这样的包仍可能被认出，但游戏已经把它原生加载了，切换器无法再做启动隔离（见 6.5）。 |

---

## 3. 资源放在哪里（纯 PCK 就能做的皮肤）

**基本规则**：按下表覆盖游戏（或已加载的内容 Mod）里**已有对象**的规范路径，切换器就能认出来，不需要写代码。下表里 `<id>` 是对象 ID（小写），`[...]` 表示可选部分，`(a|b)` 表示任选其一。表里的路径是切换器的匹配规则；具体文件请照着目标游戏版本里实际的资源路径放，不要只改扩展名。

支持的打包形态：标准 `.import` / `.remap` 加 `res://.godot/imported/`、`res://.godot/exported/` 里的导入产物；也可以直接放 `.tres` / `.tscn`。

**同包附属资源**：包里有某个对象的主资源（例如角色战斗场景）时，包里其他路径中含 `<id>` 这个词的资源（以 `/ _ . -` 分隔），如果只对得上一个已识别的主对象，会自动归到它下面一起切换。卡图按第 4 节处理。

### 3.1 角色

原版角色：`ironclad`、`silent`、`regent`、`necrobinder`、`defect`；已经进入游戏的内容 Mod 角色（例如观者 `watcher`）同样适用（代码声明见 5.3）。

| 内容 | 路径 |
| --- | --- |
| 战斗模型与骨骼 | `res://scenes/creature_visuals/<id>.tscn`、`res://animations/characters/<id>/**` |
| 选人背景（普通、闪电、恐惧模式共用） | `res://scenes/screens/char_select/char_select_bg_<id>.tscn`、`res://animations/character_select/<id>[_character_select]/**` |
| 营火 | `res://scenes/rest_site/characters/<id>_rest_site.tscn`、`res://animations/rest_site/<id>[_rest_site]/**` |
| 商店里的角色 | `res://scenes/merchant/characters/<id>_merchant.tscn`、`res://animations/merchant/<id>[_merchant]/**` |
| 选人头像 | `res://images/packed/character_select/char_select_<id>[_locked].(png\|tres)` |
| 局内左上角头像 | `res://scenes/ui/character_icons/<id>_icon.tscn`、`res://images/ui/top_panel/character_icon_<id>[_outline].(png\|tres)` |
| 地图标记 | `res://images/packed/map/icons/map_marker_<id>.(png\|tres)` |
| 联机手势 | `res://images/ui/hands/multiplayer_hand_<id>_(paper\|point\|rock\|scissors).(png\|tres)` |
| 能量计数器 | `res://scenes/combat/energy_counters/<id>_energy_counter.tscn` |
| 出牌拖尾、选人过渡 | `res://scenes/vfx/card_trail_<id>.tscn`、`res://materials/transitions/<id>_transition_mat.tres` |
| 角色名称与描述 | `res://<你的 Mod ID>/localization/<语言>/characters.json` |
| 时间线纪元肖像 | `res://images/timeline/epoch_portraits/[placeholder/]<epochId>.png` |

**锚点**：纯 PCK 的角色外观，要用战斗、选人背景、营火、商店中**任一**场景或动画路径作为锚点。联机手势、能量计数器、出牌拖尾等附属资源，要放在带有该角色锚点的包里。只提供头像、顶栏或地图标记这类补充资源、没有锚点的包，按"补充外观"处理。

战斗动画：纯 PCK 皮肤的动画名请和原版角色保持一致，局内由游戏按原版动画名直接播放。只有带 DLL、角色场景里含托管 Godot 脚本的包，切换器才会按常见命名自动对应攻击、施法、受击、死亡、待机等动作。

### 3.2 怪物与独立生物

- 战斗场景与动画：`res://scenes/creature_visuals/<id>.tscn`、`res://animations/monsters/<id>/**`。
- 共用动画的怪物家族会一起切换（如邪教徒、千足虫的各段、皇帝蟹的各形态、碗虫的几种）。
- 内容 Mod 加的怪物：可以覆盖它在 `MonsterModel.AssetPaths` 里、能被静态读出的资源路径。
- 怪物意图图标没有可单独选择的替换入口。
- 异鸟宝宝、瓦皮等不在怪物列表里的生物，见 3.3。

### 3.3 同伴与独立生物（奥斯提、异鸟宝宝、瓦皮等）

这几个生物不在怪物图鉴里，玩家在切换器的「其他图鉴」里预览和选择，局内也可以点它们换外观。路径规则和怪物相同：`res://scenes/creature_visuals/<id>.tscn`、`res://animations/monsters/<id>/**`。

| 生物 | `<id>` | 「其他图鉴」预览会播放的动画名（任选其一） |
| --- | --- | --- |
| 奥斯提（亡灵契约师的同伴） | `osty` | 待机 `idle_loop` / `idle` / `stand` / `standing`；攻击 `attack` / `attack1` / `atk`；施法 `cast` / `skill`；受击 `hurt` / `hit`；死亡 `die` / `death`（之后 `dead_loop` / `dead`）；复活 `revive` / `resurrect` |
| 异鸟宝宝 | `byrdpip` | 待机同上；攻击 `attack` / `attack1` / `attack_1` / `atk` / `bite` |
| 佩尔的士兵 | `paels_legion` | 待机同上；格挡 `block`（之后 `block_loop`）；睡眠 `sleep`（之后 `sleep_loop`）；醒来 `wake_up` / `wake` / `wakeup` |
| 异鸟成鸟 | `byrdine_monster` | 待机同上；攻击 `attack` / `attack1` / `atk` |
| 瓦皮 | `wuppy` | 待机同上；受击 `hurt` / `hit`；死亡 `die` / `death` |

- 上表的名字只用于「其他图鉴」的预览：对不上时，预览里播不出对应动作。局内的动画由游戏按原版的动画名播放，所以最稳妥的是和原版保持一致。
- 异鸟成鸟和瓦皮**只在当前游戏版本里有这个生物时**才出现在「其他图鉴」里。
- 奥斯提也可以放在自己的目录里：包里**只保留一个**能匹配 `.../osty/osty.tscn`（父目录名和文件名都等于 `osty`）的场景，并带上它引用的全部资源。
- 只在奥斯提上选中你的皮肤时，你包里针对角色本体的代码补丁不会因此启用（5.2）。
- 奥斯提的下拉里有「跟随角色皮肤」（默认）。你的**角色皮肤**如果顺带把奥斯提也画成自己的样子，请看 5.5。

### 3.4 先古

原版先古：`darv`、`neow`、`nonupeipe`、`orobas`、`pael`、`tanx`、`tezcatara`、`vakuu`。

| 内容 | 路径 |
| --- | --- |
| 背景场景 | `res://scenes/events/background_scenes/<id>.tscn` |
| 背景动画 | `res://animations/backgrounds/<id>[_room]/**` |
| 整张静态图 | `res://images/[ancients/]<id>[_placeholder].(png\|webp\|jpg\|jpeg\|svg)` |
| 分层图 | `res://images/ancients/<id>_(character\|character_sleeping\|character_mask\|background_cover).(png\|webp\|jpg\|jpeg\|svg)` |
| 地图节点、历史图标 | `res://images/packed/map/ancients/ancient_node_<id>[_outline].(png\|tres)`、`res://images/ui/run_history/<id>[_outline].(png\|tres)` |
| 磁盘散图 | Mod 文件夹里的 PNG、WebP、JPEG；任一上级目录名或图片文件名要是先古 ID。Spine 图集和名为 `vanilla` 的图会跳过。**请只放立绘**，不要把小头像、图标也放进去，否则会出现多个同名选项。 |

### 3.5 商人

- 商人：`res://animations/backgrounds/merchant_room/**`、`res://animations/customs/merchant/**`、商店房间场景 `res://scenes/rooms/merchant_room.tscn`（测试版为 `standard_merchant_room.tscn`）。
- 闪电商人（测试版）：`res://animations/backgrounds/blitz_merchant_room/**`。
- 假商人：`res://animations/backgrounds/fake_merchant_room/(top|hand)/**`、`res://scenes/creature_visuals/fake_merchant_monster.tscn`；帐篷和插画属于事件资源：`res://animations/backgrounds/fake_merchant_room/bottom/**`、`res://images/events/fake_merchant.png`。
- **只换商人的手**：包只覆盖已有商人或假商人的手部（`res://animations/backgrounds/merchant_room/hand/**` 或 `res://animations/backgrounds/fake_merchant_room/hand/**`）、没有商人主外观时，整包由游戏照常加载，只有"手"可以在切换器里单独选。

### 3.6 事件

- 路径前缀：`res://images/events/`、`res://images/packed/vfx/event/`、`res://scenes/vfx/events/`、`res://scenes/events/background_scenes/`、`res://scenes/events/custom/`、`res://animations/events/`、`res://audio/events/`。
- 只对游戏已有的普通事件有效：前缀后面的文件名或子目录名要以事件 ID 开头，后面跟 `.`、`/` 或 `_`。
- 事件文本：`*/localization/<语言>/events.json` 里和原版不同的条目。只有文本差异、没有这个事件的视觉或音频资源（图片、场景、特效、动画、音频）时，下拉里标「（仅文本）」，选中时只换文字。

### 3.7 战斗背景

- 分层战场：`res://scenes/backgrounds/<名称>/<名称>_background.tscn` 加同目录 `layers/*.tscn`；或者放在自己命名空间下路径含 `/backgrounds/` 或 `/battlefields/` 的同样结构。
- 单张静态图：放在 `/images/backgrounds/` 或 `/images/background/` 下，PNG、WebP、JPEG。
- 请把战斗背景和事件、商店、先古、UI、地图、宝箱、营火等资源分开存放，混在这些路径里可能不被当成战斗背景。

### 3.8 遗物

- 小图标：`res://images/atlases/relic_atlas.sprites/<relic>.tres`、`res://images/atlases/relic_outline_atlas.sprites/<relic>.tres`。
- 大图：`res://images/relics/<relic>.png`（不含 `*_outline.png`）。
- 只用 PCK 提供遗物图时，遗物图要跟着同一个包里的角色、先古或事件外观一起生效，单独的遗物图包不会成为可选项。带代码的包也可以用 5.3 的 `RelicSkin` 声明。**不要覆盖整页 `relic_atlas.png`**（见 6.1）。

---

## 4. 卡图

有三种做法（4.1–4.3），任选一种。

### 4.1 放在 PCK 里

- 路径要经过一个卡图目录（`card_portraits`、`cards`、`card`、`card_art`、`cardart` 或名字含 `card` 的 `.sprites` 目录），**后面至少再加一层子目录，推荐用真实卡池名**：例如 `res://images/packed/card_portraits/silent/<卡名>.png`。卡池名用来归属和区分同名卡。
- 直接放在 `images/cards/<图>`、没有子目录那一层的文件，不算卡图。
- 也可以把整批卡图直接放在 `res://<你的资源命名空间>/` 下：要有至少 20 个格式符合的候选图直接放在这一层，并且占这个命名空间里所有格式符合的候选（**包括子目录里的**）的至少 80%。入选后仍要逐张对应到卡牌。

### 4.2 散图文件夹（不用打 PCK）

- 在已启用、带清单的 Mod 里，让同一个文件夹至少有 **20 张可读图片能对应到卡牌**，并且占这个文件夹候选图片的 **至少 80%**。
- 格式：`.png`、`.webp`、`.jpg`、`.jpeg`。单张不超过 32 MiB。以 `.` 开头的文件会被忽略。
- **只认一个文件夹**：把卡图分散在几个平级文件夹里（例如 `cards/ironclad/` 和 `cards/silent/`）不会合并；满足门槛的文件夹里，只用对应上的卡最多的那个。
- Mod 根目录有不以 `.` 开头的 `.pck`，或目录树里任何地方有不以 `.` 开头的 `*.cardartpack.json` 时，不走散图扫描。
- **有和别的角色同名的卡**（不同卡池里同名）：请放进 `cards/<卡池>/` 这样带卡池目录的位置。没有卡池目录时，原版卡会优先；仍然分不清的图会被跳过。

### 4.3 Card Art Editor 卡图包（`*.cardartpack.json`）

- 文件名以 `.cardartpack.json` 结尾。不需要 PCK、DLL，也可以不带清单：放进一个独立的文件夹，让这个文件夹和至少一个已启用 Mod 的文件夹**同级**。
- 文件开头 4096 个字符内要出现 `"card_art_bundle"`（区分大小写）。
- 外层对象放一个 `"overrides"` 数组，每张卡一个对象：
  - `"source_path"`：必填，以 `res://` 开头，文件名部分对应卡牌；
  - `"edit_source_png_base64"`（未裁切原图）或 `"png_base64"`（卡框裁切图），至少一个。**只接受 PNG**；base64 里不能有空格或换行。原图字段读到且非空时优先使用；这段 base64 解码失败或不是 PNG 时，这一条会被跳过，不会改读裁切图。
  - 单张卡的对象里不要出现 `"overrides"` 这个词，也不要再嵌套 `{}`。
  - 单条不超过 67,108,864 个字符。
- 包 ID：优先用卡图包同目录里那份元数据 `.json`（不超过 64 KB、带字符串 `"id"`）的 `id`，没有就用文件名去掉 `.cardartpack.json`。**ID 必须符合 `^[A-Za-z_][A-Za-z0-9_]*$`**（字母、数字、下划线，不以数字开头）；带 `-`、`.`、空格的会被统一改成 `card_art_pack`，和别的包混在一起。
- 同一个 ID 有多份（例如高清版和普通版）时，只用解码后图片总字节数最大的那份。
- 不同的卡图包请各自放在独立文件夹里，不要和其他 Mod 混放（见 6.4）。

### 4.4 卡名怎么对应

- 优先用卡牌的 **C# 类名**或本卡池原版卡图的文件名来命名。比较时忽略大小写和分隔符（例如 `Strike_Ironclad.png` 对应 `StrikeIronclad`）。
- 可以在完整名字后面加 `ancient`、`normal`、`portrait`、`art` 或数字（例如 `abrasive_art.png`）。
- 散图文件名和卡图包 `source_path` 里的文件名不要带类的命名空间前缀（`Xxx.Abrasive`）；同名卡请标明卡池（4.2）。
- 对应不上的图会被忽略，不报错。

### 4.5 全画幅

- **散图**和 **Card Art Editor 卡图包**里，竖图（高 > 宽）的 PNG 会自动用全画幅布局（隐藏原画框）；方图、横图，以及散图里的非 PNG，按普通卡框窗口显示。
- 卡图包里的 `"display_mode"` 不改变实际布局，决定布局的是图片的宽高。
- 放在 PCK 里的普通卡图不会按图片纵横比改变卡框。需要改卡框或布局时，可以在 PCK 里用 `frame_replacements.json` 或 `framed_card_project.json` 声明卡面呈现；`card_replacements.json` 可以声明立绘和受支持的先古布局。

---

## 5. 带代码（DLL）的皮肤

### 5.1 生命周期

- **识别阶段**：切换器只静态读取你的 DLL，不执行任何代码。
- **激活**：启动时恢复玩家上次的选择，有的 DLL 立即激活，有的稍后分批激活，或等进入对应画面时激活；玩家新选中时也会激活。需要 Godot 脚本的包会先注册脚本类型。
- **初始化器**：普通托管皮肤第一次激活时，你的 `[ModInitializer]` 通常只执行一次；之后再启用时，切换器恢复第一次记录下的补丁，不再执行初始化器。按单卡提供卡图的包、与原皮肤管理器协作的声明式包走专门的流程。
- **初始化器出错**：会记录日志，并尽量保留可用的外观。出错前一个补丁都没装上时，切换器才会逐个补丁类尝试安装、跳过装不上的。
- **切走时**：卸载相应的托管行为补丁，恢复记录过的呈现改动，停止已跟踪的环境控制器音频。你的程序集不再有活跃的皮肤时，会暂停它残留的自定义节点。

### 5.2 你的 Harmony 补丁会怎样

- **交给切换器管理的资源入口和呈现补丁，即使你的皮肤被选中，也可能被移除**。典型的有：
  - 资源查询与加载：`AssetCache`、`ResourceLoader`、`AtlasManager`、`SceneHelper`、`ImageHelper` 上的取资源 / 加载 / 实例化方法；
  - `CardModel.PortraitPath`、`NRelic._Ready`；
  - 角色、怪物的呈现创建（`CreateVisuals`）和画面相关的 getter；
  - 选人界面的 `NCharacterSelectScreen.SelectCharacter`、`NCharacterSelectButton.Init`；
  - `NCreature`、`NMerchantRoom`、`NRestSiteRoom` 等节点的 `_Ready` 画面处理。

  其中一部分呈现回调会由切换器在对应对象上重放；被识别为"逐怪物运行时呈现"的包可以保留自己的呈现创建和节点回调。**不要把必需的初始化、设置逻辑写在这些呈现补丁里。**
- **保留的例外**：`CharacterModel` 的 `VisualsPath` / `MerchantAnimPath` / `RestSiteAnimPath` getter，以及返回资源对象的头像与标记 getter：`CharacterSelectIcon`、`CharacterSelectLockedIcon`、`IconTexture`、`IconOutlineTexture`、`Icon`、`MapMarker`（对应的 `*Path` 字符串 getter 不在保留之列）。
- **选人头像**：用 `CharacterModel` 头像 getter 的后置补丁，或用 `NCharacterSelectButton.Init` 的后置补丁改头像，都可以。后者用 `[HarmonyPatch]` 特性或 `TargetMethods` 声明都行，参数请写 `NCharacterSelectButton __instance`。玩家切到别的角色、你的行为暂停时，切换器会对你那个角色的按钮重放这些后置补丁，头像不会退回原版或别的包。重放有三个前提：
  - getter 写法只认 `CharacterSelectIcon` / `CharacterSelectLockedIcon`，必须带 `ref Texture2D __result`，参数只能用 `__instance`、`__originalMethod`、`__result`；
  - `Init` 写法只对未锁定的角色重放，锁定态头像请用 `CharacterSelectLockedIcon` getter 或规范路径 `_locked.png`；
  - 你的包在规范路径 `char_select_<id>[_locked].png` 提供了头像时，直接用那张图，不走重放。
- **其他行为**（骨骼动画、特效、音效 / 语音、充能球、卡牌悬浮立绘、自定义着色器与控制器等）：没被筛掉的，按实际授权在选中期间启用。背景音乐、战斗背景这类环境行为，只在本场环境由你的皮肤提供时启用。
- **按场景收窄**：进入画面时，按当前角色、本场怪物和环境决定启用哪些皮肤的行为，离开画面时重新计算。仍被选中的普通商人皮肤可以继续启用；只在同伴（奥斯提）上选中你的包时，不会为此启用整套角色级补丁。

### 5.3 用代码声明外观（资源放在私有路径时）

通过下面的代码契约把私有路径关联到替换对象时，切换器会**静态读取** DLL 的 IL，请使用对应的写法：

**A. thunninoiSkinManager 声明式皮肤**

- 类型**直接继承**框架的 `CharacterSkin<TCharacter>`（不要中间再隔一层自己的基类），并声明这个角色的资源。至少要有一个带有效资源的 `CharacterSkin`，才会被识别。
- 需要随角色附带 `OrbSkin<TOrb>` 或 `RelicSkin<TRelic>` 时，让这个 DLL 只声明**一个**目标角色。
- 资源属性写在这个子类自己身上，getter 直接 `return "res://..."` 字面量（`const string` 也行；不要拼接、不要读字段、不要调辅助方法）。
- 颜色属性名以 `Color` 结尾，返回 6 位或 8 位十六进制字符串，**不带 `#`**。
- 为了让皮肤 ID 和显示名对得上，在同一个方法里先 `new SkinData(角色, "皮肤ID", "显示名")`，再构造对应的 `CharacterSkin`；其中皮肤 ID 和显示名用字符串字面量。
- **每份声明引用的资源都要存在**（在你的包里，或在切换器能看到的游戏资源里），缺一条，这份声明不被接受。
- 玩家没装原管理器时，切换器自带一个兼容接口支持这类皮肤。装了兼容的原管理器时，切换器和它同步已选的皮肤和受支持的设置。

**B. RitsuLib 角色资源替换**

- 注册调用（`CharacterAssetReplacement` 或 `RegisterCharacterAssetReplacement`）使用一个能静态读出、并且游戏里存在的角色 ID。把角色 ID 写成字面量，在同一段调用里不要再用别的字符串覆盖它。
- 资源用 `new CharacterSceneAssetSet(...)`、`CharacterUiAssetSet(...)`、`CharacterSpineAssetSet(...)`、`CharacterMultiplayerAssetSet(...)` 传入时，**每个参数必须是 `"res://..."` 字面量或 `null`**，个数和顺序与框架的构造函数一致；或者直接给受支持的路径属性赋值（`VisualsPath = "res://..."` 等）。
- 整个 DLL 只登记一个目标角色。`RegisterGlobalCharacterAssetReplacement`（不指定角色的全局注册）不会被识别。
- 这类托管包首次激活时，通常会执行你的初始化器。切换器会拦截会覆盖全局角色呈现的框架注册写入。

**C. 让行为跟随选择（可选，只对已识别并符合对应契约的托管包有效）**

这些写法不能单独让你的包被认成皮肤，只是让已托管的包的行为跟着选择走：

- 类型有 `string ProfileId`、`Type TargetCharacterType`、`string BodyTexturePath`、`string BodySkeletonDataPath` 四个公有实例属性时，它公开的 `bool AppliesTo(CharacterModel)` / `bool AppliesTo(Player)` 会被切换器进一步收窄：你返回的 `false` 保持不变；切换器确认这个对象没在用你的皮肤时，把 `true` 收窄成 `false`。
- 按怪物开关（`bool IsEnabled(TProfile)` / `void SetEnabled(TProfile, bool)`，`TProfile.Target.MonsterId`）和按角色分发路径（静态 `string XxxSkinPath(string 角色)`），只有识别到对应的运行时契约时，才会跟随切换器的选择。

### 5.4 外观变体（同一个包里有几种配色 / 形态）

最简单、最推荐的做法：**同目录多个场景**。在 `res://scenes/creature_visuals/<id>.tscn` 旁边放 `res://scenes/creature_visuals/<id>_<变体名>.tscn`（营火、商店可选地分别提供 `<id>_<变体名>_rest_site.tscn`、`<id>_<变体名>_merchant.tscn`），每个变体会成为下拉里一个独立选项。用了这种做法，就不会再叠加下面的设置型变体。

用设置项切换配色的包（较复杂，只在需要时用）：

- 要求带 DLL、包里有角色战斗场景；
- 设置对象从静态成员 `Current` / `Instance` / `Settings` / `Config` 等取得（PascalCase）；
- 外观属性是带 setter 的实例属性，名字像外观（`Appearance`、`Palette`、`Variant`、`Outfit`、`Costume`、`Style`、`Look` 等），支持 2–16 项：
  - 类型是本程序集的**枚举**时，直接用枚举成员名当标签；
  - 类型是 `int` 时，标签放在静态构造函数里初始化的静态字符串数组，数组名要和属性名对应（例如 `AppearanceNames`）；
- 可选：静态 `Action<int>` 字段或属性 `Persist<属性名>` 用来保存；静态 `Refresh*(SceneTree)` 或 `Apply*(SceneTree)` 用来重绘；
- 成功时日志会出现「已把 … 个外观变体注册为独立皮肤选项」。

战损档：战斗中按血量换档要由你的包自己实现。已有战损行为的皮肤，可以支持在选人界面点角色预览各档：初始骨架指向 `s1_<组>`，包里提供 `s2_<组>_data.tres` 及后续连续档位，最多预览 5 档。

### 5.5 同伴（奥斯提）跟随

切换器的奥斯提下拉里有「跟随角色皮肤」（默认），玩家也可以给奥斯提单独选别的皮肤、独立随从，或手动选「游戏默认」。你的角色皮肤如果会把奥斯提也画成自己的样子（隐藏原身体、挂自己的节点、改站位偏移），请只在“跟随”时这样做：

```csharp
// 每次要画奥斯提之前现读（玩家随时会改）。没装切换器时 config 为 null，按“跟随”处理。
var skinService = AccessTools.TypeByName("STS2SkinChanger.Core.SkinService");
var config = skinService == null ? null : AccessTools.Property(skinService, "Config")?.GetValue(null);
var traverse = Traverse.Create(config);

// 适用于不自带 PCK 奥斯提选项、用代码改画奥斯提的角色皮肤；包里如果也有 PCK 奥斯提皮肤，
// 跟随时 GetSelection("osty") 会是你这个包的选项 ID，而不是 "__base__"。
bool ostyFollowsCharacter = config == null || (
    string.IsNullOrEmpty(traverse.Property<string?>("CompanionImpostorSkinId").Value) &&
    string.IsNullOrEmpty(traverse.Property<string?>("CompanionProviderVariantId").Value) &&
    string.Equals(traverse.Method("GetSelection", "osty").GetValue<string>(), "__base__", StringComparison.OrdinalIgnoreCase) &&
    !traverse.Property<bool>("CompanionSelectionDecoupled").Value);
```

- 为 `false` 时不要改画奥斯提；如果已经挂上了自己的节点，请卸下并恢复原身体可见。
- 判断奥斯提有没有被单独改选时，**不要**用 `GetSelectedRuntimeProvider("osty")`：它对纯资源奥斯提皮肤、独立随从都会返回 `null`。
- `SkinService` 和 `SkinConfig` 是 `internal` 类型（上面用到的属性和方法本身是 `public`），无法在编译期直接引用。请用 `AccessTools` / `Traverse`，或带 `BindingFlags.Public` 的反射读取；你的项目不需要引用切换器的 DLL。

### 5.6 选人界面的角色预览

选人界面右侧的角色预览不是真正的战斗角色，里面没有 `NCreature` 节点，所以挂在 `NCreature._Ready` 上的外观代码不会在预览里执行，预览会是原版。

- 如果你的外观挂在 `CharacterModel.CreateVisuals` 或 `Creature.CreateVisuals` 的后置补丁上，切换器会在预览里自动重放并取景，不需要做下面这些。
- 否则，可以给切换器的预览入口加一个后置补丁：

```csharp
// 切换器的预览入口：internal static bool TryRefresh(Node selector, CharacterModel character)
var preview = AccessTools.TypeByName("STS2SkinChanger.Core.FrameworkModelPreview");
var tryRefresh = preview == null ? null : AccessTools.Method(preview, "TryRefresh");
var service = AccessTools.TypeByName("STS2SkinChanger.Core.SkinService");
var getSelected = service == null ? null : AccessTools.Method(service, "GetSelectedRuntimeProvider");
selectedProvider = getSelected?.CreateDelegate<Func<string, string?>>();   // 存到静态字段
if (tryRefresh != null)
    harmony.Patch(tryRefresh, postfix: new HarmonyMethod(typeof(YourPatchClass), nameof(AddPreviewActor)));

private static Func<string, string?>? selectedProvider;

private static void AddPreviewActor(Node selector, CharacterModel character, bool __result)
{
    if (!__result) return;
    // 只在当前预览的是这个角色、且它选的是你的包时添加（"<角色 ID>" 用小写，如 "necrobinder"；"<你的 Mod ID>" 是清单 id）
    if (!string.Equals(character?.Id.Entry, "<角色 ID>", StringComparison.OrdinalIgnoreCase)) return;
    if (!string.Equals(selectedProvider?.Invoke("<角色 ID>"), "<你的 Mod ID>", StringComparison.OrdinalIgnoreCase)) return;
    var surface = selector.GetNodeOrNull<Node2D>("VisualContainer/PreviewSprite");
    if (surface == null) return;
    // 挂在 PreviewSprite 下：玩家切走皮肤或角色时，即使你的补丁已经停用，切换器销毁旧 PreviewSprite 也会连带清掉你的节点
    var old = surface.GetNodeOrNull<Node>("YourModPreviewActor");
    if (old != null) { surface.RemoveChild(old); old.QueueFree(); }   // 先移出再释放，否则新节点同名会被改名
    // 隐藏底下的原版预览画面（不要删 PreviewSprite 本身，切换器靠它判断缓存；ModelImage 取景完成后会重新显示）
    AccessTools.Method(surface.GetType(), "StopCapture")?.Invoke(surface, null);
    if (surface.GetNodeOrNull<CanvasItem>("ModelImage") is { } image) image.Modulate = Colors.Transparent;
    var actor = CreateYourPreviewActor();
    actor.Name = "YourModPreviewActor";
    surface.AddChild(actor);
}
```

- 要检查 `character`：选人界面所有角色共用同一个预览面板，不检查的话你的角色会叠到别的角色预览上。

---

## 6. 风险：请不要这样做

### 6.1 不要覆盖游戏共享资源

| 不要覆盖 | 为什么 | 改成 |
| --- | --- | --- |
| 整页图集：`res://images/atlases/` 顶层的 `.png` / `.tpsheet`（`card_atlas_N`、`relic_atlas`、`relic_outline_atlas`、`epoch_atlas`、`compressed_atlas`、`ui_atlas` 等）及它们的导入产物 | 一页图集画着几十上百张无关的卡和图标，覆盖它会让别的皮肤、甚至"游戏默认"都显示你的图 | 只放单张卡图 / 单个图标（第 3、4 节） |

- 对于被切换器托管的皮肤，**可以**在原版规范路径提供单张卡图（`res://images/packed/card_portraits/**`）和选人头像，切换器会按选择隔离加载。
- 托管皮肤的覆盖挂载前，切换器会处理改写了游戏共享资源的条目（剔除或拦截），日志见 7.1 的 `[全局写入]`。已经被游戏原生加载的包不在这个保护范围内。

### 6.2 不要给卡面挂全局补丁

一个需要隔离的皮肤包如果排在切换器前面加载，并且检测到归属于它的下面这些卡面补丁（含这些类型的子类），切换器会把它列为加载顺序风险：`NCard` 的 `_EnterTree` / `_Ready` / `UpdateVisuals` / `Reload` / `UpdateVisualsFromModel`，`CardModel` 的 `PortraitPath` / `Portrait` / `BetaPortraitPath` / `PackedPortraitPath` / `HasPortrait` / `GetPortraitPath`。即使顺序正确，也请用第 4 节的方式提供卡图。

### 6.3 程序集名要唯一

- 独立的 Mod 请用**唯一的程序集简单名**（AssemblyName）。只改 DLL 文件名不能解决撞名：切换器比较的是程序集身份。不同代码的程序集身份冲突时，其中一份可能只保留资源、不执行代码。
- 同一个皮肤的完整版和精简版（例如 sfw / nsfw）共用同一套代码时，可以被识别为"姊妹包"：精简版借用完整版的代码、用自己的资源。对不同 Mod ID 的姊妹包，程序集简单名、文化、公钥标记必须一致，作者定义类型全名的交集占并集至少 80%（同一逻辑 ID 的副本走已有的复用规则，不要求这个门槛）；只支持"精简版借完整版"这个方向，精简版先被加载占用时不会反过来。

### 6.4 每个 Mod 一个独立文件夹

- 不要把几个 Mod 的文件挤进同一个文件夹。混放时，玩家禁用其中一个，它的 `*.cardartpack.json` 卡图仍可能出现在可选项里（无法区分属于谁）；切换器会提示玩家分开存放。
- 本地和工坊都装了同一个 `id` 时，切换器能区分两个来源。仍建议只留需要的一份，并检查实际加载顺序。

### 6.5 不要让玩家把你的包排在切换器前面

- 切换器只能在启动时隔离排在它后面的包。排在前面的包已经被游戏原生加载，PCK 无法卸载，即使切回"游戏默认"也可能残留它的覆盖。
- 不要在说明里写"把本 Mod 排到切换器上面"。使用 ModLaunchManager 时，顺序是 ModLaunchManager 第一、切换器第二。

### 6.6 `affects_gameplay` 要照实填

- 纯外观包写 `false`；有玩法内容的写 `true`。定义了新内容模型的 DLL 无论怎么写都按内容 Mod 处理（2.3）。

### 6.7 代码健壮性

- **对跨版本容易变化的补丁目标，按补丁类隔离失败**：不要因为一个绑定失败，就 `UnpatchAll()` 把其他可用的补丁一起卸掉。这样单个目标变化时，其他能绑定的补丁仍会尝试安装。
- Godot C# 脚本使用你自己独立的 `res://` 路径（例如 `res://<你的 Mod ID>/`）。和别的 Mod 重复时，切换器保留先登记的那个，你的包可能缺模型或缺交互。
- 你的内容模型 ID 不要和游戏或其他 Mod 重复。纯皮肤不需要新增联机消息；如果已有自定义联机消息，先确认对方也支持再发送，并实测只有一方安装的情况。
- 换肤时，让依赖外观的缓存（例如按规范路径静态缓存的贴图、骨骼）失效，避免复用旧图。
- 你在初始化器里（包括初始化器里排队的 `CallDeferred`）用 C# `+=` 或 `Callable.From(...)` 连接的 `SceneTree` 信号（例如 `NodeAdded`，回调在你自己的 DLL 里），由切换器托管：皮肤切走时暂停，再次选中时恢复成一份订阅，不会重复。在补丁或节点回调里稍后连接的 `SceneTree` 信号、用 `new Callable(node, MethodName.…)` 连接的信号，以及其他 C# 事件和 Godot 信号，切换器卸载补丁时不会替你取消订阅：回调要检查节点是否有效、这个对象当前是否仍在用你的皮肤，或者在停用时自己解除订阅。
- 自定义 UI 的字体要支持目标语言，或使用游戏的字体替代机制，否则中日韩文字可能显示成方框。
- 保证 Spine 的每个图集页都能从生成的运行时资源里解析到，自定义页要带上导入产物。切换器预检发现缺页时，会回退原版。
- 不要把用不到的大文件打进包：单次生成的外观覆盖层估算超过 1536 MiB 时，切换器会跳过这次写入、保留当前外观。

### 6.8 `min_game_version`

- 游戏版本可比较、且低于你声明的最低版本时：其他条件都满足的纯资源皮肤仍可接管；带 DLL 的包，切换器会在独立的环境里对能检查的方法做 JIT 编译核验，通过才继续。核验阶段不执行你的代码；通过了也请在游戏里实测。
- 声明的版本号无法解析时，按游戏原流程处理。

### 6.9 私有依赖

- 私有的托管依赖 DLL，按程序集名命名，放在**请求它的那个 Mod DLL 同目录**。不要和游戏自带的 DLL 同名。
- 切换器能为从磁盘加载的 Mod 做"同目录查找"的兜底。这个兜底只为它新载入的依赖探测同目录的原生库（`.dll`）；你的主 DLL 自己的原生依赖，请自行处理并测试。

### 6.10 界面类 Mod（换皮 UI、改布局）

切换器会在下面几处挂自己的控件，或读取原版节点。改界面的 Mod 请**隐藏**原版节点（`Visible = false`），不要删除、改名或移到别的父节点下：切换器靠原版节点找挂载点、读几何。

| 位置 | 切换器的做法 | 请这样配合 |
| --- | --- | --- |
| 主菜单百科页 `NCompendiumSubmenu` 的怪物图鉴入口 | 在百科页下的 `NClickableControl` 里，按节点名或 `Released` 回调名含 `Bestiary`（或 `OpenBestiary`）找到怪物图鉴入口，在它右上角挂「切换」小按钮（`STS2AncientCompendiumToggleHost`，`ZIndex = 40`，宿主不拦鼠标）；切到「其他图鉴」模式后，拦截 `NSubmenuStack.Push` 改开其他图鉴 | 替换或重排怪物图鉴按钮时，保持它是 `NClickableControl`，节点名或 `Released` 回调名含 `Bestiary`；不要用 `ClipContents` 裁掉或遮住按钮右上角 |
| 选人界面 `NCharacterSelectScreen` | 挂皮肤下拉 `STS2SkinSelector` 和整包 / 合并按钮；皮肤包自带的设置工具条被祖先的 `ClipContents` 裁掉时，切换器会把它提升到 `TopLevel` | 不要把这些节点移到别的父节点下，也不要盖一层拦鼠标的全屏控件 |
| 选人信息栏 `InfoPanel` | 皮肤下拉和多人面板挂在这里；角色预览 `STS2CharacterModelPreview`、奥斯提预览 `STS2OstyModelPreview` 读取 `InfoPanel/NinePatchRect` 的位置、大小、贴图和 `Modulate × SelfModulate` 作底板与拖拽条 | 保留 `InfoPanel` 和 `InfoPanel/NinePatchRect`。要隐藏底板请用 `Visible = false`，不要把 `Modulate` / `SelfModulate` 的透明度设成 0，也不要清空 `Texture`，否则两个预览的底板和拖拽条会一起看不见 |
| 卡牌图鉴 `NCardLibrary`、单卡详情 `NInspectCardScreen` | 在 `Sidebar/MarginContainer/TopVBox` 挂卡图工具栏 `STS2CardSkinToolbar`；单卡详情里挂单卡下拉，并查找子节点 `Card` | 保留 `Sidebar/MarginContainer/TopVBox` 和 `Card` 的节点路径（隐藏可以，不要删除或改名） |
| 卡牌 | 全画幅、无框和自定义牌框的卡图会改写 `Frame`、`PortraitBorder`、`TitleBanner`、`TypePlaque`、`AncientPortrait`、`AncientBorder`、`AncientTextBg`、`PortraitCanvasGroup` 等节点；只有部分带外框叠层的旧式整框包，会在 `%AncientBorder` 同级追加 `STS2ManagedFullFrameOverlay` | 改卡框的 UI 不要**每帧**重设这些节点，在卡牌刷新时改一次，并给卡框改绘留一个开关，方便玩家和全画幅 / 自定义牌框皮肤共存。不要只凭有没有 `STS2ManagedFullFrameOverlay` 判断卡面是否全画幅：多数全画幅包不会创建它，它也不是 `NCard` 的直接子节点 |
| 先古画面 | 先古皮肤按原版路径替换贴图时，贴图的文件名和原版一样 | 不要只按贴图文件名判断“这是原版先古图”再叠自己的遮罩，否则遮罩会盖在玩家选的先古立绘上 |

切换器主要的界面注入点各自隔离异常：某个注入出错只记日志，不会打断同一回调链上其他 Mod 的回调。

---

## 7. 自查

### 7.1 看日志

日志文件（Windows）：`%APPDATA%\SlayTheSpire2\logs\godot.log`。搜索日志里的 `[SkinChanger]` 标签、你的 Mod 名或 ID，以及下表的关键词（下表 `<…>` 是变量部分，搜索时去掉）：

| 你看到 | 意思 |
| --- | --- |
| `已隔离皮肤提供者 <名字>：视觉组=…, 卡图=…` | 整包已由切换器隔离，各字段是识别到的数量 |
| `按部件接管 <名字>：覆盖 … 个外观分组的部件` | 只按部件接管（如只换商人的手），游戏照常加载你的包 |
| `未按皮肤接管 <名字>：…` | 没被当成皮肤，后面写了原因（内容 Mod、只改骨架路径、资源管线工具、没有自己的外观资源等） |
| `跳过无法读取的 Mod 资源包 …` | 建目录时读不了这个 PCK，跳过它继续扫描 |
| `[全局写入] <位置>/<调用方> 已剔除 <N> 条：<包>` | 这个包里改写了受保护的共享资源，已被剔除（6.1）。主菜单那行 `[全局写入] 启动共 …` 是总汇总，不是你的包 |
| `[完整性自检] 确认` 或 `[完整性自检] 嫌疑`（后接 `<路径> ← <名字>`） | 被游戏原生加载的包，可能改写了受检的原版资源（共享图集、选人头像或先古卡牌模板）。"确认"表示实时资源和这个包一致，"嫌疑"表示还没确认 |
| `[加载顺序] 提前加载的危险提供者: …` | 你的包排在切换器前面。`原因a`：装了卡面补丁；`原因b`：包里有受保护的共享资源路径；`原因a/b`：两者都有（6.2、6.5） |
| `托管加载模式仅能拦截排在本 Mod 后面的皮肤提供者` | 有皮肤排在切换器前面 |
| `已把 <选项名> 的 <N> 个外观变体注册为独立皮肤选项` | 设置型变体识别成功（5.4） |
| `未接受 <名字> 的框架皮肤 …` | 已读到 5.3A 的声明，但引用的资源不齐（后面列出缺失路径）。完全没读到有效声明时，可能根本没有这条日志 |
| `已接管 <N> 个纯素材卡图包（…）` | 卡图包或散图被认出，并且确实覆盖了卡牌 |
| `忽略卡图包 …：缺少 card_art_bundle 标识` | 4.3 的文件开头 4096 个字符里没有找到 `"card_art_bundle"` |
| `同名程序集姊妹包 …`；`差分包 DLL 与已加载程序集同名但内容不同` | 程序集同名（6.3），两句分开搜 |
| `<名字> 的补丁类 … 装不上，已跳过` | 这个补丁类安装失败，其余补丁类仍会尝试。具体原因看这一行末尾 |
| `[资源检查] … 缺少贴图页 …，已回退原版` | Spine 图集缺贴图页（6.7） |
| `注册 … 的 Godot 场景脚本时遇到重复路径` | 这个 `res://` 脚本路径已经被登记过，切换器保留了原来的映射（6.7） |

### 7.2 常见症状

| 症状 | 先查 |
| --- | --- |
| 选中后只有图标变了，模型还是原版 | 外观是代码挂上去的：是否满足 2.2 的整包条件（生命周期补丁 **和** 选人补丁都要有） |
| 选人界面右侧的预览还是原版 | 预览里没有 `NCreature`，见 5.6 |
| 玩家给奥斯提单独选了别的皮肤，你的角色皮肤仍把它画成自己的样子 | 见 5.5 |
| 下拉里没有我的皮肤 | 日志里是"未按皮肤接管"还是根本没出现；`affects_gameplay`；路径是否和原版一致；PCK 文件名是否是 `<id>.pck` |
| 选了"游戏默认"还是显示我的图 | 是否覆盖了整页图集（6.1）；是否排在切换器前面（6.5） |
| 卡图只认出一部分 | 文件名能否对应类名（4.4）；散图是否分散在多个文件夹（4.2）；同名卡有没有卡池目录 |
| 我的设置页 / 快捷键不工作 | 查首次激活的日志（启动时恢复已选皮肤也可能触发激活）；设置初始化不要依赖会被切换器接管的呈现补丁（5.2） |
| 切换后画面花屏或残留 | 依赖外观的缓存是否在换肤后失效；事件回调是否检查了节点有效、对象是否仍在用你的皮肤（6.7） |

### 7.3 诊断开关

- `STS2SC_PROF=1`（环境变量，默认关闭）：打开卡牌图鉴内存探针。打开图鉴（开始打开和首屏就绪各一行）、翻页、在图鉴里切换卡图皮肤、关闭图鉴以及关闭后 1 秒，都会记一行 `[图鉴内存探针]`，内容有系统可用内存、进程内存、托管堆、纹理内存、卡图缓存、隔离写包 / 挂载次数和低内存冷却状态。卡图包很大、怀疑图鉴吃内存时，用它确认是哪一步涨上去的。

---

## 8. 发布

- **Steam 创意工坊**：可以照常发布。要列进切换器游戏内的工坊目录，请按切换器里的提交入口办理。
- **GitHub**：给仓库添加 Topic（主题，不是 Git tag）`sts2-sc-mod`，在最新的正式 Release 上传 `.zip`，再按下面的投稿说明在游戏里扫描，把信息码存成仓库根目录的 `sc.info`。详细步骤见切换器仓库的 `docs/publish-github-skin-mod.md`（中文版 `docs/投稿GitHub皮肤Mod说明.md`）。

---

## 9. 检查清单（给 AI 逐项核对）

**清单**
- [ ] `id` 合法；需要另设显示名时填 `name`。
- [ ] `affects_gameplay` 为 `false`（纯外观包）。
- [ ] `has_pck` / `has_dll` 显式写出，并与实际文件一致。
- [ ] 游戏的 Mod 管理器能列出这个包；PCK / DLL 命名为 `<id>.pck` / `<id>.dll`，和清单在同一层。

**资源**
- [ ] 按资源类型逐项核对第 3 节的规范路径、目录结构，或第 5.3 节的声明。
- [ ] 纯 PCK 角色外观有锚点（3.1）；附属资源和锚点在同一个包里。
- [ ] 没有覆盖 `res://images/atlases/` 顶层的整页图集及其导入产物。
- [ ] 每个 Spine 图集页都能从生成的运行时资源里解析到。
- [ ] 先古散图只有立绘，没有小头像、图标。

**卡图**（有的话）
- [ ] PCK 卡图按 4.1 检查；散图按 4.2 的门槛检查；卡图包按 4.3 检查（文件头、只用 PNG、包 ID 符合 `^[A-Za-z_][A-Za-z0-9_]*$`）。
- [ ] 跨卡池同名卡放在 `cards/<卡池>/` 下。
- [ ] 散图和卡图包里要自动全画幅的图是竖图 PNG。

**代码**（有 DLL 的话）
- [ ] DLL 里没有直接继承内容模型基类的类型（2.3）。
- [ ] 独立 Mod 的程序集简单名唯一；确需跨 ID 共用行为时，核对 6.3 的姊妹包条件。
- [ ] 补丁按类隔离失败，没有"一个出错就 `UnpatchAll()`"。
- [ ] 没有给卡面挂全局补丁（6.2）。
- [ ] Godot 脚本使用自己独立的 `res://` 路径。
- [ ] 换肤后依赖外观的缓存可失效；回调检查对象有效性和皮肤归属。
- [ ] 用 5.3 声明私有资源时，声明形状正确，引用的资源都存在。
- [ ] 必需的初始化、设置逻辑不放在会被切换器接管的呈现补丁里（5.2）。
- [ ] 在代码里给角色挂外观的整包：同时补丁了战斗角色生命周期和选人界面（2.2）；需要时接入选人预览（5.6）。
- [ ] 会改画奥斯提的角色皮肤，只在“跟随角色皮肤”时改画（5.5）。

**界面**（改界面的 Mod）
- [ ] 隐藏原版节点用 `Visible = false`，不删除、不改名、不移出原父节点；保留 `InfoPanel/NinePatchRect`、`Sidebar/MarginContainer/TopVBox`，怪物图鉴入口名仍含 `Bestiary`（6.10）。
- [ ] 不每帧重设卡框节点，只在卡牌刷新时改一次，并提供关闭卡框改绘的开关（6.10）。
- [ ] 不只按贴图文件名判断原版先古图（6.10）。

**发布与说明**
- [ ] 每个 Mod 一个独立文件夹。
- [ ] 说明里没有要求玩家把你的包排在切换器前面。

---

本文对应皮肤切换器 1.0.42。规则有变化时，以切换器仓库中最新版本为准。
