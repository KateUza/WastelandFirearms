# Asset Credits / 资产版权与来源清单

- Mod / 模组版本：**Wasteland Firearms 1.0.0**
- Scope / 范围：9 weapon sound effects (WAV) + 9 weapon pixel sprites (PNG).
- This file is the single attribution list for the shipped assets. It is copied next to `modinfo.json` in both installers and is safe to reuse in the open-source repository / Steam Workshop description.
- 本文件是随附资产的统一版权清单；两个安装包都会把它复制到 `modinfo.json` 旁，可直接用于开源仓库与创意工坊说明。

## 1. Sound effects / 音效（全部 CC0 1.0）

All nine WAV files are sourced from Freesound and released under **CC0 1.0 Universal (Public Domain Dedication)**. CC0 places the recordings in the public domain; no attribution is legally required, but we credit every author here.

9 个 WAV 全部来自 Freesound，均采用 **CC0 1.0 Universal（公有领域贡献）** 许可；本表逐项保留作者、原始页面与许可链接。

| Final WAV / 最终文件 | Freesound ID | Original title / 原始标题 | Author / 作者 | Source page / 原站链接 | License / 协议 | DSP applied / 是否 DSP | Final SHA-256 |
|---|---:|---|---|---|---|---|---|
| `pistol_shoot.wav` | 574818 | Gunshot.ogg | Wenpire | https://freesound.org/people/Wenpire/sounds/574818/ | [CC0 1.0](https://creativecommons.org/publicdomain/zero/1.0/) | No (master only) | `9D783F516499B217F8AF3E2130A9EB3259A4D3C9ED3D2450CE3418DD1DF40831` |
| `rifle_shoot.wav` | 855842 | An AK-47 being shot // has distinctive metallic kalashnikov-esque report // punchy sounding | serøutōnin--deprivəd | https://freesound.org/people/ser%C3%B8ut%C5%8Dnin--depriv%C9%99d/sounds/855842/ | [CC0 1.0](https://creativecommons.org/publicdomain/zero/1.0/) | No (master only) | `2962F089E3A5EABD5BA72FAEA86776D1D1D3F73BBD6EC2E7B0EACF1975AA3A9F` |
| `shotgun_shoot.wav` | 318973 | Shotgun - Fire.wav | AbuNijmeh | https://freesound.org/people/AbuNijmeh/sounds/318973/ | [CC0 1.0](https://creativecommons.org/publicdomain/zero/1.0/) | Yes — clean 45 Hz HPF master (see below) | `32027BF5931D8DEEDDE87D82A9559AA631A1507246890851986015DBC97CED8C` |
| `pistol_reload.wav` | 405538 | Pistol Cock.wav | nebulasnails | https://freesound.org/people/nebulasnails/sounds/405538/ | [CC0 1.0](https://creativecommons.org/publicdomain/zero/1.0/) | No (master only) | `DEDAD6EB0377B643700EE7EB3D089CFAE0F082F5CA91E450C3A7947E10C8A98D` |
| `rifle_reload.wav` | 628640 | Bug-a-salt reload - Plastic Shotgun | el_boss | https://freesound.org/people/el_boss/sounds/628640/ | [CC0 1.0](https://creativecommons.org/publicdomain/zero/1.0/) | No (master only) | `C8EB5921C2690BD5795E600CED65139ADA7E999B615B89CB824A1EC3445164CC` |
| `shotgun_reload_open.wav` | 449612 | SXP_SHOTGUN_RACK_03 | dasBUTCHER84 | https://freesound.org/people/dasBUTCHER84/sounds/449612/ | [CC0 1.0](https://creativecommons.org/publicdomain/zero/1.0/) | No (master only) | `A60DAD81AAFE5DEF7F963CC091F9CB87BD7EC84969D699B57CC35647B0E52479` |
| `shotgun_reload_insert.wav` | 379976 | Inserting Shell.wav | morganpurkis | https://freesound.org/people/morganpurkis/sounds/379976/ | [CC0 1.0](https://creativecommons.org/publicdomain/zero/1.0/) | No (master only) | `D5BFD0CEFBDDF1E27C6F59F91DFE4167FB9CC47EB06252FC5358DDCF10C5CC18` |
| `shotgun_reload_close.wav` | 449612 | SXP_SHOTGUN_RACK_03 | dasBUTCHER84 | https://freesound.org/people/dasBUTCHER84/sounds/449612/ | [CC0 1.0](https://creativecommons.org/publicdomain/zero/1.0/) | No (master only) | `A60DAD81AAFE5DEF7F963CC091F9CB87BD7EC84969D699B57CC35647B0E52479` |
| `clip_empty.wav` | 379985 | Running Dry.wav | morganpurkis | https://freesound.org/people/morganpurkis/sounds/379985/ | [CC0 1.0](https://creativecommons.org/publicdomain/zero/1.0/) | No (master only) | `0DB92392A7D72E93BB463BDE53E86BF980846BBA9D10A6EA1FEAE159866A5153` |

### Processing notes / 处理说明

- **Master only / 仅母带处理**：the eight non-DSP slots are trimmed at silence (≤ −50 dBFS), edge-faded (shots: 3 ms in / 20 ms out; reload + empty: 15 ms out) and peak-normalized (shots −1.5 dBFS, mechanical −3.0 dBFS, 44.1 kHz / 16-bit PCM, zero clipped samples). This is level/cleanup mastering, not a creative DSP remix.
- **`shotgun_shoot.wav` clean master / 霰弹枪干净母带**：the 1.0.0 master replaces the older #523091 recipe with CC0 #318973. Chain: 45 Hz HPF + Attack trim + −3.0 dBFS peak normalize (2 × `highpass=f=45:poles=2` = 24 dB/oct, trimming the slow onset to Attack ≤ 8 ms with a 2 ms de-click fade-in, trimming the tail at the 50 ms trailing-RMS −60 dBFS point with a 50 ms fade to silence, then peak-normalizing to −3.0 dBFS). No 80–180 Hz body gain, no `tanh` saturation, no reverb, no synthetic thump/gate; zero clipped samples. 45 Hz 高通（两级 2 阶 = 24 dB/oct）彻底滤除 5–25 Hz 次声与直流漂移，Attack 裁切后加 2 ms 防爆音起振斜坡，末 50 ms 淡出至低于 −60 dBFS，Peak 严格归一化至 −3.0 dBFS。
- **Source files / 源档**：the nine masters were produced from the Freesound high-quality previews (`previews/<id>.mp3`, reported as `hq_preview`). The production pipeline prefers `originals/<id>.*` when available.
- `shotgun_reload_open.wav` and `shotgun_reload_close.wav` intentionally share Freesound #449612 (user-locked; identical final bytes). `shotgun_reload_insert.wav` is a different recording (#379976), and `clip_empty.wav` (#379985) is independent as well.
- Rebuild tooling / 构建工具：maintained by the project maintainers; the hashes above are the authoritative record of the shipped assets.

## 2. Weapon pixel art / 枪械像素图（本项目原创）

All nine weapon PNG files are **original project artwork**, generated deterministically by the project's weapon-sprite generator (ASCII pixel maps + fixed cold-steel / worn-wood palette, binary alpha 0/255). They are **not** extracted, traced or recoloured from any commercial game.

以下 9 张枪械 PNG 均为本项目原创像素作品，由项目自带的枪械像素生成器以 ASCII 像素图与固定冷钢/旧木色板确定性生成，Alpha 仅为 0/255；不属于任何第三方商业游戏素材。

| PNG | Canvas / 画布 | Role / 用途 |
|---|---|---|
| `pistol_body.png` | 24×12 | 手枪固定枪身 + 握把 |
| `pistol_slide.png` | 24×12 | 手枪滑动套筒 |
| `pistol.png` | 24×12 | 手枪静态合成图 / HUD |
| `shotgun_body.png` | 36×12 | 霰弹枪枪托 + 机匣 + 枪管 |
| `shotgun_pump.png` | 36×12 | 霰弹枪滑动护木 |
| `shotgun.png` | 36×12 | 霰弹枪静态合成图 / HUD |
| `rifle_body.png` | 40×14 | 步枪骨架枪托 + 机匣 + 弹匣 + 枪管 |
| `rifle_bolt.png` | 40×14 | 步枪枪机 + 拉柄 |
| `rifle.png` | 40×14 | 步枪静态合成图 / HUD |

**Original-work statement / 原创声明**：All nine weapon PNGs are original works of this project. The mod package no longer contains any third-party commercial game assets; the previous commercial-game sound effects have been fully replaced by the CC0 recordings listed in section 1.

**原创声明**：全部 9 张枪械像素 PNG 均为本项目原创作品；模组内已不含任何第三方商业游戏资产，原有商业游戏音频已全部替换为第 1 节列出的 CC0 录音。
