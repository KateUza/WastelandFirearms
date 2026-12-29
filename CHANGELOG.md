# Changelog / 更新日志

All notable public releases of Wasteland Firearms are documented here. Each entry is bilingual.
荒原军械的公开版本更新记录如下，每条均提供中英双语说明。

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
