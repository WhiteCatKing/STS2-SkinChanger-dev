# 卡牌图鉴长文本布局检查

使用 Godot 4.5.1 .NET 和 .NET 9。在当前目录执行以下命令，将 Godot 可执行文件名换成本机路径。

```powershell
dotnet build
godot --headless --path . --quit-after 300
```

检查最后一行包含 `PASS: 15 languages, 3 font scales, 630 Godot rows`。超时、无 PASS 或报错均表示本次未通过。

测试直接编译主项目的 `CardTextLayout.cs`，读取当前 15 种语言的本地化文件。用 Godot 默认字体、原侧栏宽度和按钮边距构造独立控件，校验最小尺寸、长文字提示、动态字号和宽度变化。先构造一次未经适配的俄语按钮行作为对照。仅替代主题设置的字号来源，不启动游戏，不写玩家配置。游戏字体、原生筛选框动画和其他模组叠加需实机检查。
