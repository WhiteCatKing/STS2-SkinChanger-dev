# Skin Changer Compatibility Guide (for mod authors and your AI)

> Applies to Skin Changer 1.0.42 (`Gurio.SkinChanger`), game stable v0.111.1 and beta v0.114.0.
> If your mod is a skin, card art or other cosmetic mod and you want players to pick it in Skin Changer without it interfering with other skins, check it against this guide.
> **You do not need to reference any Skin Changer DLL or API.** Most skins only need resources at the right paths and a correct manifest.

## 0. Notes for AI

You will receive a mod package (manifest `.json`, `.pck`, `.dll`, image folders, etc.). Use this guide as follows:

1. Read section 2 to confirm whether it will be recognized as a skin, then read sections 3–5 by package type.
2. Check every risk in section 6; for mods that change the UI, focus on 6.10.
3. Finally go through the checklist in section 9 item by item: **pass / fail / not applicable**. For each failure, give the concrete fix (which file, changed to what).
4. This guide covers common compatible practices, not every recognition rule. Where unsure, tell the author to verify with the logs in section 7 on the target game version instead of guessing.

---

## 1. What Skin Changer does to your package

- Skin Changer must load **before** the skin mods it isolates. When players get a load-order prompt, they adjust as prompted and restart.
- Packages loaded after it that are recognized as skins and fully taken over are **no longer loaded the normal way by the game**: the `.pck` is not mounted globally, the `.dll` is not loaded by the game, and the initializer is not run by the game.
- Skin Changer supplies these skins' resources according to the player's choice and prepares isolated resources for each screen and object, reducing skins overwriting each other. Switching back to "Game default" restores the vanilla looks it took over.
- Skins with a DLL: during recognition your DLL is only read statically; no code runs. When it is actually activated (the player selects it, or the last choice is restored on startup), your initializer usually runs once. Which patches stay and when they are disabled is covered in section 5.
- Mods that are not skins (gameplay, frameworks, tools) are not taken over and load normally.

---

## 2. How a package is recognized as a skin

### 2.1 Manifest

| Field | Requirement |
| --- | --- |
| `id` | Required, non-empty and usable as a file name. The whole ID must not be `.` or `..`; avoid spaces; no `/`, `\`, `:` or characters the OS disallows in file names. |
| `name` | Optional; the name shown in dropdowns. Falls back to `id`. |
| `affects_gameplay` | **Must be `false`.** Packages with `true` are treated as gameplay mods and not taken over. |
| `has_pck` / `has_dll` | Fill in truthfully and **write them explicitly**; do not rely on defaults. |
| `dependencies` | Declare your real dependencies. |
| `min_game_version` | See 6.8. |

**File names**: keep the manifest name and location the game can discover; first confirm the game's mod manager lists your package. Naming the PCK and DLL `<id>.pck` and `<id>.dll`, in the same folder as the manifest, is the safest choice.

### 2.2 When a package counts as a skin

For manifest packages the game has discovered, any of the following can be recognition evidence; whether it can be isolated at startup also depends on 2.3. Manifest-less card art packs are covered in 4.3.

- the `.pck` contains resources **at the vanilla paths** that replace the look of vanilla characters / monsters / Ancients / merchants / companions / events, etc. (section 3);
- card art (section 4);
- looks declared in code (5.3);
- a whole-character package with a DLL that attaches the character's look in code, in one of two shapes:
  - it patches `CharacterModel.CreateVisuals` with `[HarmonyPatch]`. If the package has no vanilla canonical paths at all, the target character must be statically readable from the DLL;
  - the package already has resources at vanilla canonical paths (even just icons), patches the combat creature lifecycle (`NCreature._Ready` or `NCreature.SetAnimationTrigger`) with `[HarmonyPatch]`, **and** patches character select (`NCharacterSelectScreen.SelectCharacter` or `NCharacterSelectButton.Init`). Only `SelectCharacter` may instead be declared in `TargetMethod(s)`; the DLL must then reference the `NCharacterSelectScreen` type and contain the string `"SelectCharacter"`.

  Both are treated as whole-character skins, and your code is enabled while it is selected;
- loose Ancient images on disk (3.4).

### 2.3 Cases that may not be recognized, or not fully isolated

| Case | Notes |
| --- | --- |
| `affects_gameplay: true` | Gameplay mod. |
| The DLL defines new game content | If Skin Changer statically finds a type in the DLL that **directly inherits** one of `CardModel`, `CardPoolModel`, `CharacterModel`, `MonsterModel`, `RelicModel`, `RelicPoolModel`, `PotionModel`, `PotionPoolModel`, `EventModel`, `ActModel`, `EncounterModel`, `OrbModel`, `EnchantmentModel`, `AfflictionModel`, `ModifierModel`, it is treated as a content mod **whatever the manifest says**. |
| Other mods depend on it | When other mods really depend on the package (frameworks, base libraries), Skin Changer keeps it natively loaded. Recognized optional framework compatibility paths are the exception; keeping native loading also does not prevent its optional looks from appearing in dropdowns. |
| Required dependencies missing, or the game detects a dependency cycle | Handed back to the game's own loader. |
| Asset loading pipeline tools | If the DLL provides no recognized look, and either its patches hit `AssetLoadingSession` or a single patch type hits both `AssetCache` and `LoadAsset`, it is handed back to the game as a resource tool. |
| Character packages that write skeleton paths directly | If the code writes `BodySkeletonDataPath` / `NonCombatBodySkeletonPaths` directly and there is no recognizable canonical skeleton resource mapping (`res://animations/characters/<id>/<id>_skel_data.tres`), native loading is kept. |
| DLLs that only add effects on top of the vanilla look | With no look resources of their own and no replacement of the character presentation, e.g. only patching `NCreature._Ready` to add effects without patching character select (compare the whole-character condition in 2.2), native loading is usually kept. |
| Unreadable PCK | Encrypted, sparse, unsupported version (only PCK format versions 2–4), or corrupted. Unreadable PCKs are not used as evidence. |
| Loaded before Skin Changer | Such packages may still be recognized, but the game has already loaded them natively and Skin Changer can no longer isolate them at startup (see 6.5). |

---

## 3. Where resources go (skins that need only a PCK)

**Basic rule**: override the canonical paths of **existing objects** in the game (or loaded content mods) as listed below, and Skin Changer recognizes them without code. `<id>` is the object ID (lowercase), `[...]` is optional, `(a|b)` means either. The paths are Skin Changer's matching rules; place the actual files as they exist in the target game version, not just with a changed extension.

Supported packaging: standard `.import` / `.remap` plus imported artifacts under `res://.godot/imported/` and `res://.godot/exported/`; `.tres` / `.tscn` placed directly also work.

**Resources attached to the same package**: when a package contains an object's main resource (e.g. a character's combat scene), other resources in the package whose path contains the word `<id>` (separated by `/ _ . -`) are switched together with it, as long as they match only one recognized main object. Card art follows section 4.

### 3.1 Characters

Vanilla characters: `ironclad`, `silent`, `regent`, `necrobinder`, `defect`; characters from content mods already in the game (e.g. the Watcher, `watcher`) work the same way (code declarations: 5.3).

| Content | Path |
| --- | --- |
| Combat model and skeleton | `res://scenes/creature_visuals/<id>.tscn`, `res://animations/characters/<id>/**` |
| Character select background (shared by normal, blitz and dread modes) | `res://scenes/screens/char_select/char_select_bg_<id>.tscn`, `res://animations/character_select/<id>[_character_select]/**` |
| Rest site | `res://scenes/rest_site/characters/<id>_rest_site.tscn`, `res://animations/rest_site/<id>[_rest_site]/**` |
| Character in the shop | `res://scenes/merchant/characters/<id>_merchant.tscn`, `res://animations/merchant/<id>[_merchant]/**` |
| Character select portrait | `res://images/packed/character_select/char_select_<id>[_locked].(png\|tres)` |
| In-run top-left icon | `res://scenes/ui/character_icons/<id>_icon.tscn`, `res://images/ui/top_panel/character_icon_<id>[_outline].(png\|tres)` |
| Map marker | `res://images/packed/map/icons/map_marker_<id>.(png\|tres)` |
| Multiplayer hand gestures | `res://images/ui/hands/multiplayer_hand_<id>_(paper\|point\|rock\|scissors).(png\|tres)` |
| Energy counter | `res://scenes/combat/energy_counters/<id>_energy_counter.tscn` |
| Card trail, select transition | `res://scenes/vfx/card_trail_<id>.tscn`, `res://materials/transitions/<id>_transition_mat.tres` |
| Character name and description | `res://<your mod ID>/localization/<language>/characters.json` |
| Timeline epoch portraits | `res://images/timeline/epoch_portraits/[placeholder/]<epochId>.png` |

**Anchor**: a PCK-only character look needs **at least one** scene or animation path of combat, character select background, rest site or shop as its anchor. Accessory resources such as hand gestures, energy counters and card trails must be in the package that has that character's anchor. Packages that only provide portraits, top-bar icons or map markers without an anchor are handled as "supplementary looks".

Combat animations: for PCK-only skins, keep the vanilla animation names; in runs the game plays them directly by vanilla name. Only packages with a DLL whose character scene contains managed Godot scripts get attack, cast, hurt, death and idle actions mapped automatically by common names.

### 3.2 Monsters and standalone creatures

- Combat scenes and animations: `res://scenes/creature_visuals/<id>.tscn`, `res://animations/monsters/<id>/**`.
- Monster families that share animations switch together (cultists, the segments of the centipede, the forms of the emperor crab, the bowl bugs, etc.).
- Monsters added by content mods: override the resource paths in their `MonsterModel.AssetPaths` that can be read statically.
- Monster intent icons have no separately selectable replacement.
- Creatures not in the monster list, such as Byrdpip and Wuppy, see 3.3.

### 3.3 Companions and standalone creatures (Osty, Byrdpip, Wuppy, etc.)

These creatures are not in the Bestiary; players preview and pick them in Skin Changer's "Other Compendium", and can also click them in a run to change their look. The path rules are the same as monsters: `res://scenes/creature_visuals/<id>.tscn`, `res://animations/monsters/<id>/**`.

| Creature | `<id>` | Animation names the Other Compendium preview plays (any one) |
| --- | --- | --- |
| Osty (the Necrobinder's companion) | `osty` | idle `idle_loop` / `idle` / `stand` / `standing`; attack `attack` / `attack1` / `atk`; cast `cast` / `skill`; hurt `hurt` / `hit`; death `die` / `death` (then `dead_loop` / `dead`); revive `revive` / `resurrect` |
| Byrdpip | `byrdpip` | idle as above; attack `attack` / `attack1` / `attack_1` / `atk` / `bite` |
| Pael's Legion | `paels_legion` | idle as above; block `block` (then `block_loop`); sleep `sleep` (then `sleep_loop`); wake `wake_up` / `wake` / `wakeup` |
| Adult Byrdine | `byrdine_monster` | idle as above; attack `attack` / `attack1` / `atk` |
| Wuppy | `wuppy` | idle as above; hurt `hurt` / `hit`; death `die` / `death` |

- These names are only used by the Other Compendium preview: if they don't match, the preview cannot play that action. In runs the game plays animations by their vanilla names, so matching the vanilla names is safest.
- Adult Byrdine and Wuppy appear in the Other Compendium **only when the current game version has that creature**.
- Osty can also live in your own folder: keep **exactly one** scene in the package matching `.../osty/osty.tscn` (both the parent folder and the file named `osty`), together with every resource it references.
- If your skin is selected only for Osty, your package's code patches for the character itself are not enabled by that (5.2).
- Osty's dropdown has "Follow character skin" (the default). If your **character skin** also redraws Osty in its own style, see 5.5.

### 3.4 Ancients

Vanilla Ancients: `darv`, `neow`, `nonupeipe`, `orobas`, `pael`, `tanx`, `tezcatara`, `vakuu`.

| Content | Path |
| --- | --- |
| Background scene | `res://scenes/events/background_scenes/<id>.tscn` |
| Background animation | `res://animations/backgrounds/<id>[_room]/**` |
| Whole static image | `res://images/[ancients/]<id>[_placeholder].(png\|webp\|jpg\|jpeg\|svg)` |
| Layered images | `res://images/ancients/<id>_(character\|character_sleeping\|character_mask\|background_cover).(png\|webp\|jpg\|jpeg\|svg)` |
| Map node, history icon | `res://images/packed/map/ancients/ancient_node_<id>[_outline].(png\|tres)`, `res://images/ui/run_history/<id>[_outline].(png\|tres)` |
| Loose images on disk | PNG, WebP or JPEG in the mod folder; some ancestor folder name or the image file name must be the Ancient ID. Spine atlases and images named `vanilla` are skipped. **Only include full portraits**; small avatars or icons create several options with the same name. |

### 3.5 Merchants

- Merchant: `res://animations/backgrounds/merchant_room/**`, `res://animations/customs/merchant/**`, shop room scene `res://scenes/rooms/merchant_room.tscn` (`standard_merchant_room.tscn` on the beta).
- Blitz merchant (beta): `res://animations/backgrounds/blitz_merchant_room/**`.
- Fake Merchant: `res://animations/backgrounds/fake_merchant_room/(top|hand)/**`, `res://scenes/creature_visuals/fake_merchant_monster.tscn`; the tent and illustration are event resources: `res://animations/backgrounds/fake_merchant_room/bottom/**`, `res://images/events/fake_merchant.png`.
- **Hands only**: if a package only overrides the hands of an existing merchant or the Fake Merchant (`res://animations/backgrounds/merchant_room/hand/**` or `res://animations/backgrounds/fake_merchant_room/hand/**`) without a main merchant look, the game loads the package normally and only the "hand" is separately selectable in Skin Changer.

### 3.6 Events

- Path prefixes: `res://images/events/`, `res://images/packed/vfx/event/`, `res://scenes/vfx/events/`, `res://scenes/events/background_scenes/`, `res://scenes/events/custom/`, `res://animations/events/`, `res://audio/events/`.
- Only applies to the game's existing regular events: the file or subfolder name after the prefix must start with the event ID, followed by `.`, `/` or `_`.
- Event text: entries in `*/localization/<language>/events.json` that differ from vanilla. If there is only a text difference and no visual or audio resources for that event (images, scenes, effects, animations, audio), the dropdown labels it "(text only)" and selecting it only changes the text.

### 3.7 Combat backgrounds

- Layered battlefields: `res://scenes/backgrounds/<name>/<name>_background.tscn` plus `layers/*.tscn` in the same folder; or the same structure under your own namespace in a path containing `/backgrounds/` or `/battlefields/`.
- Single static image: under `/images/backgrounds/` or `/images/background/`, PNG, WebP or JPEG.
- Keep combat backgrounds separate from event, shop, Ancient, UI, map, chest, rest site and similar resources; mixed into those paths they may not be treated as combat backgrounds.

### 3.8 Relics

- Small icons: `res://images/atlases/relic_atlas.sprites/<relic>.tres`, `res://images/atlases/relic_outline_atlas.sprites/<relic>.tres`.
- Large images: `res://images/relics/<relic>.png` (excluding `*_outline.png`).
- With PCK-only relic art, the relic images take effect together with a character, Ancient or event look in the same package; a relic-only image package does not become an option. Packages with code can also declare `RelicSkin` (5.3). **Do not override the whole `relic_atlas.png` page** (see 6.1).

---

## 4. Card art

Three ways (4.1–4.3); pick any one.

### 4.1 Inside the PCK

- The path must pass through a card art folder (`card_portraits`, `cards`, `card`, `card_art`, `cardart`, or a `.sprites` folder whose name contains `card`), **followed by at least one more subfolder, preferably the real card pool name**: e.g. `res://images/packed/card_portraits/silent/<card name>.png`. The pool name is used for ownership and to tell same-named cards apart.
- Files directly under `images/cards/<image>`, without that subfolder level, are not card art.
- You can also put a whole batch of card art directly under `res://<your resource namespace>/`: at least 20 eligible candidate images must sit directly at that level, and they must make up at least 80% of all eligible candidates in that namespace (**including subfolders**). Each image still has to map to a card.

### 4.2 Loose image folder (no PCK needed)

- In an enabled mod with a manifest, one folder must contain at least **20 readable images that map to cards**, making up **at least 80%** of that folder's candidate images.
- Formats: `.png`, `.webp`, `.jpg`, `.jpeg`. At most 32 MiB per image. Files starting with `.` are ignored.
- **Only one folder is used**: card art spread over several sibling folders (e.g. `cards/ironclad/` and `cards/silent/`) is not merged; among qualifying folders, the one mapping the most cards wins.
- If the mod root has a `.pck` not starting with `.`, or there is a `*.cardartpack.json` not starting with `.` anywhere in the folder tree, loose scanning is skipped.
- **Cards that share a name with another character's card** (same name in different pools): put them under a pool folder such as `cards/<pool>/`. Without a pool folder vanilla cards take precedence; images that are still ambiguous are skipped.

### 4.3 Card Art Editor packs (`*.cardartpack.json`)

- The file name ends with `.cardartpack.json`. No PCK or DLL needed, and it can even lack a manifest: put it in its own folder, **next to** (same level as) at least one enabled mod's folder.
- `"card_art_bundle"` (case-sensitive) must appear within the first 4096 characters of the file.
- The outer object holds an `"overrides"` array, one object per card:
  - `"source_path"`: required, starts with `res://`; its file name part maps to the card;
  - `"edit_source_png_base64"` (uncropped original) or `"png_base64"` (frame-cropped), at least one. **PNG only**; no spaces or line breaks in the base64. The original is preferred when present and non-empty; if that base64 fails to decode or is not a PNG, the entry is skipped and the cropped image is not used instead.
  - Do not use the word `"overrides"` inside a single card's object, and do not nest `{}` there.
  - At most 67,108,864 characters per entry.
- Pack ID: the `id` of the metadata `.json` in the same folder as the pack (at most 64 KB, with a string `"id"`) is preferred; otherwise the file name minus `.cardartpack.json`. **The ID must match `^[A-Za-z_][A-Za-z0-9_]*$`** (letters, digits, underscores, not starting with a digit); IDs with `-`, `.` or spaces are all turned into `card_art_pack` and mixed with other packs.
- With several copies of the same ID (e.g. HD and normal), only the one with the largest total decoded image size is used.
- Keep different card art packs in their own separate folders rather than mixing them with other mods (see 6.4).

### 4.4 How card names are matched

- Prefer the card's **C# class name** or the file name of the pool's vanilla card art. Case and separators are ignored (e.g. `Strike_Ironclad.png` matches `StrikeIronclad`).
- You may append `ancient`, `normal`, `portrait`, `art` or a number after the full name (e.g. `abrasive_art.png`).
- Card file names in loose folders and inside card art packs (`source_path`) must not carry a class namespace prefix (`Xxx.Abrasive`); mark the pool for same-named cards (4.2).
- Images that match nothing are ignored without error.

### 4.5 Full art

- In **loose images** and **Card Art Editor packs**, portrait-oriented PNGs (height > width) automatically use the full-art layout (original frame hidden); square or landscape images, and non-PNG loose images, show in the normal frame window.
- `"display_mode"` in a pack does not change the actual layout; the image's aspect ratio does.
- Normal card art inside a PCK does not change the frame by aspect ratio. To change the frame or layout, declare the card presentation in the PCK with `frame_replacements.json` or `framed_card_project.json`; `card_replacements.json` can declare portraits and supported Ancient layouts.

---

## 5. Skins with code (DLL)

### 5.1 Lifecycle

- **Recognition**: Skin Changer only reads your DLL statically; no code runs.
- **Activation**: when the player's last choice is restored at startup, some DLLs activate immediately, some later in batches, or when the relevant screen is entered; a new selection also activates. Packages that need Godot scripts register their script types first.
- **Initializer**: for ordinary managed skins, your `[ModInitializer]` usually runs once on first activation; later activations restore the patches recorded the first time instead of running the initializer again. Packages that provide card art per card, and declarative packages that cooperate with the original skin manager, use dedicated flows.
- **Initializer errors**: logged, and usable looks are kept where possible. Only if not a single patch was installed before the error does Skin Changer try installing patch classes one by one, skipping those that fail.
- **When switched away**: the corresponding managed behavior patches are removed, recorded presentation changes are restored, and tracked environment controller audio stops. When your assembly has no active skin left, its remaining custom nodes are paused.

### 5.2 What happens to your Harmony patches

- **Resource entry points and presentation patches managed by Skin Changer may be removed even when your skin is selected.** Typical ones:
  - resource lookup and loading: get / load / instantiate methods on `AssetCache`, `ResourceLoader`, `AtlasManager`, `SceneHelper`, `ImageHelper`;
  - `CardModel.PortraitPath`, `NRelic._Ready`;
  - character and monster presentation creation (`CreateVisuals`) and look-related getters;
  - `NCharacterSelectScreen.SelectCharacter` and `NCharacterSelectButton.Init` on character select;
  - look handling in `_Ready` of nodes such as `NCreature`, `NMerchantRoom`, `NRestSiteRoom`.

  Some of these presentation callbacks are replayed by Skin Changer on the relevant objects; packages recognized as "per-monster runtime presentation" may keep their own presentation creation and node callbacks. **Do not put required initialization or settings logic in these presentation patches.**
- **Kept exceptions**: the `VisualsPath` / `MerchantAnimPath` / `RestSiteAnimPath` getters of `CharacterModel`, and the getters that return resource objects for portraits and markers: `CharacterSelectIcon`, `CharacterSelectLockedIcon`, `IconTexture`, `IconOutlineTexture`, `Icon`, `MapMarker` (the matching `*Path` string getters are not kept).
- **Character select portrait**: you can change the portrait with a postfix on the `CharacterModel` portrait getters, or with a postfix on `NCharacterSelectButton.Init`. The latter may be declared with the `[HarmonyPatch]` attribute or with `TargetMethods`; write the parameter as `NCharacterSelectButton __instance`. When the player selects another character and your behavior is paused, Skin Changer replays these postfixes on your character's button, so the portrait does not fall back to vanilla or another pack. Three conditions apply:
  - the getter shape only covers `CharacterSelectIcon` / `CharacterSelectLockedIcon`, must take `ref Texture2D __result`, and may only use the parameters `__instance`, `__originalMethod`, `__result`;
  - the `Init` shape is replayed only for unlocked characters; for the locked portrait use the `CharacterSelectLockedIcon` getter or the canonical `_locked.png`;
  - if your package provides a portrait at the canonical path `char_select_<id>[_locked].png`, that image is used directly and nothing is replayed.
- **Other behavior** (skeleton animation, effects, sound / voice, orbs, card hover portraits, custom shaders and controllers, etc.): whatever is not filtered out is enabled while selected, as actually authorized. Environment behavior such as music and combat backgrounds is enabled only when the current environment is provided by your skin.
- **Narrowed per scene**: on entering a screen, which skins' behavior is enabled is decided by the current character, the monsters in the fight and the environment, and recalculated on leaving. A still-selected regular merchant skin may stay enabled; selecting your package only for the companion (Osty) does not enable the full set of character-level patches.

### 5.3 Declaring looks in code (resources at private paths)

When private paths are linked to replacement targets through the code contracts below, Skin Changer **reads the DLL's IL statically**; use the corresponding shapes:

**A. thunninoiSkinManager declarative skins**

- The type **directly inherits** the framework's `CharacterSkin<TCharacter>` (no intermediate base class of your own) and declares that character's resources. At least one `CharacterSkin` with valid resources is needed for recognition.
- If `OrbSkin<TOrb>` or `RelicSkin<TRelic>` should come with the character, have the DLL declare only **one** target character.
- Resource properties are on that subclass itself, and the getter returns a `"res://..."` literal directly (`const string` also works; no concatenation, no field reads, no helper calls).
- Color property names end with `Color` and return a 6- or 8-digit hex string **without `#`**.
- To match skin IDs and display names, in one method first `new SkinData(character, "skinId", "Display name")`, then construct the matching `CharacterSkin`; the skin ID and display name are string literals.
- **Every resource a declaration references must exist** (in your package, or in game resources Skin Changer can see); if one is missing, that declaration is not accepted.
- When players do not have the original manager, Skin Changer's built-in compatibility interface supports these skins. With a compatible original manager installed, Skin Changer syncs the selected skin and supported settings with it.

**B. RitsuLib character asset replacement**

- The registration call (`CharacterAssetReplacement` or `RegisterCharacterAssetReplacement`) uses a character ID that can be read statically and exists in the game. Write the character ID as a literal and do not overwrite it with another string in the same call.
- When resources are passed via `new CharacterSceneAssetSet(...)`, `CharacterUiAssetSet(...)`, `CharacterSpineAssetSet(...)` or `CharacterMultiplayerAssetSet(...)`, **every argument must be a `"res://..."` literal or `null`**, with count and order matching the framework's constructor; or assign supported path properties directly (`VisualsPath = "res://..."`, etc.).
- Register only one target character per DLL. `RegisterGlobalCharacterAssetReplacement` (global registration without a character) is not recognized.
- On first activation of such a managed package your initializer usually runs. Skin Changer intercepts framework registrations that would overwrite global character presentation.

**C. Making behavior follow the selection (optional; only for recognized managed packages that match the contract)**

These shapes do not by themselves make your package a skin; they only make an already managed package's behavior follow the selection:

- If a type has the four public instance properties `string ProfileId`, `Type TargetCharacterType`, `string BodyTexturePath`, `string BodySkeletonDataPath`, its public `bool AppliesTo(CharacterModel)` / `bool AppliesTo(Player)` is further narrowed by Skin Changer: a `false` you return stays `false`; when Skin Changer confirms the object is not using your skin, `true` is narrowed to `false`.
- Per-monster switches (`bool IsEnabled(TProfile)` / `void SetEnabled(TProfile, bool)`, `TProfile.Target.MonsterId`) and per-character path dispatch (static `string XxxSkinPath(string character)`) follow Skin Changer's selection only when the matching runtime contract is recognized.

### 5.4 Look variants (several palettes / forms in one package)

Simplest and recommended: **several scenes in the same folder**. Next to `res://scenes/creature_visuals/<id>.tscn` place `res://scenes/creature_visuals/<id>_<variant>.tscn` (optionally `<id>_<variant>_rest_site.tscn` and `<id>_<variant>_merchant.tscn` for rest site and shop); each variant becomes its own dropdown option. With this approach, the settings-based variants below are not added on top.

Packages that switch palettes through a setting (more complex; only when needed):

- must have a DLL and a character combat scene in the package;
- the settings object is obtained from a static member such as `Current` / `Instance` / `Settings` / `Config` (PascalCase);
- the look property is an instance property with a setter and a look-like name (`Appearance`, `Palette`, `Variant`, `Outfit`, `Costume`, `Style`, `Look`, etc.), with 2–16 values:
  - if its type is an **enum** of your assembly, the enum member names are the labels;
  - if its type is `int`, the labels are a static string array initialized in the static constructor, named after the property (e.g. `AppearanceNames`);
- optional: a static `Action<int>` field or property `Persist<PropertyName>` for saving; static `Refresh*(SceneTree)` or `Apply*(SceneTree)` for redrawing;
- on success the log shows "已把 … 个外观变体注册为独立皮肤选项" (N look variants registered as separate skin options).

Battle-damage stages: switching stages by HP in combat must be implemented by your package. Skins that already have battle-damage behavior can let players click the character preview on character select to view each stage: the initial skeleton points to `s1_<group>`, and the package provides `s2_<group>_data.tres` and following consecutive stages, up to 5 previewed stages.

### 5.5 Companion (Osty) following

Skin Changer's Osty dropdown has "Follow character skin" (the default); players can also pick another skin or a standalone companion for Osty, or manually pick "Game default". If your character skin also redraws Osty in its own style (hiding its body, attaching your own node, changing its position offset), do so only while Osty follows the character skin:

```csharp
// Read it each time before drawing Osty (players can change it at any time).
// Without Skin Changer, config is null: treat that as "following".
var skinService = AccessTools.TypeByName("STS2SkinChanger.Core.SkinService");
var config = skinService == null ? null : AccessTools.Property(skinService, "Config")?.GetValue(null);
var traverse = Traverse.Create(config);

// For character skins that redraw Osty in code without shipping their own PCK Osty option. If your package
// also has a PCK Osty skin, GetSelection("osty") is your package's option ID while following, not "__base__".
bool ostyFollowsCharacter = config == null || (
    string.IsNullOrEmpty(traverse.Property<string?>("CompanionImpostorSkinId").Value) &&
    string.IsNullOrEmpty(traverse.Property<string?>("CompanionProviderVariantId").Value) &&
    string.Equals(traverse.Method("GetSelection", "osty").GetValue<string>(), "__base__", StringComparison.OrdinalIgnoreCase) &&
    !traverse.Property<bool>("CompanionSelectionDecoupled").Value);
```

- When it is `false`, do not redraw Osty; if your node is already attached, remove it and make the original body visible again.
- To tell whether Osty was chosen separately, **do not** use `GetSelectedRuntimeProvider("osty")`: it returns `null` for resource-only Osty skins and standalone companions alike.
- `SkinService` and `SkinConfig` are `internal` types (the properties and methods used above are themselves `public`), so they can't be referenced at compile time. Use `AccessTools` / `Traverse`, or reflection with `BindingFlags.Public`; your project does not need to reference Skin Changer's DLL.

### 5.6 The character preview on character select

The character preview on the right of character select is not a real combat creature and has no `NCreature` node, so look code attached to `NCreature._Ready` does not run there and the preview stays vanilla.

- If your look is attached in a postfix on `CharacterModel.CreateVisuals` or `Creature.CreateVisuals`, Skin Changer replays it in the preview and frames it automatically; you don't need the steps below.
- Otherwise, add a postfix to Skin Changer's preview entry point:

```csharp
// Skin Changer's preview entry: internal static bool TryRefresh(Node selector, CharacterModel character)
var preview = AccessTools.TypeByName("STS2SkinChanger.Core.FrameworkModelPreview");
var tryRefresh = preview == null ? null : AccessTools.Method(preview, "TryRefresh");
var service = AccessTools.TypeByName("STS2SkinChanger.Core.SkinService");
var getSelected = service == null ? null : AccessTools.Method(service, "GetSelectedRuntimeProvider");
selectedProvider = getSelected?.CreateDelegate<Func<string, string?>>();   // keep in a static field
if (tryRefresh != null)
    harmony.Patch(tryRefresh, postfix: new HarmonyMethod(typeof(YourPatchClass), nameof(AddPreviewActor)));

private static Func<string, string?>? selectedProvider;

private static void AddPreviewActor(Node selector, CharacterModel character, bool __result)
{
    if (!__result) return;
    // Only when this character is being previewed and uses your package
    // ("<character id>" lowercase, e.g. "necrobinder"; "<your mod id>" is the manifest id)
    if (!string.Equals(character?.Id.Entry, "<character id>", StringComparison.OrdinalIgnoreCase)) return;
    if (!string.Equals(selectedProvider?.Invoke("<character id>"), "<your mod id>", StringComparison.OrdinalIgnoreCase)) return;
    var surface = selector.GetNodeOrNull<Node2D>("VisualContainer/PreviewSprite");
    if (surface == null) return;
    // Attach under PreviewSprite: when the player switches skin or character, Skin Changer frees the old
    // PreviewSprite and your node goes with it, even if your patch has already been disabled
    var old = surface.GetNodeOrNull<Node>("YourModPreviewActor");
    if (old != null) { surface.RemoveChild(old); old.QueueFree(); }   // remove first, or the new node gets renamed
    // Hide the vanilla preview image underneath (don't delete PreviewSprite itself: Skin Changer uses it to
    // detect its cache; ModelImage becomes visible again after framing)
    AccessTools.Method(surface.GetType(), "StopCapture")?.Invoke(surface, null);
    if (surface.GetNodeOrNull<CanvasItem>("ModelImage") is { } image) image.Modulate = Colors.Transparent;
    var actor = CreateYourPreviewActor();
    actor.Name = "YourModPreviewActor";
    surface.AddChild(actor);
}
```

- Check `character`: all characters on the select screen share one preview panel; without the check your actor shows up on other characters' previews.

---

## 6. Risks: please don't do this

### 6.1 Don't override shared game resources

| Don't override | Why | Instead |
| --- | --- | --- |
| Whole atlas pages: top-level `.png` / `.tpsheet` in `res://images/atlases/` (`card_atlas_N`, `relic_atlas`, `relic_outline_atlas`, `epoch_atlas`, `compressed_atlas`, `ui_atlas`, etc.) and their imported artifacts | One atlas page holds dozens or hundreds of unrelated cards and icons; overriding it makes other skins, and even "Game default", show your images | Provide single card images / single icons only (sections 3 and 4) |

- Skins managed by Skin Changer **may** provide single card images (`res://images/packed/card_portraits/**`) and character select portraits at vanilla canonical paths; Skin Changer loads them isolated per selection.
- Before mounting a managed skin's overrides, Skin Changer handles entries that rewrite shared game resources (removes or intercepts them); see the `[全局写入]` log in 7.1. Packages already loaded natively by the game are outside this protection.

### 6.2 Don't put global patches on card faces

If a skin package that needs isolation loads before Skin Changer and has any of these card face patches attributed to it (including subclasses of these types), Skin Changer lists it as a load-order risk: `NCard` `_EnterTree` / `_Ready` / `UpdateVisuals` / `Reload` / `UpdateVisualsFromModel`, `CardModel` `PortraitPath` / `Portrait` / `BetaPortraitPath` / `PackedPortraitPath` / `HasPortrait` / `GetPortraitPath`. Even with the right order, please provide card art as in section 4.

### 6.3 Unique assembly names

- Standalone mods should use a **unique assembly simple name** (AssemblyName). Renaming only the DLL file does not fix a clash: Skin Changer compares assembly identity. When different code shares an assembly identity, one copy may keep only its resources and not run code.
- Full and lite versions of one skin (e.g. sfw / nsfw) sharing the same code can be recognized as "sibling packs": the lite version borrows the full version's code and uses its own resources. For sibling packs with different mod IDs, the assembly simple name, culture and public key token must match, and the intersection of author-defined full type names must be at least 80% of their union (copies of the same logical ID follow the existing reuse rules without this threshold). Only "lite borrows full" is supported; if the lite version is loaded and claimed first, it does not work the other way round.

### 6.4 One folder per mod

- Don't put several mods' files in one folder. When mixed, disabling one of them may still leave its `*.cardartpack.json` art among the options (ownership can't be told apart); Skin Changer asks the player to separate them.
- When the same `id` is installed both locally and from the Workshop, Skin Changer can tell the two sources apart. Still, keep only the copy you need and check the actual load order.

### 6.5 Don't make players load your package before Skin Changer

- Skin Changer can only isolate packages loaded after it at startup. Packages loaded earlier are already loaded natively by the game; their PCK cannot be unloaded, and their overrides may remain even after switching back to "Game default".
- Don't write "put this mod above Skin Changer" in your description. With ModLaunchManager, the order is ModLaunchManager first, Skin Changer second.

### 6.6 Fill `affects_gameplay` truthfully

- Cosmetic-only packages use `false`; packages with gameplay content use `true`. DLLs that define new content models are treated as content mods whatever you write (2.3).

### 6.7 Robust code

- **Isolate failures per patch class for targets that change across versions**: don't `UnpatchAll()` and drop every working patch because one binding failed. That way, when a single target changes, the other patches can still install.
- Godot C# scripts should use your own `res://` path (e.g. `res://<your mod ID>/`). If it clashes with another mod, Skin Changer keeps the one registered first and your package may lose models or interactions.
- Your content model IDs must not clash with the game or other mods. Pure skins need no new multiplayer messages; if you already have custom multiplayer messages, confirm the other side supports them before sending, and test the case where only one side has the mod.
- On skin switch, invalidate look-dependent caches (e.g. textures or skeletons statically cached by canonical path) so stale images aren't reused.
- `SceneTree` signals (e.g. `NodeAdded`) that you connect in your initializer (including `CallDeferred` calls queued from it) with C# `+=` or `Callable.From(...)`, with the callback in your own DLL, are managed by Skin Changer: paused when your skin is switched away and restored as a single subscription (without duplicates) when it is selected again. `SceneTree` signals connected later from patches or node callbacks, signals connected with `new Callable(node, MethodName.…)`, and other C# events and Godot signals are not unsubscribed for you when Skin Changer removes patches: callbacks should check that the node is valid and the object is still using your skin, or unsubscribe yourself when disabled.
- Fonts in custom UI should support the target language, or use the game's font fallback; otherwise CJK text may render as boxes.
- Make sure every Spine atlas page resolves from the generated runtime resources; custom pages must include their imported artifacts. When the pre-check finds a missing page, Skin Changer falls back to vanilla.
- Don't ship large unused files: if one generated look overlay is estimated above 1536 MiB, Skin Changer skips that write and keeps the current look.

### 6.8 `min_game_version`

- When the game version is comparable and lower than the minimum you declare: resource-only skins that meet all other conditions can still be taken over; for packages with a DLL, Skin Changer JIT-compiles the checkable methods in a separate environment and continues only if that passes. Your code is not run during this check; even if it passes, test in game.
- If the declared version can't be parsed, the game's original flow applies.

### 6.9 Private dependencies

- Name private managed dependency DLLs after their assembly name and put them **in the same folder as the mod DLL that requests them**. Don't give them the same name as DLLs shipped with the game.
- Skin Changer provides a "same folder lookup" fallback for mods loaded from disk. This fallback only probes the same folder for native libraries (`.dll`) of the dependencies it newly loads; handle and test the native dependencies of your main DLL yourself.

### 6.10 UI mods (reskinned UI, changed layouts)

Skin Changer attaches its own controls at the places below, or reads vanilla nodes there. Mods that change the UI should **hide** vanilla nodes (`Visible = false`) rather than delete, rename or reparent them: Skin Changer finds its attachment points and reads geometry from the vanilla nodes.

| Where | What Skin Changer does | How to cooperate |
| --- | --- | --- |
| The Bestiary entry on the main menu compendium page `NCompendiumSubmenu` | Among the `NClickableControl`s on the compendium page, finds the Bestiary entry by a node name or `Released` callback name containing `Bestiary` (or `OpenBestiary`), and attaches a small "switch" button at its top-right corner (`STS2AncientCompendiumToggleHost`, `ZIndex = 40`, the host ignores the mouse). In "Other Compendium" mode it intercepts `NSubmenuStack.Push` to open the Other Compendium instead | When replacing or rearranging the Bestiary button, keep it an `NClickableControl` whose node name or `Released` callback name contains `Bestiary`; don't clip or cover its top-right corner with `ClipContents` |
| Character select `NCharacterSelectScreen` | Attaches the skin dropdown `STS2SkinSelector` and the bundle / merge buttons; when a skin package's own settings toolbar is clipped by an ancestor's `ClipContents`, Skin Changer raises it to `TopLevel` | Don't reparent these nodes or cover them with a full-screen control that blocks the mouse |
| Character select info panel `InfoPanel` | The skin dropdown and the multiplayer panel attach here; the character preview `STS2CharacterModelPreview` and Osty preview `STS2OstyModelPreview` read the position, size, texture and `Modulate × SelfModulate` of `InfoPanel/NinePatchRect` for their backing panel and drag bar | Keep `InfoPanel` and `InfoPanel/NinePatchRect`. To hide the panel use `Visible = false`; don't set the alpha of `Modulate` / `SelfModulate` to 0 or clear `Texture`, or both previews lose their backing panel and drag bar |
| Card library `NCardLibrary`, card inspect `NInspectCardScreen` | Attaches the card art toolbar `STS2CardSkinToolbar` to `Sidebar/MarginContainer/TopVBox`; in card inspect it attaches the per-card dropdown and looks for the child node `Card` | Keep the node paths `Sidebar/MarginContainer/TopVBox` and `Card` (hiding is fine; don't delete or rename them) |
| Cards | Full-art, frameless and custom-frame card art rewrites `Frame`, `PortraitBorder`, `TitleBanner`, `TypePlaque`, `AncientPortrait`, `AncientBorder`, `AncientTextBg`, `PortraitCanvasGroup` and other nodes; only some legacy whole-frame packs with a frame overlay add `STS2ManagedFullFrameOverlay` next to `%AncientBorder` | UI that restyles card frames should not reset these nodes **every frame**: change them once when the card refreshes, and offer a switch for your frame restyling so players can combine it with full-art / custom-frame skins. Don't decide whether a card is full art only by the presence of `STS2ManagedFullFrameOverlay`: most full-art packs don't create it, and it is not a direct child of `NCard` |
| Ancient screens | When an Ancient skin replaces textures at vanilla paths, the texture file names stay the same as vanilla | Don't decide "this is the vanilla Ancient image" by texture file name alone before adding your own mask, or the mask will cover the Ancient portrait the player chose |

Skin Changer's main UI injection points each isolate exceptions: an error in one is only logged and does not interrupt other mods' callbacks in the same chain.

---

## 7. Self-check

### 7.1 Logs

Log file (Windows): `%APPDATA%\SlayTheSpire2\logs\godot.log`. Search for the `[SkinChanger]` tag, your mod name or ID, and the keywords below. Skin Changer's log lines are in Chinese; search for the Chinese text in the left column (`<…>` are variable parts; drop them when searching).

| You see | Meaning |
| --- | --- |
| `已隔离皮肤提供者 <name>：视觉组=…, 卡图=…` | Package isolated by Skin Changer; the fields are recognized counts (look groups, card art, …) |
| `按部件接管 <name>：覆盖 … 个外观分组的部件` | Taken over per part only (e.g. merchant hands only); the game loads your package normally |
| `未按皮肤接管 <name>：…` | Not treated as a skin; the reason follows (content mod, skeleton paths only, resource pipeline tool, no look resources of its own, etc.) |
| `跳过无法读取的 Mod 资源包 …` | This PCK couldn't be read while building the catalog; skipped, scanning continues |
| `[全局写入] <place>/<caller> 已剔除 <N> 条：<package>` | Protected shared resources rewritten by this package were removed (6.1). The main menu line `[全局写入] 启动共 …` is the overall summary, not your package |
| `[完整性自检] 确认` or `[完整性自检] 嫌疑` (followed by `<path> ← <name>`) | A package loaded natively by the game may have rewritten checked vanilla resources (shared atlases, select portraits or Ancient card templates). "确认" (confirmed) means the live resource matches this package; "嫌疑" (suspected) means not yet confirmed |
| `[加载顺序] 提前加载的危险提供者: …` | Your package loads before Skin Changer. `原因a`: card face patches; `原因b`: protected shared resource paths in the package; `原因a/b`: both (6.2, 6.5) |
| `托管加载模式仅能拦截排在本 Mod 后面的皮肤提供者` | Some skin loads before Skin Changer |
| `已把 <option> 的 <N> 个外观变体注册为独立皮肤选项` | Settings-based variants recognized (5.4) |
| `未接受 <name> 的框架皮肤 …` | A 5.3A declaration was read, but its referenced resources are incomplete (missing paths follow). If no valid declaration was read at all, this line may not appear |
| `已接管 <N> 个纯素材卡图包（…）` | A card art pack or loose images were recognized and actually cover cards |
| `忽略卡图包 …：缺少 card_art_bundle 标识` | `"card_art_bundle"` was not found in the first 4096 characters of a 4.3 file |
| `同名程序集姊妹包 …`; `差分包 DLL 与已加载程序集同名但内容不同` | Assembly name clash (6.3); search for the two phrases separately |
| `<name> 的补丁类 … 装不上，已跳过` | This patch class failed to install; the other patch classes are still tried. The reason is at the end of the line |
| `[资源检查] … 缺少贴图页 …，已回退原版` | A Spine atlas is missing a texture page (6.7) |
| `注册 … 的 Godot 场景脚本时遇到重复路径` | This `res://` script path was already registered; Skin Changer kept the original mapping (6.7) |

### 7.2 Common symptoms

| Symptom | Check first |
| --- | --- |
| After selecting it, only the icon changes and the model stays vanilla | Your look is attached in code: does it meet the whole-character condition in 2.2 (both a lifecycle patch **and** a character select patch)? |
| The preview on the right of character select is still vanilla | The preview has no `NCreature`; see 5.6 |
| The player picked another skin for Osty, but your character skin still draws it in your style | See 5.5 |
| My skin isn't in the dropdown | Does the log say "未按皮肤接管" or is the package missing entirely; `affects_gameplay`; are the paths the same as vanilla; is the PCK named `<id>.pck` |
| "Game default" still shows my images | Did you override a whole atlas page (6.1); does it load before Skin Changer (6.5) |
| Only some card art is recognized | Do file names map to class names (4.4); is loose art spread over several folders (4.2); do same-named cards have a pool folder |
| My settings page / hotkeys don't work | Check the logs of the first activation (restoring the selected skin at startup can also activate it); don't make settings initialization depend on presentation patches Skin Changer takes over (5.2) |
| Garbled or leftover visuals after switching | Are look-dependent caches invalidated after a switch; do event callbacks check node validity and whether the object still uses your skin (6.7) |

### 7.3 Diagnostic switches

- `STS2SC_PROF=1` (environment variable, off by default): enables the card library memory probe. Opening the library (one line when opening starts and one when the first grid is ready), paging, changing a card skin selection in the library, closing the library and one second after closing each log a `[图鉴内存探针]` line with available system memory, process memory, managed heap, texture memory, card art caches, isolated pack writes / mounts and the low-memory cooldown state. If your card art pack is large and you suspect the card library uses too much memory, use it to see which step raises memory.

---

## 8. Publishing

- **Steam Workshop**: publish as usual. To be listed in Skin Changer's in-game Workshop catalog, use the submission entry in Skin Changer.
- **GitHub**: add the Topic (a repository topic, not a Git tag) `sts2-sc-mod`, upload a `.zip` to the latest full Release, then follow the publishing guide below to scan in game and save the info code as `sc.info` at the repository root. Details: `docs/publish-github-skin-mod.md` in the Skin Changer repository (Chinese version `docs/投稿GitHub皮肤Mod说明.md`).

---

## 9. Checklist (for AI to verify item by item)

**Manifest**
- [ ] `id` is valid; fill in `name` if a different display name is needed.
- [ ] `affects_gameplay` is `false` (cosmetic-only package).
- [ ] `has_pck` / `has_dll` are written explicitly and match the actual files.
- [ ] The game's mod manager lists the package; the PCK / DLL are named `<id>.pck` / `<id>.dll`, in the same folder as the manifest.

**Resources**
- [ ] Check each resource type against the canonical paths and folder structure in section 3, or the declarations in 5.3.
- [ ] A PCK-only character look has an anchor (3.1); accessory resources are in the same package as the anchor.
- [ ] No whole atlas page at the top level of `res://images/atlases/` (or its imported artifacts) is overridden.
- [ ] Every Spine atlas page resolves from the generated runtime resources.
- [ ] Loose Ancient images are portraits only, with no small avatars or icons.

**Card art** (if any)
- [ ] PCK card art checked against 4.1; loose images against the 4.2 thresholds; packs against 4.3 (file header, PNG only, pack ID matches `^[A-Za-z_][A-Za-z0-9_]*$`).
- [ ] Cards sharing a name across pools are under `cards/<pool>/`.
- [ ] Images in loose folders and packs meant to be full art are portrait-oriented PNGs.

**Code** (if there is a DLL)
- [ ] No type in the DLL directly inherits a content model base class (2.3).
- [ ] Standalone mods have a unique assembly simple name; if behavior must really be shared across IDs, check the sibling pack conditions in 6.3.
- [ ] Patch failures are isolated per class; no "one error, `UnpatchAll()`".
- [ ] No global patches on card faces (6.2).
- [ ] Godot scripts use your own `res://` path.
- [ ] Look-dependent caches can be invalidated after a skin switch; callbacks check object validity and skin ownership.
- [ ] When declaring private resources via 5.3, the declaration shape is correct and all referenced resources exist.
- [ ] Required initialization and settings logic is not in presentation patches Skin Changer takes over (5.2).
- [ ] Whole-character packages that attach the look in code patch both the combat creature lifecycle and character select (2.2); hook the character select preview if needed (5.6).
- [ ] Character skins that redraw Osty do so only while "Follow character skin" is in effect (5.5).

**UI** (mods that change the UI)
- [ ] Vanilla nodes are hidden with `Visible = false`, not deleted, renamed or reparented; `InfoPanel/NinePatchRect` and `Sidebar/MarginContainer/TopVBox` are kept, and the Bestiary entry's name still contains `Bestiary` (6.10).
- [ ] Card frame nodes are not reset every frame, only once when the card refreshes, and there is a switch to turn off frame restyling (6.10).
- [ ] Vanilla Ancient images are not identified by texture file name alone (6.10).

**Publishing and description**
- [ ] One folder per mod.
- [ ] The description does not ask players to load your package before Skin Changer.

---

This guide matches Skin Changer 1.0.42. When rules change, the latest version in the Skin Changer repository takes precedence.
