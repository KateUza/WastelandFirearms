# Wasteland Firearms

[English](README.md) | [简体中文](README_ZH.md)

**Version 1.0.2** · for **Rain World v1.11.8 (Remix)** · [Changelog](CHANGELOG.md)

Wasteland Firearms is a weapon and survival overhaul for Rain World. It puts three original
pixel firearms in your hands, tightens movement and aiming, adds a three-pip health buffer with
counterplay against the wasteland's worst hazards, and turns the high-altitude cloud sea into a
place where you can wait out the night and earn a new dawn.

The mod is designed to sit alongside vanilla progression, not replace it. Guns need ammunition
that comes from loot drops; the survival layer still punishes mistakes, but gives you tools to
read danger and react. All weapon art and effects are original project work, and every sound
effect is a CC0 recording.

## What's new in 1.0.2

- **The Watcher DLC input fix** — keyboard and mouse takeover now passes the complete vanilla
  `InputPackage.spec` and all DLC fields through, so Watcher stealth and other abilities keep
  working. The default melee key moves from `C` to `F` (alternate `F3`) to leave vanilla `C`
  free, and the Controls tab adds optional custom Special Key slots.
- **Normal mode / one-key weapon toggle** — press `F6` at any time (or use the switch on the
  Remix Combat tab) to turn the weapon system off for the current session. The gun sprite and
  crosshair disappear, the system cursor returns, and fire, reload, melee, weapon-wheel and
  360-degree throw redirection are blocked. The health buffer, medkits and movement upgrades
  keep working.
- **Six Remix master switches** — every Remix page now opens with a switch for its whole
  section: keyboard and mouse input takeover (off restores vanilla two-handed keyboard or
  gamepad play), movement and sprint upgrades, the weapon system, the three-pip health buffer,
  ecosystem hazard counterplay, and high-altitude sunrise.
- **F7 debug panel restyle** — the debug panel follows Rain World's white pixel-frame style,
  and its supply button is split into separate **Add Ammo** and **Add Medkit** buttons.
- **Upgrade note** — an existing `rw_tuning.json` keeps its old keys. If melee is still on `C`
  and conflicts with The Watcher, rebind it on the Controls tab or reset the configuration.

## Features

- **Three original pixel firearms** — a pistol, a pump shotgun and a rifle. Each has a detailed
  static sprite plus a moving slide, pump or bolt, so every shot and reload has a readable
  mechanical beat. The guns scale cleanly to the game's world-pixel look.
- **360-degree mouse aiming and throwing** — aim at any angle, with a crosshair, an on-screen
  weapon silhouette and a subtle horizontal snap for vanilla-style spear throws.
- **Sprint and movement polish** — hold sprint for a real second tier of speed, with a dedicated
  sprint-jump, snappier acceleration and better ledge, pole and climb handling. Jumping is crisp
  without feeling weightless.
- **A three-pip health buffer and hazard counterplay** — lethal damage can be buffered down to the
  next pip while you still have health to spend. Counterplay covers pole plants, worm grass,
  leeches, centipede shocks, ambush grabs, corruption and pit falls, with anti-drag protection for
  king vulture harpoons and the ability to break out with a shot or a struggle.
- **Melee and corpse carving** — a quick melee swing costs no ammunition; press and hold the same
  key next to an edible corpse to carve it into food. Melee also clears leeches and cuts through
  some vegetation.
- **Normal mode** — `F6` (or the Combat tab switch) disables the weapon system for the session:
  no gun, no crosshair, normal cursor, and no fire / reload / melee / weapon-wheel / 360-degree
  throw redirection, while the health buffer, medkits and movement upgrades stay active.
- **High-altitude sunrise and rain-cycle reset** — a full night in an above-clouds or rooftop room
  leads into a slow, four-phase sunrise over the cloud sea. Finishing an automatic sunrise restores
  health and begins a fresh rain cycle. A preview button lets you watch the sequence safely.
- **Six-tab Remix configuration** — Movement, Combat & Loot, Survival & Debug, Controls, Config
  and HUD & Sunrise. Each tab starts with a master switch for its whole section, and the Controls
  tab adds an optional custom Special Key for The Watcher. Tune values, rebind actions, read and
  write settings, and use the Config tab for local backup/import, clipboard share codes,
  pre-upgrade restore and a confirmed reset to defaults.
- **English / Simplified Chinese** — HUD, weapon wheel, inventory, toasts, debug panel and the
  Remix pages switch automatically with the game language. Use `hud.language` or the Config tab to
  force English or Chinese.

## Default controls

The standard keyboard layout is shown below. The **Remix → Controls** tab gives every
mod-specific combat, survival and utility action it exposes its own clickable key field — fire,
reload, grab/eat, melee, heal, weapon wheel, throw, sprint, map, inventory, the F6 weapon toggle,
the optional Watcher Special Key and the debug panel — including alternate bindings where
available. Mouse bindings are supported: click a field, hover it, then press the mouse button you
want. Side buttons (Mouse3 / Mouse4 / Mouse5) work the same way. Movement and jump keep the
vanilla W/A/S/D, arrow-key and Space defaults; movement keys can be changed in `rw_tuning.json`
if you need to.

| Action | Default keys |
|---|---|
| Move | `W` `A` `S` `D` (arrow keys also work) |
| Jump | `Space` |
| Sprint / sprint jump | `Left Shift` |
| Fire | `Mouse 0` (left button) |
| Reload | `R` / `Mouse 1` (right button) |
| Direct weapon select | `1` pistol · `2` shotgun · `3` rifle |
| Weapon wheel | `G` (tap to cycle, hold to open the wheel) / `F2` |
| Melee | `F` / `F3` — tap to swing, hold to carve |
| Toggle weapons / normal mode | `F6` |
| Use medkit | `V` / `H` |
| Grab / eat | `E` / `Right Ctrl` |
| Throw | `Q` |
| Map | `Tab` / `Mouse 2` (middle button) |
| Inventory | `B` / `Right Alt` |
| Debug spawner panel | `F7` |
| Reload configuration from disk | `F8` |
| Watcher Special Key (optional) | `None` by default — assign one in Controls |

Inside the Controls tab, **Standard Keyboard** and **G502 + Standard** fill the default presets.
Both presets set melee to `F` / `F3`, the weapon toggle to `F6` and the Special Key to `None`.
Presets only stage values; click **Apply** to write them. `Esc` clears a binding.

## Installation

A standard Rain World modding setup is required: **Rain World v1.11.8** with **BepInEx 5** and
**HOOKS-Assembly-CSharp**. These normally come with a Remix-enabled Rain World installation.

### Steam Workshop

1. Subscribe to **Wasteland Firearms** on the Steam Workshop.
2. Launch Rain World, open **Remix**, enable the mod, then restart if prompted.
3. If the mod does not appear, verify that BepInEx and HOOKS are installed and that the game is
   the v1.11.8 branch.

### Manual install from a GitHub Release

> **The GitHub repository is source-only.** It does not contain compiled `.dll` files. For a
> ready-to-install package (including the compiled `WastelandFirearms.dll`), download
> `WastelandFirearms_v1.0.2.zip` from the
> [GitHub Releases page](https://github.com/KateUza/WastelandFirearms/releases).

1. Download `WastelandFirearms_v1.0.2.zip` from the
   [GitHub Releases page](https://github.com/KateUza/WastelandFirearms/releases).
2. Extract the archive. It contains a single top-level `wasteland_firearms\` folder.
3. Copy that folder into:

   ```text
   <Rain World>\RainWorld_Data\StreamingAssets\mods\
   ```

   The result should be `<Rain World>\RainWorld_Data\StreamingAssets\mods\wasteland_firearms\modinfo.json`.
4. Start Rain World, enable **Wasteland Firearms** in Remix, and restart if prompted.

Do not copy only the DLL. The mod needs its `text\`, `thumbnail.png` and `plugins\assets\` folders.

### Your settings survive upgrades

Your own values live outside the mod folder:

```text
<Rain World>\BepInEx\config\wasteland_firearms\rw_tuning.json
```

Steam Workshop updates and manual reinstallations replace the mod package but never overwrite this
file. New versions backfill only newly added fields; existing values are kept. Press `F8` in game to
reload it, or use the Remix **Config** tab to export/import a backup or copy a share code. The
package ships a clean reference template at `plugins\rw_tuning.default.json`.

> **Upgrading from 1.0.1 or earlier:** your existing keys are preserved. In 1.0.2 the new default
> melee key is `F` (`F3` alternate). If your melee is still on `C` and conflicts with The Watcher's
> vanilla special input, rebind melee on the Controls tab or reset the configuration.

### Uninstall

- Workshop: unsubscribe from the item in Steam, or disable it in Remix.
- Manual: delete `StreamingAssets\mods\wasteland_firearms\`.
- Optional: delete `BepInEx\config\wasteland_firearms\` to remove your saved settings.

The mod never writes the game's original `Assembly-CSharp.dll` or `HOOKS-Assembly-CSharp.dll`.

## Build from source

The public repository contains the full mod source in `src\` and a template mod folder in `mod\`
(modinfo, cover, credits, strings, reference tuning and the nine PNG + nine WAV assets). The
repository is source-only and does not contain any compiled `.dll`; ready-to-install builds are
attached to Releases. To build it yourself you need the .NET SDK (the project targets .NET
Framework 4.8 and uses the `Microsoft.NETFramework.ReferenceAssemblies` package) and a Rain World
installation with BepInEx and HOOKS.

The project finds the game in this order:

1. the `RAINWORLD_DIR` environment variable;
2. `src\Directory.Build.props.user`;
3. no built-in fallback — the build stops with a clear error if neither is set.

Copy the example and edit the path:

```powershell
Copy-Item src\Directory.Build.props.example src\Directory.Build.props.user
notepad src\Directory.Build.props.user
```

Or set the environment variable for the current shell:

```powershell
$env:RAINWORLD_DIR = "C:\Program Files (x86)\Steam\steamapps\common\Rain World"
dotnet build src\WastelandFirearms.csproj -c Release
```

The first build restores NuGet packages. The compiled `WastelandFirearms.dll` is written to the
project's Release output folder.
To assemble your own package, create `mod\plugins\` and copy the DLL to
`mod\plugins\WastelandFirearms.dll`; the rest of the `mod\` template is already in place. The
template is not loadable until that DLL is added. For normal play, use the Release ZIP.

## Credits and licenses

- **Code and documentation:** MIT License. See [LICENSE](LICENSE).
- **Sound effects:** nine CC0 1.0 recordings from Freesound, with authors, source pages and
  SHA-256 hashes listed in [ASSETS_CREDITS.md](ASSETS_CREDITS.md).
- **Weapon pixel art:** original project artwork. The nine PNGs in `plugins\assets\` are not
  extracted, traced or recoloured from any other game.
- **Rain World:** a game by Videocult. This is an unofficial fan mod and is not affiliated with or
  endorsed by Videocult. BepInEx and HOOKS belong to their respective authors.

Source, issues and release downloads: <https://github.com/KateUza/WastelandFirearms>
