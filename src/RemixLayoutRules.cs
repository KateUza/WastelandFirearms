using System;
using System.Collections.Generic;

namespace AIGame2.RWProto
{
    internal enum RemixRowKind
    {
        Bool,
        Float
    }

    internal struct RemixRowSpec
    {
        internal RemixRowKind Kind;
        internal string BindKey;
        internal string FallbackLabel;
        internal int Decimals;

        internal RemixRowSpec(RemixRowKind kind, string bindKey, string fallbackLabel, int decimals = 0)
        {
            Kind = kind;
            BindKey = bindKey;
            FallbackLabel = fallbackLabel;
            Decimals = decimals;
        }
    }

    internal struct RemixBox
    {
        internal float X;
        internal float Y;
        internal float Width;
        internal float Height;

        internal RemixBox(float x, float y, float width, float height)
        {
            X = x;
            Y = y;
            Width = width;
            Height = height;
        }

        internal float XMax { get { return X + Width; } }
        internal float YMax { get { return Y + Height; } }
    }

    /// <summary>
    /// release pure Remix 600x600 canvas layout / text-fit rules. The six option tabs are
    /// built from these row specs and constants, so the standalone suite can prove that no two
    /// widgets overlap, every widget stays inside 600x600 and every visible EN/ZH label fits its
    /// rendered width. No game types are used.
    /// </summary>
    internal static class RemixLayoutRules
    {
        internal const int PageCount = 6;
        internal const float CanvasWidth = 600f;
        internal const float CanvasHeight = 600f;
        internal const float ContentMarginX = 18f;
        internal const float ContentWidth = CanvasWidth - ContentMarginX * 2f; // 564
        internal const float RowX = 40f;
        internal const float RowLabelWidth = 500f;
        internal const float RowLabelCheckboxIndent = 32f;
        internal const float SliderLength = 380f;
        internal const float TopY = 552f;

        // Compact row metrics. FloatRowPitch = 20 caption + 2 gap + 30 slider + 8 row gap,
        // BoolRowPitch = 24 widget + 8 row gap. All five row-based tabs stay well above y=0.
        internal const float FloatCaptionHeight = 20f;
        internal const float FloatCaptionSliderGap = 2f;
        internal const float FloatSliderHeight = 30f;
        internal const float BoolHeight = 24f;
        internal const float DefaultRowGap = 8f;
        internal const float FloatRowPitch = FloatCaptionHeight + FloatCaptionSliderGap
            + FloatSliderHeight + DefaultRowGap; // 60
        internal const float BoolRowPitch = BoolHeight + DefaultRowGap; // 32

        // Controls tab: 11 key rows per column, two columns inside the 600px canvas.
        internal const float ControlsHintY = 548f;
        internal const float ControlsHintHeight = 24f;
        internal const float ControlsOverrideY = 520f;
        internal const float ControlsOverrideHeight = 24f;
        internal const float ControlsLeftX = 18f;
        internal const float ControlsRightX = 312f;
        internal const float ControlsKeyTopY = 484f;
        internal const float ControlsKeyStep = 31f;
        internal const float ControlsKeyHeight = 30f;
        internal const int ControlsColumnRows = 11;
        internal const float ControlsKeyLabelWidth = 140f;
        internal const float ControlsKeyBinderOffset = 144f;
        internal const float ControlsKeyBinderWidth = 120f;
        internal const float ControlsPresetsLabelY = 130f;
        internal const float ControlsPresetsLabelHeight = 22f;
        internal const float ControlsPresetsButtonY = 88f;
        internal const float ControlsPresetsButtonHeight = 30f;
        internal const float ControlsPresetsButtonWidth = 270f;
        internal const float ControlsFooterY = 44f;
        internal const float ControlsFooterHeight = 22f;

        // Config tab fixed widget bands (unchanged from release).
        internal const float ConfigTitleY = 548f;
        internal const float ConfigBackupY = 506f;
        internal const float ConfigFolderY = 480f;
        internal const float ConfigButtonsY = 436f;
        internal const float ConfigOpenY = 394f;
        internal const float ConfigShareY = 352f;
        internal const float ConfigShareHintY = 326f;
        internal const float ConfigShareButtonsY = 282f;
        internal const float ConfigRecoveryY = 240f;
        internal const float ConfigRestoreY = 196f;
        internal const float ConfigResetY = 154f;
        internal const float ConfigLanguageLabelX = 330f;
        internal const float ConfigLanguageLabelY = 196f;
        internal const float ConfigLanguageButtonX = 330f;
        internal const float ConfigLanguageButtonY = 154f;
        internal const float ConfigLanguageButtonWidth = 252f;
        internal const float ConfigLanguageButtonHeight = 30f;
        internal const float ConfigStatusY = 40f;
        internal const float ConfigStatusHeight = 96f;

        // Conservative Remix (Futile) label metrics: ASCII glyphs are treated as 9.5px and CJK
        // glyphs as 14px. Slightly wider than the real atlas so a passing line never touches the
        // right border.
        internal const float AsciiGlyphWidthPx = 9.5f;
        internal const float CjkGlyphWidthPx = 14f;

        // Row specs in the exact order RemixOptions renders them.
        internal static readonly RemixRowSpec[] MovementRows =
        {
            new RemixRowSpec(RemixRowKind.Bool, "movement_enabled", "Movement & Sprint Enhancements"),
            new RemixRowSpec(RemixRowKind.Float, "move_speed", "Move Speed Multiplier", 2),
            new RemixRowSpec(RemixRowKind.Float, "jump_speed", "Jump Speed Multiplier", 2),
            new RemixRowSpec(RemixRowKind.Float, "instant_jump", "Instant Jump Multiplier", 2),
            new RemixRowSpec(RemixRowKind.Bool, "sprint_enabled", "Sprint Enabled"),
            new RemixRowSpec(RemixRowKind.Float, "sprint_speed", "Sprint Speed Multiplier", 2),
            new RemixRowSpec(RemixRowKind.Float, "swim_max_speed", "Zero-G Swim Speed Cap", 1),
            new RemixRowSpec(RemixRowKind.Float, "swim_accel", "Zero-G Swim Acceleration", 2),
            new RemixRowSpec(RemixRowKind.Bool, "disable_crouch_charge_jump", "Disable Crouch Charge Jump")
        };

        internal static readonly RemixRowSpec[] CombatRows =
        {
            new RemixRowSpec(RemixRowKind.Bool, "weapons_enabled", "Weapons Enabled"),
            new RemixRowSpec(RemixRowKind.Float, "master_volume", "Gun Audio Master Volume"),
            new RemixRowSpec(RemixRowKind.Bool, "loot_physical_drops", "Physical Loot Drops"),
            new RemixRowSpec(RemixRowKind.Float, "kill_ammo_chance", "Kill Ammo Chance", 2),
            new RemixRowSpec(RemixRowKind.Float, "low_health_medkit_chance", "Low-Health Medkit Chance", 2),
            new RemixRowSpec(RemixRowKind.Bool, "scavenger_headshot_gore", "Scavenger Headshot Gore"),
            new RemixRowSpec(RemixRowKind.Bool, "corpse_carving_enabled", "Hold-Melee Corpse Carving")
        };

        internal static readonly RemixRowSpec[] SurvivalRows =
        {
            new RemixRowSpec(RemixRowKind.Bool, "health_enabled", "Health Buffer Enabled"),
            new RemixRowSpec(RemixRowKind.Bool, "anti_hazard_enabled", "Anti-Hazard Countermeasures"),
            new RemixRowSpec(RemixRowKind.Bool, "pit_rescue_enabled", "Pit Rescue Enabled"),
            new RemixRowSpec(RemixRowKind.Float, "pit_rescue_edge_inset", "Pit Rescue Edge Inset (px)", 1),
            new RemixRowSpec(RemixRowKind.Float, "worm_grass_radius", "WormGrass Suppress Radius (px)", 0),
            new RemixRowSpec(RemixRowKind.Float, "corruption_threshold", "Corruption Suppress Threshold", 1),
            new RemixRowSpec(RemixRowKind.Bool, "debug_panel_enabled", "F7 Debug Panel Enabled"),
            new RemixRowSpec(RemixRowKind.Bool, "corpse_pass_through_enabled", "Corpse Tunnel Pass-Through")
        };

        internal static readonly RemixRowSpec[] HudRows =
        {
            new RemixRowSpec(RemixRowKind.Bool, "sunrise_enabled", "High-Altitude Cloud Sunrise"),
            new RemixRowSpec(RemixRowKind.Bool, "hud_auto_fade_enabled", "HUD Auto-Fade When Idle"),
            new RemixRowSpec(RemixRowKind.Float, "hud_idle_alpha", "HUD Idle Opacity", 2),
            new RemixRowSpec(RemixRowKind.Float, "hud_backdrop_alpha", "HUD Backdrop Glow Alpha", 2),
            new RemixRowSpec(RemixRowKind.Bool, "hud_threat_pulse_ignore_dead_only", "Hide Threat Pulse If Only Corpses"),
            new RemixRowSpec(RemixRowKind.Bool, "sunrise_reset_rain_cycle", "Sunrise Resets Rain Cycle"),
            new RemixRowSpec(RemixRowKind.Bool, "sunrise_cross_room_night_timer", "Cross-Room Night Timer"),
            new RemixRowSpec(RemixRowKind.Bool, "sunrise_night_countdown_ring", "Night Wait Ring on Map")
        };

        internal static readonly string[] ControlsKeyBindKeys =
        {
            "kb_fire", "kb_reload", "kb_reload_alt", "kb_pickup", "kb_pickup_alt",
            "kb_melee", "kb_melee_alt", "kb_heal", "kb_heal_alt",
            "kb_weapon_wheel", "kb_weapon_wheel_alt", "kb_throw", "kb_sprint",
            "kb_map", "kb_map_alt", "kb_inventory", "kb_inventory_alt",
            "kb_special", "kb_special_alt", "kb_toggle_weapons", "kb_toggle_weapons_alt",
            "kb_debug_toggle"
        };

        internal static readonly string[] ControlsStaticKeys =
        {
            "remix.controls.hint", "remix.controls.presets", "remix.controls.standard",
            "remix.controls.g502", "remix.controls.footer", "remix.label.controls_override",
            "remix.desc.controls_override", "remix.controls.standard.desc", "remix.controls.g502.desc"
        };

        internal static readonly string[] ConfigStaticKeys =
        {
            "remix.config.title", "remix.config.backup", "remix.config.folder",
            "remix.config.export", "remix.config.export.desc", "remix.config.import",
            "remix.config.import.desc", "remix.config.open", "remix.config.open.desc",
            "remix.config.share", "remix.config.share.hint", "remix.config.copy",
            "remix.config.copy.desc", "remix.config.paste", "remix.config.paste.desc",
            "remix.config.recovery", "remix.config.restore", "remix.config.restore.desc",
            "remix.config.reset.desc", "remix.config.status.ready", "remix.reset.defaults",
            "remix.reset.confirm", "lang.label", "lang.button", "lang.desc",
            "lang.mode.auto", "lang.mode.en", "lang.mode.zh"
        };

        internal static float EstimatedLineWidth(string line)
        {
            if (string.IsNullOrEmpty(line)) return 0f;
            float width = 0f;
            for (int i = 0; i < line.Length; i++)
            {
                char c = line[i];
                if (c == '\r' || c == '\n') continue;
                width += c > 0x2E7F ? CjkGlyphWidthPx : AsciiGlyphWidthPx;
            }
            return width;
        }

        internal static bool LineFits(string line, float maxWidth)
        {
            return EstimatedLineWidth(line) <= maxWidth + 0.001f;
        }

        internal static bool TextKeyFits(string key, float maxWidth)
        {
            string[] pair;
            if (!ModText.Table.TryGetValue(key, out pair) || pair == null || pair.Length < 2) return false;
            return LineFits(pair[0], maxWidth) && LineFits(pair[1], maxWidth);
        }

        internal static bool TextKeyPresent(string key)
        {
            string[] pair;
            return !string.IsNullOrEmpty(key) && ModText.Table.TryGetValue(key, out pair)
                && pair != null && pair.Length == 2
                && !string.IsNullOrWhiteSpace(pair[0]) && !string.IsNullOrWhiteSpace(pair[1]);
        }

        internal static bool BoxesDisjoint(RemixBox[] boxes)
        {
            if (boxes == null) return true;
            for (int i = 0; i < boxes.Length; i++)
            {
                RemixBox a = boxes[i];
                if (a.Width < 0f || a.Height < 0f) return false;
                if (a.X < 0f || a.Y < 0f || a.XMax > CanvasWidth + 0.001f || a.YMax > CanvasHeight + 0.001f)
                {
                    return false;
                }
                for (int j = i + 1; j < boxes.Length; j++)
                {
                    RemixBox b = boxes[j];
                    bool overlapX = a.X < b.XMax - 0.001f && b.X < a.XMax - 0.001f;
                    bool overlapY = a.Y < b.YMax - 0.001f && b.Y < a.YMax - 0.001f;
                    if (overlapX && overlapY) return false;
                }
            }
            return true;
        }

        private static void AddRowBoxes(List<RemixBox> boxes, RemixRowSpec spec, ref float y)
        {
            if (spec.Kind == RemixRowKind.Float)
            {
                boxes.Add(new RemixBox(RowX, y - FloatCaptionHeight, RowLabelWidth, FloatCaptionHeight));
                float sliderTop = y - FloatCaptionHeight - FloatCaptionSliderGap;
                boxes.Add(new RemixBox(RowX, sliderTop - FloatSliderHeight, SliderLength, FloatSliderHeight));
                y -= FloatRowPitch;
            }
            else
            {
                boxes.Add(new RemixBox(RowX, y - BoolHeight, BoolHeight, BoolHeight));
                boxes.Add(new RemixBox(RowX + RowLabelCheckboxIndent, y - BoolHeight,
                    RowLabelWidth - RowLabelCheckboxIndent, BoolHeight));
                y -= BoolRowPitch;
            }
        }

        internal static float RowsEndY(RemixRowSpec[] rows)
        {
            float y = TopY;
            if (rows != null)
            {
                for (int i = 0; i < rows.Length; i++)
                {
                    y -= rows[i].Kind == RemixRowKind.Float ? FloatRowPitch : BoolRowPitch;
                }
            }
            return y;
        }

        internal static RemixBox[] RowBoxes(RemixRowSpec[] rows)
        {
            List<RemixBox> boxes = new List<RemixBox>();
            float y = TopY;
            if (rows != null)
            {
                for (int i = 0; i < rows.Length; i++) AddRowBoxes(boxes, rows[i], ref y);
            }
            return boxes.ToArray();
        }

        internal static RemixBox[] MovementBoxes() { return RowBoxes(MovementRows); }
        internal static RemixBox[] CombatBoxes() { return RowBoxes(CombatRows); }
        internal static RemixBox[] SurvivalBoxes() { return RowBoxes(SurvivalRows); }
        internal static RemixBox[] HudBoxes() { return RowBoxes(HudRows); }

        internal static RemixBox[] ControlsBoxes()
        {
            List<RemixBox> boxes = new List<RemixBox>();
            boxes.Add(new RemixBox(ContentMarginX, ControlsHintY, ContentWidth, ControlsHintHeight));
            boxes.Add(new RemixBox(RowX, ControlsOverrideY, BoolHeight, ControlsOverrideHeight));
            boxes.Add(new RemixBox(RowX + RowLabelCheckboxIndent, ControlsOverrideY,
                RowLabelWidth - RowLabelCheckboxIndent, ControlsOverrideHeight));
            for (int i = 0; i < ControlsColumnRows; i++)
            {
                float y = ControlsKeyTopY - ControlsKeyStep * i;
                boxes.Add(new RemixBox(ControlsLeftX, y, ControlsKeyLabelWidth, ControlsKeyHeight));
                boxes.Add(new RemixBox(ControlsLeftX + ControlsKeyBinderOffset, y,
                    ControlsKeyBinderWidth, ControlsKeyHeight));
                boxes.Add(new RemixBox(ControlsRightX, y, ControlsKeyLabelWidth, ControlsKeyHeight));
                boxes.Add(new RemixBox(ControlsRightX + ControlsKeyBinderOffset, y,
                    ControlsKeyBinderWidth, ControlsKeyHeight));
            }
            boxes.Add(new RemixBox(ContentMarginX, ControlsPresetsLabelY, ContentWidth, ControlsPresetsLabelHeight));
            boxes.Add(new RemixBox(ContentMarginX, ControlsPresetsButtonY,
                ControlsPresetsButtonWidth, ControlsPresetsButtonHeight));
            boxes.Add(new RemixBox(ControlsRightX, ControlsPresetsButtonY,
                ControlsPresetsButtonWidth, ControlsPresetsButtonHeight));
            boxes.Add(new RemixBox(ContentMarginX, ControlsFooterY, ContentWidth, ControlsFooterHeight));
            return boxes.ToArray();
        }

        internal static RemixBox[] ConfigBoxes()
        {
            return new[]
            {
                new RemixBox(18f, ConfigTitleY, 564f, 24f),
                new RemixBox(18f, ConfigBackupY, 564f, 24f),
                new RemixBox(18f, ConfigFolderY, 564f, 20f),
                new RemixBox(18f, ConfigButtonsY, 260f, 30f),
                new RemixBox(298f, ConfigButtonsY, 260f, 30f),
                new RemixBox(18f, ConfigOpenY, 260f, 30f),
                new RemixBox(18f, ConfigShareY, 564f, 24f),
                new RemixBox(18f, ConfigShareHintY, 564f, 20f),
                new RemixBox(18f, ConfigShareButtonsY, 260f, 30f),
                new RemixBox(298f, ConfigShareButtonsY, 260f, 30f),
                new RemixBox(18f, ConfigRecoveryY, 564f, 24f),
                new RemixBox(18f, ConfigRestoreY, 300f, 30f),
                new RemixBox(18f, ConfigResetY, 300f, 30f),
                new RemixBox(ConfigLanguageLabelX, ConfigLanguageLabelY,
                    ConfigLanguageButtonWidth, 22f),
                new RemixBox(ConfigLanguageButtonX, ConfigLanguageButtonY,
                    ConfigLanguageButtonWidth, ConfigLanguageButtonHeight),
                new RemixBox(18f, ConfigStatusY, 564f, ConfigStatusHeight)
            };
        }

        internal static bool RowLabelsFit(RemixRowSpec[] rows)
        {
            if (rows == null) return true;
            for (int i = 0; i < rows.Length; i++)
            {
                float width = rows[i].Kind == RemixRowKind.Bool
                    ? RowLabelWidth - RowLabelCheckboxIndent
                    : RowLabelWidth;
                if (!TextKeyFits("remix.label." + rows[i].BindKey, width)) return false;
                if (!TextKeyPresent("remix.desc." + rows[i].BindKey)) return false;
            }
            return true;
        }

        internal static bool ControlsTextsPresent()
        {
            if (!TextKeyPresent("remix.controls.hint")) return false;
            if (!TextKeyPresent("remix.controls.presets")) return false;
            if (!TextKeyPresent("remix.controls.standard")) return false;
            if (!TextKeyPresent("remix.controls.g502")) return false;
            if (!TextKeyPresent("remix.controls.footer")) return false;
            if (!TextKeyPresent("remix.label.controls_override")) return false;
            if (!TextKeyPresent("remix.desc.controls_override")) return false;
            for (int i = 0; i < ControlsKeyBindKeys.Length; i++)
            {
                if (!TextKeyPresent("remix.label." + ControlsKeyBindKeys[i])) return false;
                if (!TextKeyPresent("remix.desc." + ControlsKeyBindKeys[i])) return false;
            }
            return true;
        }

        internal static bool ControlsLabelsFit()
        {
            if (!TextKeyFits("remix.controls.hint", ContentWidth)) return false;
            if (!TextKeyFits("remix.controls.presets", ContentWidth)) return false;
            if (!TextKeyFits("remix.controls.standard", ControlsPresetsButtonWidth)) return false;
            if (!TextKeyFits("remix.controls.g502", ControlsPresetsButtonWidth)) return false;
            if (!TextKeyFits("remix.controls.footer", ContentWidth)) return false;
            if (!TextKeyFits("remix.label.controls_override",
                RowLabelWidth - RowLabelCheckboxIndent)) return false;
            for (int i = 0; i < ControlsKeyBindKeys.Length; i++)
            {
                if (!TextKeyFits("remix.label." + ControlsKeyBindKeys[i], ControlsKeyLabelWidth)) return false;
            }
            return true;
        }

        internal static bool ConfigTextsPresent()
        {
            for (int i = 0; i < ConfigStaticKeys.Length; i++)
            {
                if (!TextKeyPresent(ConfigStaticKeys[i])) return false;
            }
            return TextKeyPresent("remix.config.folder");
        }

        internal static bool ConfigLabelsFit()
        {
            if (!TextKeyFits("remix.config.title", ContentWidth)) return false;
            if (!TextKeyFits("remix.config.backup", ContentWidth)) return false;
            if (!TextKeyFits("remix.config.share", ContentWidth)) return false;
            if (!TextKeyFits("remix.config.share.hint", ContentWidth)) return false;
            if (!TextKeyFits("remix.config.recovery", ContentWidth)) return false;
            if (!TextKeyFits("remix.config.status.ready", ContentWidth)) return false;
            if (!TextKeyFits("remix.config.export", 260f)) return false;
            if (!TextKeyFits("remix.config.import", 260f)) return false;
            if (!TextKeyFits("remix.config.open", 260f)) return false;
            if (!TextKeyFits("remix.config.copy", 260f)) return false;
            if (!TextKeyFits("remix.config.paste", 260f)) return false;
            if (!TextKeyFits("remix.config.restore", 300f)) return false;
            if (!TextKeyFits("remix.reset.defaults", 300f)) return false;
            if (!TextKeyFits("remix.reset.confirm", 300f)) return false;
            if (!TextKeyFits("lang.label", ConfigLanguageButtonWidth)) return false;
            if (!FolderLabelFits()) return false;
            if (!LanguageButtonFits()) return false;
            return true;
        }

        private static bool FolderLabelFits()
        {
            string[] pair;
            if (!ModText.Table.TryGetValue("remix.config.folder", out pair) || pair == null
                || pair.Length < 2) return false;
            for (int lang = 0; lang < 2; lang++)
            {
                string text = (pair[lang] ?? string.Empty).Replace("{0}", ModIdentity.BackupFolderName);
                if (!LineFits(text, ContentWidth)) return false;
            }
            return true;
        }

        private static bool LanguageButtonFits()
        {
            string[] button;
            if (!ModText.Table.TryGetValue("lang.button", out button) || button == null
                || button.Length < 2) return false;
            string[] modes = { "lang.mode.auto", "lang.mode.en", "lang.mode.zh" };
            for (int lang = 0; lang < 2; lang++)
            {
                string pattern = button[lang] ?? string.Empty;
                int placeholder = pattern.IndexOf("{0}", StringComparison.Ordinal);
                string prefix = placeholder >= 0 ? pattern.Substring(0, placeholder) : pattern;
                string suffix = placeholder >= 0 ? pattern.Substring(placeholder + 3) : string.Empty;
                for (int m = 0; m < modes.Length; m++)
                {
                    string[] modeText;
                    if (!ModText.Table.TryGetValue(modes[m], out modeText) || modeText == null
                        || modeText.Length < 2) return false;
                    string text = prefix + (modeText[lang] ?? string.Empty) + suffix;
                    if (!LineFits(text, ConfigLanguageButtonWidth)) return false;
                }
            }
            return true;
        }

        internal static bool AllPageBoxesInsideCanvas()
        {
            return BoxesDisjoint(MovementBoxes()) && BoxesDisjoint(CombatBoxes())
                && BoxesDisjoint(SurvivalBoxes()) && BoxesDisjoint(HudBoxes())
                && BoxesDisjoint(ControlsBoxes()) && BoxesDisjoint(ConfigBoxes());
        }

        internal static bool AllRowLabelsFit()
        {
            return RowLabelsFit(MovementRows) && RowLabelsFit(CombatRows)
                && RowLabelsFit(SurvivalRows) && RowLabelsFit(HudRows);
        }
    }
}
