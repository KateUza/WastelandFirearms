using System;
using System.Collections.Generic;
using System.IO;
using BepInEx;
using BepInEx.Bootstrap;
using BepInEx.Logging;
using RWCustom;
using UnityEngine;

namespace AIGame2.RWProto
{
    [BepInPlugin(ModIdentity.PluginGuid, ModIdentity.PluginName, ModIdentity.PluginVersion)]
    public sealed class RWProtoPlugin : BaseUnityPlugin
    {
        internal static ManualLogSource Log;
        private static readonly HashSet<string> LoggedErrors = new HashSet<string>();
        private bool _effectsActive;

        /// <summary>True when the other release track already owns the shared track lock.</summary>
        internal static bool IsDisabledByConflict { get; private set; }

        internal static void InfoLog(string message)
        {
            if (Log != null) Log.LogInfo(message);
        }

        internal static void WarnLog(string message)
        {
            if (Log != null) Log.LogWarning(message);
        }

        /// <summary>
        /// release: first action in Awake. A second track must not install hooks, touch files, poll
        /// Update or register Remix options. Layer 1 catches a modern peer via the AppDomain lock;
        /// layer 2 yields to a legacy beta DLL that never wrote that lock.
        /// </summary>
        private bool InstallConflictGuard()
        {
            try
            {
                string owner;
                bool acquired = ModConflictGuard.TryAcquire(
                    ModIdentity.PluginGuid,
                    ModIdentity.PeerPluginGuid,
                    key => AppDomain.CurrentDomain.GetData(key),
                    (key, value) => AppDomain.CurrentDomain.SetData(key, value),
                    guid => Chainloader.PluginInfos != null && Chainloader.PluginInfos.ContainsKey(guid),
                    out owner);
                if (acquired)
                {
                    IsDisabledByConflict = false;
                    return true;
                }

                IsDisabledByConflict = true;
                Logger.LogWarning("[conflict] skipped loading " + ModIdentity.PluginName
                    + " (" + ModIdentity.PluginGuid + ") because peer mod ("
                    + (string.IsNullOrEmpty(owner) ? "unknown" : owner)
                    + ") is already active; please enable only one in Remix");
                return false;
            }
            catch (Exception ex)
            {
                LogErrorOnce("conflict-guard", ex);
                return true;
            }
        }

        private void Awake()
        {
            Log = Logger;
            if (!InstallConflictGuard()) return;

            try
            {
                // release: migrate legacy plugins\rw_tuning.json or seed defaults before any read.
                ConfigTransfer.MigrateLegacyConfigIfNeeded();
            }
            catch (Exception ex)
            {
                LogErrorOnce("config-migrate", ex);
            }

            // release: upgrade-safe config. Only an existing file is migrated: missing sections and
            // scalars are appended from RWConfig.DefaultJson, never overwriting a user value.
            try
            {
                if (File.Exists(PluginPaths.ConfigFile))
                {
                    ConfigTransfer.BackfillMissingDefaults(PluginPaths.ConfigFile);
                }
            }
            catch (Exception ex)
            {
                LogErrorOnce("config-backfill", ex);
            }

            ReloadConfig("startup");
            GameHooks.Install();
            try
            {
                On.RainWorld.OnModsInit += ModsInitHook;
            }
            catch (Exception ex)
            {
                LogErrorOnce("remix-hook", ex);
            }
            WeaponAudio.ResetForNewSession();
            Logger.LogInfo("[" + ModIdentity.AssemblyName + "] loaded " + ModIdentity.PluginVersion + "; LMB = weapon fire (3 weapons, G/F2 wheel, 1/2/3 direct), R/Mouse1 = reload, " + RWConfig.Current.Controls.Melee.Describe() + " = quick melee (zero ammo), " + RWConfig.Current.Controls.Special.Describe() + " = Watcher special key (optional, OR'ed with vanilla spec), " + RWConfig.Current.Controls.ToggleWeapons.Describe() + " = weapons / normal-mode toggle, V/H = medkit, E/RightControl = pickup, Tab/Mouse2 = map, B/RightAlt = inventory, F8 = reload " + PluginPaths.ConfigFile + ", " + RWConfig.Current.DebugSpawner.ToggleName + " = debug spawner panel, LeftShift = true sprint/sprint-jump, Space = crisp jump, W = climb assist; WASD/space/mouse keybinds = " + (RWConfig.Current.Controls.OverrideEnabled ? "on" : "off") + ", weapons default = " + (RWConfig.Current.Weapons.Enabled ? "on" : "off") + ", 360 throw = " + (RWConfig.Current.Throw.Aim360Enabled ? "on" : "off") + ", universal lethal buffer = " + (RWConfig.Current.Health.UniversalLethalBufferEnabled ? "on" : "off") + ", anti-den-drag = " + (RWConfig.Current.Health.AntiDenDragEnabled ? "on" : "off"));
            BootLog.Awake("config=ok hooks=installed textures=deferred audio=deferred");
        }

        private void Update()
        {
            if (IsDisabledByConflict) return;
            try
            {
                bool gameplay = GameHooks.IsGameplayActive();
                BootLog.FirstUpdate(MainLoopName(), gameplay);
                bool active = gameplay && Application.isFocused;
                if (!active)
                {
                    // release: menu/loading/paused frames only idle + one-time hide cleanup.
                    // No atlas manager access, no disk IO, no Texture2D.LoadImage, no WAV decode.
                    DebugSpawner.Suspend();
                    if (_effectsActive) SuspendEffects();
                    return;
                }
                if (!_effectsActive) _effectsActive = true;

                if (!BootLog.FirstRoomLogged)
                {
                    Player player;
                    RoomCamera camera;
                    if (GameHooks.TryGetLocalPlayerCamera(out player, out camera)
                        && player != null && camera != null && camera.room != null)
                    {
                        string roomName = camera.room.abstractRoom != null ? camera.room.abstractRoom.name : "?";
                        string gameName = camera.room.game != null ? camera.room.game.GetType().Name : "?";
                        BootLog.FirstRoom(roomName, gameName);
                    }
                }

                if (BootLog.FirstRoomLogged && !BootLog.AssetsLogged)
                {
                    Player player;
                    RoomCamera camera;
                    if (GameHooks.TryGetLocalPlayerCamera(out player, out camera) && player != null)
                    {
                        string textureDetail;
                        bool textureReady = GunVisual.PreloadCurrentWeapon(player, out textureDetail);
                        if (textureReady)
                        {
                            WeaponDef weapon = WeaponSystem.CurrentDef(player);
                            string audioDetail = WeaponAudio.PreloadWeapon(weapon);
                            BootLog.AssetsLoaded(textureDetail + " " + audioDetail + " firstRoomOnly=true");
                        }
                    }
                }

                if (Input.GetKeyDown(KeyCode.F8))
                {
                    ReloadConfig("F8");
                }

                float dt = Time.unscaledDeltaTime;
                // release: toggle the F7 panel before TickGlobal/HudFx so fire latching and the
                // crosshair/cursor see the current open state on the same frame.
                DebugSpawner.Tick(RWConfig.Current);
                WeaponSystem.TickGlobal(RWConfig.Current);
                TracerFx.Update(dt);
                HudFx.Update(dt);
                HudPanel.Update(dt);
                GunVisual.Update(dt);
                MeleeFx.Update(dt);
                ScavengerHeadshot.Update(dt);
                WeaponFx.Update(dt);
                BottomEdgeIndicator.Update();
            }
            catch (Exception ex)
            {
                LogErrorOnce("plugin-update", ex);
            }
        }

        private void SuspendEffects()
        {
            _effectsActive = false;
            DebugSpawner.Suspend();
            try
            {
                TracerFx.Clear();
            }
            catch (Exception ex)
            {
                LogErrorOnce("suspend-tracer", ex);
            }
            try
            {
                HudFx.Suspend();
            }
            catch (Exception ex)
            {
                LogErrorOnce("suspend-hudfx", ex);
            }
            try
            {
                HudPanel.Suspend();
            }
            catch (Exception ex)
            {
                LogErrorOnce("suspend-hudpanel", ex);
            }
            try
            {
                GunVisual.Suspend();
            }
            catch (Exception ex)
            {
                LogErrorOnce("suspend-gunvisual", ex);
            }
            try
            {
                WeaponFx.Suspend();
            }
            catch (Exception ex)
            {
                LogErrorOnce("suspend-weaponfx", ex);
            }
            try
            {
                MeleeFx.Suspend();
            }
            catch (Exception ex)
            {
                LogErrorOnce("suspend-meleefx", ex);
            }
            try
            {
                // release: drop the headshot gore burst and hide the carve ring on pause/menu.
                ScavengerHeadshot.Suspend();
                CorpseCarving.Suspend();
            }
            catch (Exception ex)
            {
                LogErrorOnce("suspend-rw4d-fx", ex);
            }
            try
            {
                WeaponSystem.SuspendGlobal();
            }
            catch (Exception ex)
            {
                LogErrorOnce("suspend-weapons", ex);
            }
            try
            {
                BottomEdgeIndicator.Suspend();
            }
            catch (Exception ex)
            {
                LogErrorOnce("suspend-bottomedge", ex);
            }
            try
            {
                MuzzleLightFx.Suspend();
            }
            catch (Exception ex)
            {
                LogErrorOnce("suspend-muzzlelight", ex);
            }
        }

        private static string MainLoopName()
        {
            try
            {
                RainWorld rainWorld = Custom.rainWorld;
                if (rainWorld == null || rainWorld.processManager == null) return "none";
                MainLoopProcess loop = rainWorld.processManager.currentMainLoop;
                return loop != null ? loop.GetType().Name : "null";
            }
            catch
            {
                return "?";
            }
        }

        private void OnGUI()
        {
            if (IsDisabledByConflict) return;
            // release: crisp HUD / wheel / reload text. HudPanel.DrawGui() checks gameplay active,
            // focus, initialized state and EventType.Repaint before touching GUI.
            try
            {
                HudPanel.DrawGui();
            }
            catch (Exception ex)
            {
                LogErrorOnce("hud-ongui", ex);
            }
            try
            {
                DebugSpawner.OnGUI();
            }
            catch (Exception ex)
            {
                LogErrorOnce("debugspawner-ongui", ex);
            }
        }

        private void OnApplicationFocus(bool hasFocus)
        {
            if (IsDisabledByConflict) return;
            if (!hasFocus)
            {
                DebugSpawner.Suspend();
                HudFx.RestoreCursor();
            }
        }

        private static void ModsInitHook(On.RainWorld.orig_OnModsInit orig, RainWorld self)
        {
            orig(self);
            try
            {
                RemixOptions.Register();
            }
            catch (Exception ex)
            {
                LogErrorOnce("remix-register", ex);
            }
        }

        private void OnDestroy()
        {
            if (IsDisabledByConflict) return;
            try
            {
                On.RainWorld.OnModsInit -= ModsInitHook;
            }
            catch
            {
            }
            GameHooks.Uninstall();
            TracerFx.Clear();
            HudFx.Shutdown();
            HudPanel.Shutdown();
            GunVisual.Shutdown();
            MeleeFx.Shutdown();
            WeaponFx.Suspend();
            BottomEdgeIndicator.Shutdown();
            MuzzleLightFx.Shutdown();
            DebugSpawner.Shutdown();
            ScavengerHeadshot.Shutdown();
            CorpseCarving.Shutdown();
            WeaponSystem.ResetAll();
            WeaponAudio.Shutdown();
        }

        internal static void ReloadConfig(string reason)
        {
            string error;
            RWConfig config = RWConfig.Load(PluginPaths.ConfigFile, out error);
            if (config == null)
            {
                if (Log != null)
                {
                    Log.LogError("[rw_tuning] reload FAILED (" + reason + "): " + error + "; keeping previous values");
                }
                return;
            }
            RWConfig.Current = config;
            try
            {
                WeaponSystem.OnConfigReloaded(config);
            }
            catch (Exception ex)
            {
                LogErrorOnce("config-reload-weapons", ex);
            }
            if (Log != null)
            {
                Log.LogInfo("[rw_tuning] reload OK (" + reason + ") from " + PluginPaths.ConfigFile + " :: " + config.Describe());
                for (int i = 0; i < config.Controls.Warnings.Count; i++)
                {
                    Log.LogWarning("[rw_tuning] " + config.Controls.Warnings[i]);
                }
            }
        }

        internal static void LogErrorOnce(string where, Exception ex)
        {
            if (ex == null) return;
            string key = where + "|" + ex.GetType().FullName + "|" + ex.Message;
            if (!LoggedErrors.Add(key)) return;
            if (Log != null)
            {
                Log.LogError("[" + where + "] " + ex);
            }
        }
    }
}
