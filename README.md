# Valley Dreams (v2.0.0)

Visit other players' Stardew Valley farms and interiors via shareable **Dream Codes (`VD-XXXX-XXXX`)**, customize postcard-style **Dream Cards**, choose custom farm music, walk alongside ephemeral **Host Companions**, and decorate at pixel precision with **Free Decor Mode (`F7`)**. Rebuild a farm you love with a legit **Ghost Blueprint (`F6`)**, or apply it to your own farm with the **Safe Farm Copy**, protected by an automatic backup and one-click **Undo Copy**.

## What's new in v2.0.0

### New: painted dreams

- Fall asleep into a farm. Press Visit and your eyelids close, clouds roll by, and a hand sketches and paints that farm in watercolour before you walk into the picture. Each season has its own short lullaby. Click to skip at any moment; in the settings you choose always, the first time only, short or off.
- A postcard to remember it. When you leave, the farm turns into paint and shrinks into a stamped postcard that drops into your journal.
- An easel. Press P during a visit, or use the button in your journal anywhere in the valley: frame the view you want and watch it being painted. Five paints: watercolour, ink, sunset, moonlight and sepia.
- A dream journal. Up to 80 postcards with the name, the author, the date and a note in your own words. Dream the same farm again from its page, tear a page out, or hang it.
- Paintings for your walls. Hang any postcard at home, in a cabin, in a shed or on the front of your house, in three sizes and with a frame that matches its paint. Click it to open its page. It costs nothing and never touches your save.

### The farm you visit is now the real one

- Only the first visit of each day showed the right farm; the next ones showed that first farm again, inside and out, under the new name. Now every visit is the farm you asked for.
- Visited farms are alive: their animals and pets are there and answer when you greet them, with their name and a heart.
- Trees, bushes, boulders, giant crops, moss, fruit, tilled soil, fish ponds, open barn doors, the horse and the house with its real upgrades are all where their owner has them. No more rocks from an empty map on top of the crops.
- Fences join, gates open, signs show their item or text, chests keep their colour, garden pots keep their plants, braziers burn and mannequins wear their clothes.
- The photo of your farm is always saved, whole, in daylight and without this mod's own bars in it.

### Fixed

- Doors, signs and the return post always answer while your guide is walking next to you.
- "Undo copy" leaves your farm exactly as it was: chests, machines, weeds, sign texts and mannequin outfits included. Nothing is lost and nothing is duplicated.
- In copied houses, a rug with furniture on top was skipped.
- The "visit only / allow copies" choice is remembered.
- With an interface size different from the zoom level, the blueprint bar buttons did not answer.
- Five of the six guide personalities showed "(no translation)".
- Where there is no clipboard, the copy button shows the Dream Code instead of saying that it was copied.
- On small screens and with a larger interface, the names of the farms in the album were covered and the second row ran out of the window.
- Farm and player names written in Chinese, Japanese, Korean or Cyrillic showed as empty boxes in other languages.

### Easier to read

- Every window, tab and button is sized from its words, in the ten languages and from 1280x720 up.
- Notices fold into lines, one at a time, and stay in sight above the mod's windows.
- After uploading a farm you are told that it shows up in the public catalogue once it is approved.
- The farm page lists the mods you are missing and the ones you already have.

### Changed

- Your ornaments, postcards and preferences live outside the mod folder, so deleting the folder to update no longer loses them. Old files are brought over by themselves.
- With Valley Architect installed, the photo key moves from F8 to F5, because both mods used F8.

## What's new in v1.4.0

- **Optional travel relay for Valley Buddies:** exposes a small mod API (`IValleyDreamsTravelApi`) that the *Valley Buddies* mod can use to send a grown child's trip to another player's farm. It is used only when the player turns it on in Valley Buddies and online submission is enabled here; with it off, no request is made. Routes are limited to a fixed list (`send`, `claim`, `finish`, `refuse`, `status`, `ack`, `forget`), bodies are capped at 4 KB, and only HTTPS endpoints are accepted (plain HTTP only for a local test address on the same computer).
- **No external process launching:** the mod no longer calls `Process.Start`. The **Copy Exports Folder Path** button copies the folder path to the clipboard and shows it on screen, so you can paste it into your own file manager.
- **Clean release archive:** the release zip contains only `manifest.json`, `ValleyDreams.dll` and the `i18n/` translations: no nested archives, no executables, no scripts, no `Exports/` or `Cache/` data.

## What's new in v1.3.3

- **Sealed Cellar Stairs Collision in Tours:** After stripping cellar warps inside ephemeral Dream houses, the stair opening (`(x, y)` and `(x, y + 1)`) is now sealed both on the map (`Passable = "F"`) and in `EphemeralDreamInterior.isCollidingPosition`, preventing visitors from walking past the bottom step into the black void and displaying the localized *"The cellar is closed during Dream Tours."* notice (~4 s cooldown).
- **Missing Mod Wallpaper & Floor Filtering:** Validates custom wallpaper/floor set IDs against `Data/AdditionalWallpaperFlooring` before applying them in Dream Tours and Safe Farm Copy, keeping clean vanilla walls/floors and eliminating duplicate `[game]` missing-tilesheet errors in the SMAPI log.

## What's new in v1.3.2

- **Co-op & Tour Hardening:**
  - Dream Tours are safely restricted to the Host in multiplayer co-op (with a clear localized HUD notice; Ghost Blueprints continue working for farmhands).
  - Automatic return to `BusStop` at 1:50 AM (`2550`) prevents 2:00 AM pass-outs inside ephemeral tour locations.
  - Dismounts cleanly before entering a tour and relocates any horse back to `Farm` before purging ephemeral tour maps.
  - Waiting Host Companions stay on their original location when the visitor enters an interior instead of teleporting inside.
  - Replaced all silent empty `catch` blocks in tour building with a single summarized Trace counter.
- **Safe Farm Copy, Terraforming & Ghost Blueprint Precision:**
  - Co-op terraforming synchronization: applied or cleared terrain patches sync automatically from Host to connected Farmhands via SMAPI multiplayer messages.
  - Surgical terrain restore: clearing or rolling back terrain restores only the patched `(X, Y)` tiles from a temporary base map instead of destructive full `reloadMap()`.
  - Safe-zone protection around the FarmHouse door, mailbox, building doors, warps, and players so copied fences/objects/trees never trap you.
  - `Stable` is now protected from demolition, and functional buildings holding items (`Mill`, `JunimoHut`) are preserved.
  - Animated vanilla water tiles stay animated in copied terrain, and non-water tiles preserve proper ground footstep types instead of forcing grass.
  - Ghost Blueprint now counts upgraded buildings (`Big`/`Deluxe Coop`, `Big`/`Deluxe Barn`, `Big Shed`), filters FarmHouse wallpaper/floor materials to unlocked rooms, and matches Sheds in the exact same deterministic order as the applier.
  - Atomic data store warns and shows a HUD notice if a corrupted file falls back to `.bak`.
- **Network, 60 FPS Draw Performance & Responsive UI Polish:**
  - In-flight reaction lock prevents double-click duplicate requests on Hearts and Weekly Votes; HTTP `403` preserves local `Cache/`; thread-safe upload cooldown timestamp; Surprise Me never opens an empty cloud stub; deletion always reloads the catalog in `finally`.
  - Precomputed layout, text wrapping, and measurements outside `draw()` across the Album detail modal, Designer tab (zero state mutation during draw), Tour HUD bar, Host speech bubbles, Free Decor F7 HUD, Palette, and Inspector menus, plus binary-search cached `TrimEllipsis`.
  - HiDPI/UI-scale backdrop fix (`Game1.uiViewport`), music preview restore when exiting from the copy modal, narrow-screen (< 850 px / Android) F7 HUD clamp, compact Album header (< 900 px) with zero overlap, and auto-sized pixel icon cache.

## Highlights from v1.3.0 / v1.3.1

- **Safe Farm Copy (Host only):**
  - Open any Dream Card in the Album and press **Apply / Blueprint**. Pick the layers to copy (Paths and Floors, Decor and Fences, F7 Decor, Trees and Grass, Buildings, House Interior, Shed Interiors, Terraforming; Endgame buildings such as Obelisks and the Gold Clock are off by default).
  - Same map type: full copy. Different map type: interiors only (House and Sheds), clearly marked with a green or amber pill.
  - A safety panel lists every mod the design needs (`[OK]` / `[Missing]`, with **Copy Missing Mods** to clipboard). Missing mod items are skipped safely, never placed as broken items.
  - Buildings with animals are never demolished; machines in progress, garden pots with crops, beds and quest items stay untouched.
  - Optional gold cost (GMCM `CopyUseGoldCost`, off by default) and a 2-step confirmation.
- **Moving Chests:** every item removed from your farm (and the contents of displaced chests and machines) goes into gold **Moving Chests** near the porch; overflow goes to the Lost and Found. Zero item loss.
- **Rollback / Undo Copy:** an automatic backup is written before any change (the copy aborts if the backup fails). The Album shows **Undo Copy** with a 2-step confirmation to restore your farm as it was.
- **Ghost Blueprint (Legit, host and farmhands):** projects the design as a see-through overlay on your farm, house and sheds without touching your save or giving items. Tracks placed pieces live, counts what you carry, shows a materials list with 8 tabs, and can be toggled with `F6` (configurable), with adjustable opacity and an optional HUD bar.
- **Album upgrades:** farm type pill on every card (green when it matches your map), **Copyable** / **Visit only** pill, **My Map** filter, **Blueprint Active** shortcut, and a **Allow copying my design** checkbox in My Card (creators decide whether their farm can be copied).

## Features

- **Ephemeral Farm & Interior Tours (`BusStop` Mailbox at `(26, 22)`):**
  - Explore other players' Farm layouts, Farmhouses (with verified SDV 1.6.15 sparse overlays for cellar & all 8 renovations, exact nursery crib placement, spouse rooms, and `EphemeralDreamInterior` wallpaper/floor area fidelity), Sheds, Big Sheds, and Cabins inside 100% in-memory, ephemeral tour maps (`ValleyDreams_Tour*`).
  - Full fidelity for wallpapers, floors, indoor paths, anchored furniture and tabletop decorations, lamps/light sources, chest colors, signs, potted crops, and fish tanks, plus the creator's exact farm season.
  - Smooth breadcrumb-following Host Companion with tour-speed pacing, steady stride animation, and directional hysteresis.
  - Time pauses automatically during visits (configurable), with an optional walk speed boost, full-screen aerial map zoom, crisp 1:1 (`1.0f`) native Stardew typography, adaptive 2-row tour HUD, and clean return to `BusStop` `(26, 23)`.
  - Zero save-file contamination: ephemeral tour locations are never persisted to your save XML.
- **Customizable Dream Cards & Shareable Dream Codes (`VD-XXXX-XXXX`):**
  - Personalize your card with 6 visual themes, 8 pixel-art postal stamps, style tags, creator handle, welcome phrase, custom music track (18 verified Stardew tracks with live preview), and host companion personality archetype.
  - Strict 1-farm-per-save rule (`SaveBoundDreams`) with unlimited updates to your farm's Dream Code, non-blocking atomic aerial screenshot capture (with automatic temporary screenshot cleanup), and safe code-confirmed deletion.
- **100% Opt-In Cloud Sharing & Community Catalog:**
  - Zero automatic network requests on game launch, save load, or passive gameplay.
  - Upload/update your farm, download friends' farms by `VD-XXXX-XXXX` code into a bounded local `Cache/` (deduplicated against local exports), browse approved community farms (automatically purging removed/unapproved cached entries when syncing), delete your own cloud upload, or report inappropriate farms — all strictly on explicit button click or console command, and fully disableable in settings for 100% offline play.
- **Free Decor Mode (`F7`):**
  - Place tiny decorative items with pixel precision on your Farm, Farmhouse, Cabins, or Sheds (`Tab` Catalog, `X` Eraser, `L` Inspector List with 6s Locator halo, `G` 16px Grid Snap, `R` Flip, `Q`/`E` Scale, `V` Tabletop/Ground Layer, `Ctrl+Z` Undo).
  - Stored externally in `data/decor_<SaveId>.json` (never injected into your save XML).
- **Zero Harmony Patches & Ten Languages:**
  - Built 100% on native SMAPI 4+ events (`EnableHarmony = false`) for Stardew Valley 1.6.15+ (PC and Android).
  - English, Spanish, Chinese, Portuguese, Russian, German, French, Italian, Japanese and Korean (`i18n/*.json`), and Generic Mod Config Menu (GMCM) support.

## Requirements

- Stardew Valley `1.6.15+`
- SMAPI `4.0.0+`
- *(Optional)* Generic Mod Config Menu (GMCM) for in-game configuration

## Installation

1. Install SMAPI `4.0.0+`.
2. Download the latest release zip (`ValleyDreams-2.0.0.zip`) from [Nexus Mods](https://www.nexusmods.com/stardewvalley/mods/56441).
3. Extract the `ValleyDreams/` folder into your `Stardew Valley/Mods/` directory.
4. Launch the game via SMAPI and visit the Valley Dreams mailbox in `BusStop` (tile `(26, 22)`).

## Building from Source

The release DLL is built from exactly the source in this repository, with no extra steps.

1. Install the `.NET 6.0` SDK (or newer) and Stardew Valley 1.6 with SMAPI `4.0.0+`.
2. Clone this repository:
   ```bash
   git clone https://github.com/juxxan3/ValleyDreams.git
   cd ValleyDreams
   ```
3. Build:
   ```bash
   dotnet build ValleyDreams/ValleyDreams.csproj -c Release
   ```
   `Pathoschild.Stardew.ModBuildConfig` finds your local Stardew Valley installation by itself (no hardcoded paths). If it cannot, pass it: `-p:GamePath="<path to Stardew Valley>"`.
4. The result is `ValleyDreams/bin/Release/net6.0/ValleyDreams.dll`. By default the build also copies the mod into your `Mods/` folder; add `-p:EnableModDeploy=false` to only compile.

The build is deterministic (`Deterministic=true` with `PathMap`), so the DLL contains no local folder names. The only dependency is the `Pathoschild.Stardew.ModBuildConfig` NuGet package; the game and SMAPI assemblies are referenced, never bundled.

**What the release zip contains:** `ValleyDreams/manifest.json`, `ValleyDreams/ValleyDreams.dll`, the translations in `ValleyDreams/i18n/*.json` and the pictures and sounds in `ValleyDreams/assets/`. Nothing else.

**Network use:** the mod talks to one HTTPS endpoint (see `Config/DreamConfig.cs`) and only for features the player turns on: sharing or downloading a Dream Farm by code, and the optional travel relay. It does not launch other programs and does not download or run code.

## Console Commands

- `dreams_menu` — Open the Valley Dreams Album from any map.
- `dreams_export [welcome message]` — Export your current farm snapshot locally to `Exports/`.
- `dreams_code <VD-XXXX-XXXX>` — Visit a Dream Farm by code (downloads from cloud if online and not cached locally).
- `dreams_fetch <VD-XXXX-XXXX>` — Download a farm by code into local `Cache/`.
- `dreams_delete <VD-XXXX-XXXX>` — Safely delete your own exported farm (confined strictly to `Exports/` + opt-in cloud `DELETE`).
- `dreams_leave` — Leave the current tour immediately and purge all ephemeral maps.
- `dreams_decor` / `dreams_decor_clear` — Toggle Free Decor Mode or clear Free Decor from the current editable map.
- `dreams_cloud_health` / `dreams_reload` / `dreams_status` — Diagnostics and live catalog reload.
- `dreams_copy_precheck <VD-XXXX-XXXX>` / `dreams_copy_apply <VD-XXXX-XXXX>` / `dreams_copy_rollback` — Safe Farm Copy precheck, apply and undo (host only).
- `dreams_blueprint_set <VD-XXXX-XXXX>` / `dreams_blueprint_toggle` / `dreams_blueprint_materials` / `dreams_blueprint_clear` — Ghost Blueprint controls.

## License

MIT License — see [LICENSE](LICENSE).
