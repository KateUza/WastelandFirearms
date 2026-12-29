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
        private const int ActionCount = 9;
        // release: every visible string is a ModText key; ForOnGui() falls back to English when
        // no CJK OS font can be loaded, so the F7 panel can never render tofu.
        private const string TitleKey = "debug.title";
        private const string HintKey = "debug.hint";

        private static readonly string[] Labels =
        {
            "debug.btn.food",
            "debug.btn.bluefruit",
            "debug.btn.lantern",
            "debug.btn.neuron",
            "debug.btn.glow",
            "debug.btn.worm",
            "debug.btn.spear",
            "debug.btn.refill",
            "debug.btn.sunrise"
        };

        private static bool _open;
        private static bool _suppressEscape;
        private static Texture2D _panelTexture;
        private static Texture2D _borderTexture;
        private static Texture2D _buttonNormal;
        private static Texture2D _buttonHover;
        private static Texture2D _buttonActive;
        private static GUIStyle _buttonStyle;
        private static GUIStyle _labelStyle;
        private static Font _buttonDefaultFont;
        private static Font _labelDefaultFont;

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
            DestroyTexture(ref _panelTexture);
            DestroyTexture(ref _borderTexture);
            DestroyTexture(ref _buttonNormal);
            DestroyTexture(ref _buttonHover);
            DestroyTexture(ref _buttonActive);
            _buttonStyle = null;
            _labelStyle = null;
            _buttonDefaultFont = null;
            _labelDefaultFont = null;
        }

        private static void DestroyTexture(ref Texture2D texture)
        {
            if (texture == null) return;
            try
            {
                UnityEngine.Object.Destroy(texture);
            }
            catch
            {
            }
            texture = null;
        }

        // ------------------------------------------------------------------ OnGUI

        internal static void OnGUI()
        {
            try
            {
                if (!_open || !Application.isFocused || !GameHooks.IsGameplayActive()) return;
                if (Event.current == null) return;
                if (Screen.width <= 1 || Screen.height <= 1) return;
                if (!EnsureStyles()) return;
                // release: CJK glyph gate. ModText returns null when Chinese is off or when no
                // verified OS CJK font exists; the styles then keep their stock English fonts
                // and all text comes from ForOnGui() in English (no tofu boxes).
                Font onGuiFont = ModText.OnGuiFont;
                _buttonStyle.font = onGuiFont != null ? onGuiFont : _buttonDefaultFont;
                _labelStyle.font = onGuiFont != null ? onGuiFont : _labelDefaultFont;
                if (Event.current.type == EventType.Repaint)
                {
                    Cursor.visible = true;
                }

                float scale = Screen.height / 360f;
                if (scale < 0.5f) scale = 0.5f;
                float panelWidth = 246f * scale;
                float pad = 10f * scale;
                float titleHeight = 18f * scale;
                float hintHeight = 12f * scale;
                float buttonHeight = 27f * scale;
                float gap = 4f * scale;
                float headerGap = 4f * scale;
                float panelHeight = pad + titleHeight + hintHeight + headerGap
                    + ActionCount * buttonHeight + (ActionCount - 1) * gap + pad;
                float x = Screen.width - panelWidth - 12f * scale;
                float y = 12f * scale;
                if (x < 0f) x = 0f;

                Rect panel = new Rect(x, y, panelWidth, panelHeight);
                if (Event.current.type == EventType.Repaint)
                {
                    GUI.DrawTexture(panel, _panelTexture);
                    float border = Mathf.Max(1f, scale);
                    GUI.DrawTexture(new Rect(panel.x, panel.y, panel.width, border), _borderTexture);
                    GUI.DrawTexture(new Rect(panel.x, panel.yMax - border, panel.width, border), _borderTexture);
                    GUI.DrawTexture(new Rect(panel.x, panel.y, border, panel.height), _borderTexture);
                    GUI.DrawTexture(new Rect(panel.xMax - border, panel.y, border, panel.height), _borderTexture);
                }

                _labelStyle.fontSize = Mathf.Max(9, Mathf.RoundToInt(12f * scale));
                _labelStyle.alignment = TextAnchor.MiddleLeft;
                _labelStyle.fontStyle = FontStyle.Bold;
                _labelStyle.normal.textColor = new Color(1f, 0.86f, 0.42f, 1f);
                GUI.Label(new Rect(x + pad, y + pad, panelWidth - pad * 2f, titleHeight),
                    ModText.ForOnGui(TitleKey), _labelStyle);

                _labelStyle.fontSize = Mathf.Max(8, Mathf.RoundToInt(9f * scale));
                _labelStyle.alignment = TextAnchor.MiddleLeft;
                _labelStyle.fontStyle = FontStyle.Normal;
                _labelStyle.normal.textColor = new Color(0.72f, 0.78f, 0.8f, 1f);
                GUI.Label(new Rect(x + pad, y + pad + titleHeight, panelWidth - pad * 2f, hintHeight),
                    ModText.ForOnGui(HintKey), _labelStyle);

                _buttonStyle.fontSize = Mathf.Max(9, Mathf.RoundToInt(12f * scale));
                float cursorY = y + pad + titleHeight + hintHeight + headerGap;
                Player player;
                RoomCamera camera;
                GameHooks.TryGetLocalPlayerCamera(out player, out camera);
                for (int i = 0; i < ActionCount; i++)
                {
                    Rect button = new Rect(x + pad, cursorY, panelWidth - pad * 2f, buttonHeight);
                    if (GUI.Button(button, ModText.ForOnGui(Labels[i]), _buttonStyle))
                    {
                        Execute(i, player);
                    }
                    cursorY += buttonHeight + gap;
                }
            }
            catch (Exception ex)
            {
                RWProtoPlugin.LogErrorOnce("debug-spawner-ongui", ex);
            }
        }

        private static bool EnsureStyles()
        {
            if (_panelTexture == null)
            {
                _panelTexture = SolidTexture(new Color(0.04f, 0.05f, 0.08f, 0.95f));
                _borderTexture = SolidTexture(new Color(0.72f, 0.58f, 0.28f, 1f));
                _buttonNormal = SolidTexture(new Color(0.10f, 0.12f, 0.17f, 1f));
                _buttonHover = SolidTexture(new Color(0.24f, 0.19f, 0.08f, 1f));
                _buttonActive = SolidTexture(new Color(0.88f, 0.72f, 0.32f, 1f));
            }
            if (_panelTexture == null || _buttonNormal == null) return false;

            if (_buttonStyle == null)
            {
                _buttonStyle = GUI.skin != null ? new GUIStyle(GUI.skin.button) : new GUIStyle();
                _buttonStyle.alignment = TextAnchor.MiddleCenter;
                _buttonStyle.fontStyle = FontStyle.Bold;
                _buttonStyle.richText = false;
                _buttonStyle.wordWrap = false;
                _buttonStyle.clipping = TextClipping.Clip;
                _buttonStyle.border = new RectOffset(0, 0, 0, 0);
                _buttonStyle.margin = new RectOffset(0, 0, 0, 0);
                _buttonStyle.padding = new RectOffset(0, 0, 0, 0);
                _buttonStyle.normal.background = _buttonNormal;
                _buttonStyle.normal.textColor = new Color(0.94f, 0.92f, 0.84f, 1f);
                _buttonStyle.hover.background = _buttonHover;
                _buttonStyle.hover.textColor = new Color(1f, 0.94f, 0.7f, 1f);
                _buttonStyle.active.background = _buttonActive;
                _buttonStyle.active.textColor = new Color(0.08f, 0.06f, 0.02f, 1f);
                _buttonStyle.focused.background = _buttonNormal;
                _buttonStyle.focused.textColor = new Color(0.94f, 0.92f, 0.84f, 1f);
                _buttonStyle.onNormal.background = _buttonNormal;
                _buttonStyle.onNormal.textColor = new Color(0.94f, 0.92f, 0.84f, 1f);
                _buttonStyle.onHover.background = _buttonHover;
                _buttonStyle.onHover.textColor = new Color(1f, 0.94f, 0.7f, 1f);
                _buttonStyle.onActive.background = _buttonActive;
                _buttonStyle.onActive.textColor = new Color(0.08f, 0.06f, 0.02f, 1f);
                _buttonStyle.onFocused.background = _buttonNormal;
                _buttonStyle.onFocused.textColor = new Color(0.94f, 0.92f, 0.84f, 1f);
            }
            if (_labelStyle == null)
            {
                _labelStyle = GUI.skin != null ? new GUIStyle(GUI.skin.label) : new GUIStyle();
                _labelStyle.wordWrap = false;
                _labelStyle.richText = false;
                _labelStyle.clipping = TextClipping.Clip;
                _labelStyle.padding = new RectOffset(0, 0, 0, 0);
                _labelStyle.margin = new RectOffset(0, 0, 0, 0);
            }
            if (_buttonDefaultFont == null) _buttonDefaultFont = _buttonStyle != null ? _buttonStyle.font : null;
            if (_labelDefaultFont == null) _labelDefaultFont = _labelStyle != null ? _labelStyle.font : null;
            return true;
        }

        private static Texture2D SolidTexture(Color color)
        {
            try
            {
                Texture2D texture = new Texture2D(1, 1, TextureFormat.RGBA32, false);
                texture.hideFlags = HideFlags.HideAndDontSave;
                texture.filterMode = FilterMode.Point;
                texture.SetPixel(0, 0, color);
                texture.Apply();
                return texture;
            }
            catch (Exception ex)
            {
                RWProtoPlugin.LogErrorOnce("debug-spawner-texture", ex);
                return null;
            }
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
                    case 0:
                        DoFood(player, hud);
                        break;
                    case 1:
                        DoSpawnItem(player, AbstractPhysicalObject.AbstractObjectType.DangleFruit, "debug.label.bluefruit", hud);
                        break;
                    case 2:
                        DoSpawnItem(player, AbstractPhysicalObject.AbstractObjectType.Lantern, "debug.label.lantern", hud);
                        break;
                    case 3:
                        DoSpawnItem(player, AbstractPhysicalObject.AbstractObjectType.SSOracleSwarmer, "debug.label.neuron", hud);
                        break;
                    case 4:
                        DoToggleGlow(player, hud);
                        break;
                    case 5:
                        DoSpawnCreature(player, CreatureTemplate.Type.TubeWorm, "debug.label.worm", hud);
                        break;
                    case 6:
                        DoSpawnSpear(player, hud);
                        break;
                    case 7:
                        DoRefill(player, hud);
                        break;
                    case 8:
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

        private static void DoRefill(Player player, HudConfig hud)
        {
            WeaponsConfig wcfg = RWConfig.Current.Weapons;
            if (!wcfg.Enabled)
            {
                HudPanel.Toast(ModText.ForOnGui("debug.toast.weapons_disabled"), hud.WarningColor, 1.0f);
                return;
            }
            PlayerArsenal arsenal = WeaponSystem.GetOrCreate(player);
            if (arsenal == null || arsenal.Slots == null)
            {
                HudPanel.Toast(ModText.ForOnGui("debug.toast.refill_failed"), hud.WarningColor, 1.0f);
                return;
            }
            int count = Mathf.Min(arsenal.Slots.Length, wcfg.Entries.Count);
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
            }
            arsenal.Medkits += 1;
            HudPanel.Toast(ModText.ForOnGui("debug.toast.ammo_full"), hud.AccentColor, 1.1f);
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
