using System.Collections;
using System.Reflection;
using System.Runtime.CompilerServices;
using System.Text;
using Godot;
using HarmonyLib;
using MegaCrit.Sts2.Core.Models;
using MegaCrit.Sts2.Core.Models.CardPools;
using MegaCrit.Sts2.Core.Models.Cards;
using STS2SkinChanger.Catalog;
using STS2SkinChanger.Core;
using STS2SkinChanger.Core.Features.Card;
using STS2SkinChanger.Pck;

internal static class CardLibraryMemoryTests
{
    private sealed class PixelBox(int pixels) { internal int Pixels { get; } = pixels; }
    private static readonly ConditionalWeakTable<Texture2D, PixelBox> TexturePixels = new();
    private static string _cacheDir = "";
    private static long _clockMs = 100_000L;
    private static bool _blockMemory;
    private static int _prepGuardChecks;
    private static int _headroomChecks;
    private static int _writeCacheCalls;
    private static int _loadPackCalls;
    private static int _textureLoadCalls;
    private static bool _failWriteCache;
    private static bool _loadPackResult = true;
    private static bool _throwLoadPack;
    private static List<string>? _capturedLogs;

    internal static void Run()
    {
        const string strikePath = "res://images/atlases/card_atlas.sprites/ironclad/strike_ironclad.tres";
        const string defendPath = "res://images/atlases/card_atlas.sprites/ironclad/defend_ironclad.tres";
        const string bashPath = "res://images/atlases/card_atlas.sprites/ironclad/bash.tres";
        const string angerPath = "res://images/atlases/card_atlas.sprites/ironclad/anger.tres";
        const string providerId = "MemTestIroncladCards";

        var root = Directory.CreateTempSubdirectory("sc-card-library-memory-");
        _cacheDir = Path.Combine(root.FullName, "cache");
        Directory.CreateDirectory(_cacheDir);

        var harmony = new Harmony("sc.tests.card-library-memory");
        var logging = AuditLogSilencer.Install();
        var service = typeof(SkinService);
        var catalogProperty = AccessTools.Property(service, nameof(SkinService.Catalog));
        var configProperty = AccessTools.Property(service, nameof(SkinService.Config));
        var lookupCacheField = AccessTools.Field(service, "_cardLookupCache");
        var guardField = AccessTools.Field(service, "CardMemoryGuard");
        var overlayCache = (IDictionary)AccessTools.Field(service, "IsolatedCardOverlayCache").GetValue(null)!;
        var runtimeCache = (IDictionary)AccessTools.Field(service, "RuntimeResourceCache").GetValue(null)!;
        var failedRequests = (HashSet<string>)AccessTools.Field(service, "FailedCardPortraitRequests").GetValue(null)!;
        var privateCache = (CardPortraitSessionCache)AccessTools.Field(service, "PrivateCardPortraits").GetValue(null)!;
        var sessionCache = (CardPortraitSessionCache)AccessTools.Field(service, "SessionCardPortraits").GetValue(null)!;
        var l1Cache = AccessTools.Field(service, "CardPortraitCache").GetValue(null)!;
        var ensureOverlay = AccessTools.Method(service, "EnsureIsolatedCardOverlay");
        var getPortrait = AccessTools.Method(service, "GetOrLoadCardPortrait");
        var clearRuntimeCache = AccessTools.Method(service, "ClearRuntimeResourceCache");
        var requestType = AccessTools.Inner(service, "CardPortraitRequest");

        var previousCatalog = catalogProperty.GetValue(null);
        var previousConfig = configProperty.GetValue(null);
        var previousLookupCache = lookupCacheField.GetValue(null);
        var previousGuard = guardField.GetValue(null);
        var previousWriter = PckArchive.WriteOutput;
        var previousOverlays = overlayCache.Keys.Cast<object>().ToDictionary(k => k, k => overlayCache[k]);
        var previousRuntimeEntries = runtimeCache.Keys.Cast<object>().ToDictionary(k => k, k => runtimeCache[k]);

        _clockMs = 100_000L;
        _blockMemory = false;
        _failWriteCache = false;
        _loadPackResult = true;
        _throwLoadPack = false;
        _capturedLogs = null;
        ResetCounters();

        try
        {
            void Patch(MethodBase method, string prefix) =>
                harmony.Patch(method, prefix: new HarmonyMethod(typeof(CardLibraryMemoryTests), prefix));

            var loadGeneric = typeof(ResourceLoader).GetMethods()
                .Single(m => m.Name == nameof(ResourceLoader.Load) && m.IsGenericMethodDefinition);
            Patch(loadGeneric.MakeGenericMethod(typeof(Texture2D)), nameof(LoadTextureStub));
            Patch(AccessTools.Method(typeof(Texture2D), nameof(Texture2D.GetWidth)), nameof(GetWidthStub));
            Patch(AccessTools.Method(typeof(Texture2D), nameof(Texture2D.GetHeight)), nameof(GetHeightStub));
            Patch(AccessTools.Method(typeof(GodotObject), nameof(GodotObject.GetInstanceId)), nameof(GetInstanceIdStub));
            Patch(AccessTools.Method(typeof(GodotObject), nameof(GodotObject.IsInstanceValid)), nameof(IsInstanceValidStub));
            Patch(AccessTools.Method(typeof(GodotObject), "Dispose", [typeof(bool)]), nameof(DisposeStub));
            Patch(AccessTools.PropertyGetter(typeof(AtlasTexture), nameof(AtlasTexture.Atlas)), nameof(AtlasStub));
            Patch(AccessTools.Method(typeof(CardPortraitSessionCache), "EnsureReleasePump"), nameof(Skip));
            Patch(AccessTools.Method(typeof(Performance), nameof(Performance.GetMonitor)), nameof(MonitorStub));
            Patch(AccessTools.PropertyGetter(typeof(SkinChangerPaths), nameof(SkinChangerPaths.CacheDirectory)), nameof(CacheDirStub));
            Patch(AccessTools.Method(typeof(SkinChangerPaths), nameof(SkinChangerPaths.WriteCache)), nameof(WriteCacheStub));
            Patch(AccessTools.Method(typeof(SkinChangerPaths), nameof(SkinChangerPaths.LoadResourcePack)), nameof(LoadPackStub));
            Patch(AccessTools.Method(typeof(RuntimeLoadSafety), nameof(RuntimeLoadSafety.RequirePreparationHeadroom)), nameof(RequirePrepStub));
            Patch(AccessTools.Method(typeof(RuntimeLoadSafety), nameof(RuntimeLoadSafety.RequireHeadroom)), nameof(RequireHeadroomStub));
            var captureLog = new HarmonyMethod(typeof(CardLibraryMemoryTests), nameof(CaptureLogStub)) { priority = Priority.First };
            harmony.Patch(AccessTools.Method(typeof(ModLog), nameof(ModLog.Info)), prefix: captureLog);
            harmony.Patch(AccessTools.Method(typeof(ModLog), nameof(ModLog.Warn)), prefix: captureLog);
            CardPortraitPerformanceView.MemoryProbeEnabledOverride = false;

            PckArchive.WriteOutput = null;
            var gamePck = Path.Combine(root.FullName, "game.pck");
            var providerPck = Path.Combine(root.FullName, providerId + ".pck");
            static byte[] Remap(string target) => Encoding.UTF8.GetBytes($"[remap]\npath=\"{target}\"\n");
            static byte[] Import(string src, string target) => Encoding.UTF8.GetBytes(
                $"[remap]\npath=\"{target}\"\n[deps]\nsource_file=\"{src}\"\ndest_files=[\"{target}\"]\n");
            static byte[] AtlasTres(string texPath) => Encoding.UTF8.GetBytes(
                $"[gd_resource type=\"AtlasTexture\" load_steps=2 format=3]\n[ext_resource type=\"Texture2D\" path=\"{texPath}\" id=\"1\"]\n[resource]\natlas = ExtResource(\"1\")\n");
            static byte[] DummyCtex()
            {
                var bytes = new byte[52];
                "GST2"u8.CopyTo(bytes);
                bytes[40] = 0; bytes[41] = 2; // 512
                bytes[42] = 0; bytes[43] = 2; // 512
                return bytes;
            }

            PckArchive.Write(gamePck, new Dictionary<string, byte[]>
            {
                [strikePath + ".remap"] = Remap("res://.godot/exported/base_strike.tres"),
                ["res://.godot/exported/base_strike.tres"] = AtlasTres("res://images/base_strike.png"),
                ["res://images/base_strike.png.import"] = Import("res://images/base_strike.png", "res://.godot/imported/base_strike.ctex"),
                ["res://.godot/imported/base_strike.ctex"] = DummyCtex(),
                [defendPath + ".remap"] = Remap("res://.godot/exported/base_defend.tres"),
                ["res://.godot/exported/base_defend.tres"] = AtlasTres("res://images/base_defend.png"),
                ["res://images/base_defend.png.import"] = Import("res://images/base_defend.png", "res://.godot/imported/base_defend.ctex"),
                ["res://.godot/imported/base_defend.ctex"] = DummyCtex(),
                [bashPath + ".remap"] = Remap("res://.godot/exported/base_bash.tres"),
                ["res://.godot/exported/base_bash.tres"] = AtlasTres("res://images/base_bash.png"),
                ["res://images/base_bash.png.import"] = Import("res://images/base_bash.png", "res://.godot/imported/base_bash.ctex"),
                ["res://.godot/imported/base_bash.ctex"] = DummyCtex(),
                [angerPath + ".remap"] = Remap("res://.godot/exported/base_anger.tres"),
                ["res://.godot/exported/base_anger.tres"] = AtlasTres("res://images/base_anger.png"),
                ["res://images/base_anger.png.import"] = Import("res://images/base_anger.png", "res://.godot/imported/base_anger.ctex"),
                ["res://.godot/imported/base_anger.ctex"] = DummyCtex()
            });
            PckArchive.Write(providerPck, new Dictionary<string, byte[]>
            {
                [strikePath + ".remap"] = Remap("res://memtest/strike.tres"),
                ["res://memtest/strike.tres"] = AtlasTres("res://memtest/strike.png"),
                ["res://memtest/strike.png.import"] = Import("res://memtest/strike.png", "res://.godot/imported/memtest_strike.ctex"),
                ["res://.godot/imported/memtest_strike.ctex"] = DummyCtex(),
                [defendPath + ".remap"] = Remap("res://memtest/defend.tres"),
                ["res://memtest/defend.tres"] = AtlasTres("res://memtest/defend.png"),
                ["res://memtest/defend.png.import"] = Import("res://memtest/defend.png", "res://.godot/imported/memtest_defend.ctex"),
                ["res://.godot/imported/memtest_defend.ctex"] = DummyCtex(),
                [bashPath + ".remap"] = Remap("res://memtest/bash.tres"),
                ["res://memtest/bash.tres"] = AtlasTres("res://memtest/bash.png"),
                ["res://memtest/bash.png.import"] = Import("res://memtest/bash.png", "res://.godot/imported/memtest_bash.ctex"),
                ["res://.godot/imported/memtest_bash.ctex"] = DummyCtex(),
                [angerPath + ".remap"] = Remap("res://memtest/anger.tres"),
                ["res://memtest/anger.tres"] = AtlasTres("res://memtest/anger.png"),
                ["res://memtest/anger.png.import"] = Import("res://memtest/anger.png", "res://.godot/imported/memtest_anger.ctex"),
                ["res://.godot/imported/memtest_anger.ctex"] = DummyCtex()
            });

            using var catalog = SkinCatalog.Build(gamePck,
                [new SkinModDescriptor(providerId, providerId, providerPck, false)]);
            catalog.FinalizeCardGroups(
            [
                new CardCatalogEntry("StrikeIronclad", strikePath, "ironclad", "ironclad", "ironclad") { IsCharacterPool = true },
                new CardCatalogEntry("DefendIronclad", defendPath, "ironclad", "ironclad", "ironclad") { IsCharacterPool = true },
                new CardCatalogEntry("Bash", bashPath, "ironclad", "ironclad", "ironclad") { IsCharacterPool = true },
                new CardCatalogEntry("Anger", angerPath, "ironclad", "ironclad", "ironclad") { IsCharacterPool = true }
            ]);

            var config = AccessTools.Method(typeof(SkinConfig), "Deserialize").Invoke(null,
            [$$"""
            {
              "Selections": {
                "cards:ironclad": "{{providerId}}"
              },
              "CardSkinPriorities": {
                "ironclad": [{ "OptionId": "{{providerId}}", "Enabled": true }]
              }
            }
            """])!;
            catalogProperty.SetValue(null, catalog);
            configProperty.SetValue(null, config);
            lookupCacheField.SetValue(null, Activator.CreateInstance(lookupCacheField.FieldType));
            var testGuard = new CardPortraitMemoryGuard(() => _clockMs, cooldownMs: 8_000);
            guardField.SetValue(null, testGuard);
            overlayCache.Clear();
            runtimeCache.Clear();
            SkinService.ResetCardPortraitSession();

            var strikeCard = InitCard(new StrikeIronclad(), new IroncladCardPool(), "STRIKE_IRONCLAD");
            var defendCard = InitCard(new DefendIronclad(), new IroncladCardPool(), "DEFEND_IRONCLAD");
            var bashCard = InitCard(new Bash(), new IroncladCardPool(), "BASH");
            var angerCard = InitCard(new Anger(), new IroncladCardPool(), "ANGER");

            var resolveRequest = AccessTools.Method(service, "ResolveCardPortraitRequest");
            var probeReq = resolveRequest.Invoke(null, [strikeCard]);
            Require(probeReq != null,
                $"测试夹具未解析出 strikeCard 请求：groups=[{string.Join(",", catalog.CardGroups.Select(g => g.Id + ":" + string.Join("|", g.Options.Select(o => o.Id))))}], portraitPath={strikeCard.PortraitPath}");

            // 1. 守卫不过时 EnsureIsolatedCardOverlay 不写包、不挂载、不留空状态。
            _blockMemory = true;
            ResetCounters();
            var blockedOverlayThrew = false;
            try
            {
                ensureOverlay.Invoke(null, ["ironclad", providerId, true, new[] { strikePath }]);
            }
            catch (TargetInvocationException ex) when (ex.InnerException is AppearanceResourceUnavailableException unavailable &&
                                                      RuntimeLoadSafety.IsMemoryPressureException(unavailable))
            {
                blockedOverlayThrew = true;
            }
            Require(blockedOverlayThrew, "内存守卫不过时 EnsureIsolatedCardOverlay 必须抛出内存压力异常。");
            Require(_prepGuardChecks == 1 && _writeCacheCalls == 0 && _loadPackCalls == 0,
                $"守卫拒绝时不得写盘或挂载运行包（prep={_prepGuardChecks}, write={_writeCacheCalls}, mount={_loadPackCalls}）。");
            Require(overlayCache.Count == 0, "守卫拒绝时不得在 IsolatedCardOverlayCache 中残留空壳状态。");
            Require(Directory.GetFiles(_cacheDir, "*.pck").Length == 0, "守卫拒绝时缓存目录不得产生任何 .pck 文件。");
            Require(testGuard.IsInCooldown(), "守卫拒绝后必须进入短冷却窗口。");

            // 冷却期内再次预加载：不再复查准备守卫、不写盘、不解码、不写入失败负缓存。
            ResetCounters();
            SkinService.PreloadCardPortraits([strikeCard, defendCard]);
            Require(_prepGuardChecks == 0 && _writeCacheCalls == 0 && _loadPackCalls == 0 && _textureLoadCalls == 0,
                $"冷却期内不得重复写包或解码（prep={_prepGuardChecks}, write={_writeCacheCalls}, mount={_loadPackCalls}, load={_textureLoadCalls}）。");
            Require(failedRequests.Count == 0, "内存余量不足冷却回退不得写入 FailedCardPortraitRequests 永久负缓存。");

            // 2. 内存充足正常路径：正常建包、写盘、挂载并填充缓存；再次触发内存保护时主动裁剪两级缓存，同时保留已缓存项命中。
            _clockMs += 8_000;
            _blockMemory = false;
            ResetCounters();
            SkinService.PreloadCardPortraits([strikeCard, defendCard]);
            Require(_prepGuardChecks == 1 && _writeCacheCalls == 1 && _loadPackCalls == 1 && _textureLoadCalls == 2,
                $"内存充足时正常批量隔离与解码行为不能改变（prep={_prepGuardChecks}, write={_writeCacheCalls}, mount={_loadPackCalls}, load={_textureLoadCalls}）。");
            Require(privateCache.Count == 2 && privateCache.EstimatedBytes > 0,
                "正常加载的 2 张提供者卡图应驻留于 PrivateCardPortraits。");

            // 往 SessionCardPortraits 也塞入 2 张缓存纹理以验证两级缓存都会被主动裁剪。
            sessionCache.GetOrLoad("session/card-a", false, () => FakeTexture(512));
            sessionCache.GetOrLoad("session/card-b", false, () => FakeTexture(512));
            var privateBeforePressure = privateCache.EstimatedBytes;
            var sessionBeforePressure = sessionCache.EstimatedBytes;
            Require(privateBeforePressure > 0 && sessionBeforePressure > 0, "预置两级卡图缓存失败。");

            // 内存转紧，请求一张未隔离的新卡 bash：触发保护、不写包、主动裁剪两级缓存、冷却期内已留存卡仍命中。
            _blockMemory = true;
            ResetCounters();
            SkinService.PreloadCardPortraits([bashCard, angerCard]);
            Require(_prepGuardChecks == 1 && _writeCacheCalls == 0 && _loadPackCalls == 0 && _textureLoadCalls == 0,
                $"低压触发时必须短路批处理写包与解码（prep={_prepGuardChecks}, write={_writeCacheCalls}, mount={_loadPackCalls}, load={_textureLoadCalls}）。");
            Require(testGuard.IsInCooldown(), "低压触发后必须进入短冷却。");
            Require(privateCache.EstimatedBytes < privateBeforePressure && privateCache.Evictions > 0,
                $"触发内存保护后必须主动裁剪 PrivateCardPortraits（before={privateBeforePressure}, after={privateCache.EstimatedBytes}, evictions={privateCache.Evictions}）。");
            Require(sessionCache.EstimatedBytes < sessionBeforePressure && sessionCache.Evictions > 0,
                $"触发内存保护后必须主动裁剪 SessionCardPortraits（before={sessionBeforePressure}, after={sessionCache.EstimatedBytes}, evictions={sessionCache.Evictions}）。");
            Require(failedRequests.Count == 0, "内存压力触发不得污染 FailedCardPortraitRequests。");

            // 冷却期内访问仍留在缓存里的 defendCard（LRU 较新项）应仍能命中而不触发加载。
            var defendRequest = Activator.CreateInstance(requestType, "ironclad", providerId,
                defendPath, $"ironclad\n{providerId}\npck\n{defendPath}", true, false)!;
            var cachedDefend = (Texture2D?)getPortrait.Invoke(null, [defendRequest]);
            Require(cachedDefend != null && _textureLoadCalls == 0 && _writeCacheCalls == 0,
                "冷却期内已缓存在两级池中的卡图仍应直接命中返回，不能无故回退原版。");

            // 冷却到期且内存恢复后，之前未写入负缓存的 bashCard 可以正常恢复加载。
            _clockMs += 8_000;
            _blockMemory = false;
            ResetCounters();
            SkinService.PreloadCardPortraits([bashCard]);
            Require(_writeCacheCalls == 1 && _loadPackCalls == 1 && _textureLoadCalls == 1,
                "冷却结束且内存恢复后，此前回退的卡图必须可正常隔离并加载。");

            // 3. 关闭卡牌图鉴（library_close）后：两级卡图缓存、L1、失败负缓存与呈现缓存回落，非卡图运行缓存保留，下次重开可恢复加载。
            CardPortraitPerformanceView.OnLibraryOpening();
            sessionCache.GetOrLoad("session/library-keep", false, () => FakeTexture(512));
            failedRequests.Add($"ironclad\n{providerId}\npck\n{angerPath}");
            var keepRuntimeResource = FakeTexture(64);
            var cardPresentationResource = FakeTexture(64);
            runtimeCache["ironclad\nres://character_model.tscn"] = keepRuntimeResource;
            runtimeCache[$"card-presentation:ironclad:{typeof(Texture2D).FullName}:{providerId}:res://frame.png"] = cardPresentationResource;
            Require(privateCache.EstimatedBytes > 0 && sessionCache.EstimatedBytes > 0,
                "关闭图鉴前测试夹具应存在非零卡图缓存占用。");

            CardPortraitPerformanceView.OnLibraryClosed();
            var l1Count = (int)AccessTools.Property(l1Cache.GetType(), "Count").GetValue(l1Cache)!;
            Require(privateCache.Count == 0 && privateCache.EstimatedBytes == 0 && privateCache.Evictions > 0,
                $"关闭图鉴后 PrivateCardPortraits 必须清空并计入淘汰（count={privateCache.Count}, bytes={privateCache.EstimatedBytes}, evictions={privateCache.Evictions}）。");
            Require(sessionCache.Count == 0 && sessionCache.EstimatedBytes == 0 && sessionCache.Evictions > 0,
                $"关闭图鉴后 SessionCardPortraits 必须清空并计入淘汰（count={sessionCache.Count}, bytes={sessionCache.EstimatedBytes}, evictions={sessionCache.Evictions}）。");
            Require(l1Count == 0 && failedRequests.Count == 0 && !testGuard.IsInCooldown(),
                "关闭图鉴后必须清空 L1 查找表、失败负缓存并重置内存保护冷却。");
            Require(!runtimeCache.Contains($"card-presentation:ironclad:{typeof(Texture2D).FullName}:{providerId}:res://frame.png") &&
                    ReferenceEquals(runtimeCache["ironclad\nres://character_model.tscn"], keepRuntimeResource),
                "关闭图鉴必须清理 card-presentation:* 键，但不得误删非卡图运行资源缓存。");

            // 重开图鉴后，刚才在 failedRequests 里的 angerCard 可以正常加载（不再被旧负缓存锁死）。
            CardPortraitPerformanceView.OnLibraryOpening();
            ResetCounters();
            var angerRequest = Activator.CreateInstance(requestType, "ironclad", providerId,
                angerPath, $"ironclad\n{providerId}\npck\n{angerPath}", true, false)!;
            var loadedAnger = (Texture2D?)getPortrait.Invoke(null, [angerRequest]);
            Require(loadedAnger != null && _textureLoadCalls == 1,
                "关闭图鉴清掉失败负缓存后，下次重新打开图鉴必须能正常加载此前失败回退的卡图。");
            CardPortraitPerformanceView.OnLibraryClosed();

            // 4. LoadCardPresentationResource<T> 内存守卫、已缓存命中放行与 256 上限裁剪。
            _blockMemory = true;
            ResetCounters();
            var blockedPresentation = SkinService.LoadCardPresentationResource<Texture2D>(
                strikeCard, "res://images/base_strike.png");
            Require(blockedPresentation == null && _headroomChecks == 1 && _textureLoadCalls == 0 && _writeCacheCalls == 0,
                $"低内存时 LoadCardPresentationResource<T> 必须被守卫拦截且不解码不写包（headroom={_headroomChecks}, load={_textureLoadCalls}, write={_writeCacheCalls}）。");
            Require(testGuard.IsInCooldown(), "LoadCardPresentationResource<T> 触发内存不足也必须进入短冷却。");

            // 预先命中的呈现资源在低内存/冷却期仍直接返回。
            var cachedPresentationKey =
                $"card-presentation:ironclad:{typeof(Texture2D).FullName}:{providerId}:res://cached_frame.png";
            var cachedPresentationTex = FakeTexture(64);
            runtimeCache[cachedPresentationKey] = cachedPresentationTex;
            var hitPresentation = SkinService.LoadCardPresentationResource<Texture2D>(strikeCard, "res://cached_frame.png");
            Require(ReferenceEquals(hitPresentation, cachedPresentationTex),
                "已命中的卡牌呈现缓存即使在冷却期也应直接返回。");

            // 正常内存下连续写入 > 256 项呈现资源，RuntimeResourceCache 必须被封顶裁剪在 <= 256。
            testGuard.Reset();
            _blockMemory = false;
            runtimeCache.Clear();
            for (var i = 0; i < 270; i++)
            {
                var loaded = SkinService.LoadCardPresentationResource<Texture2D>(
                    strikeCard, $"res://images/pres_{i}.png");
                Require(loaded != null, "内存充足时 LoadCardPresentationResource<T> 必须正常返回纹理。");
            }
            Require(runtimeCache.Count <= 256,
                $"LoadCardPresentationResource<T> 必须接入 RuntimeResourceCache 256 项上限裁剪，当前={runtimeCache.Count}。");

            // 5. ClearRuntimeResourceCache(groupId) 精准删除 card-presentation:{groupId}:* 且不误删前缀撞名或他组。
            runtimeCache.Clear();
            var ironcladNormal = FakeTexture(32);
            var ironcladPres = FakeTexture(32);
            var ironcladExtraPres = FakeTexture(32);
            var silentPres = FakeTexture(32);
            runtimeCache["ironclad\nres://char.tscn"] = ironcladNormal;
            runtimeCache[$"card-presentation:ironclad:{typeof(Texture2D).FullName}:{providerId}:res://a.png"] = ironcladPres;
            runtimeCache[$"card-presentation:ironclad_extra:{typeof(Texture2D).FullName}:{providerId}:res://b.png"] = ironcladExtraPres;
            runtimeCache[$"card-presentation:silent:{typeof(Texture2D).FullName}:modB:res://c.png"] = silentPres;

            clearRuntimeCache.Invoke(null, ["ironclad"]);
            Require(!runtimeCache.Contains("ironclad\nres://char.tscn") &&
                    !runtimeCache.Contains($"card-presentation:ironclad:{typeof(Texture2D).FullName}:{providerId}:res://a.png"),
                "ClearRuntimeResourceCache(\"ironclad\") 必须同时清除普通前缀与 card-presentation:ironclad:* 键。");
            Require(ReferenceEquals(runtimeCache[$"card-presentation:ironclad_extra:{typeof(Texture2D).FullName}:{providerId}:res://b.png"], ironcladExtraPres) &&
                    ReferenceEquals(runtimeCache[$"card-presentation:silent:{typeof(Texture2D).FullName}:modB:res://c.png"], silentPres),
                "ClearRuntimeResourceCache(\"ironclad\") 不得误删其他组或前缀撞名组的 card-presentation 键。");

            // 6. STS2SC_PROF 门控内存探针：关闭零采样、开启基线先于首屏、旧访问 1s 延后失效、写包/挂载失败不误计。
            DeferredDispatch.ConfigureForTests(frameCounter: () => 1UL, breadcrumbDirectoryProvider: () => null);
            var logs = new List<string>();
            _capturedLogs = logs;
            var probeSampleCalls = 0;
            var scheduledProbes = new List<(double Delay, Action Callback)>();
            CardPortraitPerformanceView.ProbeMetricsSamplerOverride = () =>
            {
                probeSampleCalls++;
                return new CardLibraryProbeMetrics(
                    null, 512L * 1024 * 1024, 1024L * 1024 * 1024, 1536L * 1024 * 1024, 256L * 1024 * 1024, null);
            };
            CardPortraitPerformanceView.DelayedProbeSchedulerOverride = (delay, cb) => scheduledProbes.Add((delay, cb));

            CardPortraitPerformanceView.MemoryProbeEnabledOverride = false;
            CardPortraitPerformanceView.OnLibraryOpening();
            CardPortraitPerformanceView.ObserveInitialGrid(Task.CompletedTask);
            CardPortraitPerformanceView.OnPageObserved(1);
            CardPortraitPerformanceView.OnLibraryClosed();
            Require(probeSampleCalls == 0 && scheduledProbes.Count == 0 && logs.All(l => !l.StartsWith("[图鉴内存探针]", StringComparison.Ordinal)),
                $"探针关闭态不得采样或输出探针行（samples={probeSampleCalls}, timers={scheduledProbes.Count}）。");

            logs.Clear();
            CardPortraitPerformanceView.MemoryProbeEnabledOverride = true;
            CardPortraitPerformanceView.OnLibraryOpening();
            CardPortraitPerformanceView.ObserveInitialGrid(Task.CompletedTask);
            var beginIdx = logs.FindIndex(l => l.StartsWith("[图鉴内存探针]", StringComparison.Ordinal) && l.Contains("scene=library_begin ", StringComparison.Ordinal));
            var openSummaryIdx = logs.FindIndex(l => l.StartsWith("[卡图性能] scene=library_open ", StringComparison.Ordinal));
            var openProbeIdx = logs.FindIndex(l => l.StartsWith("[图鉴内存探针]", StringComparison.Ordinal) && l.Contains("scene=library_open ", StringComparison.Ordinal));
            Require(beginIdx >= 0 && openSummaryIdx > beginIdx && openProbeIdx > openSummaryIdx,
                $"探针开启时 library_begin 基线必须先于 library_open（begin={beginIdx}, openSummary={openSummaryIdx}, openProbe={openProbeIdx}）。");
            var visitToken = logs[beginIdx].Split(' ')[1] + " ";
            Require(visitToken.StartsWith("visit=", StringComparison.Ordinal) && logs[openProbeIdx].Contains(visitToken, StringComparison.Ordinal) &&
                    logs[beginIdx].Contains("elapsed_ms=0.00", StringComparison.Ordinal) &&
                    logs[beginIdx].Contains("sys_avail_phys_mib=na sys_avail_commit_mib=512.0 proc_ws_mib=1024.0 proc_private_mib=1536.0 gc_mib=256.0 gpu_tex_mib=na", StringComparison.Ordinal),
                $"基线/首屏探针字段或 na 回退不符合预期：{logs[beginIdx]} | {logs[openProbeIdx]}");

            CardPortraitPerformanceView.OnLibraryClosed();
            Require(scheduledProbes.Count == 1 && scheduledProbes[0].Delay == 1.0, "关闭图鉴必须安排一次 1 秒延后探针。");
            var staleCallback = scheduledProbes[0].Callback;
            CardPortraitPerformanceView.OnLibraryOpening();
            CardPortraitPerformanceView.ObserveInitialGrid(Task.CompletedTask);
            _ = getPortrait.Invoke(null, [defendRequest]);
            var samplesBeforeStale = probeSampleCalls;
            var logsBeforeStale = logs.Count;
            staleCallback();
            Require(probeSampleCalls == samplesBeforeStale && logs.Count == logsBeforeStale,
                "重开新 visit 后旧访问的 1 秒延后探针回调必须作废且不得采样。");
            var windowCheck = SkinService.TakeCardPortraitMetrics("verify", string.Empty, 0, 0);
            Require(windowCheck.Contains("requests=1 ", StringComparison.Ordinal), $"旧延后回调不得重置新访问聚合窗口：{windowCheck}");
            CardPortraitPerformanceView.OnLibraryClosed();
            var activeVisitToken = logs.Last(l => l.StartsWith("[图鉴内存探针]", StringComparison.Ordinal) && l.Contains("scene=library_close ", StringComparison.Ordinal)).Split(' ')[1] + " ";
            scheduledProbes[1].Callback();
            Require(logs.Any(l => l.StartsWith("[图鉴内存探针]", StringComparison.Ordinal) && l.Contains(activeVisitToken, StringComparison.Ordinal) && l.Contains("scene=library_close_1s ", StringComparison.Ordinal)),
                "未重开图鉴时当前访问的 1 秒延后探针应输出 library_close_1s。");

            testGuard.Reset();
            _blockMemory = false;
            SkinService.BeginCardLibraryVisit();
            logs.Clear();
            void TryOverlayFail(Action setup)
            {
                overlayCache.Clear();
                setup();
                var threw = false;
                try { ensureOverlay.Invoke(null, ["ironclad", providerId, true, new[] { strikePath }]); }
                catch (TargetInvocationException) { threw = true; }
                Require(threw, "故障注入场景下 EnsureIsolatedCardOverlay 必须抛出异常。");
            }
            TryOverlayFail(() => { _failWriteCache = true; _loadPackResult = true; _throwLoadPack = false; });
            var snap = SkinService.GetCardLibraryMemorySnapshot();
            Require(snap.OverlayWrites == 0 && snap.OverlayMounts == 0, $"写包失败不得误计（w={snap.OverlayWrites}, m={snap.OverlayMounts}）。");
            TryOverlayFail(() => { _failWriteCache = false; _loadPackResult = false; _throwLoadPack = false; });
            snap = SkinService.GetCardLibraryMemorySnapshot();
            Require(snap.OverlayWrites == 1 && snap.OverlayMounts == 0, $"挂载返回 false 仅应计写包（w={snap.OverlayWrites}, m={snap.OverlayMounts}）。");
            TryOverlayFail(() => { _failWriteCache = false; _loadPackResult = true; _throwLoadPack = true; });
            snap = SkinService.GetCardLibraryMemorySnapshot();
            Require(snap.OverlayWrites == 2 && snap.OverlayMounts == 0, $"挂载抛异常仅应计写包（w={snap.OverlayWrites}, m={snap.OverlayMounts}）。");
            TryOverlayFail(() => { _failWriteCache = false; _loadPackResult = true; _throwLoadPack = false; _blockMemory = true; });
            snap = SkinService.GetCardLibraryMemorySnapshot();
            Require(snap.OverlayWrites == 2 && snap.OverlayMounts == 0 && snap.CooldownActive &&
                    logs.Any(l => l.Contains("卡图内存保护已触发", StringComparison.Ordinal) && l.Contains("隔离写包=2，隔离挂载=0", StringComparison.Ordinal)),
                $"内存保护拦截不得增计数且首次告警应含隔离计数（w={snap.OverlayWrites}, m={snap.OverlayMounts}）。");
            TryOverlayFail(() => { });
            snap = SkinService.GetCardLibraryMemorySnapshot();
            Require(snap.OverlayWrites == 2 && snap.OverlayMounts == 0, $"冷却期跳过不得增计数（w={snap.OverlayWrites}, m={snap.OverlayMounts}）。");
            _clockMs += 8_000;
            _blockMemory = false;
            overlayCache.Clear();
            ensureOverlay.Invoke(null, ["ironclad", providerId, true, new[] { strikePath }]);
            snap = SkinService.GetCardLibraryMemorySnapshot();
            Require(snap.OverlayWrites == 3 && snap.OverlayMounts == 1, $"写包并挂载成功后两项均应递增（w={snap.OverlayWrites}, m={snap.OverlayMounts}）。");
            SkinService.BeginCardLibraryVisit();
            snap = SkinService.GetCardLibraryMemorySnapshot();
            Require(snap.OverlayWrites == 0 && snap.OverlayMounts == 0, $"新图鉴访问开始后隔离计数必须清零（w={snap.OverlayWrites}, m={snap.OverlayMounts}）。");
        }
        finally
        {
            _blockMemory = false;
            _failWriteCache = false;
            _loadPackResult = true;
            _throwLoadPack = false;
            _capturedLogs = null;
            CardPortraitPerformanceView.MemoryProbeEnabledOverride = null;
            CardPortraitPerformanceView.ProbeMetricsSamplerOverride = null;
            CardPortraitPerformanceView.DelayedProbeSchedulerOverride = null;
            CardPortraitPerformanceView.OnLibraryClosed();
            DeferredDispatch.ResetDefaultsForTests();
            SkinService.ResetCardPortraitSession();
            overlayCache.Clear();
            foreach (var (key, value) in previousOverlays) overlayCache[key] = value;
            runtimeCache.Clear();
            foreach (var (key, value) in previousRuntimeEntries) runtimeCache[key] = value;
            guardField.SetValue(null, previousGuard);
            catalogProperty.SetValue(null, previousCatalog);
            configProperty.SetValue(null, previousConfig);
            lookupCacheField.SetValue(null, previousLookupCache);
            PckArchive.WriteOutput = previousWriter;
            GC.Collect();
            GC.WaitForPendingFinalizers();
            DrainReleaseQueue();
            harmony.UnpatchAll(harmony.Id);
            logging.UnpatchAll(logging.Id);
            root.Delete(recursive: true);
        }

        Console.WriteLine("Card library memory tests passed: overlay headroom guard, cooldown & trim, library_close release, presentation guard & cache key cleanup.");
    }

    private static void ResetCounters()
    {
        _prepGuardChecks = 0;
        _headroomChecks = 0;
        _writeCacheCalls = 0;
        _loadPackCalls = 0;
        _textureLoadCalls = 0;
    }

    private static Texture2D FakeTexture(int pixels)
    {
        var texture = (Texture2D)RuntimeHelpers.GetUninitializedObject(typeof(CompressedTexture2D));
        GC.SuppressFinalize(texture);
        TexturePixels.Add(texture, new PixelBox(pixels));
        return texture;
    }

    private static T InitCard<T>(T card, CardPoolModel pool, string id) where T : CardModel
    {
        AccessTools.Field(typeof(AbstractModel), "<Id>k__BackingField").SetValue(card, new ModelId("CARD", id));
        AccessTools.Field(typeof(CardModel), "_pool").SetValue(card, pool);
        return card;
    }

    private static void DrainReleaseQueue()
    {
        var queue = (System.Collections.Concurrent.ConcurrentQueue<Texture2D>)
            AccessTools.Field(typeof(CardPortraitSessionCache), "RetiredTextures").GetValue(null)!;
        var framePump = AccessTools.Method(typeof(CardPortraitSessionCache), "DrainRetiredTextures");
        while (!queue.IsEmpty) framePump.Invoke(null, null);
    }

    private static bool RequirePrepStub()
    {
        _prepGuardChecks++;
        if (_blockMemory)
        {
            throw new AppearanceResourceUnavailableException(
                "内存余量不足，已停止组装外观资源包并保留现有模型。",
                isMemoryPressure: true);
        }
        return false;
    }

    private static bool RequireHeadroomStub()
    {
        _headroomChecks++;
        if (_blockMemory)
        {
            throw new AppearanceResourceUnavailableException(
                "内存余量不足，已停止加载外观资源并保留现有模型。",
                isMemoryPressure: true);
        }
        return false;
    }

    private static bool CacheDirStub(ref string __result)
    {
        __result = _cacheDir;
        return false;
    }

    private static bool WriteCacheStub(string path, Action write)
    {
        _writeCacheCalls++;
        if (_failWriteCache) throw new IOException("disk full");
        write();
        return false;
    }

    private static bool LoadPackStub(ref bool __result)
    {
        _loadPackCalls++;
        if (_throwLoadPack) throw new InvalidOperationException("mount threw");
        __result = _loadPackResult;
        return false;
    }

    private static bool CaptureLogStub(string message)
    {
        _capturedLogs?.Add(message);
        return true;
    }

    private static bool LoadTextureStub(ref Texture2D? __result)
    {
        _textureLoadCalls++;
        __result = FakeTexture(512);
        return false;
    }

    private static bool GetWidthStub(Texture2D __instance, ref int __result)
    {
        __result = TexturePixels.TryGetValue(__instance, out var box) ? box.Pixels : 64;
        return false;
    }

    private static bool GetHeightStub(Texture2D __instance, ref int __result)
    {
        __result = TexturePixels.TryGetValue(__instance, out var box) ? box.Pixels : 64;
        return false;
    }

    private static bool GetInstanceIdStub(GodotObject __instance, ref ulong __result)
    {
        __result = (uint)RuntimeHelpers.GetHashCode(__instance);
        return false;
    }

    private static bool IsInstanceValidStub(GodotObject? instance, ref bool __result)
    {
        __result = instance != null;
        return false;
    }

    private static bool DisposeStub(GodotObject __instance) => __instance is not Texture2D;
    private static bool AtlasStub(ref Texture2D? __result) { __result = null; return false; }
    private static bool MonitorStub(ref double __result) { __result = 0d; return false; }
    private static bool Skip() => false;

    private static void Require(bool condition, string message)
    {
        if (!condition)
            throw new InvalidOperationException(message);
    }
}
