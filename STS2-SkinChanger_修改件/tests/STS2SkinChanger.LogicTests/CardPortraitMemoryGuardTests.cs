using STS2SkinChanger.Core;

internal static class CardPortraitMemoryGuardTests
{
    internal static void Run()
    {
        var now = 10_000L;
        var guard = new CardPortraitMemoryGuard(() => now, cooldownMs: 8_000);

        Require(!guard.IsInCooldown(), "初始状态不应处于卡图内存保护冷却期。");
        Require(guard.TryEnterCooldown(), "首次触发内存保护必须进入冷却期并通知调用方执行一次裁剪与告警。");
        Require(guard.IsInCooldown(), "进入冷却后必须立即处于冷却状态。");

        now += 3_000;
        Require(guard.IsInCooldown() && !guard.TryEnterCooldown(),
            "冷却期内再次触发不得重复进入（避免重复裁剪与日志刷屏），也不得无限续期。");

        now += 4_999;
        Require(guard.IsInCooldown(), "冷却窗口最后一毫秒仍应保持拦截。");

        now += 1;
        Require(!guard.IsInCooldown(), "冷却窗口到期后必须允许重新评估内存余量。");
        Require(guard.TryEnterCooldown(), "冷却到期后如内存仍不足，应能重新进入下一轮冷却。");

        guard.Reset();
        Require(!guard.IsInCooldown(), "关闭图鉴或切换皮肤重置冷却后，必须立即解除拦截。");

        Console.WriteLine("Card portrait memory guard tests passed.");
    }

    private static void Require(bool condition, string message)
    {
        if (!condition)
            throw new InvalidOperationException(message);
    }
}
