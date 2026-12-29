# 荒原军械（Wasteland Firearms）

[English](README.md) | [简体中文](README_ZH.md)

**版本 1.0.2** · 适用于 **Rain World v1.11.8（Remix）** · [更新日志](CHANGELOG.md)

荒原军械是《雨世界》的武器与生存玩法模组。它把三把原创像素热武器交到你手里，强化疾跑、
瞄准与移动手感，加入三格血量缓冲和对废土主要危害的反制，并让高空云海成为可以熬过长夜、
迎来新一天日出的地方。

模组不会替换原版的成长流程。枪械需要从击杀掉落中补充弹药；生存层仍然会惩罚失误，但也会
给出判断危险和反制的工具。枪械美术与特效均为本项目原创，全部音效均采用 CC0 录音。

## 1.0.2 更新内容

- **观望者（The Watcher）DLC 输入修复**：键鼠接管现在完整透传原版 `InputPackage.spec` 及全部
  DLC 字段，隐身等能力恢复正常。默认近战键由 `C` 调整为 `F`（副键 `F3`），避让原版 `C` 键；
  按键页新增可自定义的特殊键槽位。
- **正常模式 / 一键开关武器**：随时按 `F6`（或在 Remix 战斗页开关）在当前会话关闭武器系统：
  隐藏枪身与准星、恢复系统光标，屏蔽开火、换弹、近战、武器轮盘与 360° 投掷重定向；血条缓冲、
  医疗包与移动增强继续正常工作。
- **Remix 六大板块总开关**：移动、战斗与掉落、生存与调试、Controls、Config、HUD & Sunrise
  各页顶部新增本板块总开关，分别控制键入接管、移动与冲刺增强、武器系统、三格血量缓冲、全生态
  危害反制与高空云海日出。
- **F7 调试面板重构**：改为雨世界原版同款白色像素边框风格，补给按钮拆分为独立的「加弹药」与
  「加血包」。
- **升级提示**：旧版 `rw_tuning.json` 会保留旧按键。若近战仍在 `C` 键并与观望者冲突，可在按键页
  改键或重置配置。

## 核心内容

- **三把原创像素热武器**：手枪、泵动霰弹枪与步枪。每把枪都有一张精细的静态枪图，以及可动的
  套筒、护木或枪机；开火与换弹都有清楚的机械节奏。枪图按《雨世界》的世界像素观感缩放，边缘
  保持锐利。
- **360° 鼠标瞄准与投掷**：准星、枪械剪影和瞄准方向联动，可向任意方向瞄准；投掷长矛等物体时
  会在贴近水平轴的位置做轻微吸附，以保留原版的插墙手感。
- **疾跑与移动手感优化**：按住疾跑键进入第二档速度，拥有独立的冲刺跳、更跟手的加速，以及对
  台阶、杆子和攀爬的辅助。跳跃干脆，不会轻飘。
- **三格血量缓冲与危害反制**：只要还有多余血量，致命伤害可被缓冲到下一格。反制覆盖拟态杆、
  虫草、水蛭、蜈蚣电击、伏击抓取、腐化物与坠坑等危害；被秃鹫王鱼叉钉住时还能防止巢穴拖拽，
  并用开火、近战或连按挣扎键脱困。
- **近战与割肉**：短按近战键即可零弹药挥砍；站在可食用尸体旁按住同一个键可以割取食物。近战
  还能清理水蛭、斩断部分植物。
- **正常模式**：按 `F6`（或战斗页开关）可在当前会话关闭武器系统：无枪身、无准星、恢复系统光标，
  并屏蔽开火/换弹/近战/轮盘/360° 投掷重定向，同时保留血条缓冲、医疗包与移动增强。
- **高空云海日出与雨循环重置**：在高空/屋顶房间熬过完整长夜后，会进入一段四阶段的云海日出。
  自动日出完成时恢复血量并真正开始新的雨循环；调试面板中也可以安全预览整段演出。
- **六页 Remix 图形化配置**：移动、战斗与掉落、生存与调试、Controls（改键）、Config（配置）与
  HUD & Sunrise。各页顶部都有本板块总开关，Controls 页还提供观望者特殊键槽位。你可以调数值、
  可视化改键，并在 Config 页做本地备份/导入、剪贴板分享码、恢复升级前备份以及二次确认的恢复默认。
- **中英双语自动切换**：HUD、武器轮盘、背包、提示、调试面板与 Remix 页面会跟随游戏语言自动切换。
  也可以在 `hud.language` 或 Config 页强制选择 English / 简体中文。

## 默认键位速查

下表是标准键盘方案。**Remix → Controls** 页为它提供的每一项模组战斗、生存与便利动作都设有
可点击的键位框——开火、换弹、抓取/进食、近战、治疗、武器轮盘、投掷、疾跑、地图、背包、F6
武器开关、可选的观望者特殊键与调试面板——并在可用时提供备用键位。鼠标键也可以绑定：先点一下键位框，把鼠标停在该框上，再按目标鼠标键；
鼠标侧键（Mouse3 / Mouse4 / Mouse5）同样可用。移动与跳跃保留原版的 W/A/S/D、方向键与 Space
默认键位；移动键可在 `rw_tuning.json` 中修改。

| 动作 | 默认键位 |
|---|---|
| 移动 | `W` `A` `S` `D`（方向键同样可用） |
| 跳跃 | `Space` |
| 疾跑 / 冲刺跳 | `Left Shift` |
| 开火 | `Mouse 0`（鼠标左键） |
| 换弹 | `R` / `Mouse 1`（鼠标右键） |
| 直接切枪 | `1` 手枪 · `2` 霰弹枪 · `3` 步枪 |
| 武器轮盘 | `G`（点按切换下一把，长按打开轮盘）/ `F2` |
| 近战 | `F` / `F3`——短按挥砍，长按割肉 |
| 开关武器 / 正常模式 | `F6` |
| 使用医疗包 | `V` / `H` |
| 抓取 / 进食 | `E` / `Right Ctrl` |
| 投掷 | `Q` |
| 地图 | `Tab` / `Mouse 2`（鼠标中键） |
| 背包 | `B` / `Right Alt` |
| 调试刷物面板 | `F7` |
| 从磁盘重载配置 | `F8` |
| 观望者特殊键（可选） | 默认 `None`，可在 Controls 页指定 |

Controls 页顶部的 **Standard Keyboard** 与 **G502 + Standard** 可按需填入预设。两个预设都会把
近战设为 `F` / `F3`、武器开关设为 `F6`、特殊键设为 `None`。预设只是填入，仍需点击 **应用** 才会
写入。`Esc` 可以清空一个键位绑定。

## 安装

需要标准《雨世界》模组环境：**Rain World v1.11.8**、**BepInEx 5** 与
**HOOKS-Assembly-CSharp**。这些组件通常已随启用了 Remix 的《雨世界》安装存在。

### Steam 创意工坊

1. 在创意工坊订阅 **Wasteland Firearms**。
2. 启动《雨世界》，打开 **Remix（拓展）**，启用本模组；如提示需要重启，请重启游戏。
3. 如果模组没有出现，请确认 BepInEx 与 HOOKS 已正确安装，且游戏版本为 v1.11.8。

### 从 GitHub Release 手动安装

> **公开的 GitHub 仓库仅提供源码**，不包含编译好的 `.dll`。普通玩家请直接从
> [GitHub Releases 页面](https://github.com/KateUza/WastelandFirearms/releases) 下载
> `WastelandFirearms_v1.0.2.zip`（内含已编译的 `WastelandFirearms.dll`）。

1. 从 [GitHub Releases 页面](https://github.com/KateUza/WastelandFirearms/releases) 下载
   `WastelandFirearms_v1.0.2.zip`。
2. 解压。压缩包内只有一个顶层文件夹 `wasteland_firearms\`。
3. 将它复制到：

   ```text
   <Rain World>\RainWorld_Data\StreamingAssets\mods\
   ```

   正确结果是
   `<Rain World>\RainWorld_Data\StreamingAssets\mods\wasteland_firearms\modinfo.json`。
4. 启动游戏，在 Remix 中启用 **Wasteland Firearms**，如提示需要重启则重启。

不要只复制 DLL。模组还需要 `text\`、`thumbnail.png` 与 `plugins\assets\` 等目录。

### 升级不覆盖你的配置

你的个人设置保存在模组目录之外：

```text
<Rain World>\BepInEx\config\wasteland_firearms\rw_tuning.json
```

Steam 创意工坊更新或手动重装只会替换模组包，不会覆盖这份文件。新版本只会补齐缺失的新字段，
保留你已修改的值。游戏内按 `F8` 可重新读取；Remix 的 **Config** 页可以导出/导入本地备份、复制
与导入分享码。模组包内另附一份干净参考模板 `plugins\rw_tuning.default.json`。

> **从 1.0.1 或更早版本升级：** 既有按键会保留。1.0.2 的默认近战键为 `F`（副键 `F3`）。若近战
> 仍在 `C` 键并与观望者的原版特殊输入冲突，请在 Controls 页改键或重置配置。

### 卸载

- 创意工坊：在 Steam 取消订阅，或在 Remix 中禁用本模组。
- 手动安装：删除 `StreamingAssets\mods\wasteland_firearms\`。
- 可选：删除 `BepInEx\config\wasteland_firearms\`，一并清除个人设置。

本模组不会改写游戏原版的 `Assembly-CSharp.dll` 或 `HOOKS-Assembly-CSharp.dll`。

## 从源码编译

公开仓库的 `src\` 是完整模组源码，`mod\` 是模组模板目录（含 modinfo、封面、版权清单、字符串、
参考配置与 9 张 PNG + 9 个 WAV 资产）。仓库仅提供源码，不包含任何编译产物 `.dll`；可直接安装的
成品请从 Releases 下载。自行编译需要 .NET SDK（项目目标框架为 .NET Framework 4.8，并通过
`Microsoft.NETFramework.ReferenceAssemblies` 包提供引用程序集），以及已安装 BepInEx 与 HOOKS 的
《雨世界》。

项目按以下顺序查找游戏目录：

1. `RAINWORLD_DIR` 环境变量；
2. `src\Directory.Build.props.user`；
3. 没有内置后备路径——两处都未设置时，构建会以明确的错误停止。

复制示例文件并修改路径：

```powershell
Copy-Item src\Directory.Build.props.example src\Directory.Build.props.user
notepad src\Directory.Build.props.user
```

或为当前终端设置环境变量：

```powershell
$env:RAINWORLD_DIR = "C:\Program Files (x86)\Steam\steamapps\common\Rain World"
dotnet build src\WastelandFirearms.csproj -c Release
```

首次构建会还原 NuGet 包。编译出的 `WastelandFirearms.dll` 位于项目的 Release 输出目录。
如需自行组装安装包，请新建 `mod\plugins\` 并把 DLL 复制为 `mod\plugins\WastelandFirearms.dll`；
`mod\` 其余模板文件已就绪。
未放入 DLL 前该模板不能直接加载到 Remix。普通游玩请使用 Release ZIP。

## 致谢与许可

- **代码与文档**：MIT 许可证，详见 [LICENSE](LICENSE)。
- **音效**：9 条 Freesound CC0 1.0 录音；作者、原始页面与 SHA-256 逐项列在
  [ASSETS_CREDITS.md](ASSETS_CREDITS.md)。
- **枪械像素图**：本项目原创作品。`plugins\assets\` 中的 9 张 PNG 并非从其他游戏提取、描摹或改色。
- **《雨世界》**：Videocult 的作品。本模组为非官方同人模组，与 Videocult 无关联，也未获其背书。
  BepInEx 与 HOOKS 归各自作者所有。

源码、问题反馈与发布下载：<https://github.com/KateUza/WastelandFirearms>
