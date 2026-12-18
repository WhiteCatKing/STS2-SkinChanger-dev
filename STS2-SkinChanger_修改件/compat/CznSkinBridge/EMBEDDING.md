# 作者内嵌与构建

同一套 C# 源码提供外置和内嵌两种入口。此目录不包含游戏或其他模组的 DLL。编译需要 .NET 9 SDK、游戏程序集和提供 SkinPresentationApi 的皮肤切换器开发版 1.0.46.8。编译后的外置 DLL 另带工坊 1.0.46.4 兼容分支，可以直接使用。

## 外置

在开发目录复制 Source 后构建。GameAssemblyDir 指向含 sts2.dll、GodotSharp.dll、0Harmony.dll 的目录，SkinChangerDir 指向含 Gurio.SkinChanger.dll 的开发版目录。不要把编译缓存放回游戏。

    dotnet build CznSkinBridge.csproj -c Release -p:GameAssemblyDir="..." -p:SkinChangerDir="..."

只取生成的 WhiteCat.CznSkinBridge.dll。沿用根目录唯一清单。完整交付目录可直接用作工坊内容目录。

## 内嵌

在自己的项目加入 Source 根目录所有 .cs，定义 CZN_EMBEDDED，引用上述四个程序集并设置 Private=false。不要加入独立清单或独立 DLL。调用示例见 Source/Examples/Initialize.cs.txt。宿主应在 Skin Changer 与 CznCore 初始化完成后、本系列皮肤和 UI 初始化前调用。宿主原有前置与加载顺序需自行声明。

已经装有外置补丁时请避免再内嵌。入口按同一 Harmony ID 去重。请勿修改其他作者的包。Bridge.Characters 只登记外观包的清单 ID、目标和骨架相对路径。独立玩法角色由游戏加载。新增目标时核对其声明、前置与真实资源后再登记。

## Embedded use

Compile the same top-level C# files with CZN_EMBEDDED, reference the game libraries and the Skin Changer development assembly without copying them, and call WhiteCat.Czn.Bridge.Initialize() from your existing initializer. Load after both dependencies and before the CZN packs. Ship only your own manifest. Do not redistribute the game, Skin Changer or CZN assets.
