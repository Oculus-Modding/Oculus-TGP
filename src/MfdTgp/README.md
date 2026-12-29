# MFD Targeting Pod (MfdTgp)

Standalone Nuclear Option BepInEx plugin that adds a real-time Targeting Pod page to the main cockpit MFD of aircraft that have a `tacScreen` display (fixed-wing aircraft, helicopters, the VT-7 tilt-wing trainer and the VL-49 quad VTOL).

**Version:** 0.1.0  
**Game:** Nuclear Option 0.35.x (Unity 6000.3.28f1)  
**Loader:** BepInEx 5.4.x (x64)  
**Graphics APIs:** Direct3D 11 and Vulkan bundles

The mod is independent of See-Through Airframe. It does not edit game prefabs or ship any game assets. Its shaders, HUD and camera run beside the stock MFD; showing the TGP page simply covers the vanilla page and hiding it restores the stock display unchanged.

## Features

- **Cockpit MFD TGP page** on every aircraft with a usable `tacScreen` MFD: A-19 Brawler, C-75 Mercator, CI-22 Cricket, EW-25 Medusa, Alkyon AB-4, KR-67 Ifrit, FS-12 Revoker, FS-20 Vortex, SFB-81 Darkreach, T/A-30 Compass, VT-7 Vagrant, SAH-46 Chicane, UH-90 Ibis, VL-49 Tarantula and compatible modded aircraft. Only the placeholder UFO is excluded.
- **Main-MFD only, auxiliary displays untouched**: Nuclear Option maps the main MFD and the smaller cockpit displays onto separate UV islands of one shared TacScreenRenderer texture. The TGP page is anchored to the main MFD UV island. For vanilla and modded aircraft alike, the resolver discovers the actual cockpit screen renderer by `TacScreen.screenMaterial`/render texture reference, extracts UV islands from the mesh (including non-readable modded meshes via a GPU UV probe), and matches the main island to the `TacScreen` Canvas main-panel rect (`MainPanel`/`MainLeft`, etc.). Known vanilla regions are verified against the detected islands and kept as an exact fast path. The TGP page renders on its own top-most override Canvas so nested modded MFD/menu controls cannot draw over it. Per-aircraft calibration (`F6` cycles detected islands and saves; `F7` resets to automatic) plus `BepInEx/config/MfdTgp.screenregions.txt` and the global `Main Screen Region` config handle unusual modded cockpits.
- **Real-time infrared sensor feed** rendered from a separate stabilised pod camera at 512 px height by default, throttled to 30 Hz (configurable).
- **White Hot / Black Hot FLIR** with an exact display-space polarity inversion, so the HUD is never inverted. Cold clear sky is kept black in White Hot and compressed to a light grey in Black Hot so a bright sky cannot wash out ground detail.
- **Auto exposure / AGC**: the TGP scene is metered at 8 Hz through a linear `ARGBFloat` 32x32 meter (no sRGB byte readback), and an EV solver (adapted from Oculus Optical System) trims black sky, solves against the shared WHOT/BHOT tone curve, caps highlights using the p98 sample, and tracks day/night brightness smoothly. Manual mode uses a manual EV plus level-key EV trim and span-key contrast trim; `Log Metering` writes EV, meter-sample and cloud/depth diagnostics to the BepInEx log.
- **Sensor character**: noise, scanlines, gain flicker, vignette, scene halation, digital-zoom softness and a short cooler spin-up static transition.
- **Thermal overhaul** (based on the Oculus Optical System FLIR/thermal source):
  - **Hot/Cold object catalogue**: units and world colliders are assigned cold, ambient, warm or hot classes (aircraft, ground vehicles, ships, buildings, terrain, water, runway/vegetation materials). `Hot Object Overrides` and `Cold Object Overrides` force arbitrary names/materials into either class.
  - **Real cloud-shadow cooling**: the TGP camera renders depth; URP 17 `RawDepthHistory` is copied and verified into an `RFloat` depth target. The composite and auto-exposure meter reconstruct ground world position and sample the game's active direct-light cloud-shadow cookie, so terrain, valleys and structures under real clouds cool while sunlit ground stays warm. Depth is verified with async readback and fails closed if unavailable.
- **Real cloud-shadow cooling**: the TGP camera renders depth; URP 17 `RawDepthHistory` is copied and verified into an `RFloat` depth target. The composite and auto-exposure meter reconstruct ground world position and sample a smoothed 9-tap version of the game's active direct-light cloud-shadow cookie, with depth-edge fading to prevent edge speckles and blocky patches.
- **Terrain/object classification**: low-resolution terrain class grids were removed because they caused blocky terrain patches. Rendered scene luminance provides continuous terrain detail; `TgpThermalClassifier` still assigns hot/cold classes and hull heat to aircraft, ships, ground vehicles and configurable hot/cold overrides.
- **Vehicle/object mesh glow**: visible units (ground vehicles, aircraft, ships and target-list/tracked contacts) render their actual exteriors into a supersampled (up to 2048 px) coverage+heat thermal mask with instanced heat batches, self-occluding hull fill and a hot-exhaust pass. A box-downsampled, double-pass Gaussian bloom creates a smooth glow halo; the crisp core and bloom are composited in the shared WHOT domain before polarity, so silhouettes glow white in WHOT and dark in BHOT. Own aircraft is excluded from heat sources and silhouettes.
- **Exhaust/missile plumes**: a procedural depth-tested plume mask adds turbulent afterburner and missile-motor signatures to the same thermal layer.
- **Inertially stabilised gimbal** with manual slew, slew limits, auto-boresight, zoom from wide to narrow FOV (default 28 deg down to 0.8 deg), and smooth tracking of explicitly selected or game-lased targets.
- **Target tracking**: there is no automatic target acquisition or auto-lock. `U` explicitly cycles the aircraft target list; the pod aims at the cached geometric bounds centre of the selected unit and uses velocity lead plus a smoothed servo so fast movers stay centred. `End` breaks lock.
- **TGP HUD** inside the MFD: reticle, heading tape, target gate, range/class/name, track state, FOV/magnification, polarity/AGC/declutter state, gimbal azimuth/elevation, laser state and a declutter cycle (FULL / MED / MIN). Layout scales from a 384 px design height with a compact, width-capped reflow so text stays legible on the smaller SFB-81 main MFD island as well as the CI-22; a subtle dark text shadow keeps the configured HUD colour readable over both white-hot and black-hot video, and the footer hint hides automatically in MED/MIN declutter or on very narrow regions.
- **Ownship exclusion in the pod image**: while the TGP page is active, render-only ownship parts (cockpit interior, glass, displays, pylons, stores) are moved to reserved layers 29/31 that the pod camera excludes, while the game's main and cockpit cameras are temporarily given those layer bits so the normal view is unchanged. Physics-bearing parts keep their layers and are hidden only for the pod camera render; all layers, renderers and camera masks are restored on page exit, aircraft change or external/map view.
- **Game laser sync**: the TGP UI reads the aircraft's real `LaserDesignator.GetLasedTargets()` state and shows the active game-lased target with a HUD diamond and laser readout. Pressing `P` redirects the existing base designator's target list to the selected TGP target (only when the aircraft has a designator and the target passes range/LOS/tracking checks), so the previous target stops lasing through the game's own loop. It never calls `UpdateLasedState` directly and never emulates a designator on aircraft without one.
- **Unique power-on transition**: a brief static/snow field, rolling bar and Cooler status resolve into the live FLIR image (no video or external footage is used in-game).

## Installation

1. Install BepInEx 5.4.x (x64) for Nuclear Option.
2. Copy the `BepInEx` folder from the package into the Nuclear Option install folder (merge folders).
3. Start the game, enter the cockpit of a supported aircraft, and press **Z**.

```text
Nuclear Option/
  BepInEx/
    plugins/
      MfdTgp/
        MfdTgp.dll
        mfdtgp.bundle
```

Use the D3D11 package unless the game is launched with `-force-vulkan`; in that case use the Vulkan package.

## Controls

All keys are editable in `BepInEx/config/com.yaeger.mfdtgp.cfg`.

| Key | Action |
| --- | --- |
| **Z** | Enter/leave the TGP MFD page |
| **I / K / J / ;** (up/down/left/right) or first HOTAS hat | Slew the pod line of sight |
| **Right Arrow / Left Arrow** | Narrow / widen FOV |
| **C** | Toggle White Hot / Black Hot |
| **Y** | Toggle AGC / manual exposure |
| **- / =** | Manual EV down / up (when not in AGC) |
| **[ / ]** | Manual contrast wider / narrower (when not in AGC) |
| **U** | Explicitly cycle / select target-list lock |
| **End** | Break lock and return to manual slew |
| **P** | Redirect the aircraft's existing laser designator to the selected target (toggle TGP override off if already active on it) |
| **O** | Cycle declutter (FULL / MED / MIN) |
| **Home** | Boresight the pod and reset FOV to default |
| **F6** | Cycle detected MFD screen UV islands for modded cockpits and save the chosen region for this aircraft |
| **F7** | Delete the saved per-aircraft MFD region and return to automatic detection |

None of these defaults appear in the stock Nuclear Option keyboard map. Keys such as `T` (chat), `L` (switch view), `G` (gear), `H`, `Backspace`, `PageUp/PageDown`, `Comma` and the arrow Up/Down keys remain untouched for the base game.

Controls only act while the TGP page is active in cockpit view. A text field, the maximized map, external views and the boot screen suppress input.

## FLIR accuracy notes

"Accurate FLIR" here means a real-time sensor simulation tuned to look and behave like public targeting-pod footage: correct WHOT/BHOT polarity, linear auto exposure, sky rejection, smooth cloud-shadow ground cooling, hot engine/exhaust and flare/explosion signatures, mesh-based thermal silhouettes with bloom, restrained noise and softness, and a clean HUD. It is **not** a radiometric temperature simulation; Nuclear Option does not expose per-material temperatures, so the thermal model combines rendered scene luminance, the game's smoothed cloud-shadow cookie, explicit heat-source tracking and heat-weighted unit mesh masks.

The FLIR metering, auto-exposure solver, cloud-cookie cooling, thermal body mask and plume components are adapted from the Oculus Optical System source by Komi and Fujin (`OculusOpticalSystem.01`), with all shader globals prefixed `_MfdTgp` so both plugins can coexist. The low-resolution terrain class grid was removed after visual testing showed blocky terrain artifacts.

The thermal model is data-driven at runtime through `BepInEx/config/com.yaeger.mfdtgp.cfg`:

- `3. FLIR > Auto Level/Span (AGC) / Auto Exposure Speed / Auto Exposure Deadband / Auto Exposure Gain / Auto Exposure Brightness Target / Auto Exposure Metering Region / Auto Exposure Black Sky Trim / Auto Exposure Black Sky Mode / Exposure Compensation / Manual Exposure EV / FLIR Highlight Headroom / FLIR White Clip Knee`
- `4. Thermals > Cloud Shadows / Cloud Cooling` (`Environment Thermal Model` and `Environment Class Strength` are deprecated/no-op; `Cloud Field Scale` / `Cloud Coverage Override` are legacy compatibility keys)
- `3. FLIR > Thermal Glow Strength / Thermal Mask Feather / Thermal Body Resolution Scale`
- `4. Thermals > Hot Object Overrides / Cold Object Overrides` (comma-separated unit, object or material name fragments)
- `3. FLIR > Thermal Heat Opacity / Thermal Mask Edge Glow / Thermal Mask Feather / Thermal Body Resolution Scale / Ground Vehicle Minimum Heat / Afterburner Plume / Plume Opacity / Plume Length / Plume Width / Plume Turbulence / Plume Range`
- `3. FLIR > Black Hot Sky Level / Log Metering`
- `4. Thermals > Log Thermal Model` for cloud/depth, surface-grid and thermal-mask diagnostics

No real footage is bundled. Reference material is intended for offline visual calibration only; see `docs/REFERENCE_SOURCES.md` for the source list, licence checks and calibration checklist.

## Known limits (v0.1.0)

- Laser control only redirects an existing base-game `LaserDesignator`; aircraft without one cannot lase. The game's own range, line-of-sight and tracking-accuracy checks remain authoritative. Coordinate/point lasing, laser codes and spot tracking are not implemented.
- Target selection uses the game's explicit target list; there is no automatic acquisition or auto-lock and no separate radar/EOTS sensor model. Game-lased targets are shown in the UI even if they are not the current TGP lock.
- TGP rendering pauses in external views and while the map is open; the last frame remains on the MFD.
- Single-player and host/client lasing should be smoke-tested in your own multiplayer session. No custom network messages are sent.
- The pod camera offset prefers the game's existing target-camera mount and otherwise uses `Mount Offset` from config. There is no external 3D pod model attached to hardpoints.
- Screenshot-verified on the CI-22 Cricket and SFB-81 Darkreach (clear pod feed with no ownship/canopy geometry, stock auxiliary displays, legible HUD text on both MFD islands). Vanilla UV regions are verified against measured screen-mesh islands; modded aircraft are resolved automatically at runtime from their screen renderer material/texture, UV islands and TacScreen Canvas main panel, including meshes that are not readable from C#. If a custom cockpit has multiple ambiguous MFDs or a merged UV layout, use `F6` to cycle candidate regions (saved per aircraft) or set `Main Screen Region`/`MfdTgp.screenregions.txt`. A modded aircraft that does not use the game's `TacScreen` component has no MFD page to host the TGP and is skipped.
- Cloud cooling reads the game's active direct-light cloud-shadow cookie through TGP scene depth. If the game/URP version does not expose a valid depth texture or cloud cookie, cloud cooling disables itself and the feed falls back to scene luminance; `Log Metering` reports the active cloud and depth status. The legacy environment-class grid is deprecated/no-op after causing blocky terrain artifacts.
- The thermal catalogue covers units, building/terrain/water/runway-style colliders by name/material; unusual modded materials can be assigned with the hot/cold override lists. The legacy `Cloud Field Scale` and `Cloud Coverage Override` config keys are retained for compatibility but no longer drive shadow placement.
- `Z` is the default TGP page toggle; it is not bound to anything in the stock game. If upgrading from an early test build, untouched old default keys are migrated once to the conflict-free scheme and custom bindings are left alone.

## Build

Requirements: Visual Studio 2022/2026 C# build tools, Unity 6000.3.28f1, Nuclear Option 0.35.

```powershell
# D3D11 bundle + DLL + dist package
powershell -ExecutionPolicy Bypass -File .\build.ps1

# Vulkan bundle
powershell -ExecutionPolicy Bypass -File .\build.ps1 -GraphicsApi Vulkan

# Install the built package into the game
powershell -ExecutionPolicy Bypass -File .\build.ps1 -Install
```

The shader project lives in `..\MfdTgpShader` and builds `mfdtgp` bundles containing `MfdTgp/FlirComposite`, `MfdTgp/ThermalMask`, `MfdTgp/ThermalMaskBlur`, `MfdTgp/Meter`, `MfdTgp/DepthCopy`, `MfdTgp/DepthPrefill`, `MfdTgp/ThermalPlume` and `MfdTgp/UvIslandProbe`.
