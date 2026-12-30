# CZN 补丁的界面加载回归

本项目仅用于离线测试，单独构建，不放入游戏 mods 或工坊包。GameAssemblyDir 和 SkinChangerDir 与补丁项目一致。使用已发布的切换器 1.0.49 和真实 Style UI 目录。每种顺序需启动一个独立进程，避免沿用前一轮注册状态。

```powershell
dotnet build -c Release -o ./bin/check "-p:GameAssemblyDir=$gameDir" "-p:SkinChangerDir=$skinDir"
foreach ($mode in 'late','early','native','disabled','duplicate') {
    dotnet ./bin/check/CznSkinBridge.Tests.dll $bridgeDll $styleUiDir $mode $coreDll
    if ($LASTEXITCODE) { throw $mode }
}
```

提供 CznCore DLL 时调用两次补丁完整入口。省略该参数时单独测试注册和恢复方法。使用游戏 TestMode 和真实加载器，替换界面初始化回调并统计次数，隔离 Godot 日志。此测试不渲染界面。late 必须先复现真实的切换器隔离。late 与 early 均只初始化和通知一次，原生、禁用和重复实例均不补载。