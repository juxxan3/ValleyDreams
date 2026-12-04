# Valley Dreams (v1.1.2)

Visit other players' Stardew Valley farms and interiors via shareable **Dream Codes (`VD-XXXX-XXXX`)**, customize postcard-style **Dream Cards**, choose custom farm music, walk alongside ephemeral **Host Companions**, and decorate at pixel precision with **Free Decor Mode (`F7`)** — without ever modifying or risking your save file.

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
- **Zero Harmony Patches & Full EN/ES Localization:**
  - Built 100% on native SMAPI 4+ events (`EnableHarmony = false`) for Stardew Valley 1.6.15+ (PC and Android).
  - Full English and Spanish localization (`i18n/default.json`, `i18n/en.json`, `i18n/es.json`) and Generic Mod Config Menu (GMCM) support.

## Requirements

- Stardew Valley `1.6.15+`
- SMAPI `4.0.0+`
- *(Optional)* Generic Mod Config Menu (GMCM) for in-game configuration

## Installation

1. Install SMAPI `4.0.0+`.
2. Download the latest release zip (`ValleyDreams-1.1.2.zip`).
3. Extract the `ValleyDreams/` folder into your `Stardew Valley/Mods/` directory.
4. Launch the game via SMAPI and visit the Valley Dreams mailbox in `BusStop` (tile `(26, 22)`).

## Building from Source

1. Install the `.NET 6.0` (or `.NET 8.0`) SDK.
2. Clone this repository.
3. Run:
   ```bash
   dotnet build ValleyDreams/ValleyDreams.csproj -c Release
   ```
   `Pathoschild.Stardew.ModBuildConfig` automatically resolves your local Stardew Valley installation without hardcoded paths.

## Console Commands

- `dreams_menu` — Open the Valley Dreams Album from any map.
- `dreams_export [welcome message]` — Export your current farm snapshot locally to `Exports/`.
- `dreams_code <VD-XXXX-XXXX>` — Visit a Dream Farm by code (downloads from cloud if online and not cached locally).
- `dreams_fetch <VD-XXXX-XXXX>` — Download a farm by code into local `Cache/`.
- `dreams_delete <VD-XXXX-XXXX>` — Safely delete your own exported farm (confined strictly to `Exports/` + opt-in cloud `DELETE`).
- `dreams_leave` — Leave the current tour immediately and purge all ephemeral maps.
- `dreams_decor` / `dreams_decor_clear` — Toggle Free Decor Mode or clear Free Decor from the current editable map.
- `dreams_cloud_health` / `dreams_reload` / `dreams_status` — Diagnostics and live catalog reload.

## License

MIT License — see [LICENSE](LICENSE).
