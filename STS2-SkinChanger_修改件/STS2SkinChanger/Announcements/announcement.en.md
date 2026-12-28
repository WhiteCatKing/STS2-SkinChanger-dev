## Note from the Authors

To report a bug, email WhiteCatKing@outlook.com with the godot*.log for that session (under %APPDATA%\SlayTheSpire2\logs\), the diagnostic files under %APPDATA%\SlayTheSpire2\Gurio.SkinChanger\diagnostics\ if the game crashed, and your list of enabled mods and skins. Bug reports only; requests for new skins or features are not accepted.

Mod authors: see the compatibility guide in this mod's folder (FOR_MOD_AUTHORS.md / 皮肤切换器兼容指南_给Mod作者.md).

## Update Notes

### 1.0.48 (2026-12-19)

#### 1.0.48.4 test build

- Long labels in Russian and other languages no longer push the card library sidebar off-screen.
- Card priority, lock filters, batch copy and preset controls fit their available width. Hover over shortened labels to read the full text.

#### 1.0.48.3 test build

- Thanks to S1nnerfps for contributing per-card priority, previews, locking, filtering and batch copy in GitHub PR #3.
- Open Priority in card details to preview and reorder sources. Lock cards to exclude them from batch copies.
- Category ordering and switches still apply. Batch copy edits a separate template and applies it only to filtered, unlocked cards in the category. Manual picks are preserved.

#### 1.0.48.2 test build fixes

- For packs with matching portraits and signature art, enable signatures to show the pack’s full artwork. Turn them off to keep its regular portrait.
- Mad Science now shows the artwork provided for its card type and chosen effect. Some packs previously showed the original artwork instead.

#### Added

- The Random Character reveal now shows the selected skin’s character art. If you roll the Silent with Seo Yoon selected, the reveal shows her animated portrait in the current outfit.

#### Changes

- Selecting the question mark hides the skin menu, model preview, bundle manager and skin composition buttons. Selecting a specific character brings those controls back.
- The reveal appears only during the transition into a run and leaves your skin choices intact.

#### Fixes

- Fixed a possible crash when the preview tried to load a combat model for the question mark.
- Fixed an invalid starting relic icon interrupting character select after a random run, which could leave the background and model out of sync.
- When you reopen a mode with the question mark still selected, the other portraits now show their selected skins without an extra click.

### 1.0.47 (2026-12-18)

#### Added

- Standalone skins can now appear in character select even when the character mod stores its scenes in a private folder. Leike’s two skins (RedHoodSkin and PixieAliceSkin) work together without the anchor pack in this version.

#### Changes

- If you use Skin Changer with Pelleas’s CZN series, install “CZN × Skin Changer — Compatibility Patch”. Other players can skip it.
- Load Skin Changer and CznCore first, then the patch, then CZN skins, characters and UI packs. Restart the game after reordering. The patch keeps the two appearance menus in sync.

#### Fixes

- Fixed merchant skins resetting fonts on price tags, in shops and on returning to the main menu. Skin Changer now preserves shared fonts, text styles, UI themes and title backgrounds set by other mods.
- Fixed shrunken or misaligned static backgrounds and gaps above Tanx, Pael, Darv, Nonupeipe and Vakuu in AncientWaifus. Vanilla, easter egg and animated backgrounds keep their original layout.
- Selecting the default appearance now restores the character mod’s own background and model. Fixed an error when entering shops with some modded characters in their default appearance.
- Fixed an error that could occur when refreshing map music before the first room was ready.

### 1.0.46 (2026-12-14)

#### 1.0.46.4 (test build)

- The load order reminder now appears on every launch whenever any skin mod loads before Skin Changer, until the order is fixed, and no longer lists the individual mods. Without Load Order Manager you can restart and reorder automatically in one click; with Load Order Manager, please adjust the order there yourself.

#### 1.0.46.1 (test build)

- Fixed Kaiser Crab's half-health outfit switch and an exception that interrupted the shared half-health callback for monsters. Kaiser Crab and Cultist portraits from the Workshop Monster Makeover mod now follow the active skin selection.

#### 1.0.45.2 (test build)

- Fixed switching away from skins that add card decorations (such as Sorasaki Hina) leaving frames, title banners, and other overlays behind in the Card Library and inspect view, or bleeding them onto other characters' cards such as Ironclad's.

#### 1.0.45.1 (test build)

- SignatureLib alternate art now appears as separate entries per pack in the priority list so each pack can be reordered and toggled independently while individual cards can still pick a specific art; the inspect view no longer shows signature switch arrows when SignatureLib is active, existing configs migrate automatically, and new signature packs are placed at the top and enabled by default.
- Fixed path-based card portrait replacement potentially picking a disabled pack or a pack that does not cover the card.

### 1.0.45 (2026-12-12)

#### 1.0.44.9 (test build)

- Merged the v0.115.0 compatibility fixes with the multiplayer and non-combat room repairs, kept the existing author integration interface contract, and completed a single-player test on game v0.115.0 with a full mod setup.

#### 1.0.44.8 (test build)

- Fixed a combat stall when an older skin reads the target of a single-target attack. Fixed two fake merchant skins displaying the default model and the fake merchant compendium shop failing to open.

#### 1.0.44.7 (test build: v0.115 support)

- Added support for the v0.115.0 multi-file mod manifest and link API. Disabled background packs are removed from the dropdown, and the current background stays visible if the selected scene is missing.

#### 1.0.44.7 (test build: multiplayer & room fixes)

- Added automatic dropdown registration for DLL-only character appearance packs without a .pck (such as IroncladSkinMod), restored Seo Yoon's embedded bridge integration, and added multiplayer teammate portrait support for Solovey.
- Added live teammate reskinning in multiplayer inside standard shops, rest sites, and Fake Merchant rooms, with Fake Merchant rooms displaying each player's chosen appearance per seat.
- Fixed Red Hood Ironclad overlapping with the vanilla Ironclad layer in standard shops, rest sites, and Fake Merchant rooms when Solovey is also enabled, stopped Red Hood from attaching to other seats, and fixed hot-switching a teammate back to Solovey in standard shops.
- Adapted to the updated mod assemblies list field on v0.115.0, and documented two new read-only seat-skin query APIs for mod authors in the bundled compatibility guide.

#### 1.0.44.6 (test build)

- Added toggles under Settings -> Gameplay to show or hide the pause-menu Appearance and Background entry buttons, synced with the pause-menu corner toggles and the Other Compendium so hidden entries can always be restored.

#### 1.0.44.5 (test build)

- Generalized combat animation trigger forwarding and shop/rest-site idle model borrowing for modded character skins without per-skin special cases.
- Registered Ancient skin groups at startup, added a minimum resolution threshold for loose Ancient image packs, and prioritized shallower, larger artwork as the primary illustration.
- Separated Blitz merchant skin ownership from the standard merchant with transactional hand swaps that validate first and roll back on failure, preventing cross-mode asset bleed.

#### 1.0.44.4 (test build)

- Fixed the scene used when restoring a modded character's default body in combat. The Hornet skin now plays its hit reaction and displays its idle model at shops and rest sites.

#### 1.0.44.3 (test build)

- Verified the standalone bridge for Solovey and Seo Yoon. It handles compatibility checks for existing skins and keeps their original presentation callbacks.

#### 1.0.44.2 (test build)

- Restored the embedded Solovey and Seo Yoon integrations. Standalone skins for modded characters use their own character groups, with existing groups taking precedence.

#### 1.0.44.1 (test build)

- Compatible standalone DLL skins for modded characters such as Hornet appear in that character's own dropdown. Selecting Game Default restores the character's original model, background, and selection icon.

### 1.0.44 (2026-12-06)

#### New
- Added a spinning dice badge in the top-right corner of the main menu stacked neatly below the patch notes button and other mod badges; hovering pauses it to show credits, and clicking spins it and opens this panel.
- Added a bilingual (Chinese/English) update notes panel on the main menu with bug-report guidance, quick buttons for copying the email and opening the logs folder, and full recent release notes.
- Multiplayer no longer syncs skins: everyone sees all players according to their own local settings, and the "Vanilla / Shared only / Show my skin to teammates" options were removed. You can still change a teammate's skin, position, and size mid-run on your own machine only, and players on old and new versions can play together.
- Added support for SignatureLib: card categories and individual cards can follow SignatureLib, with alternate art shown properly in the Card Library and the inspect view. When Skin Changer picks the art for a card, the SignatureLib arrows in the inspect view are hidden automatically.
- Added support for the Solovey Ironclad skin across character select, combat, shops, the Fake Merchant, rest sites, and in-shop switching, without overwriting the author's own settings.

#### Changes
- Upgrading keeps your existing skins, companions, presets, and appearance adjustments. The old multiplayer sync settings are ignored and removed the next time your settings are saved.
- Skins and companions picked for a teammate in multiplayer are kept after Save & Quit and Continue.
- Teammate portraits in multiplayer (top-left, vote icons, and outlines) follow the skin you picked for that teammate.
- Teammates' Osty now stands next to its owner the same way as in vanilla.
- The Osty preview on character select now uses the bone hand inside the character skin pack when set to "Follow character skin".

#### Fixes
- Fixed some skins showing only their name with a vanilla model after continuing a saved run.
- A skin picked for a teammate is no longer drawn on your own character, and shops no longer show two overlapping looks.
- When Osty has its own look, the owner's skin no longer hides it on revive or hit, so Osty no longer turns invisible after reviving.
- Fixed Jerry with a separately chosen Poro showing as a bone hand at rest sites, and Red Hood with vanilla Osty turning back into Poro at rest sites.
- Monster makeover packs keep the author's appearance by default. An explicit choice of vanilla or another skin still takes effect. Skin options for Slimes and other monsters now appear in the correct groups.
- Typhlos's multiplayer map marker now follows the corresponding player's appearance. Fixed teammate portraits reverting to an outdated image after a mid-run skin change.
- Fixed Joan of Arc's character-select colors after switching variants and restored phase-two colors and glow in combat and at rest sites after switching to the battle-damage skin.
- Fixed character-select backgrounds for Regent, Red Hood, and Jerry. Jerry and Osty can now switch skins independently.
- Fixed Kaiser Crab's body, claw, and rocket positioning in the Bestiary and overlapping Fake Merchant artwork.
- Defeat screens keep the monster skins used in combat. Under memory pressure, full-art cards missing their background return temporarily to the standard layout while keeping your selection.

### 1.0.43 (2026-12-02)

#### New
- Tom & Jerry's "Fencer Tom" can now be selected as a standalone Osty companion skin and also appears automatically when Osty is set to "Follow character skin" with the Tom & Jerry Necrobinder skin, covering character select previews, combat, mid-run switching, save reloads, rest sites, defeat animations, and per-player display in multiplayer.
- Added support for the Workshop skin "Necrobinder Skin", displaying its character model properly on character select previews and in combat.
- Added support for standalone map marker packs (such as "Map Marker Replacer"): packs containing only map markers are loaded natively by the game and take priority over markers bundled in character skins.

#### Changes
- When free physical memory is below 512 MiB, skins that need no extra resource loading (such as Tom & Jerry or Miku) keep the vanilla scene with their skin effects intact instead of reverting to vanilla or rolling back selections, while skins that require loading resources still fall back to vanilla temporarily to avoid crashes.
- Low memory no longer triggers a 30-second skin loading lockout, allowing skins to be switched again as soon as memory recovers.
- Character select main and Osty previews now allow weapons, wings, and similar details to extend slightly past horizontal frame bounds, Osty previews scale proportionally to visible artwork, and built-in position/size adjustments were added for several Ironclad and Osty skins.
- Removed the dedicated local green map marker fallback for Li Huo; that marker is now provided natively by standalone map marker packs.

#### Fixes
- Choosing a full skin set for the Kaiser Crab body while claws or rockets still follow the category no longer resets the whole set to vanilla after restarting the game.
- Skins whose portraits are supplied by their own code (such as Red Hood) now display the current skin's portrait in the Card Library, the main-menu "Continue" tooltip, and card pool filters.
- Replacement artwork for Ancient cards now preserves its original aspect ratio and crops excess edges instead of stretching or squashing to fit the frame.
- Full-card art packs no longer vanish when ArkUI is enabled alongside them, and cards cleanly restore their layout when reused.
- Switching Necrobinder from vanilla back to a full skin now refreshes the Osty preview on character select.
- Fixed Fencer Tom reverting to vanilla in follow mode, after loading a save, or starting a new combat, overlapping with the author's own model, or shifting toward the top-left in the preview box.
- Cache cleanup on game exit now finishes on the main thread, reducing the risk of crashing when closing the game.

### 1.0.42 (2026-12-01)

#### New
- Added a "Follow character skin" option for Necrobinder's Osty on both character select and the mid-run appearance panel (listed before "Game Default" and used as the default when resetting).
- Added the standalone Osty skin "Little Witch Hand", which can be freely paired with any Necrobinder character skin across character select, the Other Compendium, and combat.
- Added support for full-package skins including "Blue Witch", "Tom & Jerry", and "Tiphira Necrobinder", plus Other Compendium animation previews for the standalone "Defect-on-Ground" Osty and Wuppy previews for "Whale Girl".
- Added a dedicated shop background selector and six-relic shopping preview under Other Compendium -> Merchants -> "Merchant???", removing the duplicate event entry while preserving previous manual selections.
- Rest sites and the Fake Merchant event now support instant mid-run skin switching, Red Hood uses its author's shop pose in the Fake Merchant event, and full-package skins such as Tom & Jerry also show their chosen look upon entering the Fake Merchant room.
- The main-menu "Continue" hover tooltip and the Card Library class filter buttons now match the active character skin portrait and revert cleanly when switching back to vanilla.
- Adapted the animated Fool skin's character select background across Standard, Blitz, and Dread modes, preserving the chosen background during start fade-out and restoring its defeat look when abandoning immediately.
- Added support for reading a local standalone green map marker texture for the Li Huo Silent skin.
- Event mods that only change text without replacing event art are labeled "(Text Only)" in dropdowns, avoiding unnecessary full-pack activation, redundant vanilla art reloads, and duplicated vanilla effects.
- Added a background read-only vanilla asset check on the main menu that logs suspected mods overwriting vanilla shared assets, along with recent-action breadcrumbs in crash diagnostics to aid troubleshooting.
- Expanded offline compatibility verification to beta v0.114.0 while maintaining full compatibility with stable v0.111.1.

#### Changes
- Relic skin packs now cache as a whole and strip stale asset references from private copies, dramatically speeding up first entry to character select for Defect, cutting log warnings, and preventing repeated relic atlas rebuilds after subscribing to unrelated mods.
- Card art from the same source is now reused across switches, multi-stage battle-damage skin runtime packs stay resident within a memory budget, and skin selection and mod isolation run noticeably faster.
- Added memory headroom protection with automatic cache release when closing the Card Library, gave small Monster Compendium previews their own memory budget, and kept scale sliders attached to the current model on skin fallback.
- When full and lite versions of the same skin coexist, both share the full version's behavior so picking the lite version first no longer drops battle-damage stages, and switching directly between them avoids unload/reload churn.
- Added fault isolation across UI hooks, pre-run cleanup, and pack scanning, automatically filtering out vanilla shared atlases, card art, and portraits from full packs so one broken mod cannot break detection or block starting a run.
- Restricted the Fake Merchant background tuning hotkeys (U/O/I/J/K/L) to debug mode so normal gameplay no longer intercepts those keys.

#### Fixes
- Disabled card art mods in the mod manager are no longer applied, falling back by priority and restoring saved choices once re-enabled; mixing enabled and unloaded card art mods in the same folder now shows a main-menu warning.
- Fixed standalone card art packs missing Ancient card options under the Ancient category, losing vanilla art when a modded card shares a name, or disappearing from dropdowns when folder-organized loose packs contained cross-pool duplicate names.
- Fixed full-package skins that swap visuals during combat and character select (such as Tom & Jerry) being misclassified as portrait-only packs and showing a blank model in combat.
- Fixed manual Osty choices being overwritten by full Necrobinder packs, "Blue Witch" spawning Mother outside follow mode, character select failing to refresh previews when toggling Follow and Default, switching "Little Witch Hand" mid-run stacking the vanilla Osty, undersized hand previews, and multiplayer teammates inheriting the local hand skin.
- Fixed the Necrobinder character select button portrait falling back to another Necrobinder skin's portrait when clicking another character while "Blue Witch" is selected.
- Fixed Red Hood skins re-applying their old visuals to newly opened shops after switching away to another skin.
- Fixed Fake Merchant softlocks on entry, shopping hand texture bleed across skins, brief vanilla flashes on entry or switch, and oversized models or white boxes after mid-combat switching while keeping custom battle animations intact.
- Fixed several merchant skins staying stuck on the old appearance after reverting to "Game Default" and fixed certain merchant skins ignoring the first click.
- Fixed Orchis character select backgrounds freezing on a static frame when mixing Necrobinder and Osty skins, lingering vanilla effects on preview models alongside third-party character select mods, character select controls leaking onto the main menu, and controls failing to restore when reopening a cached character select screen.
- Restored missing illustrations for certain Vakuu skins in the compendium, eliminated heavy load errors from missing regular event background scenes in compendium previews, fixed stale third-party caches and skipped cross-group remounts when switching skins, and stopped background polling when the Kaiser Crab mod is absent as well as repeated firing of expired cache warnings.
