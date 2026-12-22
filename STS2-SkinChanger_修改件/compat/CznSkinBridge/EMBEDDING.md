# 作者内嵌与构建

本补丁可独立加载，也可由兼容模组内嵌。只需选择一种方式。需要 .NET 9 SDK、游戏程序集和提供 SkinPresentationApi 的皮肤切换器程序集。不要打包第三方 DLL、PCK 或构建缓存。

## 外置

在开发目录复制 Source 后构建。GameAssemblyDir 指向含 sts2.dll、GodotSharp.dll、0Harmony.dll 的目录，SkinChangerDir 指向含 Gurio.SkinChanger.dll 的目录。

    dotnet build CznSkinBridge.csproj -c Release -p:GameAssemblyDir="..." -p:SkinChangerDir="..."

只取生成的 WhiteCat.CznSkinBridge.dll。根目录保留一份加载清单。完整交付目录可直接用作工坊内容目录。

## 内嵌

将 Source 顶层所有 C# 文件加入宿主工程，定义 CZN_EMBEDDED，引用上述程序集。不要带上外置清单和 DLL。在皮肤切换器、CznCore 均已初始化后且各皮肤包初始化之前调用 WhiteCat.Czn.Bridge.Initialize()。见 Source/Examples/Initialize.cs.txt。宿主自行声明依赖及加载顺序。

## 新皮肤的接入条件

- 清单需要声明依赖 CznCore、has_dll 和 has_pck，affects_gameplay 为 false。程序集名、DLL 和 PCK 基名与清单 ID 一致。外观包遵循 Czn + 目标角色类型名 + 皮肤名 + Skin，例如 CznNecrobinderReiSkin。
- 程序集引用 CznCore.Presentation 下的 CharacterSkinModBootstrap 及 CharacterSkinProfile。角色由游戏角色类型引用与 ID 前缀交叉识别，兼容按名称解析的 Watcher 和 Fool。
- 在程序集的字符串常量中保留唯一的本体骨架路径，例如 `res://CznNecrobinderReiSkin/animations/body/body_skel_data.tres`。支持子目录。战斗准备、表情、粒子、随从等其他骨架应放在 body 目录外。多个不同的本体路径需要作者另行适配。
- 发现阶段只读元数据，不执行皮肤初始化器。运行期沿用 CznCore 的 ProfileId 和实际角色类型处理切换。角色和随从的演出仍由皮肤作者实现。
- 优先使用切换器公开接口。旧接口分支仅补充缺失的声明。商店、房间、服装菜单、卡图等可选接口分别安装。日志中的 Skipped 表示对应功能需复查。游戏或框架更改关键签名、资源布局或加载时序后，需要重新验证。

## Embedded use

Compile all top-level C# files with CZN_EMBEDDED and reference the game and Skin Changer without redistributing them. Call WhiteCat.Czn.Bridge.Initialize() after the frameworks load and before the skins initialize. A new cosmetic pack should retain the CznCore bootstrap, a matching manifest and assembly name, and one unambiguous private combat body resource.