using System;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using Menu.Remix;
using Menu.Remix.MixedUI;
using UnityEngine;

namespace AIGame2.RWProto
{
    /// <summary>
    /// release native Remix option page. rw_tuning.json stays the single runtime source of truth:
    /// - Initialize/open reads the JSON into the bound configurables.
    /// - Only an actual user edit followed by Apply/Save (UI OnValueChanged -> _uiDirty, then
    ///   OnConfigChanged from OptionInterface._SaveConfigFile) writes changed fields back.
    /// - Startup/ConfigHolder.Reload events are ignored (they would otherwise let the stale
    ///   ModConfigs/&lt;mod id&gt;.txt override a freshly deployed rw_tuning.json).
    /// - The merge updates only the changed scalar tokens, leaving every other byte untouched.
    /// </summary>
    public sealed class RemixOptions : OptionInterface
    {
        // release: ConfigTabController renders at most 8 tabs and computes each button height as
        // min(120, 600 / tabCount). release adds a 6th tab: with 6 tabs the button height is
        // min(120, 100) = 100px, so the labels still fit without scrolling or truncation.
        // release: tab names and reset labels now come from ModText. In a Chinese game language
        // (where Rain World's Futile CJK atlas is loaded) ForRemix returns 2-character Chinese
        // tab names; otherwise it returns the English names. The 6-tab height budget is 100px
        // and ConfigTabController trims against 84px, so the short Chinese names fit safely.
        internal static string[] TabNames
        {
            get
            {
                return new[]
                {
                    ModText.ForRemix("remix.tab.movement"),
                    ModText.ForRemix("remix.tab.combat"),
                    ModText.ForRemix("remix.tab.survival"),
                    ModText.ForRemix("remix.tab.controls"),
                    ModText.ForRemix("remix.tab.config"),
                    ModText.ForRemix("remix.tab.hud")
                };
            }
        }
        internal static string ResetDefaultsText { get { return ModText.ForRemix("remix.reset.defaults"); } }
        internal static string ResetConfirmText { get { return ModText.ForRemix("remix.reset.confirm"); } }

        // release Config tab: language control lives in the free bottom-right column, beside the
        // existing Restore/Reset buttons, above the status label. It never touches the three
        // slider tabs or the 6th HUD & Sunrise tab cursor budget.
        internal const float LanguageLabelX = 330f;
        internal const float LanguageLabelY = 196f;
        internal const float LanguageButtonX = 330f;
        internal const float LanguageButtonY = 154f;
        internal const float LanguageButtonWidth = RemixLayoutRules.ConfigLanguageButtonWidth;
        internal const float LanguageButtonHeight = RemixLayoutRules.ConfigLanguageButtonHeight;

        private sealed class FloatEntry
        {
            internal string Section;
            internal string Key;
            internal string BindKey;
            internal string DescriptionFallback;
            internal Configurable<float> Config;
            internal float Original;
        }

        private sealed class BoolEntry
        {
            internal string Section;
            internal string Key;
            internal string BindKey;
            internal string DescriptionFallback;
            internal Configurable<bool> Config;
            internal bool Original;
        }

        private sealed class KeyEntry
        {
            internal string Section;
            internal string Key;
            internal string BindKey;
            internal string DescriptionFallback;
            internal Configurable<KeyCode> Config;
            internal OpKeyBinder Binder;
            internal KeyCode Original;
        }

        private readonly List<FloatEntry> _floats = new List<FloatEntry>();
        private readonly List<BoolEntry> _bools = new List<BoolEntry>();
        private readonly List<KeyEntry> _keys = new List<KeyEntry>();

        private Configurable<bool> _movementEnabled;
        private Configurable<float> _moveSpeed;
        private Configurable<float> _jumpSpeed;
        private Configurable<float> _instantJump;
        private Configurable<bool> _sprintEnabled;
        private Configurable<float> _sprintSpeed;
        // release: exposed in the Movement tab; defaults to true (vanilla crouch charge disabled).
        private Configurable<bool> _disableCrouchChargeJump;
        private Configurable<float> _swimMaxSpeed;
        private Configurable<float> _swimAccel;
        private Configurable<bool> _weaponsEnabled;
        private Configurable<bool> _controlsOverride;
        private Configurable<bool> _antiHazardEnabled;
        private Configurable<bool> _sunriseEnabled;
        private Configurable<float> _masterVolume;
        private Configurable<bool> _physicalDrops;
        private Configurable<float> _killAmmoChance;
        private Configurable<float> _lowHealthMedkitChance;
        private Configurable<bool> _healthEnabled;
        private Configurable<bool> _pitRescueEnabled;
        private Configurable<float> _pitRescueEdgeInset;
        private Configurable<float> _wormGrassRadius;
        private Configurable<float> _corruptionThreshold;
        private Configurable<bool> _debugPanelEnabled;
        private Configurable<bool> _scavengerHeadshotGore;
        private Configurable<bool> _corpseCarvingEnabled;
        private Configurable<bool> _corpsePassThroughEnabled;
        // release: 6th tab "HUD & Sunrise" (5 bool + 2 float).
        private Configurable<bool> _hudAutoFadeEnabled;
        private Configurable<float> _hudIdleAlpha;
        private Configurable<float> _hudBackdropAlpha;
        private Configurable<bool> _hudThreatPulseIgnoreDeadOnly;
        private Configurable<bool> _sunriseResetRainCycle;
        private Configurable<bool> _sunriseCrossRoomNightTimer;
        private Configurable<bool> _sunriseNightCountdownRing;

        private Configurable<KeyCode> _kbFire;
        private Configurable<KeyCode> _kbReload;
        private Configurable<KeyCode> _kbReloadAlt;
        private Configurable<KeyCode> _kbPickup;
        private Configurable<KeyCode> _kbPickupAlt;
        private Configurable<KeyCode> _kbMelee;
        private Configurable<KeyCode> _kbMeleeAlt;
        private Configurable<KeyCode> _kbSpecial;
        private Configurable<KeyCode> _kbSpecialAlt;
        private Configurable<KeyCode> _kbToggleWeapons;
        private Configurable<KeyCode> _kbToggleWeaponsAlt;
        private Configurable<KeyCode> _kbHeal;
        private Configurable<KeyCode> _kbHealAlt;
        private Configurable<KeyCode> _kbWeaponWheel;
        private Configurable<KeyCode> _kbWeaponWheelAlt;
        private Configurable<KeyCode> _kbThrow;
        private Configurable<KeyCode> _kbSprint;
        private Configurable<KeyCode> _kbMap;
        private Configurable<KeyCode> _kbMapAlt;
        private Configurable<KeyCode> _kbInventory;
        private Configurable<KeyCode> _kbInventoryAlt;
        private Configurable<KeyCode> _kbDebug;

        private bool _bound;
        private bool _active;
        private bool _jsonLoaded;
        private bool _uiDirty;
        private bool _suppressUiEvents = true;

        // release: Config tab widgets. The reset button needs a 5-second two-click confirmation.
        private OpLabel _configStatus;
        private OpSimpleButton _resetButton;
        private OpSimpleButton _languageButton;
        private OpLabel _languageLabel;
        private bool _resetArmed;
        private float _resetArmedUntil;

        internal RemixOptions()
        {
            OnConfigChanged += HandleConfigChanged;
            OnActivate += HandleActivate;
            OnDeactivate += HandleDeactivate;
            OnUnload += HandleUnload;
        }

        internal static void Register()
        {
            try
            {
                if (MachineConnector.GetRegisteredOI(ModIdentity.ModId) is RemixOptions)
                {
                    RWProtoPlugin.InfoLog("[remix] option interface already registered for " + ModIdentity.ModId);
                    return;
                }
                RemixOptions options = new RemixOptions();
                if (MachineConnector.SetRegisteredOI(ModIdentity.ModId, options))
                {
                    RWProtoPlugin.InfoLog("[remix] registered OptionInterface for " + ModIdentity.ModId);
                }
                else
                {
                    RWProtoPlugin.WarnLog("[remix] SetRegisteredOI(" + ModIdentity.ModId
                        + ") returned false; keeping the stock config page and continuing normally");
                }
            }
            catch (Exception ex)
            {
                RWProtoPlugin.LogErrorOnce("remix-register", ex);
            }
        }

        public override void Initialize()
        {
            base.Initialize();
            _active = false;
            _uiDirty = false;
            _suppressUiEvents = true;
            if (!_bound)
            {
                BindAll();
                _bound = true;
            }
            LoadConfigFromJson();
            BuildTabs();
        }

        private void BindAll()
        {
            RWConfig defaults = new RWConfig();
            // release: master switch at the top of the Movement tab. Off restores vanilla
            // movement, jump, sprint, zero-G and ledge parameters.
            _movementEnabled = BindBool("movement", "enabled", "movement_enabled",
                defaults.Movement.Enabled, "Movement: master switch for the custom movement, jump, sprint, zero-G and ledge assists.");
            _moveSpeed = BindFloat("movement", "moveSpeedMultiplier", "move_speed",
                defaults.Movement.MoveSpeedMultiplier, 0.5f, 3.0f, 2, "Movement: speed multiplier.");
            _jumpSpeed = BindFloat("movement", "jumpVelocityMultiplier", "jump_speed",
                defaults.Movement.JumpVelocityMultiplier, 0.5f, 3.0f, 2, "Movement: jump velocity multiplier.");
            _instantJump = BindFloat("movement", "instantJumpBoostMultiplier", "instant_jump",
                defaults.Movement.InstantJumpBoostMultiplier, 0.0f, 2.5f, 2, "Movement: instant jump charge multiplier.");
            _sprintEnabled = BindBool("movement", "sprintEnabled", "sprint_enabled",
                defaults.Movement.SprintEnabled, "Movement: enable LeftShift sprint.");
            _sprintSpeed = BindFloat("movement", "sprintSpeedMultiplier", "sprint_speed",
                defaults.Movement.SprintSpeedMultiplier, 1.0f, 3.0f, 2, "Movement: sprint speed multiplier.");
            _disableCrouchChargeJump = BindBool("movement", "disableCrouchChargeJump",
                "disable_crouch_charge_jump", defaults.Movement.DisableCrouchChargeJump,
                "Movement: disable the crouch charge jump to prevent accidental super-jumps; the SU_A43 tutorial air wall is lifted automatically while movement is enabled. Untick to restore the vanilla crouch charge jump.");
            _swimMaxSpeed = BindFloat("zeroG", "swimMaxSpeed", "swim_max_speed",
                defaults.ZeroG.SwimMaxSpeed, 0.0f, 8.0f, 1, "Movement: zero-G swimming speed cap.");
            _swimAccel = BindFloat("zeroG", "swimAccel", "swim_accel",
                defaults.ZeroG.SwimAccel, 0.0f, 1.0f, 2, "Movement: zero-G swimming acceleration.");

            _weaponsEnabled = BindBool("weapons", "enabled", "weapons_enabled",
                defaults.Weapons.Enabled, "Combat: master weapon switch (initial session state; F6 toggles it live).");
            // release: top-of-page input takeover switch on the Controls tab.
            _controlsOverride = BindBool("controls", "overrideEnabled", "controls_override",
                defaults.Controls.OverrideEnabled, "Controls: take over keyboard/mouse input; off hands control back to vanilla.");
            _masterVolume = BindFloat("audio", "masterVolume", "master_volume",
                defaults.Audio.MasterVolume, 0.0f, 1.0f, 2, "Combat: gun audio master volume.");
            _physicalDrops = BindBool("loot", "physicalDropsEnabled", "loot_physical_drops",
                defaults.Loot.PhysicalDropsEnabled, "Combat: spawn room-local physical loot drops.");
            _killAmmoChance = BindFloat("loot", "killAmmoChance", "kill_ammo_chance",
                defaults.Loot.KillAmmoChance, 0.0f, 1.0f, 2, "Loot: kill ammo drop chance.");
            _lowHealthMedkitChance = BindFloat("loot", "lowHealthMedkitChance", "low_health_medkit_chance",
                defaults.Loot.LowHealthMedkitChance, 0.0f, 1.0f, 2, "Loot: low-health medkit drop chance.");

            _healthEnabled = BindBool("health", "enabled", "health_enabled",
                defaults.Health.Enabled, "Survival: enable the health buffer.");
            // release: top-of-page anti-hazard master switch on the Survival tab.
            _antiHazardEnabled = BindBool("antiHazard", "enabled", "anti_hazard_enabled",
                defaults.AntiHazard.Enabled, "Survival: master switch for all anti-hazard countermeasures.");
            _pitRescueEnabled = BindBool("health", "pitRescueEnabled", "pit_rescue_enabled",
                defaults.Health.PitRescueEnabled, "Survival: enable tiered pit rescue.");
            _pitRescueEdgeInset = BindFloat("health", "pitRescueEdgeInsetPx", "pit_rescue_edge_inset",
                defaults.Health.PitRescueEdgeInsetPx, 0.0f, 30.0f, 1, "Survival: pit-rescue ground edge inset (px).");
            _wormGrassRadius = BindFloat("antiHazard", "wormGrassSuppressRadiusPx", "worm_grass_radius",
                defaults.AntiHazard.WormGrassSuppressRadiusPx, 0.0f, 200.0f, 0, "Survival: WormGrass burn suppression radius (px).");
            _corruptionThreshold = BindFloat("antiHazard", "daddyCorruptionSuppressThreshold", "corruption_threshold",
                defaults.AntiHazard.DaddyCorruptionSuppressThreshold, 0.5f, 10.0f, 1, "Survival: wall DaddyCorruption suppression threshold.");
            _debugPanelEnabled = BindBool("debugSpawner", "enabled", "debug_panel_enabled",
                defaults.DebugSpawner.Enabled, "Debug: enable the F7 debug panel.");

            // release: the last three Remix toggles map to the release/release feature switches. They use
            // the same text-level token write-back as every other row.
            _scavengerHeadshotGore = BindBool("scavengerHeadshot", "goreEnabled", "scavenger_headshot_gore",
                defaults.ScavengerHeadshot.GoreEnabled, "Combat: scavenger headshot gore (off keeps the headshot logic and sound but hides no head sprites and spawns no gore).");
            _corpseCarvingEnabled = BindBool("corpseCarving", "enabled", "corpse_carving_enabled",
                defaults.CorpseCarving.Enabled, "Combat: hold the melee key on a corpse to carve food.");
            _corpsePassThroughEnabled = BindBool("corpsePassThrough", "enabled", "corpse_pass_through_enabled",
                defaults.CorpsePassThrough.Enabled, "Survival: let the player pass through dead bodies in tunnels to keep paths clear.");

            // release: 6th tab "HUD & Sunrise". Same text-level JsonFieldPatch write-back, the same
            // UiMatchesConfig gate and the same cross-tab refresh as every other row.
            // release: top-of-page sunrise master switch on the HUD & Sunrise tab.
            _sunriseEnabled = BindBool("sunrise", "enabled", "sunrise_enabled",
                defaults.Sunrise.Enabled, "Sunrise: master switch for the high-altitude cloud sunrise.");
            _hudAutoFadeEnabled = BindBool("hud", "autoFadeEnabled", "hud_auto_fade_enabled",
                defaults.Hud.AutoFadeEnabled, "HUD: fade the bottom-left HUD out while idle.");
            _hudIdleAlpha = BindFloat("hud", "idleAlpha", "hud_idle_alpha",
                defaults.Hud.IdleAlpha, 0.15f, 1.00f, 2, "HUD: opacity while idle (0.15-1.00).");
            _hudBackdropAlpha = BindFloat("hud", "backdropAlpha", "hud_backdrop_alpha",
                defaults.Hud.BackdropAlpha, 0.00f, 1.00f, 2, "HUD: backdrop glow opacity (0.00-1.00).");
            _hudThreatPulseIgnoreDeadOnly = BindBool("hud", "threatPulseIgnoreDeadOnly",
                "hud_threat_pulse_ignore_dead_only", defaults.Hud.ThreatPulseIgnoreDeadOnly,
                "HUD: hide the vanilla threat-music dot circle while the room has no live dangerous creature (visual only).");
            _sunriseResetRainCycle = BindBool("sunrise", "resetRainCycleOnComplete",
                "sunrise_reset_rain_cycle", defaults.Sunrise.ResetRainCycleOnComplete,
                "Sunrise: start a real new rain cycle when the automatic sunrise completes.");
            _sunriseCrossRoomNightTimer = BindBool("sunrise", "crossRoomNightTimer",
                "sunrise_cross_room_night_timer", defaults.Sunrise.CrossRoomNightTimer,
                "Sunrise: accumulate the full-night wait across high-altitude rooms and pause indoors.");
            _sunriseNightCountdownRing = BindBool("sunrise", "nightCountdownRingEnabled",
                "sunrise_night_countdown_ring", defaults.Sunrise.NightCountdownRingEnabled,
                "Sunrise: draw the 12-dot night wait / sunrise ring on the map key.");

            // release: keyboard controls. Each KeyCode configurable mirrors one rw_tuning.json
            // controls/debugSpawner token; the OpKeyBinder in the Controls tab edits it.
            _kbFire = BindKey("controls", "fireKey", "kb_fire", defaults.Controls.Fire.Primary,
                "Controls: fire weapon.");
            _kbReload = BindKey("controls", "reloadKey", "kb_reload", defaults.Controls.Reload.Primary,
                "Controls: reload weapon (primary).");
            _kbReloadAlt = BindKey("controls", "reloadAltKey", "kb_reload_alt", defaults.Controls.Reload.Secondary,
                "Controls: reload weapon (alternate).");
            _kbPickup = BindKey("controls", "pickupKey", "kb_pickup", defaults.Controls.Pickup.Primary,
                "Controls: grab / eat (primary).");
            _kbPickupAlt = BindKey("controls", "pickupAltKey", "kb_pickup_alt", defaults.Controls.Pickup.Secondary,
                "Controls: grab / eat (alternate).");
            _kbMelee = BindKey("controls", "meleeKey", "kb_melee", defaults.Controls.Melee.Primary,
                "Controls: quick melee (primary).");
            _kbMeleeAlt = BindKey("controls", "meleeAltKey", "kb_melee_alt", defaults.Controls.Melee.Secondary,
                "Controls: quick melee (alternate).");
            _kbSpecial = BindKey("controls", "specialKey", "kb_special", defaults.Controls.Special.Primary,
                "Controls: optional Watcher special key (OR'ed with the vanilla spec input).");
            _kbSpecialAlt = BindKey("controls", "specialAltKey", "kb_special_alt", defaults.Controls.Special.Secondary,
                "Controls: optional Watcher special key (alternate).");
            _kbToggleWeapons = BindKey("controls", "toggleWeaponsKey", "kb_toggle_weapons",
                defaults.Controls.ToggleWeapons.Primary,
                "Controls: toggle weapons / normal mode for the current session.");
            _kbToggleWeaponsAlt = BindKey("controls", "toggleWeaponsAltKey", "kb_toggle_weapons_alt",
                defaults.Controls.ToggleWeapons.Secondary,
                "Controls: toggle weapons / normal mode (alternate).");
            _kbHeal = BindKey("controls", "healKey", "kb_heal", defaults.Controls.Heal.Primary,
                "Controls: use medkit (primary).");
            _kbHealAlt = BindKey("controls", "healAltKey", "kb_heal_alt", defaults.Controls.Heal.Secondary,
                "Controls: use medkit (alternate).");
            _kbWeaponWheel = BindKey("controls", "weaponWheelKey", "kb_weapon_wheel", defaults.Controls.WeaponWheel.Primary,
                "Controls: weapon wheel (primary).");
            _kbWeaponWheelAlt = BindKey("controls", "weaponWheelAltKey", "kb_weapon_wheel_alt", defaults.Controls.WeaponWheel.Secondary,
                "Controls: weapon wheel (alternate).");
            _kbThrow = BindKey("controls", "throwKey", "kb_throw", defaults.Controls.Throw.Primary,
                "Controls: throw object.");
            _kbSprint = BindKey("controls", "sprintKey", "kb_sprint", defaults.Controls.Sprint.Primary,
                "Controls: sprint.");
            _kbMap = BindKey("controls", "mapKey", "kb_map", defaults.Controls.Map.Primary,
                "Controls: map (primary).");
            _kbMapAlt = BindKey("controls", "mapAltKey", "kb_map_alt", defaults.Controls.Map.Secondary,
                "Controls: map (alternate).");
            _kbInventory = BindKey("controls", "inventoryKey", "kb_inventory", defaults.Controls.Inventory.Primary,
                "Controls: inventory (primary).");
            _kbInventoryAlt = BindKey("controls", "inventoryAltKey", "kb_inventory_alt", defaults.Controls.Inventory.Secondary,
                "Controls: inventory (alternate).");
            _kbDebug = BindKey("debugSpawner", "toggleKey", "kb_debug_toggle", defaults.DebugSpawner.Toggle,
                "Debug: debug spawner panel toggle.");
        }

        private Configurable<KeyCode> BindKey(string section, string fileKey, string bindKey,
            KeyCode defaultValue, string description)
        {
            Configurable<KeyCode> configurable = config.Bind(bindKey, defaultValue,
                new ConfigurableInfo(ModText.RemixDescription(bindKey, description), null, ""));
            _keys.Add(new KeyEntry
            {
                Section = section,
                Key = fileKey,
                BindKey = bindKey,
                DescriptionFallback = description,
                Config = configurable,
                Original = defaultValue
            });
            return configurable;
        }

        private Configurable<float> BindFloat(string section, string fileKey, string bindKey,
            float defaultValue, float min, float max, int decimals, string description)
        {
            Configurable<float> configurable = config.Bind(bindKey, defaultValue,
                new ConfigurableInfo(ModText.RemixDescription(bindKey, description),
                    new ConfigAcceptableRange<float>(min, max), ""));
            _floats.Add(new FloatEntry
            {
                Section = section,
                Key = fileKey,
                BindKey = bindKey,
                DescriptionFallback = description,
                Config = configurable,
                Original = configurable.Value
            });
            return configurable;
        }

        private Configurable<bool> BindBool(string section, string fileKey, string bindKey,
            bool defaultValue, string description)
        {
            Configurable<bool> configurable = config.Bind(bindKey, defaultValue,
                new ConfigurableInfo(ModText.RemixDescription(bindKey, description), null, ""));
            _bools.Add(new BoolEntry
            {
                Section = section,
                Key = fileKey,
                BindKey = bindKey,
                DescriptionFallback = description,
                Config = configurable,
                Original = configurable.Value
            });
            return configurable;
        }

        // release: row helpers derive their visible label + hover description from the bind key
        // (ModText "remix.label.<bindKey>" / "remix.desc.<bindKey>"), falling back to the
        // historical English literals passed by BindAll/BuildTabs when a key is absent.
        private FloatEntry FindFloatEntry(Configurable<float> configurable)
        {
            for (int i = 0; i < _floats.Count; i++)
            {
                if (ReferenceEquals(_floats[i].Config, configurable)) return _floats[i];
            }
            return null;
        }

        private BoolEntry FindBoolEntry(Configurable<bool> configurable)
        {
            for (int i = 0; i < _bools.Count; i++)
            {
                if (ReferenceEquals(_bools[i].Config, configurable)) return _bools[i];
            }
            return null;
        }

        private KeyEntry FindKeyEntry(Configurable<KeyCode> configurable)
        {
            for (int i = 0; i < _keys.Count; i++)
            {
                if (ReferenceEquals(_keys[i].Config, configurable)) return _keys[i];
            }
            return null;
        }

        private void BuildTabs()
        {
            // release: the four row-based tabs are driven by RemixLayoutRules row specs, so
            // the 600x600 layout test and the rendered widgets share one source of truth.
            OpTab movement = new OpTab(this, TabNames[0]);
            float movementY = RemixLayoutRules.TopY;
            AddSpecRows(movement, ref movementY, RemixLayoutRules.MovementRows);

            OpTab combat = new OpTab(this, TabNames[1]);
            float combatY = RemixLayoutRules.TopY;
            AddSpecRows(combat, ref combatY, RemixLayoutRules.CombatRows);

            OpTab survival = new OpTab(this, TabNames[2]);
            float survivalY = RemixLayoutRules.TopY;
            AddSpecRows(survival, ref survivalY, RemixLayoutRules.SurvivalRows);

            OpTab controls = BuildControlsTab();
            OpTab configTab = BuildConfigTab();
            OpTab hudSunrise = BuildHudSunriseTab();

            // release: 5th tab Config; release: 6th tab HUD & Sunrise. ConfigTabController supports
            // up to 8 tabs; this hotfix keeps exactly six tabs.
            Tabs = new OpTab[] { movement, combat, survival, controls, configTab, hudSunrise };
        }

        private void AddSpecRows(OpTab tab, ref float y, RemixRowSpec[] rows)
        {
            if (rows == null) return;
            for (int i = 0; i < rows.Length; i++)
            {
                RemixRowSpec spec = rows[i];
                if (spec.Kind == RemixRowKind.Float)
                {
                    Configurable<float> configurable = FindFloatConfigurable(spec.BindKey);
                    if (configurable == null) continue;
                    AddFloatRow(tab, ref y, spec.FallbackLabel, configurable, spec.Decimals);
                }
                else
                {
                    Configurable<bool> configurable = FindBoolConfigurable(spec.BindKey);
                    if (configurable == null) continue;
                    AddBoolRow(tab, ref y, spec.FallbackLabel, configurable);
                }
            }
        }

        private Configurable<float> FindFloatConfigurable(string bindKey)
        {
            for (int i = 0; i < _floats.Count; i++)
            {
                if (string.Equals(_floats[i].BindKey, bindKey, StringComparison.Ordinal))
                {
                    return _floats[i].Config;
                }
            }
            return null;
        }

        private Configurable<bool> FindBoolConfigurable(string bindKey)
        {
            for (int i = 0; i < _bools.Count; i++)
            {
                if (string.Equals(_bools[i].BindKey, bindKey, StringComparison.Ordinal))
                {
                    return _bools[i].Config;
                }
            }
            return null;
        }

        // release: 6th tab. Rows come from RemixLayoutRules.HudRows (8 rows).
        private OpTab BuildHudSunriseTab()
        {
            OpTab hudSunrise = new OpTab(this, TabNames[5]);
            float y = RemixLayoutRules.TopY;
            AddSpecRows(hudSunrise, ref y, RemixLayoutRules.HudRows);
            return hudSunrise;
        }

        private OpTab BuildControlsTab()
        {
            OpTab controls = new OpTab(this, TabNames[3]);
            controls.AddItems(new OpLabel(
                new Vector2(RemixLayoutRules.ContentMarginX, RemixLayoutRules.ControlsHintY),
                new Vector2(RemixLayoutRules.ContentWidth, RemixLayoutRules.ControlsHintHeight),
                ModText.ForRemix("remix.controls.hint"), FLabelAlignment.Left));

            // release: take-over switch at the top of the Controls tab.
            float overrideCursor = RemixLayoutRules.ControlsOverrideY + RemixLayoutRules.BoolHeight;
            AddBoolRow(controls, ref overrideCursor, "Take Over Keyboard/Mouse", _controlsOverride);

            // Two tidy columns: 11 binders each, 31px pitch, inside the 600x600 OpTab canvas.
            float leftX = RemixLayoutRules.ControlsLeftX;
            float rightX = RemixLayoutRules.ControlsRightX;
            float topY = RemixLayoutRules.ControlsKeyTopY;
            float step = RemixLayoutRules.ControlsKeyStep;
            AddKeyCell(controls, leftX, topY - step * 0f, "Fire", _kbFire);
            AddKeyCell(controls, leftX, topY - step * 1f, "Reload", _kbReload);
            AddKeyCell(controls, leftX, topY - step * 2f, "Reload Alt", _kbReloadAlt);
            AddKeyCell(controls, leftX, topY - step * 3f, "Grab / Eat", _kbPickup);
            AddKeyCell(controls, leftX, topY - step * 4f, "Grab Alt", _kbPickupAlt);
            AddKeyCell(controls, leftX, topY - step * 5f, "Melee", _kbMelee);
            AddKeyCell(controls, leftX, topY - step * 6f, "Melee Alt", _kbMeleeAlt);
            AddKeyCell(controls, leftX, topY - step * 7f, "Heal", _kbHeal);
            AddKeyCell(controls, leftX, topY - step * 8f, "Heal Alt", _kbHealAlt);
            AddKeyCell(controls, leftX, topY - step * 9f, "Special Key", _kbSpecial);
            AddKeyCell(controls, leftX, topY - step * 10f, "Special Alt", _kbSpecialAlt);

            AddKeyCell(controls, rightX, topY - step * 0f, "Weapon Wheel", _kbWeaponWheel);
            AddKeyCell(controls, rightX, topY - step * 1f, "Wheel Alt", _kbWeaponWheelAlt);
            AddKeyCell(controls, rightX, topY - step * 2f, "Throw", _kbThrow);
            AddKeyCell(controls, rightX, topY - step * 3f, "Sprint", _kbSprint);
            AddKeyCell(controls, rightX, topY - step * 4f, "Map", _kbMap);
            AddKeyCell(controls, rightX, topY - step * 5f, "Map Alt", _kbMapAlt);
            AddKeyCell(controls, rightX, topY - step * 6f, "Inventory", _kbInventory);
            AddKeyCell(controls, rightX, topY - step * 7f, "Inventory Alt", _kbInventoryAlt);
            AddKeyCell(controls, rightX, topY - step * 8f, "Toggle Weapons", _kbToggleWeapons);
            AddKeyCell(controls, rightX, topY - step * 9f, "Toggle Alt", _kbToggleWeaponsAlt);
            AddKeyCell(controls, rightX, topY - step * 10f, "Debug Panel", _kbDebug);

            controls.AddItems(new OpLabel(
                new Vector2(RemixLayoutRules.ContentMarginX, RemixLayoutRules.ControlsPresetsLabelY),
                new Vector2(RemixLayoutRules.ContentWidth, RemixLayoutRules.ControlsPresetsLabelHeight),
                ModText.ForRemix("remix.controls.presets"), FLabelAlignment.Left));
            OpSimpleButton standard = new OpSimpleButton(
                new Vector2(RemixLayoutRules.ContentMarginX, RemixLayoutRules.ControlsPresetsButtonY),
                new Vector2(RemixLayoutRules.ControlsPresetsButtonWidth, RemixLayoutRules.ControlsPresetsButtonHeight),
                ModText.ForRemix("remix.controls.standard"));
            standard.description = ModText.ForRemix("remix.controls.standard.desc");
            standard.OnClick += HandlePresetStandardKeyboard;
            OpSimpleButton g502 = new OpSimpleButton(
                new Vector2(RemixLayoutRules.ControlsRightX, RemixLayoutRules.ControlsPresetsButtonY),
                new Vector2(RemixLayoutRules.ControlsPresetsButtonWidth, RemixLayoutRules.ControlsPresetsButtonHeight),
                ModText.ForRemix("remix.controls.g502"));
            g502.description = ModText.ForRemix("remix.controls.g502.desc");
            g502.OnClick += HandlePresetG502;
            controls.AddItems(standard, g502);
            controls.AddItems(new OpLabel(
                new Vector2(RemixLayoutRules.ContentMarginX, RemixLayoutRules.ControlsFooterY),
                new Vector2(RemixLayoutRules.ContentWidth, RemixLayoutRules.ControlsFooterHeight),
                ModText.ForRemix("remix.controls.footer"), FLabelAlignment.Left));
            return controls;
        }

        // ------------------------------------------------------------------ release Config tab

        private OpTab BuildConfigTab()
        {
            OpTab tab = new OpTab(this, TabNames[4]);
            tab.AddItems(new OpLabel(new Vector2(18f, 548f), new Vector2(564f, 24f),
                ModText.ForRemix("remix.config.title"), FLabelAlignment.Left));

            tab.AddItems(new OpLabel(new Vector2(18f, 506f), new Vector2(564f, 24f),
                ModText.ForRemix("remix.config.backup"), FLabelAlignment.Left));
            OpLabel folder = new OpLabel(new Vector2(18f, 480f), new Vector2(564f, 20f),
                ModText.ForRemixFormat("remix.config.folder", ModIdentity.BackupFolderName), FLabelAlignment.Left);
            folder.alpha = 0.8f;
            tab.AddItems(folder);

            OpSimpleButton export = MakeConfigButton(new Vector2(18f, 436f), new Vector2(260f, 30f),
                ModText.ForRemix("remix.config.export"), ModText.ForRemix("remix.config.export.desc"));
            export.OnClick += HandleExportBackup;
            OpSimpleButton import = MakeConfigButton(new Vector2(298f, 436f), new Vector2(260f, 30f),
                ModText.ForRemix("remix.config.import"), ModText.ForRemix("remix.config.import.desc"));
            import.OnClick += HandleImportBackup;
            OpSimpleButton openFolder = MakeConfigButton(new Vector2(18f, 394f), new Vector2(260f, 30f),
                ModText.ForRemix("remix.config.open"), ModText.ForRemix("remix.config.open.desc"));
            openFolder.OnClick += HandleOpenBackupFolder;
            tab.AddItems(export, import, openFolder);

            tab.AddItems(new OpLabel(new Vector2(18f, 352f), new Vector2(564f, 24f),
                ModText.ForRemix("remix.config.share"), FLabelAlignment.Left));
            OpLabel shareHint = new OpLabel(new Vector2(18f, 326f), new Vector2(564f, 20f),
                ModText.ForRemix("remix.config.share.hint"), FLabelAlignment.Left);
            shareHint.alpha = 0.8f;
            tab.AddItems(shareHint);
            OpSimpleButton copy = MakeConfigButton(new Vector2(18f, 282f), new Vector2(260f, 30f),
                ModText.ForRemix("remix.config.copy"), ModText.ForRemix("remix.config.copy.desc"));
            copy.OnClick += HandleCopyShareCode;
            OpSimpleButton paste = MakeConfigButton(new Vector2(298f, 282f), new Vector2(260f, 30f),
                ModText.ForRemix("remix.config.paste"), ModText.ForRemix("remix.config.paste.desc"));
            paste.OnClick += HandleImportFromClipboard;
            tab.AddItems(copy, paste);

            tab.AddItems(new OpLabel(new Vector2(18f, 240f), new Vector2(564f, 24f),
                ModText.ForRemix("remix.config.recovery"), FLabelAlignment.Left));
            OpSimpleButton restore = MakeConfigButton(new Vector2(18f, 196f), new Vector2(300f, 30f),
                ModText.ForRemix("remix.config.restore"), ModText.ForRemix("remix.config.restore.desc"));
            restore.OnClick += HandleRestorePreUpgradeBackup;
            _resetButton = MakeConfigButton(new Vector2(18f, 154f), new Vector2(300f, 30f),
                ResetDefaultsText, ModText.ForRemix("remix.config.reset.desc"));
            _resetButton.OnClick += HandleResetDefaults;
            tab.AddItems(restore, _resetButton);

            // release: language control in the free bottom-right column (right of Restore/Reset,
            // above the status bar). It is the only new control on this page; the three slider
            // tabs and the 6th HUD & Sunrise tab are untouched.
            _languageLabel = new OpLabel(new Vector2(LanguageLabelX, LanguageLabelY),
                new Vector2(LanguageButtonWidth, 22f), ModText.ForRemix("lang.label"), FLabelAlignment.Left);
            _languageLabel.description = ModText.ForRemix("lang.desc");
            _languageButton = new OpSimpleButton(new Vector2(LanguageButtonX, LanguageButtonY),
                new Vector2(LanguageButtonWidth, LanguageButtonHeight),
                ModText.ForRemixFormat("lang.button",
                    ModText.LanguageModeLabel(ModText.CurrentMode, true)));
            _languageButton.description = ModText.ForRemix("lang.desc");
            _languageButton.OnClick += HandleLanguageCycle;
            tab.AddItems(_languageLabel, _languageButton);

            // Bottom status bar: every Config operation reports success or the validation error here.
            _configStatus = new OpLabel(new Vector2(18f, 40f), new Vector2(564f, 96f),
                ModText.ForRemix("remix.config.status.ready"), FLabelAlignment.Left);
            _configStatus.autoWrap = true;
            _configStatus.alpha = 0.9f;
            tab.AddItems(_configStatus);
            return tab;
        }

        private static OpSimpleButton MakeConfigButton(Vector2 pos, Vector2 size, string text, string description)
        {
            OpSimpleButton button = new OpSimpleButton(pos, size, text);
            button.description = description;
            return button;
        }

        private void HandleExportBackup(UIfocusable trigger)
        {
            ClearResetArm();
            SetConfigStatus(ConfigTransfer.ExportLocalBackup());
        }

        private void HandleImportBackup(UIfocusable trigger)
        {
            ClearResetArm();
            ConfigTransferResult result = ConfigTransfer.ImportLocalBackup();
            if (result.Ok) RefreshAllFromDisk();
            SetConfigStatus(result);
        }

        private void HandleOpenBackupFolder(UIfocusable trigger)
        {
            ClearResetArm();
            SetConfigStatus(ConfigTransfer.OpenBackupFolder());
        }

        private void HandleCopyShareCode(UIfocusable trigger)
        {
            ClearResetArm();
            SetConfigStatus(ConfigTransfer.CopyShareCode());
        }

        private void HandleImportFromClipboard(UIfocusable trigger)
        {
            ClearResetArm();
            ConfigTransferResult result = ConfigTransfer.ImportFromClipboard();
            if (result.Ok) RefreshAllFromDisk();
            SetConfigStatus(result);
        }

        private void HandleRestorePreUpgradeBackup(UIfocusable trigger)
        {
            ClearResetArm();
            ConfigTransferResult result = ConfigTransfer.RestorePreUpgradeBackup();
            if (result.Ok) RefreshAllFromDisk();
            SetConfigStatus(result);
        }

        private void HandleResetDefaults(UIfocusable trigger)
        {
            if (_resetArmed && Time.unscaledTime <= _resetArmedUntil)
            {
                ClearResetArm();
                ConfigTransferResult result = ConfigTransfer.ResetToDefaults();
                if (result.Ok) RefreshAllFromDisk();
                SetConfigStatus(result);
                return;
            }
            _resetArmed = true;
            _resetArmedUntil = Time.unscaledTime + 5f;
            if (_resetButton != null) _resetButton.text = ResetConfirmText;
            SetConfigStatus(ModText.ForRemixFormat("remix.reset.armed", "5.0"));
            RWProtoPlugin.InfoLog("[remix-config] reset armed (5s confirm window)");
        }

        // release: cycle Auto -> English -> Chinese (Simplified), persist hud.language through the
        // same text-level JSON patch as every other option, reload the runtime config, then ask
        // Remix to rebuild its menu so all six tabs immediately show the new language's labels
        // and hover descriptions. Pending slider edits are saved first so the reload cannot drop them.
        private void HandleLanguageCycle(UIfocusable trigger)
        {
            ClearResetArm();
            try
            {
                string next = ModText.NextLanguageMode(ModText.CurrentMode);
                if (_uiDirty && UiMatchesConfig() && ConfigConnector.InModdingMenu)
                {
                    try
                    {
                        ConfigConnector.SaveConfig(true);
                    }
                    catch (Exception ex)
                    {
                        RWProtoPlugin.LogErrorOnce("remix-language-save", ex);
                    }
                }
                string path = PluginPaths.ConfigFile;
                if (!File.Exists(path))
                {
                    SetConfigStatus(ModText.ForRemixFormat("lang.failed", ModText.ForRemix("cfg.not_found")));
                    return;
                }
                string working = File.ReadAllText(path);
                string patched;
                if (!JsonFieldPatch.TrySetScalar(working, "hud", "language", "\"" + next + "\"", out patched))
                {
                    SetConfigStatus(ModText.ForRemixFormat("lang.failed", "patch failed"));
                    return;
                }
                string writeError;
                if (!ConfigTransfer.WriteTextAtomic(path, patched, out writeError))
                {
                    SetConfigStatus(ModText.ForRemixFormat("lang.failed", writeError ?? "write failed"));
                    return;
                }
                _uiDirty = false;
                RWProtoPlugin.ReloadConfig("remix-language");
                string modeLabel = ModText.LanguageModeLabel(next, true);
                SetConfigStatus(ModText.ForRemixFormat("lang.saved", modeLabel));
                if (_languageButton != null)
                {
                    _languageButton.text = ModText.ForRemixFormat("lang.button", modeLabel);
                }
                ConfigConnector.RequestReloadMenu();
            }
            catch (Exception ex)
            {
                RWProtoPlugin.LogErrorOnce("remix-language", ex);
            }
        }

        private void ClearResetArm()
        {
            _resetArmed = false;
            _resetArmedUntil = 0f;
            if (_resetButton != null) _resetButton.text = ResetDefaultsText;
        }

        private void SetConfigStatus(ConfigTransferResult result)
        {
            if (result != null) SetConfigStatus(result.Message);
        }

        private void SetConfigStatus(string text)
        {
            if (_configStatus != null) _configStatus.text = text ?? string.Empty;
        }

        /// <summary>
        /// release/release: after import / restore / reset, reload the runtime config and rebuild every
        /// Remix configurable (all 6 tabs) from disk, including the Original snapshots, so a later
        /// Apply cannot write the stale pre-import UI values back.
        /// </summary>
        private void RefreshAllFromDisk()
        {
            ClearResetArm();
            _suppressUiEvents = true;
            try
            {
                RWProtoPlugin.ReloadConfig("remix-config");
                LoadConfigFromJson();
                if (_jsonLoaded) RefreshUiFromConfig();
                _uiDirty = false;
            }
            catch (Exception ex)
            {
                RWProtoPlugin.LogErrorOnce("remix-config-refresh", ex);
            }
            finally
            {
                _suppressUiEvents = false;
                _uiDirty = false;
            }
        }

        public override void Update()
        {
            base.Update();
            if (!_resetArmed) return;
            float remaining = _resetArmedUntil - Time.unscaledTime;
            if (remaining <= 0f)
            {
                ClearResetArm();
                SetConfigStatus(ModText.ForRemix("remix.reset.cancelled"));
                RWProtoPlugin.InfoLog("[remix-config] reset cancelled (timeout)");
                return;
            }
            if (_configStatus != null)
            {
                _configStatus.text = ModText.ForRemixFormat("remix.reset.armed",
                    remaining.ToString("0.0", CultureInfo.InvariantCulture));
            }
        }

        private void AddKeyCell(OpTab tab, float x, float y, string labelText, Configurable<KeyCode> configurable)
        {
            KeyEntry entry = FindKeyEntry(configurable);
            string localizedLabel = entry != null ? ModText.RemixLabel(entry.BindKey, labelText) : labelText;
            string description = entry != null
                ? ModText.RemixDescription(entry.BindKey, entry.DescriptionFallback) : localizedLabel;
            OpLabel label = new OpLabel(new Vector2(x, y),
                new Vector2(RemixLayoutRules.ControlsKeyLabelWidth, RemixLayoutRules.ControlsKeyHeight),
                localizedLabel, FLabelAlignment.Left);
            label.description = description;
            OpKeyBinder binder = new OpKeyBinder(configurable,
                new Vector2(x + RemixLayoutRules.ControlsKeyBinderOffset, y),
                new Vector2(RemixLayoutRules.ControlsKeyBinderWidth, RemixLayoutRules.ControlsKeyHeight), false);
            binder.description = description;
            binder.OnValueChanged += HandleUiValueChanged;
            tab.AddItems(label, binder);
            for (int i = 0; i < _keys.Count; i++)
            {
                if (ReferenceEquals(_keys[i].Config, configurable))
                {
                    _keys[i].Binder = binder;
                    break;
                }
            }
        }

        private void HandlePresetStandardKeyboard(UIfocusable trigger)
        {
            ApplyKeyPreset(false);
        }

        private void HandlePresetG502(UIfocusable trigger)
        {
            ApplyKeyPreset(true);
        }

        private void ApplyKeyPreset(bool dualG502)
        {
            if (!_active || !_jsonLoaded) return;
            try
            {
                _suppressUiEvents = true;
                SetKey(_kbFire, KeyCode.Mouse0);
                SetKey(_kbReload, KeyCode.R);
                SetKey(_kbReloadAlt, KeyCode.Mouse1);
                SetKey(_kbPickup, KeyCode.E);
                SetKey(_kbPickupAlt, dualG502 ? KeyCode.RightControl : KeyCode.None);
                SetKey(_kbMelee, KeyCode.F);
                SetKey(_kbMeleeAlt, KeyCode.F3);
                SetKey(_kbSpecial, KeyCode.None);
                SetKey(_kbSpecialAlt, KeyCode.None);
                SetKey(_kbToggleWeapons, KeyCode.F6);
                SetKey(_kbToggleWeaponsAlt, KeyCode.None);
                SetKey(_kbHeal, KeyCode.V);
                SetKey(_kbHealAlt, KeyCode.H);
                SetKey(_kbWeaponWheel, KeyCode.G);
                SetKey(_kbWeaponWheelAlt, dualG502 ? KeyCode.F2 : KeyCode.None);
                SetKey(_kbThrow, KeyCode.Q);
                SetKey(_kbSprint, KeyCode.LeftShift);
                SetKey(_kbMap, KeyCode.Tab);
                SetKey(_kbMapAlt, KeyCode.Mouse2);
                SetKey(_kbInventory, KeyCode.B);
                SetKey(_kbInventoryAlt, dualG502 ? KeyCode.RightAlt : KeyCode.None);
                SetKey(_kbDebug, KeyCode.F7);
            }
            finally
            {
                _suppressUiEvents = false;
            }
            _uiDirty = true;
        }

        private void SetKey(Configurable<KeyCode> configurable, KeyCode value)
        {
            if (configurable == null) return;
            configurable.Value = value;
            UIconfig ui = configurable.BoundUIconfig;
            if (ui != null) ui.ShowConfig();
        }

        private void AddFloatRow(OpTab tab, ref float y, string labelText, Configurable<float> configurable,
            int decimals, float rowGap = RemixLayoutRules.DefaultRowGap)
        {
            FloatEntry entry = FindFloatEntry(configurable);
            string label = entry != null ? ModText.RemixLabel(entry.BindKey, labelText) : labelText;
            string description = entry != null
                ? ModText.RemixDescription(entry.BindKey, entry.DescriptionFallback) : label;
            y -= RemixLayoutRules.FloatCaptionHeight;
            OpLabel caption = new OpLabel(
                new Vector2(RemixLayoutRules.RowX, y),
                new Vector2(RemixLayoutRules.RowLabelWidth, RemixLayoutRules.FloatCaptionHeight),
                label, FLabelAlignment.Left);
            caption.description = description;
            tab.AddItems(caption);
            y -= RemixLayoutRules.FloatCaptionSliderGap + RemixLayoutRules.FloatSliderHeight;
            OpFloatSlider slider = new OpFloatSlider(configurable,
                new Vector2(RemixLayoutRules.RowX, y), (int)RemixLayoutRules.SliderLength, (byte)decimals);
            slider.description = description;
            slider.OnValueChanged += HandleUiValueChanged;
            tab.AddItems(slider);
            y -= rowGap;
        }

        private void AddBoolRow(OpTab tab, ref float y, string labelText, Configurable<bool> configurable,
            float rowGap = RemixLayoutRules.DefaultRowGap)
        {
            BoolEntry entry = FindBoolEntry(configurable);
            string labelTextValue = entry != null ? ModText.RemixLabel(entry.BindKey, labelText) : labelText;
            string description = entry != null
                ? ModText.RemixDescription(entry.BindKey, entry.DescriptionFallback) : labelText;
            y -= RemixLayoutRules.BoolHeight;
            OpCheckBox checkBox = new OpCheckBox(configurable, new Vector2(RemixLayoutRules.RowX, y));
            checkBox.description = description;
            checkBox.OnValueChanged += HandleUiValueChanged;
            OpLabel label = new OpLabel(
                new Vector2(RemixLayoutRules.RowX + RemixLayoutRules.RowLabelCheckboxIndent, y),
                new Vector2(RemixLayoutRules.RowLabelWidth - RemixLayoutRules.RowLabelCheckboxIndent,
                    RemixLayoutRules.BoolHeight),
                labelTextValue, FLabelAlignment.Left);
            label.description = description;
            tab.AddItems(checkBox, label);
            y -= rowGap;
        }

        private void HandleUiValueChanged(UIconfig config, string value, string oldValue)
        {
            if (_suppressUiEvents) return;
            _uiDirty = true;
        }

        private void HandleActivate()
        {
            _active = true;
            _suppressUiEvents = true;
            try
            {
                ClearResetArm();
                LoadConfigFromJson();
                if (_jsonLoaded) RefreshUiFromConfig();
            }
            finally
            {
                _suppressUiEvents = false;
                _uiDirty = false;
            }
        }

        private void HandleDeactivate()
        {
            _active = false;
            _uiDirty = false;
            _suppressUiEvents = true;
            ClearResetArm();
        }

        private void HandleUnload()
        {
            _active = false;
            _uiDirty = false;
            _suppressUiEvents = true;
            ClearResetArm();
        }

        private void LoadConfigFromJson()
        {
            _jsonLoaded = false;
            string error;
            RWConfig cfg = null;
            try
            {
                cfg = RWConfig.Load(PluginPaths.ConfigFile, out error);
            }
            catch (Exception ex)
            {
                error = ex.GetType().Name + ": " + ex.Message;
                RWProtoPlugin.LogErrorOnce("remix-load", ex);
            }
            if (cfg == null)
            {
                RWProtoPlugin.WarnLog("[remix] rw_tuning.json unavailable (" + (error ?? "unknown")
                    + "); keeping UI defaults and refusing to write back");
                return;
            }
            _movementEnabled.Value = cfg.Movement.Enabled;
            _moveSpeed.Value = cfg.Movement.MoveSpeedMultiplier;
            _jumpSpeed.Value = cfg.Movement.JumpVelocityMultiplier;
            _instantJump.Value = cfg.Movement.InstantJumpBoostMultiplier;
            _sprintEnabled.Value = cfg.Movement.SprintEnabled;
            _sprintSpeed.Value = cfg.Movement.SprintSpeedMultiplier;
            _disableCrouchChargeJump.Value = cfg.Movement.DisableCrouchChargeJump;
            _swimMaxSpeed.Value = cfg.ZeroG.SwimMaxSpeed;
            _swimAccel.Value = cfg.ZeroG.SwimAccel;
            _weaponsEnabled.Value = cfg.Weapons.Enabled;
            _controlsOverride.Value = cfg.Controls.OverrideEnabled;
            _masterVolume.Value = cfg.Audio.MasterVolume;
            _physicalDrops.Value = cfg.Loot.PhysicalDropsEnabled;
            _killAmmoChance.Value = cfg.Loot.KillAmmoChance;
            _lowHealthMedkitChance.Value = cfg.Loot.LowHealthMedkitChance;
            _healthEnabled.Value = cfg.Health.Enabled;
            _antiHazardEnabled.Value = cfg.AntiHazard.Enabled;
            _pitRescueEnabled.Value = cfg.Health.PitRescueEnabled;
            _pitRescueEdgeInset.Value = cfg.Health.PitRescueEdgeInsetPx;
            _wormGrassRadius.Value = cfg.AntiHazard.WormGrassSuppressRadiusPx;
            _corruptionThreshold.Value = cfg.AntiHazard.DaddyCorruptionSuppressThreshold;
            _debugPanelEnabled.Value = cfg.DebugSpawner.Enabled;
            _scavengerHeadshotGore.Value = cfg.ScavengerHeadshot.GoreEnabled;
            _corpseCarvingEnabled.Value = cfg.CorpseCarving.Enabled;
            _corpsePassThroughEnabled.Value = cfg.CorpsePassThrough.Enabled;
            _sunriseEnabled.Value = cfg.Sunrise.Enabled;
            _hudAutoFadeEnabled.Value = cfg.Hud.AutoFadeEnabled;
            _hudIdleAlpha.Value = cfg.Hud.IdleAlpha;
            _hudBackdropAlpha.Value = cfg.Hud.BackdropAlpha;
            _hudThreatPulseIgnoreDeadOnly.Value = cfg.Hud.ThreatPulseIgnoreDeadOnly;
            _sunriseResetRainCycle.Value = cfg.Sunrise.ResetRainCycleOnComplete;
            _sunriseCrossRoomNightTimer.Value = cfg.Sunrise.CrossRoomNightTimer;
            _sunriseNightCountdownRing.Value = cfg.Sunrise.NightCountdownRingEnabled;
            _kbFire.Value = cfg.Controls.Fire.Primary;
            _kbReload.Value = cfg.Controls.Reload.Primary;
            _kbReloadAlt.Value = cfg.Controls.Reload.Secondary;
            _kbPickup.Value = cfg.Controls.Pickup.Primary;
            _kbPickupAlt.Value = cfg.Controls.Pickup.Secondary;
            _kbMelee.Value = cfg.Controls.Melee.Primary;
            _kbMeleeAlt.Value = cfg.Controls.Melee.Secondary;
            _kbSpecial.Value = cfg.Controls.Special.Primary;
            _kbSpecialAlt.Value = cfg.Controls.Special.Secondary;
            _kbToggleWeapons.Value = cfg.Controls.ToggleWeapons.Primary;
            _kbToggleWeaponsAlt.Value = cfg.Controls.ToggleWeapons.Secondary;
            _kbHeal.Value = cfg.Controls.Heal.Primary;
            _kbHealAlt.Value = cfg.Controls.Heal.Secondary;
            _kbWeaponWheel.Value = cfg.Controls.WeaponWheel.Primary;
            _kbWeaponWheelAlt.Value = cfg.Controls.WeaponWheel.Secondary;
            _kbThrow.Value = cfg.Controls.Throw.Primary;
            _kbSprint.Value = cfg.Controls.Sprint.Primary;
            _kbMap.Value = cfg.Controls.Map.Primary;
            _kbMapAlt.Value = cfg.Controls.Map.Secondary;
            _kbInventory.Value = cfg.Controls.Inventory.Primary;
            _kbInventoryAlt.Value = cfg.Controls.Inventory.Secondary;
            _kbDebug.Value = cfg.DebugSpawner.Toggle;
            for (int i = 0; i < _floats.Count; i++)
            {
                _floats[i].Original = _floats[i].Config.Value;
            }
            for (int i = 0; i < _bools.Count; i++)
            {
                _bools[i].Original = _bools[i].Config.Value;
            }
            for (int i = 0; i < _keys.Count; i++)
            {
                _keys[i].Original = _keys[i].Config.Value;
            }
            _jsonLoaded = true;
        }

        private void RefreshUiFromConfig()
        {
            for (int i = 0; i < _floats.Count; i++)
            {
                UIconfig ui = _floats[i].Config.BoundUIconfig;
                if (ui != null) ui.ShowConfig();
            }
            for (int i = 0; i < _bools.Count; i++)
            {
                UIconfig ui = _bools[i].Config.BoundUIconfig;
                if (ui != null) ui.ShowConfig();
            }
            for (int i = 0; i < _keys.Count; i++)
            {
                UIconfig ui = _keys[i].Config.BoundUIconfig;
                if (ui != null) ui.ShowConfig();
            }
        }

        private bool UiMatchesConfig()
        {
            for (int i = 0; i < _floats.Count; i++)
            {
                FloatEntry entry = _floats[i];
                UIconfig ui = entry.Config.BoundUIconfig;
                if (ui == null) continue;
                float parsed;
                if (!float.TryParse(ui.value, NumberStyles.Float, CultureInfo.InvariantCulture, out parsed)) return false;
                if (Math.Abs(parsed - entry.Config.Value) > 0.0001f) return false;
            }
            for (int i = 0; i < _bools.Count; i++)
            {
                BoolEntry entry = _bools[i];
                UIconfig ui = entry.Config.BoundUIconfig;
                if (ui == null) continue;
                bool parsed;
                if (!bool.TryParse(ui.value, out parsed)) return false;
                if (parsed != entry.Config.Value) return false;
            }
            for (int i = 0; i < _keys.Count; i++)
            {
                KeyEntry entry = _keys[i];
                UIconfig ui = entry.Config.BoundUIconfig;
                if (ui == null) continue;
                KeyCode parsed;
                string resolved;
                if (!KeyCodeParser.TryParse(ui.value, out parsed, out resolved)) return false;
                if (parsed != entry.Config.Value) return false;
            }
            return true;
        }

        private void HandleConfigChanged()
        {
            // Reload() also raises OnConfigChanged (e.g. when the config page opens and reads the
            // local ModConfigs txt). Only a user edit inside the open page can set _uiDirty, and
            // the UI must still match the configurables (Save copies UI -> configurable first).
            if (!_active || !_jsonLoaded || !_uiDirty) return;
            if (!UiMatchesConfig()) return;
            try
            {
                string path = PluginPaths.ConfigFile;
                if (!File.Exists(path))
                {
                    RWProtoPlugin.WarnLog("[remix] rw_tuning.json missing during save; write skipped");
                    return;
                }
                string working = File.ReadAllText(path);
                List<string> changed = new List<string>();
                for (int i = 0; i < _floats.Count; i++)
                {
                    FloatEntry entry = _floats[i];
                    float current = entry.Config.Value;
                    if (Math.Abs(current - entry.Original) <= 0.0001f) continue;
                    string literal = current.ToString("0.0####", CultureInfo.InvariantCulture);
                    string next;
                    if (!JsonFieldPatch.TrySetScalar(working, entry.Section, entry.Key, literal, out next))
                    {
                        RWProtoPlugin.WarnLog("[remix] could not patch " + entry.Section + "." + entry.Key
                            + "; rw_tuning.json left unchanged");
                        return;
                    }
                    working = next;
                    changed.Add(entry.Section + "." + entry.Key + "=" + literal);
                }
                for (int i = 0; i < _bools.Count; i++)
                {
                    BoolEntry entry = _bools[i];
                    bool current = entry.Config.Value;
                    if (current == entry.Original) continue;
                    string literal = current ? "true" : "false";
                    string next;
                    if (!JsonFieldPatch.TrySetScalar(working, entry.Section, entry.Key, literal, out next))
                    {
                        RWProtoPlugin.WarnLog("[remix] could not patch " + entry.Section + "." + entry.Key
                            + "; rw_tuning.json left unchanged");
                        return;
                    }
                    working = next;
                    // release: keep the controls.override alias in sync when the legacy
                    // overrideEnabled field is changed from Remix.
                    if (entry.Section == "controls" && entry.Key == "overrideEnabled")
                    {
                        string aliasNext;
                        if (JsonFieldPatch.TrySetScalar(working, "controls", "override", literal, out aliasNext))
                        {
                            working = aliasNext;
                        }
                    }
                    changed.Add(entry.Section + "." + entry.Key + "=" + literal);
                }
                for (int i = 0; i < _keys.Count; i++)
                {
                    KeyEntry entry = _keys[i];
                    KeyCode current = entry.Config.Value;
                    if (current == entry.Original) continue;
                    // Keep the JSON convention: KeyCode.None is written as an empty string.
                    string literal = current == KeyCode.None
                        ? "\"\""
                        : "\"" + current.ToString() + "\"";
                    string next;
                    if (!JsonFieldPatch.TrySetScalar(working, entry.Section, entry.Key, literal, out next))
                    {
                        RWProtoPlugin.WarnLog("[remix] could not patch " + entry.Section + "." + entry.Key
                            + "; rw_tuning.json left unchanged");
                        return;
                    }
                    working = next;
                    changed.Add(entry.Section + "." + entry.Key + "=" + literal);
                }
                if (changed.Count == 0)
                {
                    _uiDirty = false;
                    return;
                }
                if (!(global::Json.Deserialize(working) is Dictionary<string, object>))
                {
                    RWProtoPlugin.WarnLog("[remix] patched JSON failed validation; rw_tuning.json left unchanged");
                    return;
                }
                string writeError;
                if (!ConfigTransfer.WriteTextAtomic(path, working, out writeError))
                {
                    RWProtoPlugin.WarnLog("[remix] atomic save failed; rw_tuning.json left unchanged: "
                        + (writeError ?? "unknown"));
                    return;
                }
                for (int i = 0; i < _floats.Count; i++)
                {
                    _floats[i].Original = _floats[i].Config.Value;
                }
                for (int i = 0; i < _bools.Count; i++)
                {
                    _bools[i].Original = _bools[i].Config.Value;
                }
                for (int i = 0; i < _keys.Count; i++)
                {
                    _keys[i].Original = _keys[i].Config.Value;
                }
                _uiDirty = false;
                RWProtoPlugin.ReloadConfig("remix");
                RWProtoPlugin.InfoLog("[remix] synced config to " + path);
                RWProtoPlugin.InfoLog("[remix] changed fields: " + string.Join(", ", changed.ToArray()));
            }
            catch (Exception ex)
            {
                RWProtoPlugin.LogErrorOnce("remix-sync", ex);
            }
        }
    }

    /// <summary>
    /// Pure text-level JSON scalar patch: updates one direct child of a top-level object without
    /// re-serializing or reformatting the rest of the file. Returns false instead of guessing if
    /// the structure is not the simple config shape this mod ships.
    /// </summary>
    internal static class JsonFieldPatch
    {
        internal static bool TrySetScalar(string json, string section, string key, string literal, out string patched)
        {
            patched = json;
            if (string.IsNullOrEmpty(json) || string.IsNullOrEmpty(section) || string.IsNullOrEmpty(key)
                || literal == null)
            {
                return false;
            }
            int rootStart = SkipWhitespace(json, 0);
            if (rootStart < 0 || rootStart >= json.Length || json[rootStart] != '{') return false;
            int rootEnd = FindMatching(json, rootStart);
            if (rootEnd < 0) return false;
            int sectionKeyStart, sectionValueStart, sectionValueEnd, sectionLast;
            if (!FindDirectMember(json, rootStart, rootEnd, section,
                out sectionKeyStart, out sectionValueStart, out sectionValueEnd, out sectionLast))
            {
                // release: an older rw_tuning.json may predate a whole section (e.g. scavengerHeadshot).
                // Insert a minimal section holding the patched scalar so ticking that Remix option still
                // saves instead of failing. Startup backfill normally has already added it.
                string rootIndent = LineIndent(json, rootEnd);
                string memberIndent = rootIndent + "  ";
                string sectionIndent = memberIndent + "  ";
                string block = "{\n" + sectionIndent + Quote(key) + ": " + literal + "\n" + memberIndent + "}";
                if (sectionLast < 0)
                {
                    if (SkipWhitespace(json, rootStart + 1) != rootEnd) return false;
                    patched = json.Substring(0, rootStart + 1) + "\n" + memberIndent + Quote(section) + ": "
                        + block + "\n" + rootIndent + json.Substring(rootEnd);
                    return true;
                }
                if (sectionLast == -2) return false;
                patched = json.Substring(0, sectionLast) + ",\n" + memberIndent + Quote(section) + ": "
                    + block + json.Substring(sectionLast);
                return true;
            }
            if (sectionValueStart < 0 || sectionValueStart >= json.Length || json[sectionValueStart] != '{')
            {
                return false;
            }
            int sectionEnd = FindMatching(json, sectionValueStart);
            if (sectionEnd < 0) return false;

            int keyStart, valueStart, valueEnd, lastValueEnd;
            if (FindDirectMember(json, sectionValueStart, sectionEnd, key,
                out keyStart, out valueStart, out valueEnd, out lastValueEnd))
            {
                if (valueStart < 0 || valueEnd <= valueStart) return false;
                patched = json.Substring(0, valueStart) + literal + json.Substring(valueEnd);
                return true;
            }
            if (lastValueEnd == -2) return false;
            string indent = LineIndent(json, sectionEnd);
            string keyIndent = indent + "  ";
            if (lastValueEnd < 0)
            {
                if (SkipWhitespace(json, sectionValueStart + 1) != sectionEnd) return false;
                string insert = "\n" + keyIndent + Quote(key) + ": " + literal + "\n" + indent;
                patched = json.Substring(0, sectionEnd) + insert + json.Substring(sectionEnd);
                return true;
            }
            string appended = ",\n" + keyIndent + Quote(key) + ": " + literal;
            patched = json.Substring(0, lastValueEnd) + appended + json.Substring(lastValueEnd);
            return true;
        }

        private static bool FindDirectMember(string s, int objStart, int objEnd, string wanted,
            out int keyStart, out int valueStart, out int valueEnd, out int lastValueEnd)
        {
            keyStart = -1;
            valueStart = -1;
            valueEnd = -1;
            lastValueEnd = -1;
            bool found = false;
            int i = objStart + 1;
            while (i < objEnd)
            {
                i = SkipWhitespace(s, i);
                if (i >= objEnd) break;
                if (s[i] == ',')
                {
                    i++;
                    i = SkipWhitespace(s, i);
                    if (i >= objEnd) break;
                }
                if (s[i] != '"')
                {
                    lastValueEnd = -2;
                    return found;
                }
                int kStart = i;
                int kEnd = SkipString(s, i);
                if (kEnd < 0 || kEnd > objEnd)
                {
                    lastValueEnd = -2;
                    return found;
                }
                string name = s.Substring(kStart + 1, kEnd - kStart - 2);
                int colon = SkipWhitespace(s, kEnd);
                if (colon >= objEnd || s[colon] != ':')
                {
                    lastValueEnd = -2;
                    return found;
                }
                int vs = SkipWhitespace(s, colon + 1);
                int ve = ScanValueEnd(s, vs, objEnd);
                if (ve < 0 || ve > objEnd)
                {
                    lastValueEnd = -2;
                    return found;
                }
                lastValueEnd = ve;
                if (!found && string.Equals(name, wanted, StringComparison.Ordinal))
                {
                    found = true;
                    keyStart = kStart;
                    valueStart = vs;
                    valueEnd = ve;
                }
                i = ve;
            }
            return found;
        }

        private static int ScanValueEnd(string s, int start, int objEnd)
        {
            int i = SkipWhitespace(s, start);
            if (i >= objEnd) return -1;
            char c = s[i];
            if (c == '"')
            {
                int end = SkipString(s, i);
                return end < 0 || end > objEnd ? -1 : end;
            }
            if (c == '{' || c == '[')
            {
                int end = FindMatching(s, i);
                return end < 0 || end + 1 > objEnd ? -1 : end + 1;
            }
            int j = i;
            while (j < objEnd && s[j] != ',' && s[j] != '}' && s[j] != ']' && !char.IsWhiteSpace(s[j]))
            {
                j++;
            }
            return j > i ? j : -1;
        }

        private static int FindMatching(string s, int openIndex)
        {
            if (openIndex < 0 || openIndex >= s.Length) return -1;
            char open = s[openIndex];
            if (open != '{' && open != '[') return -1;
            char close = open == '{' ? '}' : ']';
            int depth = 0;
            for (int i = openIndex; i < s.Length; i++)
            {
                char c = s[i];
                if (c == '"')
                {
                    int end = SkipString(s, i);
                    if (end < 0) return -1;
                    i = end - 1;
                    continue;
                }
                if (c == open) depth++;
                else if (c == close)
                {
                    depth--;
                    if (depth == 0) return i;
                }
            }
            return -1;
        }

        private static int SkipString(string s, int start)
        {
            if (start < 0 || start >= s.Length || s[start] != '"') return -1;
            int i = start + 1;
            while (i < s.Length)
            {
                char c = s[i];
                if (c == '\\')
                {
                    i += 2;
                    continue;
                }
                if (c == '"') return i + 1;
                i++;
            }
            return -1;
        }

        private static int SkipWhitespace(string s, int i)
        {
            while (i < s.Length && char.IsWhiteSpace(s[i])) i++;
            return i;
        }

        private static string LineIndent(string s, int index)
        {
            int lineStart = index;
            while (lineStart > 0 && s[lineStart - 1] != '\n') lineStart--;
            int i = lineStart;
            while (i < index && (s[i] == ' ' || s[i] == '\t')) i++;
            return s.Substring(lineStart, i - lineStart);
        }

        private static string Quote(string key)
        {
            return "\"" + key.Replace("\\", "\\\\").Replace("\"", "\\\"") + "\"";
        }
    }
}
