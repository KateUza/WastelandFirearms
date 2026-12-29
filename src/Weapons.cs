using System;
using System.Collections.Generic;
using System.Globalization;
using System.Reflection;
using System.Text;
using MoreSlugcats;
using RWCustom;
using UnityEngine;

namespace AIGame2.RWProto
{
    internal sealed class WeaponState
    {
        internal int Mag;
        internal int Reserve;
        internal float NextFireTime;
        internal bool Reloading;
        internal float ReloadEndTime;
        internal float ReloadDuration;
        internal bool ReloadInsertSoundPlayed;
        internal bool ReloadEndSoundAtStart;
        // release: incremented only when a reload actually completes (not on cancel/switch).
        // GunVisual watches this counter to fire the shotgun's reload-end pump micro cycle.
        internal int ReloadCompletions;
    }

    internal sealed class PlayerArsenal
    {
        internal Player Owner;
        internal WeaponState[] Slots;
        internal int CurrentIndex;
        internal float Health;
        internal int Medkits;
        internal float InvulnerableUntil;
        internal float LastViolenceTime = -999f;
        internal Vector2 LastViolenceDirection = Vector2.up;
        internal string LastViolenceCause = "none";
        internal string LastViolenceSourceType = "none";
        // release: last time an ExplosiveSpear stab / mini-pop / direct blast / area explosion touched
        // this player. The deaths that follow were all produced by the same fuse, so the buffer
        // must cover the whole fuse with the longer explosiveSpearInvulnSeconds window.
        internal float LastExplosiveSpearTime = -999f;
        internal float LastStruggleTime = -999f;
        internal int StrugglePresses;
        internal int KillPity;
        // release: pity counters for the loot table (normal medkit and low-health medkit).
        internal int MedkitPity;
        internal int LowHealthMedkitPity;
        // release: input edges are latched once per rendered frame in Plugin.Update (GetKeyDown is
        // frame-scoped, while Player.Update can run zero or several times per frame). Latches are
        // OR-accumulated and cleared when consumed so no quick press is lost.
        internal bool FirePressLatched;
        internal bool ReloadPressLatched;
        internal bool HealPressLatched;
        internal bool StrugglePressLatched;
        internal int CounterHandledFrame = -1;

        internal WeaponState CurrentState
        {
            get
            {
                if (Slots == null || Slots.Length == 0) return null;
                int index = Mathf.Clamp(CurrentIndex, 0, Slots.Length - 1);
                return Slots[index];
            }
        }
    }

    /// <summary>
    /// release weapon/health runtime: 3 configurable weapons, magazines/reserves, reload timers,
    /// F2 wheel + 1/2/3 switching, medkits, 100-point/3-segment lethal buffer and kill ammo refunds.
    /// All values come from rw_tuning.json; this class only contains glue.
    /// </summary>
    internal static class WeaponSystem
    {
        private sealed class HitRecord
        {
            internal Player Scorer;
            internal float Time;
            internal string WeaponId;
        }

        private static readonly Dictionary<Player, PlayerArsenal> Arsenals =
            new Dictionary<Player, PlayerArsenal>();
        private static readonly Dictionary<Creature, HitRecord> BulletHits =
            new Dictionary<Creature, HitRecord>();
        private static readonly Dictionary<Player, bool> PreviousPickup =
            new Dictionary<Player, bool>();

        // release: On.Player.TerrainImpact brackets its vanilla call with this context. Vanilla
        // calls Die() only for a genuinely lethal first-contact fall (Player.cs:6573-6578), so
        // On.Player.Die can intercept exactly that death and no predictive threshold copy is
        // needed (roll/shortcut/pomegranate/MSC immunity branches stay untouched).
        private sealed class FallImpactContext
        {
            internal float Speed;
            internal IntVector2 Direction;
            internal bool FirstContact;
        }
        private static readonly Dictionary<Player, FallImpactContext> FallImpactContexts =
            new Dictionary<Player, FallImpactContext>();

        // release: releasing a Lizard's grasp inside its Bite() can be followed by the bite code
        // re-adding the prey's graphics to the lizard's internal container. Sweep those for a
        // short window on subsequent frames so the freed player never stays drawn inside a mouth.
        private sealed class GrabberCleanup
        {
            internal Creature Grabber;
            internal float Until;
        }

        private static readonly List<GrabberCleanup> PendingGrabberCleanups = new List<GrabberCleanup>();

        // release/release: tiered in-room safe point. Tier 1 = stable solid ground (both sides
        // sampled with PitRescueEdgeInsetPx), tier 2 = stable ClimbingOnBeam pose anchored to the
        // current pole/beam tile centre, tier 3 = room-entry coordinate from the shortcut tile.
        // A room change drops every tier before the new entry fallback is recorded.
        private sealed class SafeGroundState
        {
            internal Room Room;
            internal bool Valid;
            internal int Tier;
            internal bool HasGround;
            internal Vector2 Chunk0;
            internal Vector2 Chunk1;
            internal Vector2 BeamCenter;
            internal Vector2 BeamOffset0;
            internal Vector2 BeamOffset1;
            internal Player.BodyModeIndex BeamBodyMode;
            internal Player.AnimationIndex BeamAnimation;
        }

        private static readonly Dictionary<Player, SafeGroundState> SafeGrounds =
            new Dictionary<Player, SafeGroundState>();

        // Creature.dead is a public getter with a protected setter (Creature.cs:194). A buffered
        // lethal call never runs orig(Die), so dead is normally still false; this cached setter is
        // only a defensive reset for the rare path where a lethal call was already applied
        // elsewhere and the invulnerability gate must clear it again.
        private static readonly MethodInfo CreatureDeadSetter =
            typeof(Creature).GetProperty("dead", BindingFlags.Instance | BindingFlags.Public
                | BindingFlags.NonPublic) != null
                ? typeof(Creature).GetProperty("dead", BindingFlags.Instance | BindingFlags.Public
                    | BindingFlags.NonPublic).GetSetMethod(true)
                : null;

        private static bool _wheelActive;
        private static float _wheelPressTime;
        private static int _wheelHover;
        // release: per-session weapons/normal-mode switch. weapons.enabled seeds it on each
        // config reload; the F6 binding flips it for the current session without writing JSON.
        private static bool _weaponsActive = WeaponModeRules.DefaultSessionEnabled;

        internal static bool WheelActive { get { return _wheelActive; } }
        internal static int WheelHoverIndex { get { return _wheelHover; } }
        internal static bool WeaponsActive { get { return _weaponsActive; } }

        internal static void ResetAll()
        {
            Arsenals.Clear();
            BulletHits.Clear();
            PreviousPickup.Clear();
            FallImpactContexts.Clear();
            PendingGrabberCleanups.Clear();
            SafeGrounds.Clear();
            _wheelActive = false;
            _wheelHover = 0;
            _weaponsActive = WeaponModeRules.DefaultSessionEnabled;
        }

        internal static void SuspendGlobal()
        {
            _wheelActive = false;
            PreviousPickup.Clear();
            foreach (KeyValuePair<Player, PlayerArsenal> pair in Arsenals)
            {
                PlayerArsenal arsenal = pair.Value;
                if (arsenal == null) continue;
                arsenal.FirePressLatched = false;
                arsenal.ReloadPressLatched = false;
                arsenal.HealPressLatched = false;
                arsenal.StrugglePressLatched = false;
            }
        }

        internal static void OnConfigReloaded(RWConfig config)
        {
            WeaponsConfig wcfg = config.Weapons;
            // release: Remix/JSON weapons.enabled is the initial default for this session.
            _weaponsActive = WeaponModeRules.InitialSessionEnabled(wcfg != null && wcfg.Enabled);
            if (!_weaponsActive) SuspendWeaponActions();
            foreach (KeyValuePair<Player, PlayerArsenal> pair in Arsenals)
            {
                PlayerArsenal a = pair.Value;
                if (a == null) continue;
                EnsureSlots(a, wcfg);
                a.Health = Mathf.Min(a.Health, config.Health.MaxHealth);
            }
        }

        internal static PlayerArsenal GetOrCreate(Player player)
        {
            if (player == null) return null;
            PlayerArsenal arsenal;
            if (Arsenals.TryGetValue(player, out arsenal) && arsenal != null)
            {
                EnsureSlots(arsenal, RWConfig.Current.Weapons);
                return arsenal;
            }
            WeaponsConfig wcfg = RWConfig.Current.Weapons;
            HealthConfig hcfg = RWConfig.Current.Health;
            arsenal = new PlayerArsenal();
            arsenal.Owner = player;
            arsenal.Health = hcfg.MaxHealth;
            arsenal.Medkits = hcfg.InitialMedkits;
            EnsureSlots(arsenal, wcfg);
            Arsenals[player] = arsenal;
            return arsenal;
        }

        internal static WeaponDef CurrentDef(PlayerArsenal arsenal)
        {
            WeaponsConfig wcfg = RWConfig.Current.Weapons;
            if (arsenal == null || wcfg == null || wcfg.Entries == null || wcfg.Entries.Count == 0) return null;
            int index = Mathf.Clamp(arsenal.CurrentIndex, 0, wcfg.Entries.Count - 1);
            return wcfg.Entries[index];
        }

        internal static WeaponDef CurrentDef(Player player)
        {
            return CurrentDef(GetOrCreate(player));
        }

        /// <summary>
        /// release: read-only bridge for GunVisual's mechanical micro-animation. Returns the active
        /// weapon definition and magazine state (including Mag == 0 and Reloading) without
        /// changing any weapon logic or touching the player's hand bones.
        /// </summary>
        internal static bool TryGetVisualState(Player player, out WeaponDef def, out WeaponState state)
        {
            def = null;
            state = null;
            PlayerArsenal arsenal = GetOrCreate(player);
            if (arsenal == null) return false;
            def = CurrentDef(arsenal);
            state = arsenal.CurrentState;
            return def != null && state != null;
        }

        private static void EnsureSlots(PlayerArsenal arsenal, WeaponsConfig wcfg)
        {
            if (arsenal == null || wcfg == null || wcfg.Entries == null) return;
            int count = wcfg.Entries.Count;
            if (count == 0) return;
            if (arsenal.Slots == null || arsenal.Slots.Length != count)
            {
                WeaponState[] slots = new WeaponState[count];
                for (int i = 0; i < count; i++)
                {
                    slots[i] = new WeaponState
                    {
                        Mag = wcfg.Entries[i].MagazineSize,
                        Reserve = wcfg.Entries[i].ReserveAmmo
                    };
                }
                arsenal.Slots = slots;
                arsenal.CurrentIndex = Mathf.Clamp(arsenal.CurrentIndex, 0, count - 1);
                return;
            }
            for (int i = 0; i < count; i++)
            {
                WeaponState st = arsenal.Slots[i];
                if (st == null)
                {
                    st = new WeaponState
                    {
                        Mag = wcfg.Entries[i].MagazineSize,
                        Reserve = wcfg.Entries[i].ReserveAmmo
                    };
                    arsenal.Slots[i] = st;
                }
                if (st.Mag > wcfg.Entries[i].MagazineSize) st.Mag = wcfg.Entries[i].MagazineSize;
                if (st.Mag < 0) st.Mag = 0;
                if (st.Reserve < 0) st.Reserve = 0;
            }
        }

        // ------------------------------------------------------------------ global input (wheel / slots / inventory)

        internal static void TickGlobal(RWConfig config)
        {
            try
            {
                TickGrabberCleanups();
                Player player;
                RoomCamera camera;
                if (!GameHooks.TryGetLocalPlayerCamera(out player, out camera))
                {
                    _wheelActive = false;
                    return;
                }
                ControlsConfig controls = config.Controls;
                WeaponsConfig wcfg = config.Weapons;

                // release: one-key weapons / normal-mode toggle. The session state is seeded
                // from weapons.enabled on each config reload; F6 only flips the live session.
                if (controls.ToggleWeapons.AnyPressed() && !DebugSpawner.PanelOpen)
                {
                    _weaponsActive = WeaponModeRules.Toggle(_weaponsActive);
                    _wheelActive = false;
                    HudPanel.Toast(ModText.ForOnGui(WeaponModeRules.ModeToastKey(_weaponsActive)),
                        _weaponsActive ? config.Hud.AccentColor : config.Hud.TextColor, 1.3f);
                    if (!_weaponsActive) SuspendWeaponActions();
                    RWProtoPlugin.InfoLog("[weapons] mode=" + (_weaponsActive ? "on" : "off")
                        + " (toggleWeapons key)");
                }
                bool weaponsActive = WeaponModeRules.AllowsWeaponInput(_weaponsActive);

                // release / release: latch the melee press edge every rendered frame, but only
                // while the weapon system is enabled. In normal mode melee is blocked as well.
                PlayerCombatRuntime combat = PlayerCombat.GetOrCreate(player);
                if (combat != null)
                {
                    if (DebugSpawner.PanelOpen || !WeaponModeRules.AllowsMelee(weaponsActive)
                        || config.Melee == null || !config.Melee.Enabled)
                    {
                        combat.MeleePressLatched = false;
                    }
                    else if (controls.Melee.AnyPressed())
                    {
                        combat.MeleePressLatched = true;
                    }
                }

                // Always resolve the arsenal so the survival side (medkit / struggle latch) keeps
                // working when only the weapon system is switched off.
                PlayerArsenal arsenal = GetOrCreate(player);
                if (arsenal != null)
                {
                    // Latch press edges every rendered frame; Player.Update consumes them.
                    // release: while the F7 debug panel is open, mouse clicks belong to its buttons
                    // and must not fire/reload the weapon.
                    if (DebugSpawner.PanelOpen || !weaponsActive)
                    {
                        arsenal.FirePressLatched = false;
                        arsenal.ReloadPressLatched = false;
                    }
                    else
                    {
                        arsenal.FirePressLatched |= controls.Fire.AnyPressed();
                        arsenal.ReloadPressLatched |= controls.Reload.AnyPressed();
                    }
                    arsenal.HealPressLatched |= controls.Heal.AnyPressed();
                    bool pckpNow = player.input != null && player.input.Length > 0 && player.input[0].pckp;
                    bool pckpPrevious;
                    PreviousPickup.TryGetValue(player, out pckpPrevious);
                    bool pckpEdge = pckpNow && !pckpPrevious;
                    PreviousPickup[player] = pckpNow;
                    if (IsHeldByHazard(player, config.AntiHazard))
                    {
                        if (controls.Pickup.AnyPressed() || pckpEdge) arsenal.StrugglePressLatched = true;
                    }
                    else
                    {
                        arsenal.StrugglePressLatched = false;
                    }
                }

                // release: normal mode suppresses the wheel, weapon switching and inventory.
                if (!weaponsActive)
                {
                    _wheelActive = false;
                    return;
                }
                if (arsenal == null) return;
                float now = Time.unscaledTime;

                bool held = controls.WeaponWheel.AnyHeld();
                if (held && !_wheelActive)
                {
                    _wheelActive = true;
                    _wheelPressTime = now;
                    _wheelHover = arsenal.CurrentIndex;
                }
                if (_wheelActive)
                {
                    if (held)
                    {
                        _wheelHover = ComputeWheelHover(arsenal, wcfg);
                    }
                    else
                    {
                        float duration = now - _wheelPressTime;
                        if (duration < wcfg.WheelTapThresholdSeconds)
                        {
                            SwitchTo(arsenal, (arsenal.CurrentIndex + 1) % wcfg.Entries.Count);
                        }
                        else if (_wheelHover != arsenal.CurrentIndex)
                        {
                            SwitchTo(arsenal, _wheelHover);
                        }
                        _wheelActive = false;
                    }
                }

                int slotCount = Mathf.Min(3, wcfg.Entries.Count);
                for (int i = 0; i < slotCount; i++)
                {
                    if (controls.WeaponSlot(i).AnyPressed()) SwitchTo(arsenal, i);
                }

                if (controls.Inventory.AnyPressed()) HudPanel.ToggleInventory();

                if (BulletHits.Count > 0)
                {
                    List<Creature> expired = null;
                    foreach (KeyValuePair<Creature, HitRecord> pair in BulletHits)
                    {
                        if (pair.Value == null || now - pair.Value.Time > 8f)
                        {
                            if (expired == null) expired = new List<Creature>();
                            expired.Add(pair.Key);
                        }
                    }
                    if (expired != null)
                    {
                        for (int i = 0; i < expired.Count; i++) BulletHits.Remove(expired[i]);
                    }
                }
            }
            catch (Exception ex)
            {
                RWProtoPlugin.LogErrorOnce("weapons-global", ex);
            }
        }

        /// <summary>
        /// release: drop every weapon-owned input/timer when the session enters normal mode.
        /// Survival latches (medkit / struggle) and weapon ammunition state are left untouched.
        /// </summary>
        private static void SuspendWeaponActions()
        {
            _wheelActive = false;
            foreach (KeyValuePair<Player, PlayerArsenal> pair in Arsenals)
            {
                PlayerArsenal arsenal = pair.Value;
                if (arsenal == null) continue;
                arsenal.FirePressLatched = false;
                arsenal.ReloadPressLatched = false;
                if (arsenal.Slots != null)
                {
                    for (int i = 0; i < arsenal.Slots.Length; i++)
                    {
                        WeaponState state = arsenal.Slots[i];
                        if (state != null && state.Reloading) CancelReload(state);
                    }
                }
                PlayerCombatRuntime combat;
                if (PlayerCombat.TryGet(pair.Key, out combat) && combat != null)
                {
                    combat.MeleePressLatched = false;
                }
            }
        }

        private static int ComputeWheelHover(PlayerArsenal arsenal, WeaponsConfig wcfg)
        {
            try
            {
                if (Futile.screen == null) return arsenal.CurrentIndex;
                Vector2 mouse = AimMath.MouseScreen();
                Vector2 center = new Vector2(Futile.screen.pixelWidth * 0.5f, Futile.screen.pixelHeight * 0.5f);
                Vector2 delta = mouse - center;
                if (delta.sqrMagnitude < wcfg.WheelDeadzonePixels * wcfg.WheelDeadzonePixels) return arsenal.CurrentIndex;
                delta.Normalize();
                int count = wcfg.Entries.Count;
                int best = arsenal.CurrentIndex;
                float bestDot = -2f;
                for (int i = 0; i < count; i++)
                {
                    float degrees = 90f - i * (360f / count);
                    float radians = degrees * Mathf.Deg2Rad;
                    Vector2 direction = new Vector2(Mathf.Cos(radians), Mathf.Sin(radians));
                    float dot = Vector2.Dot(delta, direction);
                    if (dot > bestDot)
                    {
                        bestDot = dot;
                        best = i;
                    }
                }
                return best;
            }
            catch
            {
                return arsenal.CurrentIndex;
            }
        }

        private static void SwitchTo(PlayerArsenal arsenal, int index)
        {
            WeaponsConfig wcfg = RWConfig.Current.Weapons;
            if (arsenal == null || wcfg == null || index < 0 || index >= wcfg.Entries.Count) return;
            if (index == arsenal.CurrentIndex) return;
            WeaponState previous = arsenal.CurrentState;
            if (previous != null) CancelReload(previous);
            arsenal.CurrentIndex = index;
            WeaponState state = arsenal.CurrentState;
            if (state != null) state.NextFireTime = Mathf.Max(state.NextFireTime, Time.unscaledTime + 0.08f);
            HudPanel.Toast(ModText.ForOnGuiFormat("toast.weapon_switched",
                ModText.WeaponNameForOnGui(wcfg.Entries[index])), RWConfig.Current.Hud.AccentColor, 0.9f);
        }

        // ------------------------------------------------------------------ per-player tick (reload / heal / fire)

        internal static void TickPlayer(Player self, RWConfig config, RoomCamera camera)
        {
            if (self == null || self.isNPC || self.room == null) return;
            bool weaponsActive = WeaponModeRules.AllowsWeaponInput(_weaponsActive);
            PlayerArsenal arsenal = GetOrCreate(self);
            if (arsenal == null) return;
            WeaponState state = arsenal.CurrentState;
            WeaponDef def = CurrentDef(arsenal);

            float now = Time.unscaledTime;
            if (DebugSpawner.PanelOpen || !weaponsActive)
            {
                arsenal.FirePressLatched = false;
                arsenal.ReloadPressLatched = false;
            }
            if (weaponsActive && state != null && def != null && state.Reloading)
            {
                if (now >= state.ReloadEndTime) CompleteReload(self, state, def, camera);
                else if (!state.ReloadInsertSoundPlayed && !string.IsNullOrEmpty(def.ReloadInsertSound)
                    && ReloadProgress(state, now) >= 0.55f)
                {
                    state.ReloadInsertSoundPlayed = true;
                    WeaponAudio.PlayReloadInsert(def, self.room, self.mainBodyChunk.pos);
                }
            }
            if (self.dead)
            {
                arsenal.FirePressLatched = false;
                arsenal.ReloadPressLatched = false;
                arsenal.HealPressLatched = false;
                arsenal.StrugglePressLatched = false;
                PlayerCombatRuntime combatState = PlayerCombat.GetOrCreate(self);
                if (combatState != null) combatState.MeleePressLatched = false;
                return;
            }
            // release: a medkit press must never be swallowed by being grabbed or stunned.
            // Handle it before the !Consious gate: TryHeal breaks every grasp, grants the
            // short invulnerability window and pushes the player away when held/stunned.
            // release: healing stays available in normal mode whenever health.enabled is on.
            if (arsenal.HealPressLatched)
            {
                arsenal.HealPressLatched = false;
                if (config.Health.Enabled) TryHeal(self, arsenal, config.Health);
            }
            if (!self.Consious)
            {
                arsenal.FirePressLatched = false;
                arsenal.ReloadPressLatched = false;
                arsenal.StrugglePressLatched = false;
                PlayerCombatRuntime combatState = PlayerCombat.GetOrCreate(self);
                if (combatState != null) combatState.MeleePressLatched = false;
                return;
            }
            // release: normal mode blocks reload/fire; only the survival path above runs.
            if (!weaponsActive) return;
            if (state == null || def == null) return;

            if (arsenal.ReloadPressLatched)
            {
                arsenal.ReloadPressLatched = false;
                TryStartReload(self, arsenal, state, def);
            }
            if (!DebugSpawner.PanelOpen && !IsHeldByHazard(self, config.AntiHazard))
            {
                TryFire(self, config, arsenal, state, def, camera);
            }
        }

        internal static float ReloadProgress(WeaponState state, float now)
        {
            if (state == null || !state.Reloading) return 0f;
            if (state.ReloadDuration <= 0.0001f) return 1f;
            return Mathf.Clamp01(1f - (state.ReloadEndTime - now) / state.ReloadDuration);
        }

        private static void TryStartReload(Player self, PlayerArsenal arsenal, WeaponState state, WeaponDef def)
        {
            if (state.Reloading) return;
            if (state.Mag >= def.MagazineSize)
            {
                HudPanel.Toast(ModText.ForOnGui("toast.mag_full"), RWConfig.Current.Hud.TextColor, 0.8f);
                return;
            }
            if (state.Reserve <= 0)
            {
                HudPanel.Toast(ModText.ForOnGui("toast.no_reserve"), RWConfig.Current.Hud.WarningColor, 1.0f);
                return;
            }
            float now = Time.unscaledTime;
            float duration = Mathf.Max(0.05f, def.ReloadTime);
            state.Reloading = true;
            state.ReloadDuration = duration;
            state.ReloadEndTime = now + duration;
            state.ReloadInsertSoundPlayed = false;
            bool useStartSound = !string.IsNullOrEmpty(def.ReloadStartSound);
            state.ReloadEndSoundAtStart = !useStartSound;
            WeaponAudio.PlayReloadStart(def, self.room, self.mainBodyChunk.pos, useStartSound);
            HudPanel.Toast(ModText.ForOnGui("toast.reloading"), RWConfig.Current.Hud.AccentColor, duration);
        }

        private static void CompleteReload(Player self, WeaponState state, WeaponDef def, RoomCamera camera)
        {
            int missing = def.MagazineSize - state.Mag;
            int take = Mathf.Min(missing, state.Reserve);
            state.Mag += take;
            state.Reserve -= take;
            state.Reloading = false;
            state.ReloadCompletions++;
            if (!state.ReloadEndSoundAtStart)
            {
                WeaponAudio.PlayReloadEnd(def, self.room, self.mainBodyChunk.pos);
            }
            HudPanel.Toast(ModText.ForOnGuiFormat("toast.reloaded", state.Mag, state.Reserve),
                RWConfig.Current.Hud.AccentColor, 0.9f);
        }

        private static void CancelReload(WeaponState state)
        {
            if (state == null) return;
            state.Reloading = false;
            state.ReloadInsertSoundPlayed = false;
        }

        private static void TryFire(Player self, RWConfig config, PlayerArsenal arsenal, WeaponState state,
            WeaponDef def, RoomCamera camera)
        {
            bool pressed = arsenal.FirePressLatched;
            arsenal.FirePressLatched = false;
            if (arsenal.CounterHandledFrame == Time.frameCount) return;
            if (state.Reloading) return;
            bool held = config.Controls.Fire.AnyHeld();
            bool wants = def.Automatic ? (held || pressed) : pressed;
            if (!wants) return;

            float now = Time.unscaledTime;
            if (now < state.NextFireTime) return;
            if (state.Mag <= 0)
            {
                if (pressed)
                {
                    state.NextFireTime = now + 0.25f;
                    NotifyEmpty(self);
                }
                return;
            }
            if (camera == null) return;
            Vector2 direction = AimMath.DirectionFromPlayer(self, camera);
            if (direction == Vector2.zero) return;

            state.Mag--;
            state.NextFireTime = now + def.FireRate;

            GunConfig gun = config.Gun;
            Vector2 muzzle;
            if (!GunVisual.TryGetMuzzleWorld(self, camera, direction, def, gun.MuzzleOffset, out muzzle))
            {
                muzzle = self.mainBodyChunk.pos + direction * gun.MuzzleOffset;
            }

            int pellets = Mathf.Max(1, def.Pellets);
            for (int i = 0; i < pellets; i++)
            {
                float angle = 0f;
                if (def.SpreadDegrees > 0f)
                {
                    if (pellets > 1)
                    {
                        float t = (float)i / (float)(pellets - 1);
                        angle = Mathf.Lerp(-def.SpreadDegrees, def.SpreadDegrees, t)
                            + UnityEngine.Random.Range(-def.SpreadDegrees * 0.08f, def.SpreadDegrees * 0.08f);
                    }
                    else
                    {
                        angle = UnityEngine.Random.Range(-def.SpreadDegrees, def.SpreadDegrees);
                    }
                }
                Vector2 pelletDirection = Rotate(direction, angle);
                GameHooks.FireRay(self, camera, pelletDirection, gun, def, muzzle);
            }

            GunVisual.NotifyShot();
            WeaponFx.Spawn(camera, self, direction, def);
            WeaponAudio.PlayShot(def, self.room, muzzle);
            EcoAi.EmitGunshotNoise(self, muzzle);
            HudFx.Kick();
            // release: brief native muzzle light, reused across rapid-fire shots.
            MuzzleLightFx.Spawn(self, muzzle, def, config.Weapons);
        }

        internal static void NotifyEmpty(Player self)
        {
            PlayerArsenal arsenal = GetOrCreate(self);
            if (arsenal == null) return;
            WeaponDef def = CurrentDef(arsenal);
            if (def == null) return;
            WeaponAudio.PlayEmpty(def, self.room, self.mainBodyChunk.pos);
            HudPanel.Toast(ModText.ForOnGui("toast.empty_reload"), RWConfig.Current.Hud.WarningColor, 1.0f);
        }

        private static Vector2 Rotate(Vector2 vector, float degrees)
        {
            if (Mathf.Abs(degrees) < 0.0001f) return vector;
            float radians = degrees * Mathf.Deg2Rad;
            float cos = Mathf.Cos(radians);
            float sin = Mathf.Sin(radians);
            return new Vector2(vector.x * cos - vector.y * sin, vector.x * sin + vector.y * cos);
        }

        private static void TryHeal(Player self, PlayerArsenal arsenal, HealthConfig cfg)
        {
            if (self == null || arsenal == null || cfg == null) return;
            bool needsHeal = arsenal.Health < cfg.MaxHealth - 0.001f;
            if (!needsHeal)
            {
                HudPanel.Toast(ModText.ForOnGui("toast.health_full"), RWConfig.Current.Hud.TextColor, 0.8f);
                return;
            }
            if (!HealEscapeRules.CanUseMedkit(self.dead, cfg.Enabled, arsenal.Medkits > 0, needsHeal))
            {
                HudPanel.Toast(ModText.ForOnGui("toast.no_medkit"), RWConfig.Current.Hud.WarningColor, 1.0f);
                return;
            }
            arsenal.Medkits--;
            arsenal.Health = cfg.MaxHealth;
            int released = 0;
            bool brokeFree = false;
            try
            {
                PlayerCombatRuntime combat = PlayerCombat.GetOrCreate(self);
                bool grabbed = self.grabbedBy != null && self.grabbedBy.Count > 0;
                bool stunned = !self.Consious;
                // release: while held/stunned the same medkit press also forces every grasp
                // loose, grants the short invulnerability window and pushes the player away.
                brokeFree = HealEscapeRules.ShouldBreakFree(grabbed, stunned);
                if (brokeFree)
                {
                    bool vulture = IsVultureCreature(PrimaryGrabber(self))
                        || IsRecentVultureAttacker(self, arsenal, combat, cfg);
                    float now = Time.unscaledTime;
                    float invulnSeconds = Mathf.Max(0f, cfg.InvulnerableSeconds);
                    int stunTicks = VultureBufferRules.StunTicks(vulture, cfg.GrabberStunTicks,
                        cfg.VultureBufferStunTicks);
                    ApplyInterruptPush(self, arsenal, cfg, vulture);
                    released = ReleaseAllGrabbers(self, stunTicks);
                    GameHooks.ReleaseKingTuskImpales(self, stunTicks, invulnSeconds, "heal");
                    if (vulture && combat != null)
                    {
                        StunLastAttacker(self, combat, stunTicks);
                        PlayerCombat.ArmVultureWard(self,
                            Mathf.Max(invulnSeconds, stunTicks / 40f));
                    }
                    PlayerCombat.ArmShockWard(self, invulnSeconds);
                    PlayerCombat.ArmBiteWard(self, invulnSeconds);
                    arsenal.InvulnerableUntil = Mathf.Max(arsenal.InvulnerableUntil, now + invulnSeconds);
                    ClearDangerGrasp(self);
                }
            }
            catch (Exception ex)
            {
                RWProtoPlugin.LogErrorOnce("heal-break-free", ex);
            }
            LogHealth("heal", self, arsenal, cfg, "medkit",
                " medkitsLeft=" + arsenal.Medkits + " released=" + released
                + (brokeFree ? " breakFree=true" : ""));
            WeaponAudio.PlayHeal(self.room, self.mainBodyChunk.pos);
            HudPanel.Toast(ModText.ForOnGuiFormat("toast.healed",
                Mathf.RoundToInt(arsenal.Health), Mathf.RoundToInt(cfg.MaxHealth)),
                RWConfig.Current.Hud.HealthColor, 1.2f);
        }

        // ------------------------------------------------------------------ hazard counter helpers

        internal static bool TryConsumeCounterRound(Player self, out WeaponDef def, out WeaponState state)
        {
            def = null;
            state = null;
            PlayerArsenal arsenal = GetOrCreate(self);
            if (arsenal == null) return false;
            def = CurrentDef(arsenal);
            state = arsenal.CurrentState;
            if (def == null || state == null) return false;
            if (state.Mag <= 0) return false;
            state.Reloading = false;
            state.ReloadInsertSoundPlayed = false;
            state.Mag--;
            state.NextFireTime = Mathf.Max(state.NextFireTime, Time.unscaledTime + def.FireRate);
            return true;
        }

        internal static bool IsHeldByHazard(Player self, AntiHazardConfig cfg)
        {
            if (self == null || !cfg.Enabled) return false;
            if (self.grabbedBy != null)
            {
                for (int i = 0; i < self.grabbedBy.Count; i++)
                {
                    Creature.Grasp grasp = self.grabbedBy[i];
                    if (grasp == null || grasp.grabber == null) continue;
                    if (cfg.PoleMimicEnabled && grasp.grabber is PoleMimic) return true;
                    if (cfg.TentaclePlantCounterEnabled && grasp.grabber is TentaclePlant) return true;
                    // release: DropBug ambush holds share the fire/C/struggle escape paths.
                    if (cfg.DropBugEnabled && grasp.grabber is DropBug) return true;
                }
            }
            // release: DLL tentacles/corruption legs grab BodyChunks, not Creature.Grasps.
            return GameHooks.HasTentacleHold(self, cfg);
        }

        // ------------------------------------------------------------------ release range falloff / hazard buffers

        /// <summary>
        /// release: linear weapon damage falloff between weapon.falloffStartPx (full damage) and
        /// weapon.falloffEndPx (weapon.minDamageMultiplier). Distances come from the bullet's
        /// hit distance along the ray; point-blank counter shots pass 0 and keep full damage.
        /// </summary>
        internal static float DamageFalloffMultiplier(WeaponDef def, float distance)
        {
            if (def == null) return 1f;
            float min = Mathf.Clamp01(def.MinDamageMultiplier);
            float start = Mathf.Max(0f, def.FalloffStartPx);
            float end = Mathf.Max(start, def.FalloffEndPx);
            if (end - start <= 0.001f) return distance >= end ? min : 1f;
            if (distance <= start) return 1f;
            if (distance >= end) return min;
            return Mathf.Lerp(1f, min, Mathf.InverseLerp(start, end, distance));
        }

        internal static void BeginShockContext(Player self)
        {
            PlayerCombatRuntime state = PlayerCombat.GetOrCreate(self);
            if (state != null) state.ShockContextDepth++;
        }

        internal static void EndShockContext(Player self)
        {
            PlayerCombatRuntime state;
            if (!PlayerCombat.TryGet(self, out state) || state == null) return;
            if (state.ShockContextDepth > 0) state.ShockContextDepth--;
        }

        internal static bool IsShockContext(Player self)
        {
            PlayerCombatRuntime state;
            return PlayerCombat.TryGet(self, out state) && state != null && state.ShockContextDepth > 0;
        }

        private static DropBug FindDropBug(Player self)
        {
            if (self == null) return null;
            PlayerArsenal arsenal;
            bool hasArsenal = Arsenals.TryGetValue(self, out arsenal) && arsenal != null;
            float now = Time.unscaledTime;
            bool freshViolence = hasArsenal
                && now - arsenal.LastViolenceTime <= Mathf.Max(0.05f, RWConfig.Current.Health.ViolenceWindowSeconds);
            string freshSource = freshViolence ? arsenal.LastViolenceSourceType : null;
            // A different fresh attacker owns this death; do not mislabel it as a DropBug ambush
            // just because a DropBug happens to be holding the player at the same moment.
            if (freshViolence && !string.IsNullOrEmpty(freshSource) && freshSource != "DropBug" && freshSource != "none")
            {
                return null;
            }
            if (self.grabbedBy != null)
            {
                for (int i = 0; i < self.grabbedBy.Count; i++)
                {
                    Creature.Grasp grasp = self.grabbedBy[i];
                    if (grasp != null && grasp.grabber is DropBug) return (DropBug)grasp.grabber;
                }
            }
            if (freshSource == "DropBug")
            {
                // The bite source may no longer be a grasp (the 35-tick DropBug hold releases
                // itself, then slashes). Search the room for the closest realized DropBug.
                Room room = self.room;
                if (room != null && room.physicalObjects != null)
                {
                    DropBug best = null;
                    float bestDistance = float.MaxValue;
                    for (int layer = 0; layer < room.physicalObjects.Length; layer++)
                    {
                        List<PhysicalObject> objects = room.physicalObjects[layer];
                        if (objects == null) continue;
                        for (int i = 0; i < objects.Count; i++)
                        {
                            DropBug bug = objects[i] as DropBug;
                            if (bug == null || bug.dead || bug.room != room) continue;
                            float distance = Vector2.Distance(bug.mainBodyChunk.pos, self.mainBodyChunk.pos);
                            if (distance < bestDistance)
                            {
                                bestDistance = distance;
                                best = bug;
                            }
                        }
                    }
                    if (best != null && bestDistance < 160f) return best;
                }
            }
            return null;
        }

        /// <summary>True when this death is a lethal DropBug bite (fresh DropBug violence or hold).</summary>
        internal static bool IsDropBugAmbush(Player self)
        {
            AntiHazardConfig cfg = RWConfig.Current.AntiHazard;
            if (cfg == null || !cfg.DropBugEnabled) return false;
            return FindDropBug(self) != null;
        }

        private static int ReleaseGraspsBy(Player self, Creature grabber, int stunTicks)
        {
            if (self == null || self.grabbedBy == null || grabber == null) return 0;
            int released = 0;
            for (int i = self.grabbedBy.Count - 1; i >= 0; i--)
            {
                if (i >= self.grabbedBy.Count) continue;
                Creature.Grasp grasp = self.grabbedBy[i];
                if (grasp == null || !ReferenceEquals(grasp.grabber, grabber)) continue;
                int slot = grasp.graspUsed;
                try
                {
                    grabber.ReleaseGrasp(slot);
                }
                catch (Exception ex)
                {
                    RWProtoPlugin.LogErrorOnce("buffer-release-grasp", ex);
                }
                released++;
            }
            if (stunTicks > 0)
            {
                try
                {
                    grabber.Stun(stunTicks);
                }
                catch (Exception ex)
                {
                    RWProtoPlugin.LogErrorOnce("buffer-stun", ex);
                }
            }
            return released;
        }

        private static void PushAwayFrom(Player self, HealthConfig cfg, Vector2 source)
        {
            Vector2 away = self.mainBodyChunk.pos - source;
            if (away.sqrMagnitude < 0.0001f) away = Vector2.up;
            away.Normalize();
            Vector2 velocity = away * cfg.InterruptPush + Vector2.up * cfg.InterruptPushUp;
            if (self.bodyChunks[0] != null) self.bodyChunks[0].vel = velocity;
            if (self.bodyChunks.Length > 1 && self.bodyChunks[1] != null) self.bodyChunks[1].vel = velocity * 0.85f;
            self.standing = false;
        }

        /// <summary>
        /// release: Centipede.Shock would kill this player (AquaCenti electric 2.0, or a non-small
        /// centipede heavier than the player calling Die() directly). With at least two pips the
        /// lethal call is intercepted: spend one pip, release the centipede's grasp, stun it,
        /// push the player away, arm the 1.25s shock ward and arm the shared counter ward.
        /// Returns false with the last pip (or when disabled) so vanilla death runs unchanged.
        /// </summary>
        internal static bool TryBufferCentipedeShock(Player self, Centipede centipede)
        {
            if (self == null || centipede == null || self.dead || self.room == null) return false;
            if (self.room != centipede.room) return false;
            AntiHazardConfig ah = RWConfig.Current.AntiHazard;
            HealthConfig cfg = RWConfig.Current.Health;
            if (ah == null || cfg == null || !ah.Enabled || !ah.CentipedeShockBufferEnabled || !cfg.Enabled) return false;
            if (PlayerCombat.IsShockWarded(self)) return false;
            PlayerArsenal arsenal = GetOrCreate(self);
            if (arsenal == null || arsenal.Health <= 0f) return false;
            if (PipCount(arsenal, cfg) < 2) return false;
            float now = Time.unscaledTime;
            SpendPip(arsenal, cfg);
            arsenal.InvulnerableUntil = Mathf.Max(arsenal.InvulnerableUntil, now + cfg.InvulnerableSeconds);
            PlayerCombat.ArmShockWard(self, cfg.InvulnerableSeconds);
            int released = ReleaseGraspsBy(self, centipede, ah.CentipedeShockStunTicks);
            PushAwayFrom(self, cfg, centipede.mainBodyChunk.pos);
            // release: a shock that goes through Centipede.Shock on an Artificer normally calls
            // PyroDeath(); clear the water-overheat / self-explosion counters as part of the
            // shock buffer so the next tick cannot immediately detonate.
            ClearSurvivalStates(self);
            try
            {
                if (self.room != null)
                {
                    self.room.PlaySound(SoundID.Slugcat_Regain_Footing, self.mainBodyChunk, false,
                        Mathf.Clamp01(cfg.InterruptSoundVolume), 1f);
                }
            }
            catch (Exception ex)
            {
                RWProtoPlugin.LogErrorOnce("shock-buffer-sound", ex);
            }
            HudPanel.Toast(ModText.ForOnGui("toast.shock_buffer"), RWConfig.Current.Hud.WarningColor, 1.5f);
            LogHealth("centipede_shock_buffer", self, arsenal, cfg, "electric/Centipede/2.00",
                " released=" + released + " stun=" + ah.CentipedeShockStunTicks + "t shielded=true");
            return true;
        }

        /// <summary>
        /// release: DropBug ambush buffer. Called from On.Player.Die when a DropBug bite would be
        /// lethal. With at least two pips: spend one, release the hold, stun the bug, push the
        /// player away, arm the 1.25s bite/shock ward and the shared counter ward.
        /// </summary>
        internal static bool TryBufferDropBug(Player self)
        {
            if (self == null || self.dead || self.room == null) return false;
            AntiHazardConfig ah = RWConfig.Current.AntiHazard;
            HealthConfig cfg = RWConfig.Current.Health;
            if (ah == null || cfg == null || !ah.Enabled || !ah.DropBugEnabled || !cfg.Enabled) return false;
            DropBug bug = FindDropBug(self);
            if (bug == null) return false;
            PlayerArsenal arsenal = GetOrCreate(self);
            if (arsenal == null || arsenal.Health <= 0f) return false;
            if (PipCount(arsenal, cfg) < 2) return false;
            float now = Time.unscaledTime;
            SpendPip(arsenal, cfg);
            arsenal.InvulnerableUntil = Mathf.Max(arsenal.InvulnerableUntil, now + cfg.InvulnerableSeconds);
            PlayerCombat.ArmBiteWard(self, cfg.InvulnerableSeconds);
            PlayerCombat.ArmShockWard(self, cfg.InvulnerableSeconds);
            int released = ReleaseGraspsBy(self, bug, ah.DropBugStunTicks);
            PushAwayFrom(self, cfg, bug.mainBodyChunk.pos);
            try
            {
                if (self.room != null)
                {
                    self.room.PlaySound(SoundID.Slugcat_Regain_Footing, self.mainBodyChunk, false,
                        Mathf.Clamp01(cfg.InterruptSoundVolume), 1f);
                }
            }
            catch (Exception ex)
            {
                RWProtoPlugin.LogErrorOnce("ambush-buffer-sound", ex);
            }
            HudPanel.Toast(ModText.ForOnGui("toast.ambush_escape"), RWConfig.Current.Hud.WarningColor, 1.5f);
            LogHealth("dropbug_ambush_buffer", self, arsenal, cfg, "bite/DropBug/ambush",
                " released=" + released + " stun=" + ah.DropBugStunTicks + "t shielded=true");
            return true;
        }

        // ------------------------------------------------------------------ abyss pit rescue

        private static bool HasSafeFloor(Room room, Vector2 feet, float offsetX)
        {
            if (room == null) return false;
            Vector2 sample = new Vector2(feet.x + offsetX, feet.y - 12f);
            IntVector2 tile = room.GetTilePosition(sample);
            if (tile.x < 0 || tile.x >= room.TileWidth || tile.y < 0 || tile.y >= room.TileHeight) return false;
            Room.Tile t = room.Tiles[tile.x, tile.y];
            if (t == null) return false;
            bool ground = t.Terrain == Room.Tile.TerrainType.Solid
                || t.Terrain == Room.Tile.TerrainType.Floor
                || t.Terrain == Room.Tile.TerrainType.Slope;
            return ground && !t.AnyWater && !t.wormGrass;
        }

        private static bool IsSafeEntryTile(Room room, Vector2 pos)
        {
            if (room == null) return false;
            IntVector2 tilePos = room.GetTilePosition(pos);
            if (tilePos.x < 0 || tilePos.x >= room.TileWidth || tilePos.y < 0 || tilePos.y >= room.TileHeight) return false;
            Room.Tile tile = room.GetTile(tilePos);
            if (tile == null || tile.AnyWater || tile.wormGrass) return false;
            return tile.Terrain != Room.Tile.TerrainType.Solid
                && tile.Terrain != Room.Tile.TerrainType.Floor
                && tile.Terrain != Room.Tile.TerrainType.Slope;
        }

        private static SafeGroundState GetOrCreateSafeState(Player self)
        {
            SafeGroundState state;
            if (!SafeGrounds.TryGetValue(self, out state) || state == null)
            {
                state = new SafeGroundState();
                SafeGrounds[self] = state;
            }
            return state;
        }

        /// <summary>
        /// release tier 3: a room change drops every recorded tier, then the first frame with legal
        /// non-water/non-worm-grass chunk tiles stores the entry coordinates as the fallback.
        /// Player.SpitOutOfShortCut writes those coordinates from newRoom.MiddleOfTile(pos) of the
        /// shortcut entrance tile (Player.decompiled.cs:6963-6996). Called from the
        /// Creature.Update prefix before TryPitRescue and from UpdateSafeGround, so a room entered
        /// with no floor has a legal return point from its first frame.
        /// </summary>
        internal static void EnsureEntrySafePoint(Player self, HealthConfig cfg)
        {
            if (self == null || self.room == null || self.bodyChunks == null || self.bodyChunks.Length < 2) return;
            if (self.bodyChunks[0] == null || self.bodyChunks[1] == null) return;
            SafeGroundState state = GetOrCreateSafeState(self);
            if (ReferenceEquals(state.Room, self.room)) return;
            state.Room = self.room;
            state.Valid = false;
            state.Tier = 0;
            state.HasGround = false;
            state.Chunk0 = Vector2.zero;
            state.Chunk1 = Vector2.zero;
            state.BeamCenter = Vector2.zero;
            state.BeamOffset0 = Vector2.zero;
            state.BeamOffset1 = Vector2.zero;
            if (cfg == null || !cfg.PitRescueEntryFallbackEnabled) return;
            RecordEntrySafePoint(self, cfg, state);
        }

        private static bool RecordEntrySafePoint(Player self, HealthConfig cfg, SafeGroundState state)
        {
            if (cfg == null || !cfg.PitRescueEntryFallbackEnabled) return false;
            if (self == null || self.room == null || self.dead || !self.Consious) return false;
            if (self.bodyChunks == null || self.bodyChunks.Length < 2 || self.bodyChunks[0] == null
                || self.bodyChunks[1] == null) return false;
            if (!IsSafeEntryTile(self.room, self.bodyChunks[0].pos)
                || !IsSafeEntryTile(self.room, self.bodyChunks[1].pos)) return false;
            state.Chunk0 = self.bodyChunks[0].pos;
            state.Chunk1 = self.bodyChunks[1].pos;
            state.Tier = 3;
            state.Valid = true;
            state.HasGround = false;
            return true;
        }

        private static bool IsSubmergedForBeam(Player self)
        {
            if (self == null || self.bodyChunks == null || self.bodyChunks.Length < 2) return true;
            if (self.bodyChunks[0] == null || self.bodyChunks[1] == null) return true;
            return self.bodyChunks[0].submersion > 0.01f || self.bodyChunks[1].submersion > 0.01f;
        }

        private static Room.Tile SafeRoomTile(Room room, IntVector2 pos)
        {
            if (room == null) return null;
            if (pos.x < 0 || pos.x >= room.TileWidth || pos.y < 0 || pos.y >= room.TileHeight) return null;
            return room.GetTile(pos);
        }

        private static bool TryGetBeamTile(Player self, out IntVector2 tile)
        {
            tile = default(IntVector2);
            Room room = self != null ? self.room : null;
            if (room == null || self.bodyChunks == null || self.bodyChunks.Length < 2) return false;
            BodyChunk c0 = self.bodyChunks[0];
            BodyChunk c1 = self.bodyChunks[1];
            if (c0 == null || c1 == null) return false;
            IntVector2 t0 = room.GetTilePosition(c0.pos);
            IntVector2 t1 = room.GetTilePosition(c1.pos);
            // StandOnBeam anchors the feet to a horizontal beam tile; ClimbOnBeam keeps the main
            // chunk on a vertical beam; HangFromBeam keeps the main chunk on a horizontal beam.
            if (self.animation == Player.AnimationIndex.StandOnBeam)
            {
                Room.Tile foot = SafeRoomTile(room, t1);
                if (foot != null && foot.horizontalBeam)
                {
                    tile = t1;
                    return true;
                }
            }
            Room.Tile main = SafeRoomTile(room, t0);
            if (main != null && main.verticalBeam)
            {
                tile = t0;
                return true;
            }
            if (main != null && main.horizontalBeam)
            {
                tile = t0;
                return true;
            }
            Room.Tile feet = SafeRoomTile(room, t1);
            if (feet != null && feet.verticalBeam)
            {
                tile = t1;
                return true;
            }
            if (feet != null && feet.horizontalBeam)
            {
                tile = t1;
                return true;
            }
            IntVector2 below = t1 + new IntVector2(0, -1);
            Room.Tile under = SafeRoomTile(room, below);
            if (under != null && under.verticalBeam)
            {
                tile = below;
                return true;
            }
            return false;
        }

        /// <summary>
        /// release/release: called after Player.Update every tick. Records tier 1 (stable solid
        /// ground with PitRescueEdgeInsetPx of solid floor on both sides, no water/WormGrass) and
        /// tier 2 (stable ClimbingOnBeam pose anchored to the pole/beam tile centre). The tier-3
        /// entry point is kept until a higher tier is recorded. Tier 2 replaces the target only
        /// when the room has no ground point yet, or when the ground point is farther than
        /// PitRescueBeamGroundMaxDistancePx (so a long hanging room never recalls to a distant
        /// ledge).
        /// </summary>
        internal static void UpdateSafeGround(Player self, HealthConfig cfg)
        {
            if (self == null || self.room == null || self.bodyChunks == null || self.bodyChunks.Length < 2) return;
            if (self.bodyChunks[0] == null || self.bodyChunks[1] == null) return;
            EnsureEntrySafePoint(self, cfg);
            SafeGroundState state = GetOrCreateSafeState(self);
            if (cfg == null || !cfg.Enabled || self.dead || !self.Consious) return;
            if (self.stun >= 10 || self.slowMovementStun > 0) return;

            Room room = self.room;
            BodyChunk c0 = self.bodyChunks[0];
            BodyChunk c1 = self.bodyChunks[1];

            // --- tier 1: stable solid ground with both side samples on solid, non-water, non-grass floor.
            if (!(c1.ContactPoint.y >= 0 && !self.IsTileSolid(1, 0, -1))
                && Mathf.Abs(c1.vel.x) <= 4f && Mathf.Abs(c1.vel.y) <= 2f)
            {
                Room.Tile feetTile = room.GetTile(c1.pos);
                if (feetTile != null && !feetTile.AnyWater && !feetTile.wormGrass
                    && !feetTile.verticalBeam && !feetTile.horizontalBeam)
                {
                    float inset = Mathf.Max(0f, cfg.PitRescueEdgeInsetPx);
                    if (HasSafeFloor(room, c1.pos, 0f) && HasSafeFloor(room, c1.pos, inset)
                        && HasSafeFloor(room, c1.pos, -inset))
                    {
                        state.Chunk0 = c0.pos;
                        state.Chunk1 = c1.pos;
                        state.Tier = 1;
                        state.HasGround = true;
                        state.Valid = true;
                    }
                }
            }

            // --- tier 2: stable pole / beam pose (ClimbingOnBeam, not submerged, not grabbed).
            if (!cfg.PitRescueBeamEnabled || self.bodyMode != Player.BodyModeIndex.ClimbingOnBeam) return;
            if (self.animation != Player.AnimationIndex.StandOnBeam
                && self.animation != Player.AnimationIndex.HangFromBeam
                && self.animation != Player.AnimationIndex.ClimbOnBeam
                && self.animation != Player.AnimationIndex.BeamTip) return;
            if (IsSubmergedForBeam(self)) return;
            if (self.grabbedBy != null && self.grabbedBy.Count > 0) return;
            if (GameHooks.HasTentacleHold(self, RWConfig.Current.AntiHazard)) return;
            if (Mathf.Abs(c0.vel.x) > 4f || Mathf.Abs(c0.vel.y) > 4f
                || Mathf.Abs(c1.vel.x) > 4f || Mathf.Abs(c1.vel.y) > 4f) return;

            IntVector2 beamTile;
            if (!TryGetBeamTile(self, out beamTile)) return;
            Room.Tile beamRoomTile = SafeRoomTile(room, beamTile);
            if (beamRoomTile == null || beamRoomTile.AnyWater || beamRoomTile.wormGrass) return;
            if (state.HasGround && state.Tier == 1
                && Vector2.Distance(self.mainBodyChunk.pos, state.Chunk0)
                    <= Mathf.Max(0f, cfg.PitRescueBeamGroundMaxDistancePx)) return;

            Vector2 center = room.MiddleOfTile(beamTile);
            state.BeamCenter = center;
            state.BeamOffset0 = c0.pos - center;
            state.BeamOffset1 = c1.pos - center;
            state.Chunk0 = center + state.BeamOffset0;
            state.Chunk1 = center + state.BeamOffset1;
            state.BeamBodyMode = self.bodyMode;
            state.BeamAnimation = self.animation;
            state.Tier = 2;
            state.Valid = true;
        }

        /// <summary>
        /// release/release: runs as an On.Creature.Update prefix for the local player, i.e. before the
        /// vanilla out-of-room branch (Creature.decompiled.cs:600-622, death at
        /// bodyChunks[0].pos.y &lt; -500 for the default Player chunk guard). The rescue fires
        /// PitRescueTriggerMarginPx above that line, so the vanilla Die/Destroy path is never
        /// entered. If rescue is off, the player is on the last pip, or no safe point exists,
        /// this returns false and vanilla death runs unchanged.
        /// </summary>
        internal static bool TryPitRescue(Player self)
        {
            HealthConfig cfg = RWConfig.Current.Health;
            if (self == null || self.room == null || self.bodyChunks == null || self.bodyChunks.Length < 2) return false;
            if (self.bodyChunks[0] == null || self.bodyChunks[1] == null) return false;
            // Make sure a room entered without UpdateSafeGround yet still has the tier-3 fallback.
            EnsureEntrySafePoint(self, cfg);
            // release: when the universal lethal buffer is on, a valid in-room return point still
            // rescues the player even if the older standalone pitRescue switch is off, so the
            // "abyss without a legal return point" blacklist stays strictly limited to no-return
            // falls. With both switches off the old behaviour is unchanged.
            if (!cfg.Enabled || self.dead) return false;
            if (!cfg.PitRescueEnabled && !cfg.UniversalLethalBufferEnabled) return false;
            PlayerArsenal arsenal = GetOrCreate(self);
            if (arsenal == null || arsenal.Health <= 0f) return false;

            BodyChunk c0 = self.bodyChunks[0];
            float deathY = 0f - c0.restrictInRoomRange + 1f;
            if (c0.restrictInRoomRange == c0.defaultRestrictInRoomRange)
            {
                deathY = Mathf.Max(deathY, -500f);
            }
            float triggerY = deathY + Mathf.Max(1f, cfg.PitRescueTriggerMarginPx);
            if (c0.pos.y >= triggerY) return false;

            // Creature.Update only kills below the room when there is no water safety net.
            Room room = self.room;
            if (room.water && !room.waterInverted && room.defaultWaterLevel >= -10) return false;

            float now = Time.unscaledTime;
            // release: while the 1.25s lethal-buffer invulnerability is still running, a fall into
            // the pit is absorbed by the same window. No additional pip is charged, and the
            // rescue still needs a legal tier-1/2/3 return point. This is what keeps a buffered
            // player (possibly down to one pip) from being Destroy()ed by Creature.Update.
            bool invulnAbsorb = now < arsenal.InvulnerableUntil;
            int pips = PipCount(arsenal, cfg);
            if (invulnAbsorb)
            {
                if (pips < 1) return false;
            }
            else if (pips < Mathf.Max(1, cfg.PitRescueMinPips))
            {
                return false;
            }

            SafeGroundState safe;
            if (!SafeGrounds.TryGetValue(self, out safe) || safe == null || !safe.Valid
                || !ReferenceEquals(safe.Room, self.room)) return false;

            float fallY = c0.pos.y;
            if (!invulnAbsorb) SpendPip(arsenal, cfg);
            arsenal.InvulnerableUntil = Mathf.Max(arsenal.InvulnerableUntil, now + cfg.PitRescueInvulnerableSeconds);

            bool beamTarget = safe.Tier == 2;
            Vector2[] target = new Vector2[2];
            if (beamTarget)
            {
                target[0] = safe.BeamCenter + safe.BeamOffset0;
                target[1] = safe.BeamCenter + safe.BeamOffset1;
                try
                {
                    self.bodyMode = safe.BeamBodyMode;
                    self.animation = safe.BeamAnimation;
                }
                catch (Exception ex)
                {
                    RWProtoPlugin.LogErrorOnce("pit-rescue-beam-state", ex);
                }
            }
            else
            {
                target[0] = safe.Chunk0;
                target[1] = safe.Chunk1;
            }
            for (int i = 0; i < 2; i++)
            {
                BodyChunk chunk = self.bodyChunks[i];
                chunk.pos = target[i];
                chunk.lastPos = target[i];
                chunk.lastLastPos = target[i];
                chunk.vel = Vector2.zero;
            }
            self.standing = false;
            ClearSurvivalStates(self);
            try
            {
                room.PlaySound(SoundID.Slugcat_Regain_Footing, self.mainBodyChunk, false,
                    Mathf.Clamp01(cfg.InterruptSoundVolume), 1f);
            }
            catch (Exception ex)
            {
                RWProtoPlugin.LogErrorOnce("pit-rescue-sound", ex);
            }
            HudPanel.Toast(ModText.ForOnGui(invulnAbsorb ? "toast.pit_rescue" : "toast.pit_rescue_pip"),
                RWConfig.Current.Hud.WarningColor, 1.5f);
            LogHealth(invulnAbsorb ? "invuln_absorb" : "pit_rescue", self, arsenal, cfg, "abyss",
                " reason=abyss tier=" + safe.Tier
                + " fallY=" + fallY.ToString("0.0", CultureInfo.InvariantCulture)
                + " safeX=" + target[1].x.ToString("0.0", CultureInfo.InvariantCulture)
                + " safeY=" + target[1].y.ToString("0.0", CultureInfo.InvariantCulture)
                + " pipsLeft=" + PipCount(arsenal, cfg));
            return true;
        }

        // ------------------------------------------------------------------ damage / death buffer

        // release: how long after the last ExplosiveSpear violence the player is still considered to be
        // inside the same spear fuse. Decompiled fuse max is 99 ticks (~2.48s) plus the 5-tick
        // Explosion area damage; the 3.0s window matches the default explosiveSpearInvulnSeconds.
        private const float ExplosiveSpearContextWindowSeconds = 3.0f;

        private static bool IsExplosiveSpearSource(string sourceType)
        {
            return string.Equals(sourceType, "ExplosiveSpear", StringComparison.Ordinal);
        }

        /// <summary>
        /// release: an active Explosion in the player's room whose sourceObject is an ExplosiveSpear.
        /// The area Explosion calls Violence with a null source, so the source type alone cannot
        /// identify it; the live Explosion object (public sourceObject/rad/pos) can.
        /// </summary>
        private static bool HasActiveExplosiveSpearExplosion(Player self)
        {
            if (self == null || self.room == null || self.mainBodyChunk == null) return false;
            Room room = self.room;
            if (room.updateList == null) return false;
            Vector2 point = self.mainBodyChunk.pos;
            for (int i = 0; i < room.updateList.Count; i++)
            {
                Explosion explosion = room.updateList[i] as Explosion;
                if (explosion == null || explosion.room != room || !(explosion.sourceObject is ExplosiveSpear)) continue;
                float reach = Mathf.Max(0f, explosion.rad) * 1.25f + 20f;
                if (Vector2.Distance(point, explosion.pos) <= reach) return true;
            }
            return false;
        }

        private static bool IsExplosiveSpearContext(Player self, PlayerArsenal arsenal)
        {
            if (self == null) return false;
            if (arsenal != null
                && Time.unscaledTime - arsenal.LastExplosiveSpearTime <= ExplosiveSpearContextWindowSeconds)
            {
                return true;
            }
            return HasActiveExplosiveSpearExplosion(self);
        }

        private static float BufferInvulnerabilitySeconds(HealthConfig cfg, Player self, PlayerArsenal arsenal)
        {
            if (cfg == null) return 0f;
            float seconds = cfg.InvulnerableSeconds;
            if (IsExplosiveSpearContext(self, arsenal))
            {
                seconds = Mathf.Max(seconds, cfg.ExplosiveSpearInvulnSeconds);
            }
            return seconds;
        }

        internal static bool HandlePlayerViolence(Player self, BodyChunk source, Vector2? directionAndMomentum,
            Creature.DamageType type, float damage)
        {
            HealthConfig cfg = RWConfig.Current.Health;
            if (!cfg.Enabled || self == null || self.dead) return false;
            PlayerArsenal arsenal = GetOrCreate(self);
            if (arsenal == null) return false;
            float now = Time.unscaledTime;
            Vector2 incoming = Vector2.zero;
            if (directionAndMomentum.HasValue) incoming = directionAndMomentum.Value;
            if (incoming.sqrMagnitude < 0.0001f && source != null)
            {
                incoming = self.mainBodyChunk.pos - source.pos;
            }
            // directionAndMomentum is the game's knockback vector (attacker -> victim), so it
            // already points away from the attacker. release negated it in ApplyInterruptPush,
            // which pushed the player back into the grabber.
            if (incoming.sqrMagnitude > 0.0001f)
            {
                arsenal.LastViolenceDirection = incoming.normalized;
            }
            arsenal.LastViolenceTime = now;
            string sourceType = source != null && source.owner != null ? source.owner.GetType().Name : "none";
            string cause = type.ToString() + "/" + sourceType + "/" + damage.ToString("0.00", CultureInfo.InvariantCulture);
            arsenal.LastViolenceCause = cause;
            arsenal.LastViolenceSourceType = sourceType;
            // release: the stab / mini-pop / direct 4.2 blast carry source type ExplosiveSpear; the
            // area Explosion passes source=null ("none") and is identified by the live Explosion.
            if (IsExplosiveSpearSource(sourceType)
                || (string.Equals(sourceType, "none", StringComparison.Ordinal)
                    && HasActiveExplosiveSpearExplosion(self)))
            {
                arsenal.LastExplosiveSpearTime = now;
            }
            // release: remember the actual attacker so the universal lethal buffer can stun it even
            // when it is no longer grasping the player.
            if (source != null && source.owner is Creature attacker && !(attacker is Player))
            {
                PlayerCombat.SetLastAttacker(self, attacker);
            }

            bool absorbed = now < arsenal.InvulnerableUntil;
            int released = 0;
            if (absorbed)
            {
                PlayerCombatRuntime combat = PlayerCombat.GetOrCreate(self);
                bool vulture = (source != null && IsVultureCreature(source.owner as Creature))
                    || IsRecentVultureAttacker(self, arsenal, combat, cfg);
                int grabStunTicks = VultureBufferRules.StunTicks(vulture, cfg.GrabberStunTicks,
                    cfg.VultureBufferStunTicks);
                // Push first: ApplyInterruptPush aims away from the current grabber, which is
                // already gone after ReleaseAllGrabbers clears player.grabbedBy.
                ApplyInterruptPush(self, arsenal, cfg, vulture);
                // release: release grasps before stunning the attacker. Vulture.Stun (Miros)
                // silently drops grasps itself, and during the window a vulture bite otherwise
                // kept refreshing the player's stun without ever being interrupted.
                if (cfg.ReleaseGraspsOnBuffer) released = ReleaseAllGrabbers(self, grabStunTicks);
                float absorbRemaining = Mathf.Max(0f, arsenal.InvulnerableUntil - now);
                if (vulture)
                {
                    StunLastAttacker(self, combat, grabStunTicks);
                    PlayerCombat.ArmVultureWard(self,
                        Mathf.Max(cfg.VultureBufferStunTicks / 40f, absorbRemaining));
                }
                ClearDangerGrasp(self);
                // release: invulnerability absorption also frees a King Vulture tusk impale.
                GameHooks.ReleaseKingTuskImpales(self, cfg.GrabberStunTicks,
                    Mathf.Max(cfg.InvulnerableSeconds, absorbRemaining), "invuln");
            }
            LogHealth("violence", self, arsenal, cfg, cause,
                " absorbed=" + (absorbed ? "true" : "false") + " released=" + released);
            return absorbed;
        }

        /// <summary>
        /// release: marks the start of a vanilla Player.TerrainImpact call. The marker is only used
        /// by On.Player.Die while that call is on the stack; it does not predict the lethal branch.
        /// </summary>
        internal static void BeginFallImpactContext(Player self, float speed, IntVector2 direction, bool firstContact)
        {
            if (self == null) return;
            FallImpactContexts[self] = new FallImpactContext
            {
                Speed = speed,
                Direction = direction,
                FirstContact = firstContact
            };
        }

        internal static void EndFallImpactContext(Player self)
        {
            if (self == null) return;
            FallImpactContexts.Remove(self);
        }

        internal static bool IsFallImpactContext(Player self)
        {
            if (self == null) return false;
            FallImpactContext context;
            if (!FallImpactContexts.TryGetValue(self, out context) || context == null) return false;
            return context.FirstContact && context.Direction.y < 0;
        }

        /// <summary>
        /// release: called from On.Player.Die. When vanilla TerrainImpact is about to kill the
        /// player with at least two pips left, spend one pip, stun 28 ticks, refresh the 1.25s
        /// invulnerability window and cancel Die(). With the last pip (or health disabled) the
        /// original death runs unchanged.
        /// </summary>
        internal static bool TryBufferFallImpact(Player self)
        {
            if (self == null) return false;
            FallImpactContext context;
            if (!FallImpactContexts.TryGetValue(self, out context) || context == null) return false;
            if (!context.FirstContact || context.Direction.y >= 0) return false;
            HealthConfig cfg = RWConfig.Current != null ? RWConfig.Current.Health : null;
            if (cfg == null || !cfg.Enabled || !cfg.FallImpactEnabled || self.dead || self.room == null)
            {
                return false;
            }
            PlayerArsenal arsenal = GetOrCreate(self);
            if (arsenal == null || arsenal.Health <= 0f) return false;
            if (PipCount(arsenal, cfg) < 2) return false;
            float now = Time.unscaledTime;
            SpendPip(arsenal, cfg);
            arsenal.InvulnerableUntil = Mathf.Max(arsenal.InvulnerableUntil, now + cfg.InvulnerableSeconds);
            if (cfg.FallImpactStunTicks > 0)
            {
                try
                {
                    self.Stun(cfg.FallImpactStunTicks);
                }
                catch (Exception ex)
                {
                    RWProtoPlugin.LogErrorOnce("health-fall-stun", ex);
                }
            }
            HudPanel.Toast(ModText.ForOnGui("toast.fall_impact"), RWConfig.Current.Hud.WarningColor, 1.5f);
            LogHealth("fall_impact_buffer", self, arsenal, cfg, "fall_impact",
                " speed=" + context.Speed.ToString("0.0", CultureInfo.InvariantCulture)
                + " stun=" + cfg.FallImpactStunTicks + "t");
            FallImpactContexts.Remove(self);
            return true;
        }

        internal static bool TryInterceptDeath(Player self, out string reason)
        {
            reason = "disabled";
            HealthConfig cfg = RWConfig.Current.Health;
            if (!cfg.Enabled || self == null || self.room == null || self.dead)
            {
                reason = "guard";
                return false;
            }
            PlayerArsenal arsenal = GetOrCreate(self);
            if (arsenal == null || arsenal.Health <= 0f)
            {
                reason = "no-health";
                return false;
            }
            float now = Time.unscaledTime;
            bool freshViolence = now - arsenal.LastViolenceTime <= Mathf.Max(0.05f, cfg.ViolenceWindowSeconds);
            // release: a lizard can carry a grabbed player into its den; that death arrives without
            // a fresh Creature.Violence event, so being held by a creature also qualifies.
            bool held = HasCreatureGrabber(self);
            bool heldBypass = cfg.HeldGrabBypassWindow && held && !freshViolence;
            if (!freshViolence && !heldBypass)
            {
                reason = held ? "held-window-bypass-off" : "no-fresh-violence";
                return false;
            }
            if (self.bodyChunks == null || self.bodyChunks.Length < 2)
            {
                reason = "no-chunks";
                return false;
            }
            // Falling out of the room (abyss) is never covered by the buffer.
            if (self.bodyChunks[1].pos.y < 0f || self.bodyChunks[0].pos.y < 0f)
            {
                reason = "abyss";
                return false;
            }

            // release: a stab/explosion from an ExplosiveSpear covers the whole fuse with the longer
            // explosiveSpearInvulnSeconds window; every other source keeps invulnerableSeconds.
            float invulnSeconds = BufferInvulnerabilitySeconds(cfg, self, arsenal);
            SpendPip(arsenal, cfg);
            arsenal.InvulnerableUntil = Mathf.Max(arsenal.InvulnerableUntil, now + invulnSeconds);
            string heldBy = DescribeGrabbers(self);
            bool vulture = IsVultureCreature(PrimaryGrabber(self));
            int grabStunTicks = VultureBufferRules.StunTicks(vulture, cfg.GrabberStunTicks,
                cfg.VultureBufferStunTicks);
            // Push first while the grabber is still reachable, then break every grasp so the
            // lizard cannot keep carrying the player into its den. release: release BEFORE the
            // attacker stun, because Vulture.Stun (Miros) drops the grasps itself and would
            // make the release log report 0.
            ApplyInterruptPush(self, arsenal, cfg, vulture);
            int released = cfg.ReleaseGraspsOnBuffer ? ReleaseAllGrabbers(self, grabStunTicks) : 0;
            if (vulture)
            {
                PlayerCombatRuntime vultureCombat = PlayerCombat.GetOrCreate(self);
                StunLastAttacker(self, vultureCombat, grabStunTicks);
                PlayerCombat.ArmVultureWard(self, Mathf.Max(invulnSeconds, grabStunTicks / 40f));
            }
            ClearDangerGrasp(self);
            // release: a King Vulture tusk impale is not a Creature.Grasp; detach it as part of
            // the same buffered death so a dead/stunned vulture cannot keep the player pinned.
            GameHooks.ReleaseKingTuskImpales(self, cfg.GrabberStunTicks, invulnSeconds, "lethal_buffer");
            ClearSurvivalStates(self);
            try
            {
                if (self.room != null)
                {
                    self.room.PlaySound(SoundID.Slugcat_Regain_Footing, self.mainBodyChunk, false,
                        Mathf.Clamp01(cfg.InterruptSoundVolume), 1f);
                }
            }
            catch (Exception ex)
            {
                RWProtoPlugin.LogErrorOnce("health-sound", ex);
            }
            HudPanel.Toast(ModText.ForOnGuiFormat("toast.hit_survived",
                Mathf.RoundToInt(arsenal.Health), Mathf.RoundToInt(cfg.MaxHealth)),
                RWConfig.Current.Hud.WarningColor, 1.5f);
            LogHealth("buffer", self, arsenal, cfg, arsenal.LastViolenceCause,
                " released=" + released + " stun=" + cfg.GrabberStunTicks + "t heldBypass="
                + (heldBypass ? "true" : "false") + " invulnSet="
                + invulnSeconds.ToString("0.00", CultureInfo.InvariantCulture) + "s", heldBy);
            reason = "intercepted";
            return true;
        }

        // ------------------------------------------------------------------ release universal lethal buffer / anti-den-drag

        internal static bool HasUsablePitReturnPoint(Player self)
        {
            if (self == null || self.room == null) return false;
            SafeGroundState safe;
            return SafeGrounds.TryGetValue(self, out safe) && safe != null && safe.Valid
                && ReferenceEquals(safe.Room, self.room);
        }

        private static bool IsStoryScriptedDeath(Player self)
        {
            if (self == null) return false;
            if (self.inVoidSea || self.timeInVoidSeaRoom > 0) return true;
            Room room = self.room;
            if (room == null) return false;
            try
            {
                if (room.roomSettings != null
                    && room.roomSettings.GetEffectAmount(RoomSettings.RoomEffect.Type.VoidSea) > 0f)
                {
                    return true;
                }
            }
            catch (Exception ex)
            {
                RWProtoPlugin.LogErrorOnce("universal-voidsea-effect", ex);
            }
            try
            {
                RoomCamera camera = GameHooks.FindCamera(self);
                if (camera != null && (camera.voidSeaMode
                    || (camera.InCutscene && camera.cutsceneType == RoomCamera.CameraCutsceneType.VoidSea)))
                {
                    return true;
                }
            }
            catch (Exception ex)
            {
                RWProtoPlugin.LogErrorOnce("universal-voidsea-camera", ex);
            }
            string name = room.abstractRoom != null ? room.abstractRoom.name : null;
            if (string.IsNullOrEmpty(name)) return false;
            switch (name)
            {
                case "SB_L01":
                case "SS_AI":
                case "SL_AI":
                case "DM_AI":
                case "CL_AI":
                case "RM_AI":
                case "HR_AI":
                case "Multi_SL_AI":
                    return true;
            }
            return false;
        }

        private static bool IsDrowningDeath(Player self)
        {
            if (self == null) return false;
            if (self.drown >= 1f) return true;
            return self.airInLungs <= 0f && self.mainBodyChunk != null
                && self.mainBodyChunk.submersion > 0.5f;
        }

        /// <summary>
        /// release: explicit exclusions for the universal lethal buffer. Vanilla rain death is
        /// Creature.rainDeath &gt; 1 (RoomRain.ThrowAroundObjects, RoomRain.decompiled.cs:523-527);
        /// last-pip deaths are never buffered; void sea / AI story rooms must be allowed to
        /// script their ending; an abyss death below y=-500 without a recorded in-room safe
        /// point has no legal return target and is allowed to resolve normally.
        /// </summary>
        internal static bool IsUniversalLethalBlacklisted(Player self, out string reason)
        {
            reason = null;
            HealthConfig cfg = RWConfig.Current.Health;
            if (self == null) { reason = "guard"; return true; }
            if (cfg == null || !cfg.Enabled) { reason = "disabled"; return true; }
            PlayerArsenal arsenal = GetOrCreate(self);
            if (arsenal == null) { reason = "no-health"; return true; }
            if (PipCount(arsenal, cfg) <= 1) { reason = "last-pip"; return true; }
            if (self.rainDeath > 1f) { reason = "rain"; return true; }
            if (IsStoryScriptedDeath(self)) { reason = "story"; return true; }
            if (IsAbyssDeathPosition(self))
            {
                reason = HasUsablePitReturnPoint(self) ? "abyss" : "abyss-no-return";
                return true;
            }
            return false;
        }

        // ------------------------------------------------------------------ release invulnerability / pyro guards

        /// <summary>
        /// The exact out-of-room death line used by vanilla Creature.Update (Creature.cs:600-604):
        /// 1 - restrictInRoomRange, clamped to -500 for the default Player chunk range.
        /// </summary>
        internal static bool IsAbyssDeathPosition(Player self)
        {
            if (self == null || self.bodyChunks == null || self.bodyChunks.Length < 1) return false;
            BodyChunk c0 = self.bodyChunks[0];
            if (c0 == null) return false;
            float deathY = 1f - c0.restrictInRoomRange;
            if (c0.restrictInRoomRange == c0.defaultRestrictInRoomRange)
            {
                deathY = Mathf.Max(deathY, -500f);
            }
            return c0.pos.y < deathY;
        }

        private static bool IsArtificerWaterOverheat(Player self)
        {
            if (self == null) return false;
            try
            {
                if (self.SlugCatClass != MoreSlugcatsEnums.SlugcatStatsName.Artificer) return false;
            }
            catch
            {
                return false;
            }
            return self.airInLungs <= 0.65f && self.mainBodyChunk != null
                && self.mainBodyChunk.submersion > 0.5f;
        }

        /// <summary>
        /// release: clear the states that immediately re-trigger a lethal call on the next tick.
        /// Player.LungUpdate:6187-6195 drains airInLungs and raises drown by 1/120 per tick, and
        /// the Artificer branch at 6142-6165 explodes at airInLungs <= 0.65; pyroJumpCounter is
        /// incremented in ClassMechanicsArtificer (2996-3228) and re-arms PyroDeath. Clearing all
        /// of them here is what makes a buffered drown/pyro hit actually survive the next frame.
        /// </summary>
        internal static void ClearSurvivalStates(Player self)
        {
            if (self == null) return;
            try
            {
                if (self.dead && CreatureDeadSetter != null)
                {
                    CreatureDeadSetter.Invoke(self, new object[] { false });
                }
                self.airInLungs = 1f;
                self.drown = 0f;
                self.aerobicLevel = 0f;
                self.lungsExhausted = false;
                self.exhausted = false;
                if (self.SlugCatClass == MoreSlugcatsEnums.SlugcatStatsName.Artificer)
                {
                    self.pyroJumpCounter = 0;
                    self.pyroJumpCooldown = 0f;
                    self.pyroParryCooldown = 0f;
                    self.pyroJumpped = false;
                }
            }
            catch (Exception ex)
            {
                RWProtoPlugin.LogErrorOnce("health-clear-states", ex);
            }
        }

        /// <summary>
        /// release: the slim blacklist for the invulnerability window. Unlike the universal buffer
        /// blacklist this does NOT include last-pip: a player buffered down to the final pip must
        /// not be killed by a second lethal call before invulnerableSeconds expires. Rain, void
        /// sea / story rooms and an abyss fall with no recorded return point are still allowed to
        /// resolve normally.
        /// </summary>
        private static bool IsUninterceptableDuringInvuln(Player self, out string reason)
        {
            reason = null;
            HealthConfig cfg = RWConfig.Current.Health;
            if (self == null) { reason = "guard"; return true; }
            if (cfg == null || !cfg.Enabled) { reason = "disabled"; return true; }
            if (self.rainDeath > 1f) { reason = "rain"; return true; }
            if (IsStoryScriptedDeath(self)) { reason = "story"; return true; }
            if (IsAbyssDeathPosition(self) && !HasUsablePitReturnPoint(self))
            {
                reason = "abyss-no-return";
                return true;
            }
            return false;
        }

        /// <summary>
        /// release: first line of defence for On.Player.Die / On.Centipede.Shock / On.Player.PyroDeath.
        /// While the health invulnerability timer is running, a lethal call is absorbed with no HP
        /// or pip loss and the drowning / suffocation / overheat state is cleared. Return true means
        /// the caller must skip the vanilla lethal call entirely.
        /// </summary>
        internal static bool TryAbsorbLethalDuringInvuln(Player self, string context)
        {
            HealthConfig cfg = RWConfig.Current.Health;
            if (self == null || cfg == null || !cfg.Enabled) return false;
            PlayerArsenal arsenal;
            if (!Arsenals.TryGetValue(self, out arsenal) || arsenal == null) return false;
            if (arsenal.Health <= 0f) return false;
            float now = Time.unscaledTime;
            if (now >= arsenal.InvulnerableUntil) return false;
            string blacklist;
            if (IsUninterceptableDuringInvuln(self, out blacklist)) return false;

            // A fall during the window is handled by the tiered safe point (no extra pip).
            if (IsAbyssDeathPosition(self) && HasUsablePitReturnPoint(self))
            {
                try
                {
                    if (TryPitRescue(self)) return true;
                }
                catch (Exception ex)
                {
                    RWProtoPlugin.LogErrorOnce("invuln-abyss-rescue", ex);
                }
            }

            ClearSurvivalStates(self);
            // release: inside the invulnerability window do not let a tusk keep the player pinned.
            // Release both Creature.Grasp hazards and any King Vulture impale, stun the vulture,
            // and keep the tusk ward at least through health.invulnerableSeconds.
            float invulnRemaining = Mathf.Max(0f, arsenal.InvulnerableUntil - now);
            PlayerCombatRuntime state = PlayerCombat.GetOrCreate(self);
            bool vulture = IsVultureCreature(PrimaryGrabber(self))
                || IsRecentVultureAttacker(self, arsenal, state, cfg);
            int grabStunTicks = VultureBufferRules.StunTicks(vulture, cfg.GrabberStunTicks,
                cfg.VultureBufferStunTicks);
            if (vulture)
            {
                // A vulture bite during the window must not refresh the player's stun forever:
                // release first, then stun the attacker for the vulture floor and re-arm the
                // re-grab ward for the remainder of the window.
                ApplyInterruptPush(self, arsenal, cfg, true);
            }
            ReleaseAllGrabbers(self, grabStunTicks);
            if (vulture)
            {
                StunLastAttacker(self, state, grabStunTicks);
                PlayerCombat.ArmVultureWard(self,
                    Mathf.Max(cfg.VultureBufferStunTicks / 40f, invulnRemaining));
            }
            ClearDangerGrasp(self);
            GameHooks.ReleaseKingTuskImpales(self, cfg.GrabberStunTicks,
                Mathf.Max(cfg.InvulnerableSeconds, invulnRemaining), "invuln");
            if (IsAbyssDeathPosition(self) && HasUsablePitReturnPoint(self))
            {
                try
                {
                    if (TryPitRescue(self)) return true;
                }
                catch (Exception ex)
                {
                    RWProtoPlugin.LogErrorOnce("invuln-abyss-rescue", ex);
                }
            }
            if (state != null && now - state.LastInvulnAbsorbLogTime >= 0.25f)
            {
                state.LastInvulnAbsorbLogTime = now;
                LogHealth("invuln_absorb", self, arsenal, cfg,
                    string.IsNullOrEmpty(context) ? "lethal" : context,
                    " blocked=true pipsLeft=" + PipCount(arsenal, cfg));
            }
            return true;
        }

        internal static void BeginPyroDeathContext(Player self)
        {
            PlayerCombatRuntime state = PlayerCombat.GetOrCreate(self);
            if (state != null) state.PyroDeathContextDepth++;
        }

        internal static void EndPyroDeathContext(Player self)
        {
            PlayerCombatRuntime state;
            if (!PlayerCombat.TryGet(self, out state) || state == null) return;
            if (state.PyroDeathContextDepth > 0) state.PyroDeathContextDepth--;
        }

        internal static bool IsPyroDeathContext(Player self)
        {
            PlayerCombatRuntime state;
            return PlayerCombat.TryGet(self, out state) && state != null && state.PyroDeathContextDepth > 0;
        }

        /// <summary>
        /// release: Player.PyroDeath (Player.cs:3317-3351) runs an explosion then Die(). Artificer's
        /// overload is self-inflicted, so with at least two pips the whole vanilla method is skipped:
        /// spend one pip, clear pyroJumpCounter / water-overheat state, release grasps, refresh the
        /// 1.25s window. With the final pip (or a blacklisted death) vanilla PyroDeath runs unchanged.
        /// </summary>
        internal static bool TryBufferPyroDeath(Player self)
        {
            HealthConfig cfg = RWConfig.Current.Health;
            if (self == null || self.room == null || self.dead) return false;
            if (cfg == null || !cfg.Enabled || !cfg.UniversalLethalBufferEnabled) return false;
            PlayerArsenal arsenal = GetOrCreate(self);
            if (arsenal == null || arsenal.Health <= 0f) return false;
            if (PipCount(arsenal, cfg) < 2) return false;
            string blacklist;
            if (IsUniversalLethalBlacklisted(self, out blacklist)) return false;

            float now = Time.unscaledTime;
            SpendPip(arsenal, cfg);
            arsenal.InvulnerableUntil = Mathf.Max(arsenal.InvulnerableUntil, now + cfg.InvulnerableSeconds);
            PlayerCombatRuntime combat = PlayerCombat.GetOrCreate(self);
            PlayerCombat.ArmShockWard(self, cfg.InvulnerableSeconds);
            PlayerCombat.ArmBiteWard(self, cfg.InvulnerableSeconds);
            int stunTicks = Mathf.Max(0, cfg.UniversalLethalBufferStunTicks);
            bool vulture = IsVultureCreature(PrimaryGrabber(self))
                || IsRecentVultureAttacker(self, arsenal, combat, cfg);
            stunTicks = VultureBufferRules.StunTicks(vulture, stunTicks, cfg.VultureBufferStunTicks);
            ApplyInterruptPush(self, arsenal, cfg, vulture);
            // release: release every grasp before the attacker stun; a Miros Vulture's Stun
            // override silently drops grasps and would make the log report released=0.
            int released = ReleaseAllGrabbers(self, stunTicks);
            int stunned = StunLastAttacker(self, combat, stunTicks);
            if (vulture)
            {
                PlayerCombat.ArmVultureWard(self,
                    Mathf.Max(cfg.InvulnerableSeconds, stunTicks / 40f));
            }
            ClearDangerGrasp(self);
            // release: also detach King Vulture tusks on the Artificer pyro buffer.
            GameHooks.ReleaseKingTuskImpales(self, stunTicks, cfg.InvulnerableSeconds, "lethal_buffer");
            ClearSurvivalStates(self);
            try
            {
                if (self.room != null)
                {
                    self.room.PlaySound(SoundID.Slugcat_Regain_Footing, self.mainBodyChunk, false,
                        Mathf.Clamp01(cfg.InterruptSoundVolume), 1f);
                }
            }
            catch (Exception ex)
            {
                RWProtoPlugin.LogErrorOnce("pyro-buffer-sound", ex);
            }
            HudPanel.Toast(ModText.ForOnGui("toast.pyro_buffer"), RWConfig.Current.Hud.WarningColor, 1.5f);
            LogHealth("pyro_death_buffer", self, arsenal, cfg, "pyro_death",
                " released=" + released + " stunned=" + stunned + " pipsLeft=" + PipCount(arsenal, cfg));
            return true;
        }

        /// <summary>
        /// release: normalize the death reason so the log distinguishes the four routes called out
        /// by design: pyro_death (Artificer overload / water overheat), centipede_shock,
        /// drown (airInLungs/drown) and abyss_destroy (Creature.Update out-of-room Destroy path).
        /// </summary>
        internal static string ClassifyDeathReason(Player self, string current, bool fallImpact,
            bool shockContext, bool pyroContext)
        {
            if (IsAbyssDeathPosition(self)) return "abyss_destroy";
            if (pyroContext || IsArtificerWaterOverheat(self)) return "pyro_death";
            if (shockContext) return "centipede_shock";
            if (IsDrowningDeath(self)) return "drown";
            if (fallImpact) return "fall_impact";
            if (!string.IsNullOrEmpty(current) && current.IndexOf("last-pip", StringComparison.Ordinal) >= 0)
            {
                return "last-pip";
            }
            return current;
        }

        private static string BuildUniversalReason(Player self, PlayerArsenal arsenal)
        {
            if (self == null) return "unknown";
            if (IsArtificerWaterOverheat(self)) return "pyro_death";
            if (IsDrowningDeath(self)) return "drown";
            Creature grabber = PrimaryGrabber(self);
            if (grabber != null) return "held:" + grabber.GetType().Name;
            HealthConfig cfg = RWConfig.Current.Health;
            if (arsenal != null && !string.IsNullOrEmpty(arsenal.LastViolenceSourceType)
                && arsenal.LastViolenceSourceType != "none" && cfg != null
                && Time.unscaledTime - arsenal.LastViolenceTime
                    <= Mathf.Max(0.5f, cfg.ViolenceWindowSeconds * 2f))
            {
                return "violence:" + arsenal.LastViolenceSourceType;
            }
            return "unknown";
        }

        private static int StunLastAttacker(Player self, PlayerCombatRuntime combat, int stunTicks)
        {
            if (self == null || combat == null || stunTicks <= 0) return 0;
            Creature attacker = combat.LastAttacker;
            if (attacker == null || attacker.dead || attacker.room != self.room) return 0;
            try
            {
                attacker.Stun(stunTicks);
                return 1;
            }
            catch (Exception ex)
            {
                RWProtoPlugin.LogErrorOnce("universal-stun-attacker", ex);
                return 0;
            }
        }

        private static int StunNearbyDangerousCreatures(Player self, float radius, int stunTicks)
        {
            if (self == null || self.room == null || stunTicks <= 0 || radius <= 0f) return 0;
            Room room = self.room;
            if (room.physicalObjects == null || self.mainBodyChunk == null) return 0;
            Vector2 point = self.mainBodyChunk.pos;
            int stunned = 0;
            for (int layer = 0; layer < room.physicalObjects.Length; layer++)
            {
                List<PhysicalObject> objects = room.physicalObjects[layer];
                if (objects == null) continue;
                for (int i = 0; i < objects.Count; i++)
                {
                    Creature creature = objects[i] as Creature;
                    if (creature == null || creature.dead || creature.room != room
                        || ReferenceEquals(creature, self) || creature is Player) continue;
                    if (creature.mainBodyChunk == null
                        || Vector2.Distance(point, creature.mainBodyChunk.pos) > radius) continue;
                    if (creature.Template == null || creature.Template.dangerousToPlayer <= 0f) continue;
                    try
                    {
                        creature.Stun(stunTicks);
                        stunned++;
                    }
                    catch (Exception ex)
                    {
                        RWProtoPlugin.LogErrorOnce("universal-stun-nearby", ex);
                    }
                }
            }
            return stunned;
        }

        /// <summary>
        /// release: called from On.Player.Die as the default fallback. With at least two pips it
        /// spends one pip, releases every grasp in reverse order, stuns grabbers and nearby
        /// dangerous creatures (and the last Violence attacker), pushes the player away, refills
        /// airInLungs to 1.0 when low/drowning, and refreshes the 1.25s invulnerability window.
        /// Explicit blacklist entries are refused before any state is changed.
        /// </summary>
        internal static bool TryUniversalLethalBuffer(Player self, string contextReason)
        {
            HealthConfig cfg = RWConfig.Current.Health;
            if (self == null || self.dead || self.room == null) return false;
            if (cfg == null || !cfg.Enabled || !cfg.UniversalLethalBufferEnabled) return false;
            PlayerArsenal arsenal = GetOrCreate(self);
            if (arsenal == null || arsenal.Health <= 0f) return false;
            if (PipCount(arsenal, cfg) < 2) return false;
            string blacklist;
            if (IsUniversalLethalBlacklisted(self, out blacklist)) return false;

            float now = Time.unscaledTime;
            string reason = !string.IsNullOrEmpty(contextReason)
                ? contextReason : BuildUniversalReason(self, arsenal);
            // release: ExplosiveSpear stab / mini-pop / delayed main blast share one fuse; use the
            // longer explosiveSpearInvulnSeconds window for the whole fuse so it costs one pip.
            bool explosiveSpear = IsExplosiveSpearContext(self, arsenal);
            float invulnSeconds = explosiveSpear
                ? Mathf.Max(cfg.InvulnerableSeconds, cfg.ExplosiveSpearInvulnSeconds)
                : cfg.InvulnerableSeconds;
            SpendPip(arsenal, cfg);
            arsenal.InvulnerableUntil = Mathf.Max(arsenal.InvulnerableUntil, now + invulnSeconds);
            PlayerCombatRuntime combat = PlayerCombat.GetOrCreate(self);
            PlayerCombat.ArmShockWard(self, invulnSeconds);
            PlayerCombat.ArmBiteWard(self, invulnSeconds);

            int stunTicks = Mathf.Max(0, cfg.UniversalLethalBufferStunTicks);
            // release: a Vulture grasp needs the longer vulture stun/bite cooldown and a
            // stronger outward separation. Detect it BEFORE releasing, because a Miros
            // Vulture's Stun override (Vulture.cs:1654-1662) calls LoseAllGrasps() itself.
            bool vulture = IsVultureCreature(PrimaryGrabber(self))
                || (combat != null && IsVultureCreature(combat.LastAttacker));
            stunTicks = VultureBufferRules.StunTicks(vulture, stunTicks, cfg.VultureBufferStunTicks);
            // Push first while the grabber is still reachable, then break every grasp.
            ApplyInterruptPush(self, arsenal, cfg, vulture);
            // release: force-iterate player.grabbedBy BEFORE StunLastAttacker. Stunning the
            // Miros Vulture first lets Vulture.Stun release the grasp silently, so the old
            // order logged released=0 even though the player was held.
            int released = ReleaseAllGrabbers(self, stunTicks);
            int stunned = StunLastAttacker(self, combat, stunTicks);
            if (vulture && combat != null)
            {
                // 60 ticks (1.5s at 40 Hz) covers the 1.25s invulnerability window; the ward
                // also releases any re-grab that slips through before the vulture recovers.
                PlayerCombat.ArmVultureWard(self,
                    Mathf.Max(invulnSeconds, stunTicks / 40f));
            }
            ClearDangerGrasp(self);
            // release: detach any King Vulture tusk that impales the player; the vulture takes the
            // same lethal-buffer stun and the tusk ward covers the invulnerability window.
            GameHooks.ReleaseKingTuskImpales(self, stunTicks, invulnSeconds, "lethal_buffer");
            stunned += StunNearbyDangerousCreatures(self, cfg.UniversalLethalBufferStunRadiusPx, stunTicks);

            // release: air + drown + aerobicLevel + the Artificer overheat / pyroJumpCounter state
            // are cleared together, so the next LungUpdate / ClassMechanicsArtificer tick cannot
            // immediately fire the same lethal call again (the old code only touched airInLungs
            // and drown, which left aerobicLevel and the Artificer counters armed).
            bool pyroPending = false;
            try
            {
                pyroPending = self.SlugCatClass == MoreSlugcatsEnums.SlugcatStatsName.Artificer
                    && self.pyroJumpCounter > 0;
            }
            catch
            {
            }
            bool airRefilled = self.airInLungs < 1f || self.drown > 0f
                || (self.mainBodyChunk != null && self.mainBodyChunk.submersion > 0.5f
                    && self.airInLungs < 1f)
                || self.aerobicLevel > 0f || self.lungsExhausted || self.exhausted
                || pyroPending;
            ClearSurvivalStates(self);
            try
            {
                if (self.room != null)
                {
                    self.room.PlaySound(SoundID.Slugcat_Regain_Footing, self.mainBodyChunk, false,
                        Mathf.Clamp01(cfg.InterruptSoundVolume), 1f);
                }
            }
            catch (Exception ex)
            {
                RWProtoPlugin.LogErrorOnce("universal-buffer-sound", ex);
            }
            HudPanel.Toast(ModText.ForOnGui("toast.lethal_buffer"), RWConfig.Current.Hud.WarningColor, 1.5f);
            if (RWProtoPlugin.Log != null)
            {
                RWProtoPlugin.Log.LogInfo(string.Format(CultureInfo.InvariantCulture,
                    "[health] event=universal_lethal_buffer reason={0} room={1} released={2} stunned={3} airRefilled={4} invuln={5:0.00}s pipsLeft={6} explosiveSpear={7}",
                    reason, RoomLabel(self.room), released, stunned, airRefilled ? "true" : "false",
                    invulnSeconds, PipCount(arsenal, cfg), explosiveSpear ? "true" : "false"));
            }
            return true;
        }

        private static string AntiDenReason(Player self, Creature grabber, out bool shortcut)
        {
            shortcut = false;
            if (grabber == null) return "none";
            try
            {
                shortcut = grabber.enteringShortCut.HasValue
                    || (self != null && self.enteringShortCut.HasValue);
                TentaclePlant plant = grabber as TentaclePlant;
                if (plant != null)
                {
                    shortcut = shortcut || plant.enteringShortCut.HasValue
                        || plant.forceIntoShortCut > 0f || plant.extended <= 0.02f;
                }
            }
            catch (Exception ex)
            {
                RWProtoPlugin.LogErrorOnce("anti-den-shortcut", ex);
            }
            if (shortcut) return "shortcut_entry";
            try
            {
                if (self != null && self.dangerGrasp != null && self.dangerGraspTime >= 45)
                {
                    return "danger_grasp";
                }
            }
            catch (Exception ex)
            {
                RWProtoPlugin.LogErrorOnce("anti-den-danger", ex);
            }
            return "hold_timeout";
        }

        /// <summary>
        /// release: per-tick anti-den-drag guard. Called before and after Player.Update so a
        /// creature cannot reach the vanilla dangerGrasp GameOver at 60 ticks (Player.cs:5159)
        /// or a shortcut entrance before the escape fires. The same hostile creature must hold
        /// the player for antiDenDragHoldSeconds; any shortcut approach (including TentaclePlant
        /// forceIntoShortCut) or the 45-tick dangerGrasp warning triggers immediately.
        /// </summary>
        internal static void TickAntiDenDrag(Player self, RWConfig config)
        {
            if (self == null || self.room == null || self.dead) return;
            // release: release dead/stunned/warded King Vulture tusks before the health gate so a
            // tusk can never keep dragging the player even when the health HUD is disabled.
            if (config != null)
            {
                try
                {
                    GameHooks.TickKingTuskAutoRelease(self, config.AntiHazard);
                }
                catch (Exception ex)
                {
                    RWProtoPlugin.LogErrorOnce("anti-den-king-tusk-tick", ex);
                }
            }
            HealthConfig cfg = config != null ? config.Health : null;
            if (cfg == null || !cfg.Enabled) return;
            // release: the vulture re-grab ward must keep releasing free before the generic
            // anti-den-drag switch can short-circuit (the buffer can arm it independently).
            TickVultureGrabWard(self, config);
            if (!cfg.AntiDenDragEnabled) return;
            PlayerArsenal arsenal = GetOrCreate(self);
            if (arsenal == null || arsenal.Health <= 0f) return;
            PlayerCombatRuntime state = PlayerCombat.GetOrCreate(self);
            if (state == null) return;

            Creature grabber = PrimaryGrabber(self);
            if (grabber == null)
            {
                // release: a King Vulture tusk impale is not a Creature.Grasp. Treat the impaling
                // vulture as the grabber so the 0.8s hold timeout / shortcut escape also frees
                // a player being dragged by a living tusk.
                Vulture tuskHolder;
                if (GameHooks.TryGetKingTuskHolder(self, out tuskHolder)) grabber = tuskHolder;
            }
            if (grabber == null)
            {
                state.AntiDenGrabber = null;
                state.AntiDenHoldStart = 0f;
                return;
            }
            float now = Time.time;
            if (!ReferenceEquals(state.AntiDenGrabber, grabber))
            {
                state.AntiDenGrabber = grabber;
                state.AntiDenHoldStart = now;
            }
            float heldSeconds = Mathf.Max(0f, now - state.AntiDenHoldStart);
            bool shortcut;
            string reason = AntiDenReason(self, grabber, out shortcut);
            bool holdExpired = heldSeconds >= Mathf.Max(0.05f, cfg.AntiDenDragHoldSeconds);
            if (!shortcut && reason != "danger_grasp" && !holdExpired) return;
            if (PipCount(arsenal, cfg) < 2) return;

            string grabberType = grabber.GetType().Name;
            float nowUnscaled = Time.unscaledTime;
            bool vulture = IsVultureCreature(grabber);
            int escapeStunTicks = VultureBufferRules.StunTicks(vulture, cfg.AntiDenDragStunTicks,
                cfg.VultureBufferStunTicks);
            // Push while the grabber is still attached for a correct away direction.
            ApplyInterruptPush(self, arsenal, cfg, vulture);
            SpendPip(arsenal, cfg);
            arsenal.InvulnerableUntil = Mathf.Max(arsenal.InvulnerableUntil, nowUnscaled + cfg.InvulnerableSeconds);
            PlayerCombat.ArmShockWard(self, cfg.InvulnerableSeconds);
            PlayerCombat.ArmBiteWard(self, cfg.InvulnerableSeconds);
            int released = ReleaseAllGrabbers(self, escapeStunTicks);
            if (vulture)
            {
                StunLastAttacker(self, state, escapeStunTicks);
                PlayerCombat.ArmVultureWard(self,
                    Mathf.Max(cfg.InvulnerableSeconds, escapeStunTicks / 40f));
            }
            ClearDangerGrasp(self);
            // release: the tusk impale is not in player.grabbedBy, so it must be detached
            // explicitly on the same anti-den-drag timeout. The vulture is stunned for the
            // anti-den-drag stun and the tusk ward covers the same invulnerability window.
            GameHooks.ReleaseKingTuskImpales(self, escapeStunTicks,
                Mathf.Max(0f, cfg.InvulnerableSeconds), "anti_den_drag");
            try
            {
                self.enteringShortCut = null;
            }
            catch (Exception ex)
            {
                RWProtoPlugin.LogErrorOnce("anti-den-clear", ex);
            }
            state.AntiDenGrabber = null;
            state.AntiDenHoldStart = 0f;
            try
            {
                if (self.room != null)
                {
                    self.room.PlaySound(SoundID.Slugcat_Regain_Footing, self.mainBodyChunk, false,
                        Mathf.Clamp01(cfg.InterruptSoundVolume), 1f);
                }
            }
            catch (Exception ex)
            {
                RWProtoPlugin.LogErrorOnce("anti-den-sound", ex);
            }
            HudPanel.Toast(ModText.ForOnGui("toast.grab_escape"), RWConfig.Current.Hud.WarningColor, 1.5f);
            if (RWProtoPlugin.Log != null)
            {
                RWProtoPlugin.Log.LogInfo(string.Format(CultureInfo.InvariantCulture,
                    "[health] event=anti_den_drag_escape reason={0} room={1} grabber={2} held={3:0.00}s released={4} stun={5}t pipsLeft={6}",
                    reason, RoomLabel(self.room), grabberType, heldSeconds, released,
                    escapeStunTicks, PipCount(arsenal, cfg)));
            }
        }

        /// <summary>
        /// release: when On.Player.Die finally releases to vanilla, the death screen still draws our
        /// bottom-left HUD. Zeroing the player's arsenal makes it render HP 0/100 with an empty bar
        /// instead of a frozen 33/100 remainder. GetOrCreate is used so a player without an arsenal
        /// (e.g. health disabled) is zeroed too rather than showing a fresh 100/100.
        /// </summary>
        internal static void ZeroHealthForDeathHud(Player self)
        {
            if (self == null) return;
            PlayerArsenal arsenal = GetOrCreate(self);
            if (arsenal != null) arsenal.Health = 0f;
        }

        internal static void LogPlayerDeath(Player self, string reason)
        {
            HealthConfig cfg = RWConfig.Current.Health;
            PlayerArsenal arsenal = GetOrCreate(self);
            LogHealth("death", self, arsenal, cfg, arsenal != null ? arsenal.LastViolenceCause : "none",
                " reason=" + (reason ?? "unbuffered"));
        }

        internal static void LogPitDeathBypass(Player self, string interceptReason)
        {
            if (self == null || self.room == null || RWProtoPlugin.Log == null) return;
            HealthConfig cfg = RWConfig.Current.Health;
            PlayerArsenal arsenal;
            Arsenals.TryGetValue(self, out arsenal);
            SafeGroundState safe;
            SafeGrounds.TryGetValue(self, out safe);
            bool hasSafe = safe != null && safe.Valid && ReferenceEquals(safe.Room, self.room);
            int pips = PipCount(arsenal, cfg);
            string reason;
            if (!cfg.Enabled || !cfg.PitRescueEnabled) reason = "rescue-disabled";
            else if (self.bodyChunks == null || self.bodyChunks.Length < 2) reason = "no-chunks";
            else if (arsenal == null || arsenal.Health <= 0f) reason = "no-health";
            else if (pips < Mathf.Max(1, cfg.PitRescueMinPips)) reason = "min-pips";
            else if (self.room.water && !self.room.waterInverted && self.room.defaultWaterLevel >= -10f) reason = "water";
            else if (!hasSafe) reason = "no-safe";
            else reason = string.IsNullOrEmpty(interceptReason) ? "unknown" : interceptReason;
            RWProtoPlugin.Log.LogInfo(string.Format(CultureInfo.InvariantCulture,
                "[health] event=pit_death_bypass reason={0} hasSafe={1} pips={2} room={3}",
                reason, hasSafe ? "true" : "false", pips, RoomLabel(self.room)));
        }

        /// <summary>
        /// release: compact death diagnostics on On.Player.Die. killer = the most recent violence
        /// source type, otherwise the primary grabber, otherwise the nearest creature/hazard;
        /// grabbers lists every Creature.Grasp plus DLL/corruption/WormGrass hold owner types.
        /// </summary>
        internal static void LogDeathSummary(Player self)
        {
            if (self == null || self.room == null || RWProtoPlugin.Log == null) return;
            PlayerArsenal arsenal;
            Arsenals.TryGetValue(self, out arsenal);
            string killer = "none";
            if (arsenal != null && !string.IsNullOrEmpty(arsenal.LastViolenceSourceType)
                && arsenal.LastViolenceSourceType != "none"
                && Time.unscaledTime - arsenal.LastViolenceTime
                    <= Mathf.Max(0.5f, RWConfig.Current.Health.ViolenceWindowSeconds * 2f))
            {
                killer = arsenal.LastViolenceSourceType;
            }
            else
            {
                Creature grabber = PrimaryGrabber(self);
                if (grabber != null) killer = grabber.GetType().Name;
                else killer = NearestThreatType(self, 160f);
            }
            if (string.IsNullOrEmpty(killer)) killer = "none";
            RWProtoPlugin.Log.LogInfo(string.Format(CultureInfo.InvariantCulture,
                "[death] room={0} killer={1} grabbers={2}",
                RoomLabel(self.room), killer, DescribeGrabberTypes(self)));
        }

        private static string RoomLabel(Room room)
        {
            if (room == null) return "none";
            if (room.abstractRoom != null && !string.IsNullOrEmpty(room.abstractRoom.name))
            {
                return room.abstractRoom.name;
            }
            return "room";
        }

        private static string DescribeGrabberTypes(Player self)
        {
            if (self == null) return "none";
            List<string> types = new List<string>();
            if (self.grabbedBy != null)
            {
                for (int i = 0; i < self.grabbedBy.Count; i++)
                {
                    Creature.Grasp grasp = self.grabbedBy[i];
                    if (grasp == null || grasp.grabber == null) continue;
                    string name = grasp.grabber.GetType().Name;
                    if (!types.Contains(name)) types.Add(name);
                }
            }
            try
            {
                List<GameHooks.TentacleHold> holds = new List<GameHooks.TentacleHold>();
                GameHooks.CollectTentacleHolds(self, RWConfig.Current.AntiHazard, holds);
                for (int i = 0; i < holds.Count; i++)
                {
                    GameHooks.TentacleHold hold = holds[i];
                    if (hold == null) continue;
                    string name = hold.Daddy != null ? hold.Daddy.GetType().Name
                        : hold.Corruption != null ? hold.Corruption.GetType().Name
                        : hold.WormGrass != null ? hold.WormGrass.GetType().Name
                        : hold.KingVulture != null ? hold.KingVulture.GetType().Name
                        : null;
                    if (name != null && !types.Contains(name)) types.Add(name);
                }
            }
            catch (Exception ex)
            {
                RWProtoPlugin.LogErrorOnce("death-grabbers", ex);
            }
            return types.Count == 0 ? "none" : string.Join(",", types.ToArray());
        }

        private static string NearestThreatType(Player self, float radius)
        {
            if (self == null || self.room == null || self.bodyChunks == null || self.bodyChunks[0] == null) return "none";
            Room room = self.room;
            Vector2 point = self.mainBodyChunk.pos;
            float best = radius;
            string type = "none";
            if (room.physicalObjects != null)
            {
                for (int i = 0; i < room.physicalObjects.Length; i++)
                {
                    List<PhysicalObject> layer = room.physicalObjects[i];
                    if (layer == null) continue;
                    for (int j = 0; j < layer.Count; j++)
                    {
                        Creature creature = layer[j] as Creature;
                        if (creature == null || ReferenceEquals(creature, self) || creature is Player
                            || creature.dead || creature.room != room) continue;
                        float distance = Vector2.Distance(point, creature.mainBodyChunk.pos);
                        if (distance <= best)
                        {
                            best = distance;
                            type = creature.GetType().Name;
                        }
                    }
                }
            }
            if (room.updateList != null)
            {
                for (int i = 0; i < room.updateList.Count; i++)
                {
                    UpdatableAndDeletable obj = room.updateList[i];
                    if (obj == null || obj.room != room) continue;
                    Vector2 candidate;
                    if (obj is DaddyCorruption)
                    {
                        candidate = room.MiddleOfTile(((DaddyCorruption)obj).bottomLeft);
                    }
                    else if (GameHooks.IsWormGrassObject(obj))
                    {
                        Vector2? near = GameHooks.WormGrassNearPoint(obj, room, point);
                        if (!near.HasValue) continue;
                        candidate = near.Value;
                    }
                    else
                    {
                        continue;
                    }
                    float distance = Vector2.Distance(point, candidate);
                    if (distance <= best)
                    {
                        best = distance;
                        type = obj.GetType().Name;
                    }
                }
            }
            return type;
        }

        /// <summary>
        /// release: VultureGraphics calls the base GraphicsModule constructor with internalContainers
        /// = false, so internalContainerObjects is null and GraphicsModule.
        /// ReleaseAllInternallyContainedSprites() dereferences it immediately (GraphicsModule.cs:
        /// 224-233). Log L3420/L3424 showed that NRE from ReleaseAllGrabbers and TickGrabberCleanups.
        /// Check the graphics module, its list and every list element before calling; drop entries
        /// whose obj is already gone so the vanilla loop cannot dereference null.
        /// </summary>
        private static void SafeReleaseInternallyContainedSprites(Creature grabber)
        {
            if (grabber == null) return;
            GraphicsModule graphics = grabber.graphicsModule;
            if (graphics == null) return;
            List<GraphicsModule.ObjectHeldInInternalContainer> list = graphics.internalContainerObjects;
            if (list == null) return;
            for (int i = list.Count - 1; i >= 0; i--)
            {
                GraphicsModule.ObjectHeldInInternalContainer item = list[i];
                if (item == null || item.obj == null) list.RemoveAt(i);
            }
            if (list.Count == 0) return;
            graphics.ReleaseAllInternallyContainedSprites();
        }

        /// <summary>
        /// release: break every grasp currently holding the player, stun the grabbers and queue a
        /// short cleanup sweep because Lizard.Bite keeps running after the Violence call.
        /// </summary>
        private static int ReleaseAllGrabbers(Player self, int stunTicks)
        {
            if (self == null || self.grabbedBy == null || self.grabbedBy.Count == 0) return 0;
            int released = 0;
            for (int i = self.grabbedBy.Count - 1; i >= 0; i--)
            {
                if (i >= self.grabbedBy.Count) continue;
                Creature.Grasp grasp = self.grabbedBy[i];
                if (grasp == null)
                {
                    self.grabbedBy.RemoveAt(i);
                    continue;
                }
                Creature grabber = grasp.grabber;
                int slot = grasp.graspUsed;
                try
                {
                    // release: force the owning grabber to release this exact slot. The old
                    // code called ReleaseGrasp(slot) blindly and let a stale slot release a
                    // different grasp; fall back to Grasp.Release() when the slot no longer
                    // points at this grasp (e.g. after a vanilla-sided loss).
                    if (grabber != null && grabber.grasps != null && slot >= 0
                        && slot < grabber.grasps.Length
                        && ReferenceEquals(grabber.grasps[slot], grasp))
                    {
                        grabber.ReleaseGrasp(slot);
                    }
                    else
                    {
                        grasp.Release();
                    }
                }
                catch (Exception ex)
                {
                    RWProtoPlugin.LogErrorOnce("health-release", ex);
                }
                if (!grasp.discontinued)
                {
                    try
                    {
                        grasp.Release();
                    }
                    catch (Exception ex)
                    {
                        RWProtoPlugin.LogErrorOnce("health-release-fallback", ex);
                    }
                }
                // Force-remove the entry from player.grabbedBy even if the grabber's release
                // path threw, so heldGrasp bypass / PrimaryGrabber cannot keep seeing it.
                self.grabbedBy.Remove(grasp);
                released++;
                if (grabber != null)
                {
                    if (stunTicks > 0)
                    {
                        try
                        {
                            grabber.Stun(stunTicks);
                        }
                        catch (Exception ex)
                        {
                            RWProtoPlugin.LogErrorOnce("health-stun", ex);
                        }
                    }
                    try
                    {
                        SafeReleaseInternallyContainedSprites(grabber);
                    }
                    catch (Exception ex)
                    {
                        RWProtoPlugin.LogErrorOnce("health-release-sprites", ex);
                    }
                    QueueGrabberCleanup(grabber);
                }
            }
            for (int i = self.grabbedBy.Count - 1; i >= 0; i--)
            {
                if (self.grabbedBy[i] == null || self.grabbedBy[i].discontinued)
                {
                    self.grabbedBy.RemoveAt(i);
                }
            }
            return released;
        }

        private static void QueueGrabberCleanup(Creature grabber)
        {
            if (grabber == null) return;
            float until = Time.unscaledTime + 0.35f;
            for (int i = 0; i < PendingGrabberCleanups.Count; i++)
            {
                if (ReferenceEquals(PendingGrabberCleanups[i].Grabber, grabber))
                {
                    PendingGrabberCleanups[i].Until = until;
                    return;
                }
            }
            PendingGrabberCleanups.Add(new GrabberCleanup { Grabber = grabber, Until = until });
        }

        private static void TickGrabberCleanups()
        {
            if (PendingGrabberCleanups.Count == 0) return;
            float now = Time.unscaledTime;
            for (int i = PendingGrabberCleanups.Count - 1; i >= 0; i--)
            {
                GrabberCleanup cleanup = PendingGrabberCleanups[i];
                if (cleanup == null || cleanup.Grabber == null || now > cleanup.Until)
                {
                    PendingGrabberCleanups.RemoveAt(i);
                    continue;
                }
                try
                {
                    SafeReleaseInternallyContainedSprites(cleanup.Grabber);
                }
                catch (Exception ex)
                {
                    RWProtoPlugin.LogErrorOnce("health-cleanup", ex);
                    PendingGrabberCleanups.RemoveAt(i);
                }
            }
        }

        private static bool HasCreatureGrabber(Player self)
        {
            return PrimaryGrabber(self) != null;
        }

        private static Creature PrimaryGrabber(Player self)
        {
            if (self == null || self.grabbedBy == null) return null;
            for (int i = 0; i < self.grabbedBy.Count; i++)
            {
                Creature.Grasp grasp = self.grabbedBy[i];
                if (grasp == null || grasp.grabber == null) continue;
                if (grasp.grabber is Player) continue; // co-op carry is not violence
                return grasp.grabber;
            }
            return null;
        }

        private static void ApplyInterruptPush(Player self, PlayerArsenal arsenal, HealthConfig cfg,
            bool vulture = false)
        {
            Vector2 away = arsenal.LastViolenceDirection;
            Creature grabber = PrimaryGrabber(self);
            if (grabber != null && self.mainBodyChunk != null && grabber.mainBodyChunk != null)
            {
                Vector2 delta = self.mainBodyChunk.pos - grabber.mainBodyChunk.pos;
                if (delta.sqrMagnitude > 0.01f) away = delta;
            }
            if (away.sqrMagnitude < 0.0001f) away = Vector2.up;
            away.Normalize();
            // release: a vulture needs a stronger outward separation than the generic 6.5 + 2.2
            // push, otherwise the next bite lands the instant invulnerability ends.
            float push = VultureBufferRules.Push(vulture, cfg.InterruptPush, cfg.VultureBufferPush);
            float pushUp = VultureBufferRules.PushUp(vulture, cfg.InterruptPushUp, cfg.VultureBufferPushUp);
            Vector2 velocity = away * push + Vector2.up * pushUp;
            if (self.bodyChunks[0] != null) self.bodyChunks[0].vel = velocity;
            if (self.bodyChunks.Length > 1 && self.bodyChunks[1] != null) self.bodyChunks[1].vel = velocity * 0.85f;
            self.standing = false;
        }

        /// <summary>
        /// release: true for the vanilla Vulture class (regular, King and Miros Vulture all use
        /// the Vulture class with a different Template) and for any type name the pure rule set
        /// recognises.
        /// </summary>
        private static bool IsVultureCreature(Creature creature)
        {
            if (creature == null) return false;
            if (creature is Vulture) return true;
            return VultureBufferRules.IsVultureTypeName(creature.GetType().Name);
        }

        /// <summary>
        /// release: LastAttacker is never cleared, so only treat it as a vulture source while a
        /// violence event from that source is still fresh. A plain heal long after a vulture
        /// encounter must not be mistaken for a grab escape.
        /// </summary>
        private static bool IsRecentVultureAttacker(Player self, PlayerArsenal arsenal,
            PlayerCombatRuntime combat, HealthConfig cfg)
        {
            if (combat == null || !IsVultureCreature(combat.LastAttacker)) return false;
            if (arsenal == null || cfg == null) return false;
            return Time.unscaledTime - arsenal.LastViolenceTime
                <= Mathf.Max(0.5f, cfg.ViolenceWindowSeconds * 2f);
        }

        /// <summary>
        /// release: clear the vanilla dangerGrasp GameOver counter after a forced release. The
        /// counter is only reset by Player.Update when dangerGrasp.discontinued is seen; doing
        /// it here prevents the next tick from counting toward the 60-tick GameOver.
        /// </summary>
        private static void ClearDangerGrasp(Player self)
        {
            if (self == null) return;
            try
            {
                self.dangerGrasp = null;
                self.dangerGraspTime = 0;
            }
            catch (Exception ex)
            {
                RWProtoPlugin.LogErrorOnce("danger-grasp-clear", ex);
            }
        }

        /// <summary>
        /// release: per-tick Vulture re-grab ward. Any Vulture grasp during the ward is released
        /// before the vulture is stunned again; the Miros Vulture's own Stun override would
        /// otherwise hide the release by clearing player.grabbedBy first.
        /// </summary>
        private static void TickVultureGrabWard(Player self, RWConfig config)
        {
            if (self == null || self.room == null || self.dead) return;
            if (!PlayerCombat.IsVultureWarded(self)) return;
            if (self.grabbedBy == null || self.grabbedBy.Count == 0) return;
            bool vultureHeld = false;
            for (int i = 0; i < self.grabbedBy.Count; i++)
            {
                Creature.Grasp grasp = self.grabbedBy[i];
                if (grasp != null && IsVultureCreature(grasp.grabber))
                {
                    vultureHeld = true;
                    break;
                }
            }
            if (!vultureHeld) return;
            HealthConfig cfg = config != null ? config.Health : null;
            if (cfg == null) return;
            int stunTicks = VultureBufferRules.StunTicks(true, cfg.GrabberStunTicks, cfg.VultureBufferStunTicks);
            PlayerArsenal arsenal = GetOrCreate(self);
            if (arsenal != null) ApplyInterruptPush(self, arsenal, cfg, true);
            int released = ReleaseAllGrabbers(self, stunTicks);
            ClearDangerGrasp(self);
            if (RWProtoPlugin.Log != null)
            {
                RWProtoPlugin.Log.LogInfo(string.Format(CultureInfo.InvariantCulture,
                    "[health] event=vulture_ward_release room={0} released={1} stun={2}t",
                    RoomLabel(self.room), released, stunTicks));
            }
        }

        private static int PipCount(PlayerArsenal arsenal, HealthConfig cfg)
        {
            if (arsenal == null || cfg == null) return 0;
            // release: complete segments only. 66.7 HP is two pips, not three; tiny positive
            // remainders are zero pips. See HealthMath.PipsFromHealth and the design notes.
            return HealthMath.PipsFromHealth(arsenal.Health, cfg.MaxHealth, cfg.HealthSegments);
        }

        /// <summary>
        /// release: spend exactly one pip and snap HP onto the next segment boundary. The earlier
        /// code subtracted a float cost from a CeilToInt-derived count, so "hp=66.7 pips=3/3"
        /// and "hp=0.0 pips=1/3" were both possible.
        /// </summary>
        private static void SpendPip(PlayerArsenal arsenal, HealthConfig cfg)
        {
            if (arsenal == null || cfg == null) return;
            arsenal.Health = HealthMath.HealthAfterPipLoss(arsenal.Health, cfg.MaxHealth, cfg.HealthSegments);
        }

        private static string DescribeGrabbers(Player self)
        {
            if (self == null || self.grabbedBy == null || self.grabbedBy.Count == 0) return "none";
            StringBuilder builder = new StringBuilder();
            for (int i = 0; i < self.grabbedBy.Count; i++)
            {
                Creature.Grasp grasp = self.grabbedBy[i];
                if (grasp == null || grasp.grabber == null) continue;
                if (builder.Length > 0) builder.Append(',');
                builder.Append(grasp.grabber.GetType().Name);
                builder.Append(':');
                builder.Append(grasp.graspUsed);
            }
            return builder.Length == 0 ? "none" : builder.ToString();
        }

        private static void LogHealth(string evt, Player self, PlayerArsenal arsenal, HealthConfig cfg,
            string cause, string extra = "", string grabberOverride = null)
        {
            if (RWProtoPlugin.Log == null) return;
            float now = Time.unscaledTime;
            int segments = Mathf.Max(1, cfg.HealthSegments);
            float invulnerable = arsenal != null ? Mathf.Max(0f, arsenal.InvulnerableUntil - now) : 0f;
            string grabber = grabberOverride ?? DescribeGrabbers(self);
            string message = string.Format(CultureInfo.InvariantCulture,
                "[health] event={0} cause={1} grabber={2} hp={3:0.0} pips={4}/{5} invuln={6:0.00}s{7}",
                evt, string.IsNullOrEmpty(cause) ? "none" : cause, grabber,
                arsenal != null ? arsenal.Health : 0f, PipCount(arsenal, cfg), segments, invulnerable, extra ?? "");
            RWProtoPlugin.Log.LogInfo(message);
        }

        // ------------------------------------------------------------------ kill ammo refunds

        internal static void RegisterBulletHit(Creature creature, Player scorer, WeaponDef weapon)
        {
            if (creature == null || creature is Player || scorer == null) return;
            BulletHits[creature] = new HitRecord
            {
                Scorer = scorer,
                Time = Time.unscaledTime,
                WeaponId = weapon != null ? weapon.Id : null
            };
        }

        internal static bool TryAwardKill(Creature creature)
        {
            if (creature == null) return false;
            HitRecord record;
            if (!BulletHits.TryGetValue(creature, out record)) return false;
            BulletHits.Remove(creature);
            if (record == null || record.Scorer == null) return false;
            RWConfig config = RWConfig.Current;
            WeaponsConfig wcfg = config.Weapons;
            LootConfig loot = config.Loot;
            if (!wcfg.Enabled || !loot.Enabled) return false;
            PlayerArsenal arsenal = GetOrCreate(record.Scorer);
            if (arsenal == null) return false;

            bool awarded = false;
            string toast = null;
            Color toastColor = config.Hud.AccentColor;
            // --- kill ammo (chance + pity). release replaced "always refill the killing/hand-held
            // gun" with a scarcity-weighted pick across every configured weapon: a weapon at its
            // reserve cap has weight 0, other weapons are weighted by shortage^2, and the current
            // hand gets a small bias only when all three fills are close and plentiful. Both the
            // physical drop and the direct-credit fallback award the selected weapon.
            arsenal.KillPity++;
            bool ammoGuaranteed = loot.KillAmmoPityKills > 0 && arsenal.KillPity >= loot.KillAmmoPityKills;
            if (ammoGuaranteed || UnityEngine.Random.value < loot.KillAmmoChance)
            {
                int amount = UnityEngine.Random.Range(Mathf.Max(0, loot.KillAmmoMin), loot.KillAmmoMax + 1);
                if (amount > 0)
                {
                    int entryCount = wcfg.Entries != null ? wcfg.Entries.Count : 0;
                    int[] mags = new int[entryCount];
                    int[] reserves = new int[entryCount];
                    for (int i = 0; i < entryCount; i++)
                    {
                        WeaponState slotState = arsenal.Slots != null && i < arsenal.Slots.Length
                            ? arsenal.Slots[i] : null;
                        mags[i] = slotState != null ? slotState.Mag : 0;
                        reserves[i] = slotState != null ? slotState.Reserve : 0;
                    }
                    AmmoScarcityPick pick = AmmoSelection.Pick(wcfg, loot, mags, reserves,
                        arsenal.CurrentIndex, UnityEngine.Random.value);
                    LootDrops.LogEvent("ammo_select",
                        "killer=" + (record.WeaponId ?? "?") + " "
                        + AmmoSelection.Describe(pick, wcfg, arsenal.CurrentIndex));
                    if (pick.Index >= 0 && pick.Index < entryCount)
                    {
                        WeaponDef def = wcfg.Entries[pick.Index];
                        WeaponState state = arsenal.Slots != null && pick.Index < arsenal.Slots.Length
                            ? arsenal.Slots[pick.Index] : null;
                        int cap = Mathf.CeilToInt(def.ReserveAmmo * wcfg.ReserveCapMultiplier);
                        int dropAmount = state != null ? Mathf.Min(amount, cap - state.Reserve) : 0;
                        if (state != null && dropAmount > 0)
                        {
                            if (loot.PhysicalDropsEnabled)
                            {
                                string dropToast;
                                Color dropColor;
                                LootDropResult drop = LootDrops.SpawnOrAward(creature, record.Scorer,
                                    LootDropKind.Ammo, def, dropAmount, loot, config,
                                    out dropToast, out dropColor);
                                if (drop != LootDropResult.None)
                                {
                                    arsenal.KillPity = 0;
                                    awarded = true;
                                    if (drop == LootDropResult.Direct && dropToast != null)
                                    {
                                        if (toast == null) toastColor = dropColor;
                                        toast = (toast == null ? "" : toast + "  ") + dropToast;
                                    }
                                }
                            }
                            else
                            {
                                int before = state.Reserve;
                                state.Reserve = Mathf.Min(cap, state.Reserve + dropAmount);
                                int gained = state.Reserve - before;
                                if (gained > 0)
                                {
                                    arsenal.KillPity = 0;
                                    toast = "+" + gained + " " + def.Name;
                                    awarded = true;
                                }
                            }
                        }
                    }
                }
            }

            // --- medkit drop. Low health uses its own chance/pity so a long unlucky streak
            // still rescues the player; both branches print an explicit +N MEDKIT toast.
            HealthConfig health = config.Health;
            bool lowHealth = PipCount(arsenal, health) <= loot.LowHealthPipsThreshold;
            float medkitChance = lowHealth ? loot.LowHealthMedkitChance : loot.MedkitChance;
            int medkitPityKills = lowHealth ? loot.LowHealthMedkitPityKills : loot.MedkitPityKills;
            if (lowHealth) arsenal.LowHealthMedkitPity++;
            else arsenal.MedkitPity++;
            int medkitPity = lowHealth ? arsenal.LowHealthMedkitPity : arsenal.MedkitPity;
            bool medkitGuaranteed = medkitPityKills > 0 && medkitPity >= medkitPityKills;
            if (medkitGuaranteed || UnityEngine.Random.value < medkitChance)
            {
                int amount = UnityEngine.Random.Range(Mathf.Max(0, loot.MedkitMin), loot.MedkitMax + 1);
                if (amount > 0)
                {
                    if (loot.PhysicalDropsEnabled)
                    {
                        string dropToast;
                        Color dropColor;
                        LootDropResult drop = LootDrops.SpawnOrAward(creature, record.Scorer,
                            LootDropKind.Medkit, null, amount, loot, config, out dropToast, out dropColor);
                        if (drop != LootDropResult.None)
                        {
                            if (lowHealth) arsenal.LowHealthMedkitPity = 0;
                            else arsenal.MedkitPity = 0;
                            awarded = true;
                            if (drop == LootDropResult.Direct && dropToast != null)
                            {
                                if (toast == null) toastColor = dropColor;
                                toast = (toast == null ? "" : toast + "  ") + dropToast;
                            }
                        }
                    }
                    else
                    {
                        arsenal.Medkits += amount;
                        if (lowHealth) arsenal.LowHealthMedkitPity = 0;
                        else arsenal.MedkitPity = 0;
                        if (toast == null) toastColor = config.Hud.HealthColor;
                        toast = (toast == null ? "" : toast + "  ")
                            + ModText.ForOnGuiFormat("toast.medkit_amount", amount);
                        awarded = true;
                    }
                }
            }
            if (toast != null)
            {
                HudPanel.Toast(toast, toastColor, 1.1f);
            }
            return awarded;
        }
    }
}
