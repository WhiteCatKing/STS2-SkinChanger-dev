namespace STS2SkinChanger.Core;

// Called under SkinService.Sync. Short cooldown after memory protection trips so
// card library scrolling does not keep staging PCKs or spamming fallback warnings
// (evidence: 2026-11-30 16 GiB player godot.log L5295-L5520 triggered 134 fallback
// warnings and 18 wasted isolated card PCK writes within 38 seconds).
internal sealed class CardPortraitMemoryGuard(
    Func<long> clock,
    long cooldownMs = CardPortraitMemoryGuard.DefaultCooldownMs)
{
    internal const long DefaultCooldownMs = 8_000;
    private long _cooldownUntil = long.MinValue;

    internal bool IsInCooldown() => _cooldownUntil != long.MinValue && clock() < _cooldownUntil;

    internal bool TryEnterCooldown()
    {
        var now = clock();
        if (_cooldownUntil != long.MinValue && now < _cooldownUntil)
            return false;

        _cooldownUntil = now + cooldownMs;
        return true;
    }

    internal void Reset() => _cooldownUntil = long.MinValue;
}
