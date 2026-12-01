# 帝皇蟹皮肤重启回退 · 1.0.42.5

玩家的 godot (10).log 第 10876 行显示手动选择半血爆衣包，godot (11).log 第 8957 行开始记录五个分组在启动时被原版接管。旧日志没有记录发起分组。

用真实游戏 PCK 和半血爆衣包运行 `--test-kaiser-crab-startup`。模拟帝皇蟹本体手选、碾碎爪或火箭仍跟随蜂巢优先级时，1.0.42.4 会整套回退。1.0.42.5 的 `ApplyMonsterCategoryPriorityToSelections` 保留手选的完整皮肤，两个部件分别通过复测。无手动选择时仍按分类回退。`BuildVisualSelectionTransaction` 的回退日志增加触发分组。

双游戏程序集构建、LogicTests、完整 RuntimeTests 和真实皮肤包专项检查通过。已部署四处并核对三个文件的 SHA-256。实机待确认：图鉴选择帝皇蟹半血爆衣，退出并重启，打开图鉴核对本体、火箭、碾碎爪的模型和选择。
