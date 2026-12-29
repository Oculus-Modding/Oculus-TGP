# MFD TGP — reference footage and FLIR calibration plan

This document covers the reference corpus for calibrating the FLIR look. **No real-world footage is bundled or displayed by the mod.** The live TGP image is rendered from the game scene; reference clips are only for offline study and colour/tone/noise/HUD comparison.

## Source rules

- Government / military public-affairs material only. Check each item's licence/restriction field and credit line before downloading or reusing anything.
- Prefer training-range, test-event and historical public-affairs releases over current operational footage.
- Do not use leaked documents, classified material, export-controlled technical manuals, or copyrighted third-party gameplay footage.
- Manufacturer press imagery (Lockheed Martin Sniper, Northrop Grumman LITENING, Raytheon ATFLIR) is copyrighted: reference links only unless written permission is obtained.
- Do not ship any reference frame or clip in the mod package. If a public-domain clip is ever added to a menu or boot screen, record its licence proof and attribution first.

## Databases and source types

| Source | URL | What to collect | Notes |
| --- | --- | --- | --- |
| Defense Visual Information Distribution Service (DVIDS) | https://www.dvidshub.net/ | Targeting-pod sensor videos, FLIR/electro-optical clips, still frames, pod handling footage | Search `targeting pod`, `FLIR`, `Sniper pod`, `LITENING`, `ATFLIR`, `MTS`, `electro-optical`, `thermal`. Verify each asset's restrictions/public-domain field and credit. |
| U.S. Navy / NAVAIR / NAVIDS | https://www.navair.navy.mil/ and https://www.navy.mil/ | ATFLIR / LITENING context, fact sheets, public sensor imagery | Some pages are behind CDN bot protection; collect manually in a browser. |
| U.S. Air Force / AF.mil | https://www.af.mil/ | Sniper ATP public fact sheets and pod imagery | Same item-by-item licence checks. |
| DOT&E annual reports | https://www.dote.osd.mil/ | F-35 EOTS and targeting-sensor test/evaluation context | Capability context, not an imagery source. |
| GAO reports | https://www.gao.gov/ | F-35 sensor/targeting pod programme history and test issues | Public reports only. |
| DTIC | https://discover.dtic.mil/ | FLIR target acquisition, thermal contrast, display human factors, sensor performance | Public-release / unlimited distribution reports only. |
| Congressional Research Service | https://www.congress.gov/crs-products | F-35 programme and sensor-fusion overviews | Context only. |
| NARA / Wikimedia Commons US-government works | https://www.archives.gov/ and https://commons.wikimedia.org/ | Public-domain stills with explicit US-government PD tags | Check the item tag, not just the source site. |

Automated fetching from this development environment was blocked by CDN/anti-bot responses for several .mil/.gov sites; the corpus must be collected manually through a normal browser and logged item by item.

## Per-clip manifest fields

Store one line per clip/frame in `manifest.json` or `SOURCES.csv` outside the mod package:

- `id`, `source_url`, `title`, `date`, `service_or_author`, `credit_line`
- `licence` / `restrictions` as shown on the source page, plus screenshot/PDF of the terms if reusable
- `platform`, `pod_type` (only if stated), `sensor_mode` (WHOT/BHOT/TV), `zoom_or_fov` (if shown)
- `time_of_day`, `weather_or_haze`, `terrain` (land/water/desert/snow/urban)
- `frame_timestamps` used for stills, `sha256` of downloaded file, local path
- `observations`: polarity, sky tone, ground contrast, hot-source behaviour, noise, HUD style

## Calibration checklist

Compare in-game captures against selected reference frames for:

1. **Polarity** — WHOT cold sky is black, hot exhaust/flares are white; BHOT is the exact signal inversion with HUD unaffected.
2. **Auto exposure / manual EV** — ground does not wash out when sky fills most of the frame; manual EV and contrast trim can deliberately clip cold/hot ends.
3. **Scene contrast** — day, dusk and night ground/water/building separation; snow/desert/water cases.
4. **Heat signatures** — engine nozzle and exhaust are hottest; fuselage/hull warm but lower contrast; flares/explosions saturate; moving ground vehicles warm; buildings do not glow.
5. **Tone and texture** — black level, highlight roll-off, halation/softness, noise grain, scanline subtlety; avoid a clean green-tinted "night vision" look.
6. **Optics/zoom** — wide FOV shows context; narrow FOV shows softness/pixelation without HUD scaling.
7. **HUD** — readable over both WHOT and BHOT, consistent placement, no copied proprietary symbology or logos.

The settings in `BepInEx/config/com.yaeger.mfdtgp.cfg` under `3. FLIR` and `4. Thermals` are the tuning surface for these checks.

## Implementation reference

The linear FLIR metering, auto-exposure EV solver, cloud-shadow cookie ground cooling, `RG16` thermal body mask and exhaust/missile plume components are adapted from the Oculus Optical System source archive (`OculusOpticalSystem.01-source.zip`, authors Komi and Fujin). Only code logic is adapted; no fonts, textures, footage or other third-party assets are copied into this mod.
