# Changelog / 更新日志

All notable public releases of Wasteland Firearms are documented here. Each entry is bilingual.
荒原军械的公开版本更新记录如下，每条均提供中英双语说明。

## v1.0.2 — 2026-12-30

### Bug fixes / 问题修复

- **The Watcher DLC input passthrough / 观望者 DLC 输入透传** — The keyboard and mouse takeover previously swallowed The Watcher's special input (`InputPackage.spec`), so stealth and other DLC abilities could stop working. The mod now preserves the complete vanilla `InputPackage.spec` and all DLC fields. The default melee key moves from `C` to `F` (alternate `F3`) to leave vanilla `C` free, and the Controls tab gains optional custom Special Key slots.
  键鼠接管此前会吞掉观望者（The Watcher）DLC 的特殊键输入，导致隐身等能力失效。现已完整透传原版 `InputPackage.spec` 及全部 DLC 字段；默认近战键由 `C` 调整为 `F`（副键 `F3`）以避让原版 `C` 键，并在按键页新增可自定义的特殊键槽位。

### New features / 新增内容

- **Normal mode / one-key weapon toggle / 正常模式与一键开关武器** — Press `F6` at any time (or use the switch on the Remix Combat tab) to toggle the weapon system for the current session. With weapons off, the gun sprite and crosshair are hidden, the system cursor is restored, and fire, reload, melee, weapon-wheel input and 360-degree throw redirection are blocked. The three-pip health buffer, medkits and movement upgrades keep working normally.
  游戏内默认按 `F6` 随时切换（也可在 Remix 战斗页开关）：关闭武器后隐藏枪身与准星、恢复系统光标、屏蔽开火/换弹/近战/轮盘/360° 投掷重定向，同时保留血条缓冲、医疗包与移动增强正常运行。

- **Six Remix master switches / Remix 六大板块总开关** — Every Remix page now starts with a master switch: keyboard and mouse input takeover (turn it off to restore vanilla two-handed keyboard or gamepad controls, which helps with Spearmaster / Watcher left-hand workload), movement and sprint upgrades, the weapon system, the three-pip health buffer, ecosystem hazard counterplay, and high-altitude sunrise.
  Remix 各页顶部开放六大板块独立总开关：接管键鼠输入（关掉即可恢复原版双手键盘或手柄操作，缓解炸猫/观望者左手操作负担）、移动与冲刺增强、武器系统、三格血量缓冲、全生态危害反制、高空云海日出。

- **F7 debug panel restyle / F7 调试面板重构** — The panel now uses Rain World's own white pixel-frame style, and the supply button is split into separate **Add Ammo** and **Add Medkit** buttons.
  重构为雨世界原版同款白色像素边框风格，并将补给按钮拆分为独立的「加弹药」与「加血包」。

### Upgrade note / 升级提示

- Existing `rw_tuning.json` files keep their old key bindings after upgrading. If melee is still bound to `C` and conflicts with The Watcher, rebind it on the Controls tab or reset the configuration.
  从旧版升级的玩家：既有 `rw_tuning.json` 会保留旧按键。若近战仍在 `C` 键并导致与观望者冲突，可在按键页改键或重置配置。

## v1.0.1 — 2026-12-29

### Bug fixes / 问题修复

- **SU_A43 opening softlock lifted / 解除 SU_A43 开局软锁** — Survivor and Monk can no longer be trapped by the tutorial “super jump only” air wall after a crouch charge jump. The Remix **Movement** tab now exposes **Disable Crouch Charge Jump** (`禁用趴地蓄力跳`), and the SU_A43 air wall is lifted while the mod's movement module is active. Huge thanks to [@kamiliauhc](https://github.com/kamiliauhc) for [Issue #1](https://github.com/KateUza/WastelandFirearms/issues/1).
  求生者与僧侣开局蓄力跳后再也不会被教学关“仅允许超级跳”的空气墙卡住。Remix 的 **移动** 页新增 **Disable Crouch Charge Jump / 禁用趴地蓄力跳** 开关；模组移动模块启用时，SU_A43 开局的空气墙会自动解除。特别感谢 [@kamiliauhc](https://github.com/kamiliauhc) 提交的 [Issue #1](https://github.com/KateUza/WastelandFirearms/issues/1)。

- **Vulture / Miros Vulture grabs and healing / 秃鹫与米罗秃鹫抓握和回血** — When consecutive bites triggered the health buffer, the mod now releases every grasp immediately instead of leaving the player held, and heal input is no longer swallowed while controlled. Added Vulture stun and re-grab protection so an escape cannot chain straight back into another hold.
  米罗秃鹫／秃鹫连续啃咬触发血量缓冲时，现在会立即释放所有抓握，不再把玩家留在被控状态，回血输入也不会再被吞掉。新增秃鹫硬直与再抓保护，避免脱困后立刻被再次抓住。

- **OE_TREETOP and transition gun visuals / OE_TREETOP 与跨区枪身贴图** — Fixed the gun sprite disappearing in the tree-canopy zero-gravity zone and after cross-region teleports. Also corrected cloud-sea render-layer occlusion so foreground and canopy scenery stack in the intended order.
  修复 `OE_TREETOP` 树冠零重力区以及跨区传送后枪身贴图消失的问题，并修正云海区域的渲染层级遮挡，使前景与树冠景物按预期顺序叠放。

- **Loot recovery in narrow gaps / 窄缝掉落物回收** — Loot drops now pop out of creature-burrow entrances. After a short near-field dwell, a drop's pickup radius dynamically expands and pulls the item toward the player, recovering supplies stuck in ordinary narrow gaps and recesses.
  掉落物现在会从生物巢穴口弹出；在近场滞留片刻后，拾取半径会动态扩圈并把物品牵引向玩家，解决普通窄缝和凹槽里补给无法拾取的问题。

- **Farm Arrays worm grass camera replay / 农场阵列红虫草切镜头重播** — Switching cameras no longer replays the retract animation, and the first frame no longer flashes upright. The retract and restore state now follows the original timestamp.
  修复农场阵列红虫草在切换镜头后重播缩回动画以及首帧闪立的问题；缩回与恢复状态现在按原始时间戳推进。

- **High-mobility movement and impact tuning / 高机动角色移动与碰撞调校** — Tuned the acceleration stacking cap for Rivulet-class high-mobility characters and adjusted the terrain-collision stun threshold so fast movement no longer causes unfair stuns while keeping vanilla lethal impacts intact.
  优化溪流等高机动角色的加速叠乘上限，并调整地形碰撞眩晕阈值，在保留原版致命坠落判定的同时避免高速移动被不合理眩晕。

- **F7 light cleanup / F7 关光残光** — Turning the emissive glow off with F7 now clears the residual light in the current room immediately instead of leaving it behind until the room changes.
  修复 F7 关闭发光后，当前房间仍残留光效、必须换房间才消失的问题。

- **Dark-room muzzle lighting / 暗房枪口照明** — Raised the default dark-room muzzle dynamic-light duration to **7 ticks** and the radius scale to **1.35×**.
  上调暗房枪口动态照明的默认时长为 **7 拍**，半径倍率提升至 **1.35×**。

### Localization / 本地化

- **Simplified Chinese Remix key page / 简体中文 Remix 按键页** — Corrected the missing translation for `Debug Panel`, which now reads **调试面板**.
  补全简体中文 Remix 按键页中 `Debug Panel` 的翻译，现显示为 **调试面板**。

### Thanks / 致谢

Thanks to @kamiliauhc for reporting the SU_A43 charge-jump softlock and to everyone who tested the fixes.
感谢 @kamiliauhc 报告 SU_A43 蓄力跳软锁，也感谢所有参与验证这些修复的玩家。

## v1.0.0 — 2026-12-28

First public release: three original pixel firearms, 360-degree aiming, sprint and movement polish, a three-pip health buffer with hazard counterplay, melee and corpse carving, high-altitude sunrise, a six-tab Remix configuration, and English / Simplified Chinese localization.

首次公开发布：三把原创像素热武器、360° 瞄准、疾跑与移动优化、三格血量缓冲与危害反制、近战与割肉、高空云海日出、六页 Remix 配置，以及中英双语界面。
