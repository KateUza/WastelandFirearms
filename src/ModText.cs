using System;
using System.Collections.Generic;
using System.Globalization;
using RWCustom;
using UnityEngine;

namespace AIGame2.RWProto
{
    /// <summary>
    /// release central EN/ZH text table for the whole mod.
    ///
    /// Language resolution:
    ///   hud.language = "auto" -> follow InGameTranslator.LanguageID (Chinese / TraditionalChinese)
    ///   hud.language = "en"   -> English
    ///   hud.language = "zh"   -> Simplified Chinese
    ///   any other value       -> "auto" (safe fallback, written back by HudConfig.Validate)
    ///
    /// Two independent glyph gates keep tofu out of the two different UI stacks:
    ///   * OnGUI (HudPanel / DebugSpawner): a dynamic OS CJK font loaded through
    ///     Font.CreateDynamicFontFromOSFont and verified with HasCharacter('步') &amp; HasCharacter('枪').
    ///     When no such font exists the OnGUI layer silently falls back to English.
    ///   * Remix (Menu.Remix Futile fonts): the Futile CJK atlas is only loaded when Rain World's
    ///     own language is Chinese/TraditionalChinese. Elsewhere Remix falls back to English.
    /// The configured mode itself is never changed by a missing font; only the displayed text is.
    /// </summary>
    internal static class ModText
    {
        internal const string ModeAuto = "auto";
        internal const string ModeEn = "en";
        internal const string ModeZh = "zh";

        internal static readonly string[] OnGuiCjkFontNames =
        {
            "Microsoft YaHei UI",
            "Microsoft YaHei",
            "SimHei",
            "PingFang SC",
            "Noto Sans CJK SC",
            "WenQuanYi Micro Hei"
        };

        // key -> [0] English, [1] Simplified Chinese. Both values are asserted non-empty by
        // the release self-test; the fallback chain in Pick() makes a missing key visible in
        // the log instead of rendering a blank label.
        internal static readonly Dictionary<string, string[]> Table = BuildTable();

        private static readonly HashSet<string> MissingWarned = new HashSet<string>(StringComparer.Ordinal);
        private static Font _cjkFont;
        private static bool _cjkFontChecked;
        private static bool _cjkFontUsable;
        // The standalone self-test can prove the English fallback branch without calling the
        // native Unity font API outside the game runtime. Production leaves this false.
        internal static bool SkipOsFontProbeForTests = false;

        // ------------------------------------------------------------------ language resolution

        internal static string NormalizeLanguage(string value)
        {
            if (string.IsNullOrEmpty(value)) return ModeAuto;
            string text = value.Trim().ToLowerInvariant();
            if (text == ModeEn || text == "english") return ModeEn;
            if (text == ModeZh || text == "zh-cn" || text == "zh_cn" || text == "chinese" || text == "简体中文")
            {
                return ModeZh;
            }
            return ModeAuto;
        }

        /// <summary>Pure resolver (also used by the self-test): mode + game-language flag -> Chinese?</summary>
        internal static bool ResolveIsChinese(string mode, bool gameLanguageIsChinese)
        {
            string normalized = NormalizeLanguage(mode);
            if (normalized == ModeZh) return true;
            if (normalized == ModeEn) return false;
            return gameLanguageIsChinese;
        }

        internal static bool GameLanguageIsChinese
        {
            get
            {
                try
                {
                    InGameTranslator translator = Custom.rainWorld != null ? Custom.rainWorld.inGameTranslator : null;
                    if (translator == null) return false;
                    InGameTranslator.LanguageID language = translator.currentLanguage;
                    return language == InGameTranslator.LanguageID.Chinese
                        || language == InGameTranslator.LanguageID.TraditionalChinese;
                }
                catch
                {
                    return false;
                }
            }
        }

        internal static string CurrentMode
        {
            get
            {
                RWConfig config = RWConfig.Current;
                HudConfig hud = config != null ? config.Hud : null;
                return NormalizeLanguage(hud != null ? hud.Language : ModeAuto);
            }
        }

        internal static bool IsChinese
        {
            get { return ResolveIsChinese(CurrentMode, GameLanguageIsChinese); }
        }

        /// <summary>
        /// Remix uses Futile bitmap fonts chosen by Rain World's own language. Only a Chinese
        /// game language has the CJK atlas loaded, so a forced "zh" mode on an English game
        /// still shows English in Remix (the in-game OnGUI HUD can show Chinese via the OS font).
        /// </summary>
        internal static bool RemixIsChinese
        {
            get { return IsChinese && GameLanguageIsChinese; }
        }

        // ------------------------------------------------------------------ OnGUI CJK font gate

        /// <summary>Loads + verifies the first usable OS CJK font. Safe to call every frame.</summary>
        internal static bool EnsureOnGuiFont()
        {
            if (_cjkFontChecked) return _cjkFontUsable;
            _cjkFontChecked = true;
            _cjkFontUsable = false;
            if (SkipOsFontProbeForTests)
            {
                RWProtoPlugin.WarnLog("[i18n] OS CJK font probe skipped (test path); OnGUI falls back to English");
                return false;
            }
            // The Unity Font API lives in its own method so the standalone self-test can skip
            // it (SkipOsFontProbeForTests) without JIT-resolving the native font type.
            _cjkFontUsable = ProbeOsCjkFont();
            if (!_cjkFontUsable)
            {
                RWProtoPlugin.WarnLog("[i18n] no usable OS CJK font; OnGUI text falls back to English");
            }
            return _cjkFontUsable;
        }

        private static bool ProbeOsCjkFont()
        {
            try
            {
                Font font = Font.CreateDynamicFontFromOSFont(OnGuiCjkFontNames, 16);
                if (font != null && font.HasCharacter('步') && font.HasCharacter('枪'))
                {
                    _cjkFont = font;
                    return true;
                }
            }
            catch (Exception ex)
            {
                RWProtoPlugin.WarnLog("[i18n] OnGUI CJK font load failed: " + ex.Message);
            }
            return false;
        }

        internal static bool OnGuiIsChinese
        {
            get { return IsChinese && EnsureOnGuiFont(); }
        }

        /// <summary>Dynamic OS font when Chinese OnGUI is active, otherwise null (caller restores its default).</summary>
        internal static Font OnGuiFont
        {
            get { return OnGuiIsChinese ? _cjkFont : null; }
        }

        internal static void ResetFontProbeForTests()
        {
            _cjkFont = null;
            _cjkFontChecked = false;
            _cjkFontUsable = false;
        }

        // ------------------------------------------------------------------ text selection

        internal static bool TryGetEntry(string key, out string[] pair)
        {
            pair = null;
            return !string.IsNullOrEmpty(key) && Table.TryGetValue(key, out pair) && pair != null;
        }

        internal static string Pick(string key, bool chinese)
        {
            string[] pair;
            if (!TryGetEntry(key, out pair))
            {
                if (!string.IsNullOrEmpty(key) && MissingWarned.Add(key))
                {
                    RWProtoPlugin.WarnLog("[i18n] missing text key: " + key);
                }
                return key ?? string.Empty;
            }
            string text = chinese ? pair[1] : pair[0];
            if (string.IsNullOrEmpty(text)) text = pair[0];
            if (string.IsNullOrEmpty(text)) text = key;
            return text;
        }

        /// <summary>General text (config transfer status, logs) in the resolved language.</summary>
        internal static string Get(string key)
        {
            return Pick(key, IsChinese);
        }

        /// <summary>OnGUI text with the hard CJK-font fallback to English.</summary>
        internal static string ForOnGui(string key)
        {
            return Pick(key, OnGuiIsChinese);
        }

        /// <summary>Remix text with the Futile-CJK-font fallback to English.</summary>
        internal static string ForRemix(string key)
        {
            return Pick(key, RemixIsChinese);
        }

        internal static string Format(string key, params object[] args)
        {
            return FormatPattern(Get(key), args);
        }

        internal static string ForOnGuiFormat(string key, params object[] args)
        {
            return FormatPattern(ForOnGui(key), args);
        }

        internal static string ForRemixFormat(string key, params object[] args)
        {
            return FormatPattern(ForRemix(key), args);
        }

        private static string FormatPattern(string pattern, object[] args)
        {
            if (string.IsNullOrEmpty(pattern) || args == null || args.Length == 0) return pattern ?? string.Empty;
            try
            {
                return string.Format(CultureInfo.InvariantCulture, pattern, args);
            }
            catch (FormatException)
            {
                return pattern;
            }
        }

        internal static string RemixLabel(string bindKey, string fallback)
        {
            string key = "remix.label." + bindKey;
            string[] pair;
            return TryGetEntry(key, out pair) ? Pick(key, RemixIsChinese) : (fallback ?? string.Empty);
        }

        internal static string RemixDescription(string bindKey, string fallback)
        {
            string key = "remix.desc." + bindKey;
            string[] pair;
            return TryGetEntry(key, out pair) ? Pick(key, RemixIsChinese) : (fallback ?? string.Empty);
        }

        // ------------------------------------------------------------------ language control

        internal static string NextLanguageMode(string mode)
        {
            string normalized = NormalizeLanguage(mode);
            if (normalized == ModeAuto) return ModeEn;
            if (normalized == ModeEn) return ModeZh;
            return ModeAuto;
        }

        internal static string LanguageModeLabel(string mode, bool remix)
        {
            return Pick("lang.mode." + NormalizeLanguage(mode), remix ? RemixIsChinese : IsChinese);
        }

        // ------------------------------------------------------------------ weapon names

        internal static string WeaponName(WeaponDef def, bool chinese)
        {
            if (def == null) return string.Empty;
            string id = (def.Id ?? string.Empty).Trim().ToLowerInvariant();
            string key = "weapon." + id;
            string[] pair;
            if (id.Length > 0 && TryGetEntry(key, out pair)) return Pick(key, chinese);
            string name = def.Name;
            return string.IsNullOrEmpty(name) ? id : name;
        }

        internal static string WeaponName(WeaponDef def)
        {
            return WeaponName(def, IsChinese);
        }

        internal static string WeaponNameForOnGui(WeaponDef def)
        {
            return WeaponName(def, OnGuiIsChinese);
        }

        // ------------------------------------------------------------------ legacy toast compatibility

        /// <summary>
        /// LootDrops.cs and CorpseCarving.cs are outside this file's scope but still emit
        /// a few fixed user-visible toasts (+N MEDKIT, +N PISTOL/SHOTGUN/RIFLE, CARVED +N FOOD).
        /// Translate those exact legacy shapes centrally at display time without touching those
        /// two files. Any already-localized or custom text is returned unchanged.
        /// </summary>
        internal static string LocalizeLegacyToast(string message, bool chinese)
        {
            if (!chinese || string.IsNullOrEmpty(message)) return message;
            string[] parts = message.Split(new[] { "  " }, StringSplitOptions.None);
            bool changed = false;
            for (int i = 0; i < parts.Length; i++)
            {
                string part = parts[i];
                if (string.IsNullOrEmpty(part)) continue;
                if (part[0] == '+')
                {
                    int space = part.IndexOf(' ');
                    if (space > 1)
                    {
                        string amount = part.Substring(1, space - 1);
                        string tail = part.Substring(space + 1);
                        string key = null;
                        if (tail == "MEDKIT") key = "legacy.medkit";
                        else if (tail == "PISTOL") key = "weapon.pistol";
                        else if (tail == "SHOTGUN") key = "weapon.shotgun";
                        else if (tail == "RIFLE") key = "weapon.rifle";
                        if (key != null)
                        {
                            parts[i] = Pick(key, true) + " +" + amount;
                            changed = true;
                            continue;
                        }
                    }
                }
                const string carved = "CARVED +";
                const string food = " FOOD";
                if (part.StartsWith(carved, StringComparison.Ordinal)
                    && part.EndsWith(food, StringComparison.Ordinal))
                {
                    string amount = part.Substring(carved.Length, part.Length - carved.Length - food.Length);
                    parts[i] = "切取 +" + amount + " 食物";
                    changed = true;
                }
            }
            return changed ? string.Join("  ", parts) : message;
        }

        // ------------------------------------------------------------------ table

        private static Dictionary<string, string[]> BuildTable()
        {
            Dictionary<string, string[]> t = new Dictionary<string, string[]>(StringComparer.Ordinal);
            Action<string, string, string> add = delegate(string key, string en, string zh)
            {
                t[key] = new[] { en, zh };
            };

            // ---- language control + tab names
            add("lang.label", "UI Language", "界面语言");
            add("lang.button", "Lang: {0}", "语言：{0}");
            add("lang.mode.auto", "Auto (Follow Game)", "自动跟随");
            add("lang.mode.en", "English", "English");
            add("lang.mode.zh", "Chinese (Simplified)", "简体中文");
            add("lang.desc", "Cycle UI language: Auto (follow game) -> English -> Chinese (Simplified). Writes hud.language and reloads the Remix menu immediately.", "循环切换界面语言：自动跟随 → English → 简体中文。写入 hud.language 并立即重载 Remix 菜单。");
            add("lang.saved", "UI language: {0} - reloading Remix...", "界面语言：{0} - 正在重载 Remix…");
            add("lang.failed", "Could not save hud.language: {0}", "无法写入 hud.language：{0}");
            add("remix.tab.movement", "Movement", "移动");
            add("remix.tab.combat", "Combat & Loot", "战斗");
            add("remix.tab.survival", "Survival & Debug", "生存");
            add("remix.tab.controls", "Controls", "按键");
            add("remix.tab.config", "Config", "配置");
            add("remix.tab.hud", "HUD & Sunrise", "画面");
            add("remix.reset.defaults", "Reset All to Defaults", "全部恢复默认");
            add("remix.reset.confirm", "Click Again to Confirm", "再次点击确认");
            add("remix.reset.armed", "Reset armed: click again within {0}s", "已进入重置确认：请在 {0} 秒内再次点击");
            add("remix.reset.cancelled", "Reset cancelled: 5 second window expired", "重置已取消：5 秒确认窗口已过期");

            // ---- Remix bind labels + hover descriptions (keyed by the configurable's bind key)
            add("remix.label.move_speed", "Move Speed Multiplier", "移动速度倍率");
            add("remix.desc.move_speed", "Movement: speed multiplier.", "移动：速度倍率。");
            add("remix.label.jump_speed", "Jump Speed Multiplier", "跳跃速度倍率");
            add("remix.desc.jump_speed", "Movement: jump velocity multiplier.", "移动：跳跃初速度倍率。");
            add("remix.label.instant_jump", "Instant Jump Multiplier", "瞬跳蓄力倍率");
            add("remix.desc.instant_jump", "Movement: instant jump charge multiplier.", "移动：瞬跳蓄力倍率。");
            add("remix.label.sprint_enabled", "Sprint Enabled", "启用冲刺");
            add("remix.desc.sprint_enabled", "Movement: enable LeftShift sprint.", "移动：启用左 Shift 冲刺。");
            add("remix.label.sprint_speed", "Sprint Speed Multiplier", "冲刺速度倍率");
            add("remix.desc.sprint_speed", "Movement: sprint speed multiplier.", "移动：冲刺速度倍率。");
            add("remix.label.swim_max_speed", "Zero-G Swim Speed Cap", "零重力游泳速度上限");
            add("remix.desc.swim_max_speed", "Movement: zero-G swimming speed cap.", "移动：零重力游泳速度上限。");
            add("remix.label.swim_accel", "Zero-G Swim Acceleration", "零重力游泳加速度");
            add("remix.desc.swim_accel", "Movement: zero-G swimming acceleration.", "移动：零重力游泳加速度。");
            // release: Movement tab toggle for the vanilla crouch charge jump.
            add("remix.label.disable_crouch_charge_jump", "Disable Crouch Charge Jump", "禁用趴地蓄力跳");
            add("remix.desc.disable_crouch_charge_jump", "Movement: disable the crouch charge jump to prevent accidental super-jumps; the SU_A43 opening air wall is lifted automatically while movement is enabled. Untick to restore the vanilla crouch charge jump.", "移动：禁用趴地蓄力跳以防误触；模组移动功能启用时已自动解除 SU_A43 开局的空气墙。取消勾选可恢复原版趴地蓄力跳。");

            add("remix.label.weapons_enabled", "Weapons Enabled", "启用武器");
            add("remix.desc.weapons_enabled", "Combat: master weapon switch (initial session state; F6 toggles it live).", "战斗：武器总开关（作为当前会话的初始状态；F6 可在游戏内随时切换）。");
            add("remix.label.controls_override", "Take Over Keyboard/Mouse", "接管键鼠输入");
            add("remix.desc.controls_override", "Controls: take over keyboard and mouse input. Off hands keyboard and gamepad control back to vanilla.", "按键：接管键盘与鼠标输入。关闭后完全交还原版键盘/手柄操作。");
            add("remix.label.movement_enabled", "Movement & Sprint Enhancements", "移动与冲刺增强");
            add("remix.desc.movement_enabled", "Movement: master switch for custom speed, jump, sprint, zero-G and ledge assists. Off restores vanilla movement parameters.", "移动：自定义移动、跳跃、冲刺、零重力与抓边辅助的总开关。关闭后恢复原版移动参数。");
            add("remix.label.anti_hazard_enabled", "Anti-Hazard Countermeasures", "全生态危害反制");
            add("remix.desc.anti_hazard_enabled", "Survival: master switch for all anti-hazard countermeasures.", "生存：全生态危害反制的总开关。");
            add("remix.label.sunrise_enabled", "High-Altitude Cloud Sunrise", "高空云海日出");
            add("remix.desc.sunrise_enabled", "Sunrise: master switch for the high-altitude cloud sunrise.", "画面：高空云海日出的总开关。");
            add("remix.label.master_volume", "Gun Audio Master Volume", "枪械音量总控");
            add("remix.desc.master_volume", "Combat: gun audio master volume.", "战斗：枪械音效总音量。");
            add("remix.label.loot_physical_drops", "Physical Loot Drops", "实体战利品掉落");
            add("remix.desc.loot_physical_drops", "Combat: spawn room-local physical loot drops.", "战斗：在房间内生成实体战利品掉落。");
            add("remix.label.kill_ammo_chance", "Kill Ammo Chance", "击杀掉弹概率");
            add("remix.desc.kill_ammo_chance", "Loot: kill ammo drop chance.", "掉落：击杀掉弹药的概率。");
            add("remix.label.low_health_medkit_chance", "Low-Health Medkit Chance", "低血量医疗包概率");
            add("remix.desc.low_health_medkit_chance", "Loot: low-health medkit drop chance.", "掉落：低血量时掉落医疗包的概率。");
            add("remix.label.scavenger_headshot_gore", "Scavenger Headshot Gore", "拾荒者爆头血腥效果");
            add("remix.desc.scavenger_headshot_gore", "Combat: scavenger headshot gore (off keeps the headshot logic and sound but hides no head sprites and spawns no gore).", "战斗：拾荒者爆头血腥效果（关闭后保留爆头逻辑与音效，但不隐藏头部贴图、不生成血腥特效）。");
            add("remix.label.corpse_carving_enabled", "Hold-Melee Corpse Carving", "长按近战割取尸体");
            add("remix.desc.corpse_carving_enabled", "Combat: hold the melee key on a corpse to carve food.", "战斗：在尸体上长按近战键可割取食物。");

            add("remix.label.health_enabled", "Health Buffer Enabled", "启用生命缓冲");
            add("remix.desc.health_enabled", "Survival: enable the health buffer.", "生存：启用生命缓冲。");
            add("remix.label.pit_rescue_enabled", "Pit Rescue Enabled", "启用坠坑救援");
            add("remix.desc.pit_rescue_enabled", "Survival: enable tiered pit rescue.", "生存：启用分级坠坑救援。");
            add("remix.label.pit_rescue_edge_inset", "Pit Rescue Edge Inset (px)", "坠坑救援边缘内缩（px）");
            add("remix.desc.pit_rescue_edge_inset", "Survival: pit-rescue ground edge inset (px).", "生存：坠坑救援地面边缘内缩（像素）。");
            add("remix.label.worm_grass_radius", "WormGrass Suppress Radius (px)", "虫草压制半径（px）");
            add("remix.desc.worm_grass_radius", "Survival: WormGrass burn suppression radius (px).", "生存：虫草灼烧压制半径（像素）。");
            add("remix.label.corruption_threshold", "Corruption Suppress Threshold", "腐化压制阈值");
            add("remix.desc.corruption_threshold", "Survival: wall DaddyCorruption suppression threshold.", "生存：墙体腐化物的压制阈值。");
            add("remix.label.debug_panel_enabled", "F7 Debug Panel Enabled", "启用 F7 调试面板");
            add("remix.desc.debug_panel_enabled", "Debug: enable the F7 debug panel.", "调试：启用 F7 调试面板。");
            add("remix.label.corpse_pass_through_enabled", "Corpse Tunnel Pass-Through", "尸体管道穿行");
            add("remix.desc.corpse_pass_through_enabled", "Survival: let the player pass through dead bodies in tunnels to keep paths clear.", "生存：允许玩家在管道中穿过尸体，保持通道畅通。");

            add("remix.label.hud_auto_fade_enabled", "HUD Auto-Fade When Idle", "闲置时 HUD 自动淡出");
            add("remix.desc.hud_auto_fade_enabled", "HUD: fade the bottom-left HUD out while idle.", "HUD：左下角 HUD 在闲置时淡出。");
            add("remix.label.hud_idle_alpha", "HUD Idle Opacity", "HUD 闲置不透明度");
            add("remix.desc.hud_idle_alpha", "HUD: opacity while idle (0.15-1.00).", "HUD：闲置时不透明度（0.15–1.00）。");
            add("remix.label.hud_backdrop_alpha", "HUD Backdrop Glow Alpha", "HUD 背景光晕不透明度");
            add("remix.desc.hud_backdrop_alpha", "HUD: backdrop glow opacity (0.00-1.00).", "HUD：背景光晕不透明度（0.00–1.00）。");
            add("remix.label.hud_threat_pulse_ignore_dead_only", "Hide Threat Pulse If Only Corpses", "仅有尸体时隐藏威胁红圈");
            add("remix.desc.hud_threat_pulse_ignore_dead_only", "HUD: hide the vanilla threat-music dot circle while the room has no live dangerous creature (visual only).", "HUD：房间内没有存活危险生物时隐藏原版威胁红圈（仅视觉）。");
            add("remix.label.sunrise_reset_rain_cycle", "Sunrise Resets Rain Cycle", "日出重置雨循环");
            add("remix.desc.sunrise_reset_rain_cycle", "Sunrise: start a real new rain cycle when the automatic sunrise completes.", "日出：自动日出完成时开启新的雨循环。");
            add("remix.label.sunrise_cross_room_night_timer", "Cross-Room Night Timer", "跨房间夜晚计时");
            add("remix.desc.sunrise_cross_room_night_timer", "Sunrise: accumulate the full-night wait across high-altitude rooms and pause indoors.", "日出：在高空房间之间累计整夜等待，室内暂停。");
            add("remix.label.sunrise_night_countdown_ring", "Night Wait Ring on Map", "地图夜晚倒计时环");
            add("remix.desc.sunrise_night_countdown_ring", "Sunrise: draw the 12-dot night wait / sunrise ring on the map key.", "日出：按住地图键时显示 12 点夜晚等待/日出进度环。");

            add("remix.label.kb_fire", "Fire", "开火");
            add("remix.desc.kb_fire", "Controls: fire weapon.", "按键：开火。");
            add("remix.label.kb_reload", "Reload", "换弹");
            add("remix.desc.kb_reload", "Controls: reload weapon (primary).", "按键：换弹（主键）。");
            add("remix.label.kb_reload_alt", "Reload Alt", "换弹副键");
            add("remix.desc.kb_reload_alt", "Controls: reload weapon (alternate).", "按键：换弹（副键）。");
            add("remix.label.kb_pickup", "Grab / Eat", "抓取 / 进食");
            add("remix.desc.kb_pickup", "Controls: grab / eat (primary).", "按键：抓取/进食（主键）。");
            add("remix.label.kb_pickup_alt", "Grab Alt", "抓取副键");
            add("remix.desc.kb_pickup_alt", "Controls: grab / eat (alternate).", "按键：抓取/进食（副键）。");
            add("remix.label.kb_melee", "Melee", "近战");
            add("remix.desc.kb_melee", "Controls: quick melee (primary).", "按键：快速近战（主键）。");
            add("remix.label.kb_melee_alt", "Melee Alt", "近战副键");
            add("remix.desc.kb_melee_alt", "Controls: quick melee (alternate).", "按键：快速近战（副键）。");
            add("remix.label.kb_special", "Special Key", "特殊键");
            add("remix.desc.kb_special", "Controls: optional Watcher special key, OR'ed with the vanilla special input (spec). Default None.", "按键：可选的观望者特殊键，与观望者原版特殊输入（spec）取并集。默认无。");
            add("remix.label.kb_special_alt", "Special Alt", "特殊键副键");
            add("remix.desc.kb_special_alt", "Controls: optional Watcher special key (alternate).", "按键：可选的观望者特殊键（副键）。");
            add("remix.label.kb_toggle_weapons", "Toggle Weapons", "一键开关武器");
            add("remix.desc.kb_toggle_weapons", "Controls: toggle weapons / normal mode for the current session (default F6).", "按键：在当前会话切换武器模式与正常模式（默认 F6）。");
            add("remix.label.kb_toggle_weapons_alt", "Toggle Alt", "开关武器副键");
            add("remix.desc.kb_toggle_weapons_alt", "Controls: toggle weapons / normal mode (alternate).", "按键：切换武器模式与正常模式（副键）。");
            add("remix.label.kb_heal", "Heal", "治疗");
            add("remix.desc.kb_heal", "Controls: use medkit (primary).", "按键：使用医疗包（主键）。");
            add("remix.label.kb_heal_alt", "Heal Alt", "治疗副键");
            add("remix.desc.kb_heal_alt", "Controls: use medkit (alternate).", "按键：使用医疗包（副键）。");
            add("remix.label.kb_weapon_wheel", "Weapon Wheel", "武器轮盘");
            add("remix.desc.kb_weapon_wheel", "Controls: weapon wheel (primary).", "按键：武器轮盘（主键）。");
            add("remix.label.kb_weapon_wheel_alt", "Wheel Alt", "轮盘副键");
            add("remix.desc.kb_weapon_wheel_alt", "Controls: weapon wheel (alternate).", "按键：武器轮盘（副键）。");
            add("remix.label.kb_throw", "Throw", "投掷");
            add("remix.desc.kb_throw", "Controls: throw object.", "按键：投掷物品。");
            add("remix.label.kb_sprint", "Sprint", "冲刺");
            add("remix.desc.kb_sprint", "Controls: sprint.", "按键：冲刺。");
            add("remix.label.kb_map", "Map", "地图");
            add("remix.desc.kb_map", "Controls: map (primary).", "按键：地图（主键）。");
            add("remix.label.kb_map_alt", "Map Alt", "地图副键");
            add("remix.desc.kb_map_alt", "Controls: map (alternate).", "按键：地图（副键）。");
            add("remix.label.kb_inventory", "Inventory", "背包");
            add("remix.desc.kb_inventory", "Controls: inventory (primary).", "按键：背包（主键）。");
            add("remix.label.kb_inventory_alt", "Inventory Alt", "背包副键");
            add("remix.desc.kb_inventory_alt", "Controls: inventory (alternate).", "按键：背包（副键）。");
            add("remix.label.kb_debug", "Debug Panel", "调试面板");
            // release: RemixOptions binds the F7 key as "kb_debug_toggle", so the Controls tab
            // looked up remix.label.kb_debug_toggle and fell back to the English literal.
            add("remix.label.kb_debug_toggle", "Debug Panel", "调试面板");
            add("remix.desc.kb_debug_toggle", "Debug: debug spawner panel toggle.", "调试：调试面板开关。");
            add("remix.desc.kb_debug", "Debug: debug spawner panel toggle.", "调试：开关调试刷物面板。");

            // ---- Controls tab static text
            add("remix.controls.hint", "Click a key, press a new key. Esc = None. Apply saves.", "点击键位后按新键，Esc = 无，点击应用保存。");
            add("remix.controls.presets", "Quick presets (click one, then click Apply):", "快速预设（点击一项，再点击应用）：");
            add("remix.controls.standard", "Standard Keyboard", "标准键盘");
            add("remix.controls.g502", "G502 + Standard", "G502 + 标准键盘");
            add("remix.controls.standard.desc", "Plain keyboard layout: E/R/G/F/V/Q/Tab/B/LeftShift, with melee on F / F3 and F6 toggling weapons; keeps Mouse1 reload, Mouse2 map and H heal.", "纯键盘布局：E/R/G/F/V/Q/Tab/B/LeftShift，近战为 F / F3，F6 开关武器；保留鼠标左键换弹、鼠标右键地图与 H 治疗。");
            add("remix.controls.g502.desc", "Restore the dual layout: keyboard primaries with G502-compatible secondary keys.", "恢复双键位布局：键盘主键 + G502 兼容副键。");
            add("remix.controls.footer", "Presets only edit this tab; Apply writes rw_tuning.json.", "预设只修改按键页；点击应用才会写入 rw_tuning.json。");

            // ---- Config tab
            add("remix.config.title", "Manage, back up, and share settings without editing files.", "无需编辑文件，即可管理、备份与分享模组设置。");
            add("remix.config.backup", "Local File Backup", "本地文件备份");
            add("remix.config.folder", "Folder: Documents\\{0}", "文件夹：Documents\\{0}");
            add("remix.config.export", "Export Backup File", "导出备份文件");
            add("remix.config.export.desc", "Write rw_tuning_export_latest.json and a timestamped copy to the backup folder.", "把 rw_tuning_export_latest.json 与一份带时间戳的副本写入备份文件夹。");
            add("remix.config.import", "Import Backup File", "导入备份文件");
            add("remix.config.import.desc", "Validate rw_tuning_export_latest.json, back up the current config, then apply it.", "校验 rw_tuning_export_latest.json，备份当前配置后应用。");
            add("remix.config.open", "Open Backup Folder", "打开备份文件夹");
            add("remix.config.open.desc", "Create the folder if needed and open it in File Explorer.", "必要时创建文件夹，并在资源管理器中打开。");
            add("remix.config.share", "Clipboard Share Code", "剪贴板分享码");
            add("remix.config.share.hint", "RWPROTO1: compact code (raw JSON can also be pasted).", "RWPROTO1: 紧凑分享码（也可粘贴原始 JSON）。");
            add("remix.config.copy", "Copy Share Code", "复制分享码");
            add("remix.config.copy.desc", "Copy the current config as one line beginning with RWPROTO1:.", "把当前配置复制为以 RWPROTO1: 开头的一行文本。");
            add("remix.config.paste", "Import from Clipboard", "从剪贴板导入");
            add("remix.config.paste.desc", "Decode a RWPROTO1: code or raw JSON from the clipboard and apply it.", "解码剪贴板中的 RWPROTO1: 分享码或原始 JSON 并应用。");
            add("remix.config.recovery", "Recovery & Reset", "恢复与重置");
            add("remix.config.restore", "Restore Pre-Upgrade Backup", "恢复升级前备份");
            add("remix.config.restore.desc", "Apply rw_tuning.json.user.bak written by the installer before an upgrade.", "应用安装程序在升级前写入的 rw_tuning.json.user.bak。");
            add("remix.config.reset.desc", "Reset every setting to the built-in defaults. Click twice within 5 seconds.", "把所有设置重置为内置默认值。5 秒内点击两次。");
            add("remix.config.status.ready", "Ready.", "就绪。");

            // ---- HUD / wheel / inventory
            add("hud.reload", "RELOAD", "换弹");
            add("hud.inventory", "INVENTORY", "背包");
            add("hud.inv_row", "{0}   MAG {1} / RES {2}", "{0}   弹匣 {1} / 备弹 {2}");
            add("hud.wheel_hint", "AIM + RELEASE {0}  |  TAP = NEXT", "瞄准并松开 {0} 切换 | 点按切下一把");
            add("hud.wheel_none", "WHEEL", "轮盘");
            add("hud.seconds", "{0}s", "{0}秒");
            add("weapon.pistol", "PISTOL", "手枪");
            add("weapon.shotgun", "SHOTGUN", "霰弹枪");
            add("weapon.rifle", "RIFLE", "步枪");

            // ---- gameplay toasts
            add("toast.weapon_switched", "WEAPON {0}", "已切至 {0}");
            add("toast.weapons_on", "WEAPON MODE", "武器模式");
            add("toast.weapons_off", "NORMAL MODE (WEAPONS OFF)", "正常模式（已关闭武器）");
            add("toast.mag_full", "MAG FULL", "弹匣已满");
            add("toast.no_reserve", "NO RESERVE", "无备弹");
            add("toast.reloading", "RELOADING", "换弹中");
            add("toast.reloaded", "RELOADED {0}/{1}", "已换弹 {0}/{1}");
            add("toast.empty_reload", "EMPTY - RMB RELOAD", "弹匣已空 - 右键换弹");
            add("toast.health_full", "HEALTH FULL", "生命已满");
            add("toast.no_medkit", "NO MEDKIT", "无医疗包");
            add("toast.healed", "HEALED {0}/{1}", "已治疗 {0}/{1}");
            add("toast.shock_buffer", "SHOCK BUFFER -1 PIP", "电击缓冲 -1");
            add("toast.ambush_escape", "AMBUSH ESCAPE -1 PIP", "伏击脱困 -1");
            add("toast.pit_rescue", "PIT RESCUE", "坠坑救援");
            add("toast.pit_rescue_pip", "PIT RESCUE -1 PIP", "坠坑救援 -1");
            add("toast.fall_impact", "FALL IMPACT -1 PIP", "坠落缓冲 -1");
            add("toast.hit_survived", "HIT SURVIVED  HP {0}/{1}", "受击存活 血量 {0}/{1}");
            add("toast.pyro_buffer", "PYRO BUFFER -1 PIP", "火焰缓冲 -1");
            add("toast.lethal_buffer", "LETHAL BUFFER -1 PIP", "血量缓冲 -1");
            add("toast.grab_escape", "GRAB ESCAPE -1 PIP", "防活叼脱困 -1");
            add("toast.melee_escape", "MELEE ESCAPE", "近战脱困");
            add("toast.struggle", "STRUGGLE {0}/{1}", "挣扎 {0}/{1}");
            add("toast.broke_free", "BROKE FREE", "挣脱成功");
            add("toast.shot_free", "SHOT FREE", "击退脱困");
            add("toast.new_day_health", "NEW DAY - HEALTH RESTORED", "破晓 - 生命已恢复");
            add("toast.new_day_cycle", "NEW DAY - CYCLE RESET", "破晓 - 雨循环已重置");
            add("toast.sunrise_health", "SUNRISE - HEALTH RESTORED", "日出 - 生命已恢复");
            add("legacy.medkit", "MEDKIT", "医疗包");
            add("legacy.carved", "CARVED", "切取");
            add("toast.medkit_amount", "+{0} MEDKIT", "医疗包 +{0}");

            // ---- F7 debug panel
            add("debug.title", "F7 DEBUG SPAWNER", "F7 调试面板");
            add("debug.hint", "F7 / ESC CLOSE", "F7 / ESC 关闭");
            add("debug.section.supply", "SUPPLY", "补给");
            add("debug.section.spawn", "SPAWN", "生成");
            add("debug.section.world", "WORLD", "世界");
            add("debug.btn.ammo", "ADD AMMO", "加弹药");
            add("debug.btn.medkit", "ADD MEDKIT", "加血包");
            add("debug.btn.food", "FOOD +1 PIP", "食物 +1 格");
            add("debug.btn.bluefruit", "SPAWN BLUE FRUIT", "生成蓝果");
            add("debug.btn.lantern", "SPAWN LANTERN", "生成灯笼");
            add("debug.btn.neuron", "SPAWN NEURON", "生成神经元");
            add("debug.btn.glow", "TOGGLE GLOW", "切换发光");
            add("debug.btn.worm", "SPAWN GRAPPLE WORM", "生成抓钩虫");
            add("debug.btn.spear", "SPAWN SPEAR", "生成矛");
            add("debug.btn.refill", "REFILL AMMO & +1 MED", "补满弹药 +1 医疗包");
            add("debug.btn.sunrise", "PREVIEW SUNRISE", "预览日出");
            add("debug.toast.no_player", "NO PLAYER", "无玩家");
            add("debug.toast.action_failed", "ACTION FAILED", "操作失败");
            add("debug.toast.food_gain", "FOOD +1 ({0})", "食物 +1（{0}）");
            add("debug.toast.food_full", "FOOD FULL", "食物已满");
            add("debug.toast.glow_on_saved", "GLOW ON (SAVED)", "发光已开（已保存）");
            add("debug.toast.glow_on", "GLOW ON", "发光已开");
            add("debug.toast.glow_off", "GLOW OFF", "发光已关");
            add("debug.toast.spawned", "SPAWNED {0}", "已生成 {0}");
            add("debug.toast.spawn_failed", "SPAWN FAILED: {0}", "生成失败：{0}");
            add("debug.toast.weapons_disabled", "WEAPONS DISABLED", "武器已禁用");
            add("debug.toast.refill_failed", "REFILL FAILED", "补给失败");
            add("debug.toast.ammo_full", "AMMO FULL +1 MEDKIT", "弹药已满 +1 医疗包");
            add("debug.toast.ammo_added", "AMMO REFILLED", "弹药已补满");
            add("debug.toast.medkit_added", "MEDKIT +1", "医疗包 +1");
            add("debug.toast.preview_stopped", "SUNRISE PREVIEW STOPPED", "日出预览已停止");
            add("debug.toast.preview", "SUNRISE PREVIEW", "日出预览");
            add("debug.toast.not_above_clouds", "NOT ABOVE CLOUDS", "不在云端之上");
            add("debug.toast.already_running", "SUNRISE ALREADY RUNNING", "日出已在进行");
            add("debug.toast.sunrise_disabled", "SUNRISE DISABLED", "日出已禁用");
            add("debug.toast.preview_failed", "PREVIEW FAILED", "预览失败");
            add("debug.label.bluefruit", "BLUE FRUIT", "蓝果");
            add("debug.label.lantern", "LANTERN", "灯笼");
            add("debug.label.neuron", "NEURON", "神经元");
            add("debug.label.worm", "GRAPPLE WORM", "抓钩虫");
            add("debug.label.spear", "SPEAR", "矛");
            add("debug.reason.no_room", "no room", "无房间");
            add("debug.reason.no_tile", "no safe tile", "无安全格");
            add("debug.reason.realize", "realize failed", "实体化失败");
            add("debug.reason.no_template", "no template", "无模板");
            add("debug.reason.exception", "exception", "异常");

            // ---- ConfigTransfer status / errors
            add("cfg.not_found", "rw_tuning.json not found", "找不到 rw_tuning.json");
            add("cfg.current_invalid", "Current config is invalid: {0}", "当前配置无效：{0}");
            add("cfg.export.failed", "Export failed: {0}", "导出失败：{0}");
            add("cfg.export.ok", "Backup exported: {0} (+ timestamped copy)", "备份已导出：{0}（另含时间戳副本）");
            add("cfg.import.none", "No exported backup file found", "找不到已导出的备份文件");
            add("cfg.import.failed", "Import failed: {0}", "导入失败：{0}");
            add("cfg.open.ok", "Opened backup folder: {0}", "已打开备份文件夹：{0}");
            add("cfg.open.failed", "Could not open backup folder: {0}", "无法打开备份文件夹：{0}");
            add("cfg.label.backup", "Backup file", "备份文件");
            add("cfg.label.clipboard", "Clipboard config", "剪贴板配置");
            add("cfg.label.preupgrade", "Pre-upgrade backup", "升级前备份");
            add("cfg.apply.rejected", "{0} rejected: {1}", "{0} 被拒绝：{1}");
            add("cfg.apply.backup_failed", "Could not back up current config: {0}", "无法备份当前配置：{0}");
            add("cfg.apply.write_failed", "Could not write rw_tuning.json: {0}", "无法写入 rw_tuning.json：{0}");
            add("cfg.apply.imported", "{0} imported{1}; backup: {2}", "{0} 已导入{1}；备份：{2}");
            add("cfg.apply.filled", " ({0} missing defaults filled)", "（已补全 {0} 个缺失默认项）");
            add("cfg.clipboard.empty", "Clipboard is empty", "剪贴板为空");
            add("cfg.share.no_data", "Share code has no data", "分享码没有数据");
            add("cfg.share.too_large", "Share code is too large", "分享码过大");
            add("cfg.share.expand_limit", "Share code expands beyond the 512KB limit", "分享码解压后超过 512KB 上限");
            add("cfg.share.empty", "Share code is empty", "分享码为空");
            add("cfg.share.invalid", "Share code is not valid RWPROTO1 data: {0}", "分享码不是有效的 RWPROTO1 数据：{0}");
            add("cfg.clipboard.invalid", "Clipboard text is not a RWPROTO1 share code or a JSON object", "剪贴板文本既不是 RWPROTO1 分享码，也不是 JSON 对象");
            add("cfg.encode.failed", "Could not encode the config", "无法编码配置");
            add("cfg.copy.ok", "Share code copied ({0} chars)", "分享码已复制（{0} 字符）");
            add("cfg.copy.failed", "Copy share code failed: {0}", "复制分享码失败：{0}");
            add("cfg.clipboard.failed", "Clipboard import failed: {0}", "剪贴板导入失败：{0}");
            add("cfg.restore.none", "No pre-upgrade backup found (rw_tuning.json.user.bak)", "找不到升级前备份（rw_tuning.json.user.bak）");
            add("cfg.restore.failed", "Restore failed: {0}", "恢复失败：{0}");
            add("cfg.default.invalid", "Default config is invalid: {0}", "默认配置无效：{0}");
            add("cfg.reset.failed", "Reset failed: {0}", "重置失败：{0}");
            add("cfg.reset.ok", "All settings reset to defaults", "所有设置已恢复默认值");
            add("cfg.validation.failed", "config validation failed: {0}", "配置校验失败：{0}");

            return t;
        }
    }

    /// <summary>
    /// release shared weapon-silhouette geometry. The bottom-left HUD, the weapon wheel and the
    /// top-right inventory all call these three entry points, so a wide 36x9 cropped shotgun
    /// silhouette gets the exact same 14-unit-tall / 56-unit-max-width fit in every slot.
    /// Destination rects are snapped to whole screen pixels when the aspect error stays under 5%,
    /// which is what keeps the thin 1-pixel barrel/pump gaps intact under FilterMode.Point.
    /// Kept in ModText.cs because release allows only one new source file.
    /// </summary>
    internal static class WeaponIconLayout
    {
        internal const float IconHeightUnits = 14f;
        internal const float IconMaxWidthUnits = 56f;

        internal static Rect Fit(
            float sourceWidth,
            float sourceHeight,
            Rect box,
            float maxWidth,
            float maxHeight,
            int horizontalAlign,
            int verticalAlign,
            bool snapToPixels,
            out float aspectError)
        {
            aspectError = 0f;
            if (sourceWidth <= 0f || sourceHeight <= 0f || box.width <= 0f || box.height <= 0f)
            {
                return new Rect(0f, 0f, 0f, 0f);
            }
            float fit = Mathf.Min(maxWidth / sourceWidth, maxHeight / sourceHeight);
            if (fit <= 0f) return new Rect(0f, 0f, 0f, 0f);
            float width = sourceWidth * fit;
            float height = sourceHeight * fit;
            if (width > box.width)
            {
                float k = box.width / width;
                width *= k;
                height *= k;
            }
            if (height > box.height)
            {
                float k = box.height / height;
                width *= k;
                height *= k;
            }
            float sourceAspect = sourceWidth / sourceHeight;
            if (snapToPixels)
            {
                float snappedWidth = Mathf.Max(1f, Mathf.Round(width));
                float snappedHeight = Mathf.Max(1f, Mathf.Round(height));
                // Allow the half-pixel snap overshoot: at non-integer HUD scales (e.g. 1.40625
                // at 1080p) a 14-unit icon can round up by 0.3px. Rejecting that made the wheel
                // (14-unit box) stay unsnapped while the main HUD (34-unit box) snapped, so the
                // two paths produced different sizes. The outer slot boxes still contain the
                // icon after this check.
                if (snappedWidth <= box.width + 1.0f && snappedHeight <= box.height + 1.0f)
                {
                    float snappedError = Mathf.Abs((snappedWidth / snappedHeight) / sourceAspect - 1f);
                    if (snappedError < 0.04f)
                    {
                        width = snappedWidth;
                        height = snappedHeight;
                    }
                }
            }
            float x;
            if (horizontalAlign <= 0) x = box.x;
            else if (horizontalAlign >= 2) x = box.x + box.width - width;
            else x = box.x + (box.width - width) * 0.5f;
            float y;
            if (verticalAlign <= 0) y = box.y;
            else if (verticalAlign >= 2) y = box.y + box.height - height;
            else y = box.y + (box.height - height) * 0.5f;
            if (snapToPixels)
            {
                x = Mathf.Round(x);
                y = Mathf.Round(y);
            }
            if (x < box.x) x = box.x;
            if (y < box.y) y = box.y;
            if (x + width > box.x + box.width) x = box.x + box.width - width;
            if (y + height > box.y + box.height) y = box.y + box.height - height;
            if (height > 0f) aspectError = Mathf.Abs((width / height) / sourceAspect - 1f);
            return new Rect(x, y, width, height);
        }

        internal static Rect FitMainHud(Rect iconArea, float scale, float sourceWidth, float sourceHeight,
            out float aspectError)
        {
            return Fit(sourceWidth, sourceHeight, iconArea,
                IconMaxWidthUnits * scale, IconHeightUnits * scale, 0, 1, true, out aspectError);
        }

        internal static Rect FitWheel(Rect slot, float scale, float sourceWidth, float sourceHeight,
            out float aspectError)
        {
            Rect box = new Rect(slot.x, slot.y + 7f * scale, slot.width, IconHeightUnits * scale);
            return Fit(sourceWidth, sourceHeight, box,
                IconMaxWidthUnits * scale, IconHeightUnits * scale, 1, 1, true, out aspectError);
        }

        internal static Rect FitInventory(Rect row, float scale, float sourceWidth, float sourceHeight,
            out float aspectError)
        {
            return Fit(sourceWidth, sourceHeight, row,
                IconMaxWidthUnits * scale, IconHeightUnits * scale, 0, 1, true, out aspectError);
        }
    }
}
