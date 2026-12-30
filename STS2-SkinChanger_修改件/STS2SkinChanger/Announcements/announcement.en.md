## Note from the Authors

To report a bug, email WhiteCatKing@outlook.com with the godot*.log for that session (under %APPDATA%\SlayTheSpire2\logs\), the diagnostic files under %APPDATA%\SlayTheSpire2\Gurio.SkinChanger\diagnostics\ if the game crashed, and your list of enabled mods and skins. Bug reports only; requests for new skins or features are not accepted.

Mod authors: see the compatibility guide in this mod's folder (FOR_MOD_AUTHORS.md / 皮肤切换器兼容指南_给Mod作者.md).

## Update Notes

### 1.0.50 (2026-12-31)

#### Fixes

- Restored the UI settings tab in CZN Mod Settings when CZN - Style UI loads before the CZN compatibility patch. Restart the game without changing your mod order.
- The UI mod now loads its own icons, card frames and settings. Skin Changer keeps these interface assets out of the card art list while character skins remain selectable.

### 1.0.49 (2026-12-30)

#### Added

- Thanks to S1nnerfps for contributing per-card priorities, previews, lock filtering and batch copying.
- Open Priority in card details and hover over a thumbnail to preview the full card. Use the arrows to reorder its artwork or restore the category default.
- Locked cards now have a padlock badge and a filter in the compendium. Presets save individual card priorities and locks.
- Edit a priority template in Batch Copy and apply it to the filtered cards in the current category. Locked cards and manual choices, including the original art, are skipped. Category switches still control entire packs.
- Compatible mobile launchers now activate mobile support automatically. It locates renamed or separately installed game packs and finds a cache directory.

#### Changes

- Mobile loads card art and scenes on demand and reuses resource mappings during startup. It keeps more recent models when memory allows and releases idle caches on system memory warnings.
- Repeated skin changes on mobile can reuse eligible animation patches. First use still requires initialization. Desktop loading behavior is unchanged.

#### Fixes

- Mad Science now shows the correct artwork for its Attack, Skill and Power forms and chosen effects in affected packs.
- When a pack supplies both standard and alternate art, enabling alternate art displays the matching illustration. Turning it off restores the standard art from the same pack.
- The compendium sidebar, individual priorities, lock filter, batch copy and presets now accommodate longer translations, including Russian. Buttons adjust their font size and hovering reveals truncated labels.
- Missing memory readings on mobile no longer block routine skin changes. The memory warning listener now attaches after scene initialization. Large asset and disk space checks remain active.
- Improved orb placement after changing skins in combat on mobile. A visible icon behind the original orb animation helps keep the orb visible alongside its number. Custom orb scenes keep their own effects.

### 1.0.48 (2026-12-19)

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
