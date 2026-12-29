using System;
using System.Collections.Generic;
using System.Globalization;
using RWCustom;
using UnityEngine;

namespace AIGame2.RWProto
{
    /// <summary>
    /// release F7 debug spawner panel. Only the configured toggle key (default F7) opens the panel;
    /// ESC or the same key closes it. While open it shows the system cursor, hides the Futile
    /// crosshair (HudFx checks PanelOpen) and WeaponSystem drops mouse-fire latches so clicking a
    /// button cannot fire the weapon. Every spawn goes through the vanilla AbstractPhysicalObject
    /// or AbstractCreature realization path (RealizeInRoom -> PlaceInRoom -> room.AddObject).
    /// </summary>
    internal static class DebugSpawner
    {
        // release: every visible string is a ModText key; ForOnGui() falls back to English when
        // no CJK OS font can be loaded, so the F7 panel can never render tofu.
        private const string TitleKey = "debug.title";
        private const string HintKey = "debug.hint";

        // release: offline actions only. The old merged refill button is split into
        // independent Add Ammo and Add Medkit actions; no PVP / armor-tape / online controls.
        private const int ActionFood = 0;
        private const int ActionBlueFruit = 1;
        private const int ActionLantern = 2;
        private const int ActionNeuron = 3;
        private const int ActionGlow = 4;
        private const int ActionWorm = 5;
        private const int ActionSpear = 6;
        private const int ActionAmmo = 7;
        private const int ActionMedkit = 8;
        private const int ActionSunrise = 9;

        private static bool _open;
        private static bool _suppressEscape;

        internal static bool PanelOpen
        {
            get { return _open; }
        }

        internal static void Tick(RWConfig config)
        {
            try
            {
                DebugSpawnerConfig cfg = config != null ? config.DebugSpawner : null;
                if (cfg == null || !cfg.Enabled || !GameHooks.IsGameplayActive() || !Application.isFocused)
                {
                    if (_open) _open = false;
                    return;
                }
                if (Input.GetKeyDown(cfg.Toggle))
                {
                    _open = !_open;
                }
                else if (_open && Input.GetKeyDown(KeyCode.Escape))
                {
                    _open = false;
                    // ESC closed the panel: keep suppressing the game's pause check until the
                    // key is released, otherwise the held ESC would open the pause menu next frame.
                    _suppressEscape = true;
                }
                if (_open) Cursor.visible = true;
            }
            catch (Exception ex)
            {
                RWProtoPlugin.LogErrorOnce("debug-spawner-tick", ex);
            }
        }

        internal static void Suspend()
        {
            _open = false;
            _suppressEscape = false;
        }

        /// <summary>
        /// Called from the On.RWInput.CheckPauseButton hook. While the panel is open ESC belongs
        /// to it; after closing it with ESC the held key is swallowed until released.
        /// </summary>
        internal static bool ShouldSuppressPause()
        {
            if (_open) return true;
            if (!_suppressEscape) return false;
            if (!Input.GetKey(KeyCode.Escape))
            {
                _suppressEscape = false;
                return false;
            }
            return true;
        }

        internal static void Shutdown()
        {
            _open = false;
            _suppressEscape = false;
            PixelGui.Shutdown();
        }

        // ------------------------------------------------------------------ OnGUI (white pixel style)

        internal static void OnGUI()
        {
            try
            {
                if (!_open || !Application.isFocused || !GameHooks.IsGameplayActive()) return;
                if (Event.current == null) return;
                if (Screen.width <= 1 || Screen.height <= 1) return;
                if (!EnsureStyles()) return;
                if (Event.current.type == EventType.Repaint)
                {
                    Cursor.visible = true;
                }

                const float logicalWidth = 286f;
                const float padLogical = 8f;
                float scale = Screen.height / 360f;
                if (scale < 0.5f) scale = 0.5f;
                float titleHeight = 14f * scale;
                float hintHeight = 10f * scale;
                float headerGap = 3f * scale;
                float sectionHeader = 12f * scale;
                float rowHeight = 18f * scale;
                float rowGap = 3f * scale;
                float sectionGap = 4f * scale;
                // 3 section headers / 6 button rows. At 1366x768 the panel is ~610x474 px; at
                // 1080p ~858x666 px, so it never reaches the screen center and stays in frame.
                float panelHeight = (padLogical * 2f + 14f + 10f + 3f
                    + 3f * 12f + 6f * 18f + (6 + 3) * 3f + 2f * 4f) * scale;
                float panelWidth = logicalWidth * scale;
                float pad = padLogical * scale;
                float x = Screen.width - panelWidth - 10f * scale;
                float y = 10f * scale;
                if (x < 0f) x = 0f;
                if (y + panelHeight > Screen.height)
                {
                    y = Mathf.Max(0f, Screen.height - panelHeight);
                }
                Rect panel = new Rect(x, y, panelWidth, panelHeight);
                PixelGui.Panel(panel, scale);

                float leftX = panel.x + pad;
                float contentWidth = panel.width - pad * 2f;
                float cursor = panel.y + pad;
                PixelGui.Label(new Rect(leftX, cursor, contentWidth, titleHeight),
                    ModText.ForOnGui(TitleKey), 10f, scale, TextAnchor.MiddleLeft, Color.white, true);
                cursor += titleHeight;
                PixelGui.Label(new Rect(leftX, cursor, contentWidth, hintHeight),
                    ModText.ForOnGui(HintKey), 7.5f, scale, TextAnchor.MiddleLeft,
                    new Color(1f, 1f, 1f, 0.72f), false);
                cursor += hintHeight + headerGap;

                Player player;
                RoomCamera camera;
                GameHooks.TryGetLocalPlayerCamera(out player, out camera);

                float colGap = 6f * scale;
                float colWidth = (contentWidth - colGap) * 0.5f;
                float rightX = leftX + colWidth + colGap;

                DrawSectionHeader(leftX, contentWidth, ref cursor, "debug.section.supply",
                    scale, sectionHeader, rowGap);
                DrawRow(leftX, rightX, colWidth, ref cursor, rowHeight, rowGap, scale, player,
                    ActionAmmo, ModText.ForOnGui("debug.btn.ammo"), false,
                    ActionMedkit, ModText.ForOnGui("debug.btn.medkit"), false);
                cursor += sectionGap;

                DrawSectionHeader(leftX, contentWidth, ref cursor, "debug.section.spawn",
                    scale, sectionHeader, rowGap);
                DrawRow(leftX, rightX, colWidth, ref cursor, rowHeight, rowGap, scale, player,
                    ActionFood, ModText.ForOnGui("debug.btn.food"), false,
                    ActionBlueFruit, ModText.ForOnGui("debug.btn.bluefruit"), false);
                DrawRow(leftX, rightX, colWidth, ref cursor, rowHeight, rowGap, scale, player,
                    ActionLantern, ModText.ForOnGui("debug.btn.lantern"), false,
                    ActionNeuron, ModText.ForOnGui("debug.btn.neuron"), false);
                DrawRow(leftX, rightX, colWidth, ref cursor, rowHeight, rowGap, scale, player,
                    ActionGlow, ModText.ForOnGui("debug.btn.glow"), false,
                    ActionWorm, ModText.ForOnGui("debug.btn.worm"), false);
                DrawRow(leftX, rightX, colWidth, ref cursor, rowHeight, rowGap, scale, player,
                    ActionSpear, ModText.ForOnGui("debug.btn.spear"), false,
                    -1, null, false);
                cursor += sectionGap;

                DrawSectionHeader(leftX, contentWidth, ref cursor, "debug.section.world",
                    scale, sectionHeader, rowGap);
                DrawRow(leftX, rightX, colWidth, ref cursor, rowHeight, rowGap, scale, player,
                    ActionSunrise, ModText.ForOnGui("debug.btn.sunrise"), false,
                    -1, null, false);
            }
            catch (Exception ex)
            {
                RWProtoPlugin.LogErrorOnce("debug-spawner-ongui", ex);
            }
        }

        private static bool EnsureStyles()
        {
            return PixelGui.Prepare();
        }

        private static void DrawSectionHeader(float x, float width, ref float cursor, string key,
            float scale, float headerHeight, float gap)
        {
            PixelGui.Label(new Rect(x, cursor, width, headerHeight), ModText.ForOnGui(key),
                8f, scale, TextAnchor.MiddleLeft, Color.white, true);
            float thickness = Mathf.Max(1f, 0.5f * scale);
            PixelGui.Divider(new Rect(x, cursor + headerHeight - thickness, width, thickness), 0.6f);
            cursor += headerHeight + gap;
        }

        private static void DrawRow(float leftX, float rightX, float colWidth, ref float cursor,
            float rowHeight, float rowGap, float scale, Player player,
            int leftAction, string leftLabel, bool leftOn,
            int rightAction, string rightLabel, bool rightOn)
        {
            if (leftAction >= 0 && PixelGui.Button(new Rect(leftX, cursor, colWidth, rowHeight),
                    leftLabel, 8.5f, scale, true, leftOn))
            {
                Execute(leftAction, player);
            }
            if (rightAction >= 0 && PixelGui.Button(new Rect(rightX, cursor, colWidth, rowHeight),
                    rightLabel, 8.5f, scale, true, rightOn))
            {
                Execute(rightAction, player);
            }
            cursor += rowHeight + rowGap;
        }

        // ------------------------------------------------------------------ actions

        private static void Execute(int action, Player player)
        {
            try
            {
                if (player == null || player.room == null)
                {
                    Toast(ModText.ForOnGui("debug.toast.no_player"), true);
                    return;
                }
                HudConfig hud = RWConfig.Current.Hud;
                switch (action)
                {
                    case ActionFood:
                        DoFood(player, hud);
                        break;
                    case ActionBlueFruit:
                        DoSpawnItem(player, AbstractPhysicalObject.AbstractObjectType.DangleFruit, "debug.label.bluefruit", hud);
                        break;
                    case ActionLantern:
                        DoSpawnItem(player, AbstractPhysicalObject.AbstractObjectType.Lantern, "debug.label.lantern", hud);
                        break;
                    case ActionNeuron:
                        DoSpawnItem(player, AbstractPhysicalObject.AbstractObjectType.SSOracleSwarmer, "debug.label.neuron", hud);
                        break;
                    case ActionGlow:
                        DoToggleGlow(player, hud);
                        break;
                    case ActionWorm:
                        DoSpawnCreature(player, CreatureTemplate.Type.TubeWorm, "debug.label.worm", hud);
                        break;
                    case ActionSpear:
                        DoSpawnSpear(player, hud);
                        break;
                    case ActionAmmo:
                        DoAddAmmo(player, hud);
                        break;
                    case ActionMedkit:
                        DoAddMedkit(player, hud);
                        break;
                    case ActionSunrise:
                        DoPreviewSunrise(player, hud);
                        break;
                }
            }
            catch (Exception ex)
            {
                RWProtoPlugin.LogErrorOnce("debug-spawner-action", ex);
                Toast(ModText.ForOnGui("debug.toast.action_failed"), true);
            }
        }

        private static void Toast(string text, bool warning)
        {
            HudConfig hud = RWConfig.Current.Hud;
            HudPanel.Toast(text, warning ? hud.WarningColor : hud.HealthColor, 1.0f);
        }

        private static void DoFood(Player player, HudConfig hud)
        {
            int before = player.FoodInStomach;
            player.AddFood(1);
            int after = player.FoodInStomach;
            if (after > before)
            {
                HudPanel.Toast(ModText.ForOnGuiFormat("debug.toast.food_gain", after), hud.HealthColor, 1.0f);
            }
            else
            {
                HudPanel.Toast(ModText.ForOnGui("debug.toast.food_full"), hud.TextColor, 0.9f);
            }
        }

        private static void DoToggleGlow(Player player, HudConfig hud)
        {
            bool next = !player.glowing;
            player.glowing = next;
            if (!next)
            {
                // release: PlayerGraphics.Update only drops lightSource when it is slated for
                // deletion, the room darkens or the room changes (PlayerGraphics.cs:1894-1909);
                // it never checks player.glowing. Destroy the existing white glow immediately
                // so the current room goes dark without waiting for a room transition.
                try
                {
                    PlayerGraphics graphics = player.graphicsModule as PlayerGraphics;
                    LightSource light = graphics != null ? graphics.lightSource : null;
                    if (graphics != null) graphics.lightSource = null;
                    if (light != null && !light.slatedForDeletetion)
                    {
                        light.stayAlive = false;
                        light.Destroy();
                    }
                }
                catch (Exception ex)
                {
                    RWProtoPlugin.LogErrorOnce("debug-glow-off", ex);
                }
            }
            bool story = false;
            try
            {
                StoryGameSession storySession = player.room != null && player.room.game != null
                    ? player.room.game.session as StoryGameSession
                    : null;
                if (storySession != null)
                {
                    storySession.saveState.theGlow = next;
                    story = true;
                }
            }
            catch (Exception ex)
            {
                RWProtoPlugin.LogErrorOnce("debug-glow-save", ex);
            }
            HudPanel.Toast(ModText.ForOnGui(next
                ? (story ? "debug.toast.glow_on_saved" : "debug.toast.glow_on")
                : "debug.toast.glow_off"), hud.AccentColor, 1.0f);
        }

        private static void DoSpawnItem(Player player, AbstractPhysicalObject.AbstractObjectType type,
            string labelKey, HudConfig hud)
        {
            string reason;
            if (SpawnItem(player, type, out reason))
            {
                HudPanel.Toast(ModText.ForOnGuiFormat("debug.toast.spawned",
                    ModText.ForOnGui(labelKey)), hud.AccentColor, 1.0f);
            }
            else
            {
                HudPanel.Toast(ModText.ForOnGuiFormat("debug.toast.spawn_failed", reason),
                    hud.WarningColor, 1.2f);
            }
        }

        private static void DoSpawnSpear(Player player, HudConfig hud)
        {
            string reason;
            if (SpawnSpear(player, out reason))
            {
                HudPanel.Toast(ModText.ForOnGuiFormat("debug.toast.spawned",
                    ModText.ForOnGui("debug.label.spear")), hud.AccentColor, 1.0f);
            }
            else
            {
                HudPanel.Toast(ModText.ForOnGuiFormat("debug.toast.spawn_failed", reason),
                    hud.WarningColor, 1.2f);
            }
        }

        private static void DoSpawnCreature(Player player, CreatureTemplate.Type type, string labelKey, HudConfig hud)
        {
            string reason;
            if (SpawnCreature(player, type, out reason))
            {
                HudPanel.Toast(ModText.ForOnGuiFormat("debug.toast.spawned",
                    ModText.ForOnGui(labelKey)), hud.AccentColor, 1.0f);
            }
            else
            {
                HudPanel.Toast(ModText.ForOnGuiFormat("debug.toast.spawn_failed", reason),
                    hud.WarningColor, 1.2f);
            }
        }

        private static void DoAddAmmo(Player player, HudConfig hud)
        {
            WeaponsConfig wcfg = RWConfig.Current.Weapons;
            PlayerArsenal arsenal = WeaponSystem.GetOrCreate(player);
            if (arsenal == null || arsenal.Slots == null || wcfg == null || wcfg.Entries == null
                || wcfg.Entries.Count == 0)
            {
                HudPanel.Toast(ModText.ForOnGui("debug.toast.refill_failed"), hud.WarningColor, 1.0f);
                return;
            }
            int count = Mathf.Min(arsenal.Slots.Length, wcfg.Entries.Count);
            bool touched = false;
            for (int i = 0; i < count; i++)
            {
                WeaponState state = arsenal.Slots[i];
                WeaponDef def = wcfg.Entries[i];
                if (state == null || def == null) continue;
                state.Mag = Mathf.Max(0, def.MagazineSize);
                state.Reserve = Mathf.CeilToInt(def.ReserveAmmo * wcfg.ReserveCapMultiplier);
                state.Reloading = false;
                state.ReloadInsertSoundPlayed = false;
                state.NextFireTime = Mathf.Min(state.NextFireTime, Time.unscaledTime);
                touched = true;
            }
            if (!touched)
            {
                HudPanel.Toast(ModText.ForOnGui("debug.toast.refill_failed"), hud.WarningColor, 1.0f);
                return;
            }
            HudPanel.Toast(ModText.ForOnGui("debug.toast.ammo_added"), hud.AccentColor, 1.0f);
        }

        private static void DoAddMedkit(Player player, HudConfig hud)
        {
            PlayerArsenal arsenal = WeaponSystem.GetOrCreate(player);
            if (arsenal == null)
            {
                HudPanel.Toast(ModText.ForOnGui("debug.toast.refill_failed"), hud.WarningColor, 1.0f);
                return;
            }
            arsenal.Medkits += 1;
            HudPanel.Toast(ModText.ForOnGui("debug.toast.medkit_added"), hud.AccentColor, 1.0f);
        }

        /// <summary>
        /// release: F7 -> PREVIEW SUNRISE. Runs the full night -> dawn -> sunrise -> day show at
        /// previewDurationSeconds (15s by default) in the current high-altitude room. The preview
        /// snapshots and restores the scene/camera, so it never changes the real cycle state.
        /// </summary>
        private static void DoPreviewSunrise(Player player, HudConfig hud)
        {
            // release: a second click while the preview is running stops it and restores the
            // snapshot. The old code refused with SUNRISE ALREADY RUNNING, which could stick
            // forever when a failed abort left the session set.
            if (HighAltitudeSunrise.IsPreviewActive)
            {
                string stopReason;
                if (HighAltitudeSunrise.StopPreview(out stopReason))
                {
                    HudPanel.Toast(ModText.ForOnGui("debug.toast.preview_stopped"), hud.WarningColor, 1.1f);
                    return;
                }
            }
            string reason;
            if (HighAltitudeSunrise.TryStartPreview(player, out reason))
            {
                HudPanel.Toast(ModText.ForOnGui("debug.toast.preview"), hud.AccentColor, 1.0f);
                return;
            }
            if (reason == "not_above_clouds")
            {
                HudPanel.Toast(ModText.ForOnGui("debug.toast.not_above_clouds"), hud.WarningColor, 1.2f);
                return;
            }
            if (reason == "already_running")
            {
                HudPanel.Toast(ModText.ForOnGui("debug.toast.already_running"), hud.WarningColor, 1.1f);
                return;
            }
            if (reason == "disabled")
            {
                HudPanel.Toast(ModText.ForOnGui("debug.toast.sunrise_disabled"), hud.WarningColor, 1.0f);
                return;
            }
            HudPanel.Toast(ModText.ForOnGui("debug.toast.preview_failed"), hud.WarningColor, 1.0f);
        }

        // ------------------------------------------------------------------ spawning helpers

        private static bool SpawnItem(Player player, AbstractPhysicalObject.AbstractObjectType type, out string reason)
        {
            reason = null;
            Room room = player.room;
            if (room == null || room.world == null || room.game == null)
            {
                reason = ModText.ForOnGui("debug.reason.no_room");
                return false;
            }
            IntVector2 tile;
            if (!TryFindSpawnTile(player, out tile))
            {
                reason = ModText.ForOnGui("debug.reason.no_tile");
                return false;
            }
            try
            {
                WorldCoordinate coordinate = room.GetWorldCoordinate(tile);
                AbstractPhysicalObject abs;
                if (type == AbstractPhysicalObject.AbstractObjectType.DangleFruit)
                {
                    // DangleFruit.PlaceInRoom casts its abstract object to the nested
                    // DangleFruit.AbstractDangleFruit; a generic AbstractPhysicalObject would
                    // throw at the AbstrConsumable.isConsumed access.
                    abs = new DangleFruit.AbstractDangleFruit(room.world, null, coordinate,
                        room.game.GetNewID(), -1, -1, false, null);
                }
                else
                {
                    abs = new AbstractPhysicalObject(room.world, type, null, coordinate,
                        room.game.GetNewID());
                }
                abs.destroyOnAbstraction = true;
                room.abstractRoom.AddEntity(abs);
                abs.RealizeInRoom();
                if (abs.realizedObject == null)
                {
                    reason = ModText.ForOnGui("debug.reason.realize");
                    room.abstractRoom.RemoveEntity(abs);
                    return false;
                }
                return true;
            }
            catch (Exception ex)
            {
                RWProtoPlugin.LogErrorOnce("debug-spawn-item", ex);
                reason = ModText.ForOnGui("debug.reason.exception");
                return false;
            }
        }

        private static bool SpawnSpear(Player player, out string reason)
        {
            reason = null;
            Room room = player.room;
            if (room == null || room.world == null || room.game == null)
            {
                reason = ModText.ForOnGui("debug.reason.no_room");
                return false;
            }
            IntVector2 tile;
            if (!TryFindSpawnTile(player, out tile))
            {
                reason = ModText.ForOnGui("debug.reason.no_tile");
                return false;
            }
            try
            {
                WorldCoordinate coordinate = room.GetWorldCoordinate(tile);
                AbstractSpear abs = new AbstractSpear(room.world, null, coordinate, room.game.GetNewID(), false);
                abs.destroyOnAbstraction = true;
                room.abstractRoom.AddEntity(abs);
                abs.RealizeInRoom();
                if (abs.realizedObject == null)
                {
                    reason = ModText.ForOnGui("debug.reason.realize");
                    room.abstractRoom.RemoveEntity(abs);
                    return false;
                }
                return true;
            }
            catch (Exception ex)
            {
                RWProtoPlugin.LogErrorOnce("debug-spawn-spear", ex);
                reason = ModText.ForOnGui("debug.reason.exception");
                return false;
            }
        }

        private static bool SpawnCreature(Player player, CreatureTemplate.Type type, out string reason)
        {
            reason = null;
            Room room = player.room;
            if (room == null || room.world == null || room.game == null)
            {
                reason = ModText.ForOnGui("debug.reason.no_room");
                return false;
            }
            IntVector2 tile;
            if (!TryFindSpawnTile(player, out tile))
            {
                reason = ModText.ForOnGui("debug.reason.no_tile");
                return false;
            }
            try
            {
                CreatureTemplate template = StaticWorld.GetCreatureTemplate(type);
                if (template == null)
                {
                    reason = ModText.ForOnGui("debug.reason.no_template");
                    return false;
                }
                WorldCoordinate coordinate = room.GetWorldCoordinate(tile);
                AbstractCreature abs = new AbstractCreature(room.world, template, null, coordinate,
                    room.game.GetNewID());
                abs.saveCreature = false;
                abs.destroyOnAbstraction = true;
                room.abstractRoom.AddEntity(abs);
                abs.RealizeInRoom();
                if (abs.realizedCreature == null)
                {
                    reason = ModText.ForOnGui("debug.reason.realize");
                    room.abstractRoom.RemoveEntity(abs);
                    return false;
                }
                return true;
            }
            catch (Exception ex)
            {
                RWProtoPlugin.LogErrorOnce("debug-spawn-creature", ex);
                reason = ModText.ForOnGui("debug.reason.exception");
                return false;
            }
        }

        /// <summary>
        /// Prefer an air tile above/near the player's main body. Air avoids spawning half inside
        /// a Floor/Slope/Solid tile; the list is intentionally short and deterministic.
        /// </summary>
        private static bool TryFindSpawnTile(Player player, out IntVector2 tile)
        {
            tile = default(IntVector2);
            Room room = player != null ? player.room : null;
            if (room == null || room.Tiles == null || player.mainBodyChunk == null) return false;
            IntVector2 origin = room.GetTilePosition(player.mainBodyChunk.pos);
            IntVector2[] offsets =
            {
                new IntVector2(0, 1), new IntVector2(0, 2),
                new IntVector2(1, 1), new IntVector2(-1, 1),
                new IntVector2(1, 2), new IntVector2(-1, 2),
                new IntVector2(2, 1), new IntVector2(-2, 1),
                new IntVector2(0, 3), new IntVector2(2, 2), new IntVector2(-2, 2)
            };
            for (int i = 0; i < offsets.Length; i++)
            {
                IntVector2 test = origin + offsets[i];
                if (test.x < 0 || test.x >= room.TileWidth || test.y < 0 || test.y >= room.TileHeight) continue;
                if (room.GetTile(test).Terrain != Room.Tile.TerrainType.Air) continue;
                tile = test;
                return true;
            }
            if (origin.x >= 0 && origin.x < room.TileWidth && origin.y >= 0 && origin.y < room.TileHeight
                && room.GetTile(origin).Terrain == Room.Tile.TerrainType.Air)
            {
                tile = origin;
                return true;
            }
            return false;
        }
    }
}
