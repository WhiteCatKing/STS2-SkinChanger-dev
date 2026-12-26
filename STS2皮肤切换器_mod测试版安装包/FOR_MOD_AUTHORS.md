# Skin Changer Compatibility Guide for Mod Authors and Their AI

This guide applies to Skin Changer 1.0.47 (`Gurio.SkinChanger`) for Slay the Spire 2. When checking stable v0.111.1 and beta v0.115.0, use the vanilla resources and method signatures for each game version. Ordinary resource packs can ship independently and do not need a reference to the Skin Changer DLL.

## 0. Notes for AI

1. Inspect the manifest, PCK, DLL and images. Use section 2 to identify the package and its loading mode, then read the relevant parts of sections 3–5.
2. Statically check the actual patch targets, parameters, resource paths and node ownership. In multiplayer, distinguish the local viewer, the target player and the companion's owner. A loaded package may be active for a different target.
3. Mark each item in section 9 as **pass / fail / not applicable**. For failures, name the file, method or path and give the smallest fix. When static inspection leaves a question open, mark it for in-game verification and give the steps from section 7.

## 1. What Skin Changer does to your package

Load Skin Changer before the packs it needs to isolate. For eligible packs it manages in full, Skin Changer takes over the game's PCK mounting and DLL activation and supplies resources and behavior based on the selection. It reads static metadata and IL for detection. Author code runs at activation. Content mods, frameworks and tools can still load natively, and some natively loaded packs can offer individually selectable parts.

**Multiplayer visuals are decided separately on each machine.** Version 1.0.47 does not broadcast skin selections or transfer skin resources. A viewer can select a teammate's look locally during a run. The viewer's manual choice takes precedence for the teammate's body, followed by the snapshot from the start of the run and then the vanilla look. Choices are stored locally and can be restored when continuing the same multiplayer save. A pack can activate because a teammate is using it in that viewer's game even when the local character uses another pack. Resolve ownership for the target object as described in sections 5.5 and 5.7.

## 2. How a package is recognized as a skin

### 2.1 Manifest

Use a manifest the game can discover. Choose a nonempty `id` that works as a filename and avoid spaces, path separators and reserved names. The `name` is used for display. Cosmetic packs should explicitly set `affects_gameplay: false` and declare `has_pck`, `has_dll` and dependencies accurately. Keep `<id>.pck` and `<id>.dll` next to the manifest. See section 6.8 for version requirements.

### 2.2 When a package counts as a skin

Canonical resources for existing objects, matchable card art and supported resource declarations can all establish that a pack supplies a skin. A whole-character DLL can also be detected through an explicit `CharacterModel.CreateVisuals` patch. If it ships no canonical resources, the target character must be statically identifiable in the DLL. Another recognized pattern combines canonical character resources, a combat presentation callback on `NCreature._Ready` or `SetAnimationTrigger`, and a character select callback on `NCharacterSelectScreen.SelectCharacter` or `NCharacterSelectButton.Init`. A general lifecycle patch on its own provides too little evidence of a character skin.

### 2.3 Cases that may be left to the game loader

Gameplay packs, DLLs that define new game content such as cards or characters, required dependencies of other mods, packages with missing required dependencies and packs loaded before Skin Changer can remain under the game's native loader. DLLs that only take over the global resource pipeline or change skeleton paths without recognizable art should also avoid relying on managed isolation. The PCK reader supports format versions 2–4. Encrypted, sparse or damaged packs do not provide usable recognition evidence. See section 4.3 for manifest-less Card Art Editor packs.

## 3. Where resources go (skins that need only a PCK)

Use the actual `res://` paths for existing objects in the game version you target. Retain the exported `.import` and `.remap` files and anything they reference under `.godot/imported/` and `.godot/exported/`. In the examples below, `<id>` is an existing object's ID.

### 3.1 Characters

| Content | Example canonical path |
| --- | --- |
| Combat model and skeleton | `res://scenes/creature_visuals/<id>.tscn`, `res://animations/characters/<id>/` |
| Character select background | `res://scenes/screens/char_select/char_select_bg_<id>.tscn` |
| Rest site | `res://scenes/rest_site/characters/<id>_rest_site.tscn` or the game's `res://scenes/rest_site/characters/templates/<id>_rest_site_template.tscn` |
| Player character in a shop | `res://scenes/merchant/characters/<id>_merchant.tscn` |
| Character select icon and locked icon | `res://images/packed/character_select/char_select_<id>.png`, `char_select_<id>_locked.png` |
| In-run icon and outline | `res://images/ui/top_panel/character_icon_<id>.png`, `character_icon_<id>_outline.png` |
| Map marker | `res://images/packed/map/icons/map_marker_<id>.png` |

Give a whole-character resource pack a combat, character select, rest-site or merchant scene or animation as its recognition anchor. Icons and markers can also be supplementary looks. Keep the vanilla animation names for resource-only animations.

### 3.2 Monsters and standalone creatures

Common paths are `res://scenes/creature_visuals/<id>.tscn` and `res://animations/monsters/<id>/`. Monsters that share animations may be switched together. For monsters added by a content mod, consult their actual `MonsterModel.AssetPaths`.

### 3.3 Companions and standalone creatures

Use `osty` for Osty. Byrdpip and similar creatures also use their own scene or animation paths. Use the Other Compendium to check which entries were recognized. Osty can also use a single private scene path ending in `/osty/osty.tscn`, with its dependencies included. A working preview does not prove combat triggers are all mapped. Test combat with vanilla action names and see section 5.5 for ownership.

### 3.4 Ancients

Examples include `res://scenes/events/background_scenes/<id>.tscn`, animations under `res://animations/backgrounds/<id>/` and images such as `res://images/ancients/<id>.png`. For loose images, the Ancient ID can go in the folder or image name. Keep only artwork intended to be selectable in the loose image folder.

### 3.5 Merchants

The merchant and the player characters in the shop are separate objects. Merchant resources include `res://animations/backgrounds/merchant_room/`. A hand-only pack can supply just that part. The fake merchant has its own event resources and `res://scenes/creature_visuals/fake_merchant_monster.tscn`. Use the player shop scene in section 3.1 for a player slot and section 5.7 for DLL callbacks.

### 3.6 Events

Use the game's event image, scene, effect, animation or audio folders and identify the event in the filename or subfolder. One example is `res://images/events/<event ID>.png`. Changes limited to an event's text in `localization/<language>/events.json` can appear as a text-only option.

### 3.7 Combat backgrounds

A layered background can use `res://scenes/backgrounds/<name>/<name>_background.tscn` with a sibling `layers/` folder. A single image can also go in a background folder. Keep combat backgrounds separate from event, shop and UI assets.

### 3.8 Relics

Supply a standalone image in `res://images/relics/<id>.png` or an individual `.tres` under `relic_atlas.sprites` or `relic_outline_atlas.sprites`. Resource-only relic art generally follows another look in the same package. Supply each relic individually. See section 5.3 for declared relic looks.

## 4. Card art

### 4.1 Inside the PCK

A recommended path is `res://images/packed/card_portraits/<pool>/<card>.png`. Add a category subfolder under the card art folder to give the scanner a match and distinguish cards with the same name in different pools.

### 4.2 Loose image folder

For enabled loose-image mods with a manifest, the scanner requires at least 20 images matching cards in one folder and a match rate of at least 80%. Each image must be at most 32 MiB. Use PNG, WebP or JPEG. The scanner picks one qualifying folder and does not merge sibling folders. A PCK or `.cardartpack.json` in the package takes its own packaging route.

### 4.3 Card Art Editor packs (`*.cardartpack.json`)

Give each pack its own folder. Without a manifest, place the folder alongside a folder for an enabled mod. Include the `"card_art_bundle"` marker within the first 4096 characters. In each `overrides` entry, supply a `source_path` beginning with `res://` and either `edit_source_png_base64` (preferred) or `png_base64`. Use PNG and Base64 without line breaks. Start the pack ID with a letter or underscore and use only letters, digits and underscores.

### 4.4 How card names are matched

Use the C# card class name or the vanilla art filename for its pool. Add a pool folder for names shared across pools. Unmatched images can be skipped. Check the ID and folder before adding more art.

For Mad Science, a PCK can use `MegaCrit.Sts2.Core.Models.Cards.MadScience|tinker=Attack` as the `cardId` in `card_replacements.json` or `framed_card_project.json`. Use `Attack`, `Skill` or `Power` for the three card types. Append `|branch=1`, `|branch=2` or `|branch=3` for individual effects in event order. Each layer checks the chosen branch, then its card type, then the base card in the selected pack. Before the player picks an effect, the preview skips branch entries.

### 4.5 Full art

Portrait-oriented PNGs in loose folders and Card Art Editor packs can use the expanded layout automatically. Landscape and square images use the regular window. PCKs can declare custom framing with supported `frame_replacements.json` or `framed_card_project.json` files. `card_replacements.json` can declare art and supported layouts.

### 4.6 SignatureLib

After recognizing SignatureLib registrations, Skin Changer lists available signatures by full card ID. An applicable per-card selection takes precedence and can choose vanilla, a normal art pack or a signature. Without a per-card override, category priority selects an enabled option that covers the card. An explicitly all-vanilla category can end that search. Leaving signatures unchecked by default or reordering entries does not make a category explicitly all-vanilla.

- **Follow SignatureLib** means Skin Changer leaves the card's appearance up to the library. When enabled and a current signature exists, the library displays it. The library controls its switch arrows on the inspection screen in this mode.
- **A chosen appearance** includes explicit vanilla, a normal pack and a specified signature. Skin Changer hides the library's switch arrows in these modes, including while a hover preview is active. If the library is disabled, a specified signature temporarily displays vanilla, and the choice is retained. Skin Changer applies the selection for the current card without writing the library's enable or current-signature settings.


## 5. Skins with code (DLL)

### Standalone cosmetics for modded characters

For a PCK skin targeting a character that uses private scene paths, keep `affects_gameplay=false`, list the character mod in `dependencies` and include `res://scenes/creature_visuals/{id}.tscn`. Use the registered character ID in lowercase, keeping hyphens. This can be the actual scene or an instance of a scene in your own folder. Skin Changer 1.0.47 can create a missing group when the loaded dependency owns that ID unambiguously. No anchor pack, marker file or placeholder DLL is required. Switching to default uses the original character mod.

A DLL-only cosmetic pack can appear in a modded character's dropdown. Set `affects_gameplay` and `has_pck` to `false`, and declare the character's content mod in `dependencies`. Use a static Harmony postfix for `CharacterModel.CreateVisuals` that explicitly checks the target's full type name, or the dependency ID when it owns one character and that ID appears in the type name. You can also target the concrete character type directly if it declares the patched method. Keep visual edits inside the returned `__result` node so a fresh model restores the character's default appearance.

For optional loose selection art, put the PNGs in `assets` and reference their filenames in the DLL. Only an unambiguous filename containing `portrait` can replace the native scene's unique `CharArt` texture slot. Use a filename ending in `_icon_small.png` for the unlocked selection icon. Skin Changer invokes the matched visual postfix according to the target player's selection. Under the same condition it forwards every `NCreature.SetAnimationTrigger` call to the pack's static postfixes on that method (parameters limited to `NCreature __instance` and the original `string trigger`). Only triggers the game actually raises are forwarded (hit, attack, cast and so on). The game raises `"Dead"` only when a native Spine model dies; a Mod character whose model is not native Spine (for example a `Sprite2D`) never receives it, so contact us before adding a death animation. Return early when your own node is missing. Shops and rest sites borrow, as an idle outfit, the single `Node2D` root without a Godot `Owner` that your visual postfix adds to the combat model (put helper nodes under it); if there is not exactly one such node, nothing is borrowed and the room keeps its original look. Only these two kinds of postfix run; initializers, screen-wide patches and timers are outside this integration.

### 5.1 Lifecycle

An ordinary managed skin's initializer usually runs when its behavior first activates. The loader can reuse captured patches on reactivation. Startup can stagger activation, and screens narrow the set of active providers. Framework declarations and per-card providers may follow separate paths. Register settings at initialization and attach or clean up visuals in the target object's own lifecycle. Manage your own ordinary event subscriptions and delayed work when patches are disabled.

When continuing a save, Skin Changer checks the local character's effective selection and canonical resources before the first room preloads. It repairs mismatched character resources as needed and prepares relevant run-character providers, including providers selected for teammates in multiplayer. A DLL may first activate before room nodes exist. The initializer can register scripts and prepare private dependencies. Wait for the target node before decorating a room. Resuming a save may bypass character select callbacks, and the multiplayer load lobby has a separate presentation path.

### 5.2 What happens to your Harmony patches

Skin Changer may remove managed global resource overrides and presentation callbacks that it schedules itself. Examples include `AssetCache` or `ResourceLoader` hooks, card portrait path getters, visual creation and some character select or room `_Ready` callbacks. It can replay recognized presentation callbacks for the relevant node. Make these callbacks safe to repeat and give each node only one copy of your presentation. Keep required settings and registration in the initializer.

Prefer a canonical PNG for icons. For code-driven icons, use synchronous Harmony getter callbacks on `CharacterModel.CharacterSelectIcon`, `CharacterSelectLockedIcon`, `IconTexture` or `IconOutlineTexture`. Use `ref Texture2D __result` and `__instance` when needed. A character select button can also use an `NCharacterSelectButton.Init` postfix with `NCharacterSelectButton __instance`. Use the locked getter or a canonical texture for the locked state. In-run status, vote icons and outlines resolve for the target player. Skin Changer locks textures only when it has confirmed ownership. A vanilla fallback is left unlocked.

### 5.3 Declaring looks in code (resources at private paths)

- **thunninoiSkinManager**. Inherit directly from `CharacterSkin<TCharacter>` and return literal `res://` paths in the subclass's own getters. If bundling `OrbSkin<TOrb>` or `RelicSkin<TRelic>` with a character, declare only one target character per DLL. Make every referenced resource resolvable.
- **RitsuLib**. Use `CharacterAssetReplacement` or `RegisterCharacterAssetReplacement` for one existing character, with statically readable character IDs and resource paths. Use literal paths or `null` in supported `CharacterSceneAssetSet`, `CharacterUiAssetSet`, `CharacterSpineAssetSet` and `CharacterMultiplayerAssetSet` arguments. Supported path properties are another option. A global registration does not replace a per-character declaration.

### 5.4 Look variants

Place `<id>_<variant>.tscn` beside the canonical combat scene and optionally provide matching rest-site and shop variants. Some DLLs expose an enum appearance setting or a labeled integer setting that can also be recognized. If you use a settings-based variant, test startup restore and switching during a run. The author implements health-based transformations and stage logic.

### 5.5 Companion following and independent choices

Osty follows the owner's effective body appearance by default. Players can explicitly select Game default or an independent look. For teammates, the viewer stores the companion choice by owner and companion group. The host, the local global settings and the owner's class do not determine another Osty's look.

For recognized combat callbacks, Skin Changer checks the **actual target creature and effective behavior provider**. Covered hooks include visual creation, `NCreature._Ready`, `StartReviveAnim`, `SetAnimationTrigger`, `AnimShake` and `GetOstyOffsetFromPlayer`. In single player this ownership check is limited to explicitly independent companions. Selecting a package only for a companion group does not activate the whole body skin's behavior.

Before hiding the native body, attaching an actor, handling a hit, suppressing shake, changing an offset or subscribing to HP updates, check the target companion node itself. An owner's `_Ready` callback can reach into a separate node. Skin Changer guards its managed replay, and authors should still check the target at their own attachment boundary. Track your own objects by node, and remove your actors, visibility changes and subscriptions when the choice changes.

### 5.6 The character preview on character select

The model preview is not a normal combat `NCreature`. An appearance installed only in a combat node's `_Ready` may be absent there. Prefer a canonical scene or a creation callback that handles the actual visual node. For a separate preview actor, check the current character and skin, and parent it somewhere that is cleaned up with the preview.

### 5.7 Multiplayer room presentation

- **Regular shop.** The unmodified game puts the local player first on each client and creates `NMerchantRoom.PlayerVisuals` in that order. The first entry on a guest's machine is the guest. It does not identify an arbitrary teammate.
- **Fake merchant.** Player visuals are under `%CharacterContainer`. The game creates them in player order, then moves each new child to the front. This child order differs from the regular shop list.
- **Rest site.** Look up the node for the target player, for example with `NRestSiteRoom.GetCharacterForPlayer(player)`.

In multiplayer regular shops, Skin Changer checks ownership of `NRun.SetCurrentRoom` postfixes it can statically recognize as drawing only the local shop slot. A postfix can be skipped when its provider is selected only for a teammate. If this is the pack's sole visual entry, that teammate can still show the vanilla shop scene. Separate player lookup from drawing and use a presentation function that receives the actual target node. Limit changes to that node and its children. Global resource paths, `LocalContext.GetMe` and a single deduplication key for the whole room cannot stand in for per-player visual ownership.

### 5.8 Reflection contracts

These five static methods retain their exact declaring type and method names, parameter order and return types. Each name has a single matching method. Their types are under `STS2SkinChanger.Core`. Look up the exact parameter types and include nonpublic members. Use reflection without referencing the Skin Changer DLL at compile time. If Skin Changer is absent or binding fails, use your mod's regular path.

| Method | Purpose and boundaries |
| --- | --- |
| `MultiplayerSkinSync.BeginPlayerSelectionScope(ulong playerNetId)` → `IDisposable?` | Establishes a scope for synchronous selection queries using the target player's `NetId`. It may return `null`. Dispose a non-null handle with `using` or `finally`. The scope projects visual selections. Network identity and resource mounting are separate. Keep the scope on the same thread and outside `await`. |
| `MultiplayerSkinSync.TryGetPlayerSelectedRuntimeProvider(Player? player, string groupId, out string? providerId)` → `bool` | Strictly resolves the runtime visual provider ID for a concrete `Player` and character group. Returns `true` only when the player's identity and selection are definitively established (only confirmed local/single-player seats read local config while masking outer nested scopes; multiplayer teammates first verify live lobby/run seat and character identity without creating snapshot records before reading manual or snapshot choices matching `player.Character` and `groupId`; `providerId` is `null` for vanilla or resource-only selections). Returns `false` with `providerId = null` when the net service is unattached and local identity is unconfirmed, the player is null or a preview placeholder, `groupId` mismatches the character, or the teammate seat/projection cannot be verified; never falls back to local config or leaks an outer scope. |
| `SkinService.TryGetControlledReplayRuntimeProvider(string groupId, out string? providerId)` → `bool` | Checks whether the current thread's top stack frame is inside a synchronous controlled-replay callback initiated by Skin Changer after verifying the target (such as verified-seat `Creature.CreateVisuals` / combat rebuild, explicit local preview creation, or scoped portrait replay) and whether that top frame matches `groupId` with a non-empty provider ID. Returns `false` with `providerId = null` outside those synchronous callbacks or under nested masking; this guarantees stack-top group/provider matching during the synchronous callback only, and does not intercept another bare read of a same-class object issued from inside an author callback itself. |
| `SkinService.GetSelectedRuntimeProvider(string groupId)` → `string?` | Returns the runtime visual provider ID for a group in the current selection context. It can return `null`, including for resource-only selections. The result does not establish DLL activation or whether a companion follows its owner. |
| `SkinService.IsDirectCharacterRuntimeProviderSelected(string providerId, string characterTypeName)` → `bool` | For a known character group, checks that the named direct character runtime provider matches the effective selection. It allows the call through when the catalog is unavailable or the group is unknown, so `true` alone does not establish ownership of the target node. |

Bind only the methods you need. Other internal types, configuration fields, node names and signatures can change. In particular, `SkinService.Config` does not describe a teammate's or their companion's selection.

## 6. Compatibility risks

### 6.1 Shared game resources

Supply only the individual card art or icon you need. Full atlas pages and their imports can overwrite unrelated content. Skin Changer can strip or reject protected writes in managed packs. Adjust load order and restart to address overrides already mounted natively.

### 6.2 Global card face patches

Avoid unconditionally repainting every card from `NCard` lifecycle callbacks or `CardModel` portrait getters. Use the resources, declarations or SignatureLib registration in section 4. If you need custom presentation, apply it only to your cards and restore the layers you change.

### 6.3 Assembly names

Use unique assembly simple names for independent mods. Renaming the DLL file leaves the assembly identity unchanged. With related packages, the art and executing assembly may come from different copies. Avoid guessing behavior ownership from a filename or package name.

### 6.4 Separate folders

Give each mod its own folder. Mixing packages makes it difficult to identify the source of card art packs and other resources. If both a local and a Workshop copy exist, check which one is loading before reproducing an issue.

### 6.5 Load order

Place cosmetic packs that need startup isolation after Skin Changer. A PCK loaded natively before it can still influence the Game default appearance. Restart after changing the order.

### 6.6 Gameplay flag

Use `affects_gameplay: false` for cosmetic-only packs. Declare gameplay or new content accurately. Changing the flag is not a way to isolate a content mod.

### 6.7 Robust code

- Handle binding failures per entry point. Key caches by object and appearance source. Clean up nodes, caches, signals and delayed callbacks when switching or exiting. Use unique `res://` paths for Godot scripts and include every Spine atlas page and import.
- Release JIT compilation can inline short Harmony callbacks into the target wrapper, bypassing a guard later applied to the callback itself. Skin Changer rebuilds the target Harmony wrapper after installing the relevant combat and shop guards. Authors can optionally mark small callbacks with `[MethodImpl(MethodImplOptions.NoInlining)]` so other compatibility code can intercept at the callback boundary.

### 6.8 `min_game_version`

Declare the game version you tested. Some eligible resource-only packs may still be recognized. For a comparable game version below a DLL's declared minimum, Skin Changer can check compatible methods first. Test on the target version even if that check passes.

### 6.9 Private dependencies

Name private managed dependencies after their assemblies and place them next to the DLL that requests them. Avoid names that collide with game assemblies. If you need native libraries, test how your mod loads them. Do not assume players have a dependency installed globally.

### 6.10 UI mods

Keep the game's control names, parents and geometry when hiding controls. Pay particular attention to the compendium entry, `InfoPanel/NinePatchRect` in character select, `Sidebar/MarginContainer/TopVBox` in the card library and `Card` in the inspection screen. Hide the backing panel with `Visible = false` and preserve its texture and tint for the preview. Change card frames at refresh time and give players a switch for those changes. If your UI does not own the SignatureLib arrows, leave their visibility to the library and Skin Changer.

## 7. Self-check

### 7.1 Logs

Search the game log for your mod name or manifest ID. Distinguish full isolation, part takeover, native loading and an unrecognized package. Then check provider activation, missing resources or blocked overrides. For a model issue after resuming, compare resource readiness before the first room with the source of the first model. Share only relevant excerpts with local paths and player IDs removed.

### 7.2 Common symptoms

| Symptom | Check first |
| --- | --- |
| Missing option or art remains on Game default | Manifest, recognition anchor, PCK readability, load order and shared atlases |
| Only the name or icon changes | The resources and callbacks for that screen, plus first-room resources and behavior when continuing |
| Local and teammate visuals overlap, or a companion disappears | On each client, check the viewer's choice, target node and companion owner. Test the same class with different skins, then follow-owner and independent companions. |
| Signature arrows disappear in the inspection screen | Per-card selection, explicitly all-vanilla category intent and the SignatureLib enable setting |

### 7.3 Diagnostic switches

Set `STS2SC_PROF=1` to investigate card library memory at open, page changes, skin switches and close. Reproduce with the same art selection before comparing results.

## 8. Publishing

Publish normally on Steam Workshop. To submit to Skin Changer's in-game Workshop catalog, use its submission entry. On GitHub, use the repository Topic `sts2-sc-mod` and attach a ZIP to a formal release. Scan it in Skin Changer and save the resulting code in `sc.info` at the repository root.

## 9. Checklist for AI

- [ ] The manifest, dependencies, assembly name and folder are correct, and the game can discover the package.
- [ ] Canonical paths or private resource declarations match the actual objects. Dependencies and Spine pages are complete. The pack leaves shared atlas pages intact.
- [ ] Art matches the right card pool. Vanilla, normal art, a specified signature and Follow SignatureLib each display as selected.
- [ ] Initialization is separate from presentation. Replay, node exit and hot switching can clean up the mod's effects.
- [ ] In multiplayer, two players of the same class can use distinct skins. After a local teammate selection, shop, rest site, icons and outlines resolve for the intended target.
- [ ] Follow-owner, Game default and independent Osty have been tested through hits, revival, resummoning and continuing a save.
- [ ] Optional reflection uses the five signatures in section 5.8. The game version, single player and running without Skin Changer have been checked.
