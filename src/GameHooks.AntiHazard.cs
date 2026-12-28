using System;
using System.Collections;
using System.Collections.Generic;
using System.Globalization;
using System.Reflection;
using RWCustom;
using UnityEngine;

namespace AIGame2.RWProto
{
    /// <summary>
    /// Rain World gameplay hooks (partial): shared anti-hazard escape subsystem (grasp and
    /// tentacle hold collection, struggle / break-free, leech ward and clear, melee cone helpers).
    /// </summary>
    internal static partial class GameHooks
    {
        // ------------------------------------------------------------------ hazard grasp counterplay

        /// <summary>
        /// release: a hold that is not a Creature.Grasp. DaddyLongLegs tentacles use
        /// DaddyTentacle.grabChunk; DaddyCorruption uses LittleLeg.grabChunk and its
        /// eatCreatures list. Both are released by clearing the chunk, not ReleaseGrasp().
        /// </summary>
        internal sealed class TentacleHold
        {
            internal DaddyLongLegs Daddy;
            internal DaddyTentacle Tentacle;
            internal DaddyCorruption Corruption;
            internal DaddyCorruption.LittleLeg Leg;
            internal object WormGrass;
            // release: King Vulture tusk hold. The tusk is not a Creature.Grasp; it is cleared by
            // nulling impaleChunk and switching the Tusk to Dangling (see KingTusks.Tusk.SwitchMode).
            internal Vulture KingVulture;
            internal KingTusks.Tusk KingTusk;
            internal Vector2 Point;
        }

        /// <summary>
        /// Collects every DLL/corruption hold on the player plus WormGrass attachment/pull holds.
        /// Scans only realized DLLs, the room's (single) DaddyCorruption, and room WormGrass
        /// objects; each family is gated by its own antiHazard switch.
        /// </summary>
        internal static void CollectTentacleHolds(Player self, AntiHazardConfig cfg, List<TentacleHold> holds)
        {
            if (holds == null) return;
            holds.Clear();
            if (self == null || self.room == null || cfg == null || !cfg.Enabled) return;
            Room room = self.room;

            if (cfg.DaddyEnabled && room.abstractRoom != null && room.abstractRoom.creatures != null)
            {
                List<AbstractCreature> creatures = room.abstractRoom.creatures;
                for (int i = 0; i < creatures.Count; i++)
                {
                    AbstractCreature ac = creatures[i];
                    if (ac == null || ac.realizedCreature == null) continue;
                    DaddyLongLegs dll = ac.realizedCreature as DaddyLongLegs;
                    if (dll == null || dll.dead || dll.room != room || dll.tentacles == null) continue;
                    for (int t = 0; t < dll.tentacles.Length; t++)
                    {
                        DaddyTentacle tentacle = dll.tentacles[t];
                        if (tentacle == null || tentacle.grabChunk == null) continue;
                        if (tentacle.grabChunk.owner != self) continue;
                        Vector2 point = self.mainBodyChunk.pos;
                        try
                        {
                            if (tentacle.tChunks != null && tentacle.tChunks.Length > 0) point = tentacle.Tip.pos;
                        }
                        catch
                        {
                        }
                        holds.Add(new TentacleHold { Daddy = dll, Tentacle = tentacle, Point = point });
                    }
                }
            }

            // release: King Vulture tusk impales are collected independently of room.updateList
            // (the vulture lives in abstractRoom.creatures) and of the other anti-hazard families.
            CollectKingTuskHolds(self, cfg, holds);

            if (room.updateList == null) return;
            if (cfg.DaddyEnabled)
            {
                for (int i = 0; i < room.updateList.Count; i++)
                {
                    DaddyCorruption corruption = room.updateList[i] as DaddyCorruption;
                    if (corruption == null || corruption.room != room) continue;
                    if (self.GrabbedByDaddyCorruption && corruption.bulbs != null)
                    {
                        List<DaddyCorruption.Bulb>[,] bulbs = corruption.bulbs;
                        for (int bx = 0; bx < bulbs.GetLength(0); bx++)
                        {
                            for (int by = 0; by < bulbs.GetLength(1); by++)
                            {
                                List<DaddyCorruption.Bulb> list = bulbs[bx, by];
                                if (list == null) continue;
                                for (int k = 0; k < list.Count; k++)
                                {
                                    DaddyCorruption.Bulb bulb = list[k];
                                    if (bulb == null || bulb.leg == null) continue;
                                    BodyChunk grabbed = bulb.leg.grabChunk;
                                    if (grabbed == null || grabbed.owner != self) continue;
                                    holds.Add(new TentacleHold
                                    {
                                        Corruption = corruption,
                                        Leg = bulb.leg,
                                        Point = CorruptionLegTip(bulb.leg)
                                    });
                                }
                            }
                        }
                    }
                    if (corruption.eatCreatures != null)
                    {
                        for (int k = 0; k < corruption.eatCreatures.Count; k++)
                        {
                            DaddyCorruption.EatenCreature eaten = corruption.eatCreatures[k];
                            if (eaten == null || eaten.creature != self) continue;
                            holds.Add(new TentacleHold
                            {
                                Corruption = corruption,
                                Point = eaten.goalPos
                            });
                        }
                    }
                }
            }
            if (cfg.WormGrassEnabled) CollectWormGrassHolds(self, cfg, holds);
        }

        /// <summary>
        /// release: collects every King Vulture tusk whose impaleChunk currently belongs to the
        /// player. Decompiled KingTusks.Tusk exposes impaleChunk (BodyChunk) and mode; the only
        /// safe detach state is Dangling with impaleChunk cleared, because the rope-pull branch
        /// in Tusk.Update only moves the player while impaleChunk != null. Runs even when
        /// room.updateList is null.
        /// </summary>
        private static void CollectKingTuskHolds(Player self, AntiHazardConfig cfg, List<TentacleHold> holds)
        {
            if (self == null || self.room == null || cfg == null || !cfg.Enabled || holds == null) return;
            Room room = self.room;
            if (room.abstractRoom == null || room.abstractRoom.creatures == null) return;
            List<AbstractCreature> creatures = room.abstractRoom.creatures;
            for (int i = 0; i < creatures.Count; i++)
            {
                AbstractCreature ac = creatures[i];
                if (ac == null) continue;
                Vulture vulture;
                try
                {
                    vulture = ac.realizedCreature as Vulture;
                }
                catch (Exception ex)
                {
                    RWProtoPlugin.LogErrorOnce("king-tusk-scan", ex);
                    continue;
                }
                if (vulture == null || vulture.room != room || vulture.kingTusks == null
                    || vulture.kingTusks.tusks == null) continue;
                KingTusks.Tusk[] tusks = vulture.kingTusks.tusks;
                for (int t = 0; t < tusks.Length; t++)
                {
                    KingTusks.Tusk tusk = tusks[t];
                    if (tusk == null) continue;
                    BodyChunk impale;
                    try
                    {
                        impale = tusk.impaleChunk;
                    }
                    catch (Exception ex)
                    {
                        RWProtoPlugin.LogErrorOnce("king-tusk-scan-impale", ex);
                        continue;
                    }
                    if (impale == null || !ReferenceEquals(impale.owner, self)) continue;
                    Vector2 point = impale.pos;
                    try
                    {
                        if (vulture.bodyChunks != null && vulture.bodyChunks.Length > 4
                            && vulture.bodyChunks[4] != null)
                        {
                            point = vulture.bodyChunks[4].pos;
                        }
                    }
                    catch
                    {
                    }
                    holds.Add(new TentacleHold { KingVulture = vulture, KingTusk = tusk, Point = point });
                }
            }
        }

        /// <summary>
        /// release: first vulture in this room whose tusk impales the player (used by the
        /// anti-den-drag timeout so a tusk dragging the player into a shortcut is treated like
        /// a hostile grabber).
        /// </summary>
        internal static bool TryGetKingTuskHolder(Player self, out Vulture holder)
        {
            holder = null;
            if (self == null || self.room == null) return false;
            Room room = self.room;
            if (room.abstractRoom == null || room.abstractRoom.creatures == null) return false;
            List<AbstractCreature> creatures = room.abstractRoom.creatures;
            for (int i = 0; i < creatures.Count; i++)
            {
                AbstractCreature ac = creatures[i];
                if (ac == null) continue;
                Vulture vulture;
                try
                {
                    vulture = ac.realizedCreature as Vulture;
                }
                catch
                {
                    continue;
                }
                if (vulture == null || vulture.room != room || vulture.kingTusks == null
                    || vulture.kingTusks.tusks == null) continue;
                KingTusks.Tusk[] tusks = vulture.kingTusks.tusks;
                for (int t = 0; t < tusks.Length; t++)
                {
                    KingTusks.Tusk tusk = tusks[t];
                    if (tusk == null) continue;
                    try
                    {
                        if (tusk.impaleChunk != null && ReferenceEquals(tusk.impaleChunk.owner, self))
                        {
                            holder = vulture;
                            return true;
                        }
                    }
                    catch (Exception ex)
                    {
                        RWProtoPlugin.LogErrorOnce("king-tusk-holder", ex);
                    }
                }
            }
            return false;
        }

        private static bool TryGetAttachedWormPoint(IList worms, Player self, out Vector2 point)
        {
            point = self != null ? self.mainBodyChunk.pos : Vector2.zero;
            if (worms == null || self == null) return false;
            for (int i = 0; i < worms.Count; i++)
            {
                object worm = worms[i];
                if (worm == null) continue;
                BodyChunk attached = null;
                try
                {
                    if (WormGrassWormAttachedField != null)
                    {
                        attached = WormGrassWormAttachedField.GetValue(worm) as BodyChunk;
                    }
                }
                catch
                {
                }
                if (attached == null || attached.owner != self) continue;
                point = GetReflectedVector2(WormGrassWormBasePosField, worm);
                return true;
            }
            return false;
        }

        private static void CollectWormGrassHolds(Player self, AntiHazardConfig cfg, List<TentacleHold> holds)
        {
            Room room = self.room;
            if (room == null || room.updateList == null) return;
            for (int i = 0; i < room.updateList.Count; i++)
            {
                object wg = room.updateList[i];
                if (!IsWormGrassObject(wg)) continue;
                UpdatableAndDeletable ud = wg as UpdatableAndDeletable;
                if (ud == null || ud.room != room) continue;
                bool held = false;
                Vector2 point = self.mainBodyChunk.pos;
                if (TryGetAttachedWormPoint(GetList(WormGrassWormsField, wg), self, out point)) held = true;
                if (!held && TryGetAttachedWormPoint(GetList(WormGrassCosmeticWormsField, wg), self, out point))
                {
                    held = true;
                }
                if (!held)
                {
                    IList patches = GetList(WormGrassPatchesField, wg);
                    if (patches != null)
                    {
                        for (int p = 0; p < patches.Count && !held; p++)
                        {
                            object patch = patches[p];
                            if (patch == null) continue;
                            IList tracked = GetList(WormGrassPatchTrackedField, patch);
                            if (tracked == null) continue;
                            for (int k = 0; k < tracked.Count; k++)
                            {
                                object entry = tracked[k];
                                if (entry == null) continue;
                                object creature = null;
                                float pull = 0f;
                                float bury = 0f;
                                try
                                {
                                    if (WormGrassPullCreatureField != null)
                                    {
                                        creature = WormGrassPullCreatureField.GetValue(entry);
                                    }
                                    if (!ReferenceEquals(creature, self)) continue;
                                    object pullValue = WormGrassPullValueField != null
                                        ? WormGrassPullValueField.GetValue(entry) : null;
                                    object buryValue = WormGrassPullBuryField != null
                                        ? WormGrassPullBuryField.GetValue(entry) : null;
                                    if (pullValue is float) pull = (float)pullValue;
                                    if (buryValue is float) bury = (float)buryValue;
                                }
                                catch
                                {
                                    continue;
                                }
                                if (!ReferenceEquals(creature, self) || (pull <= 0.01f && bury <= 0.01f)) continue;
                                held = true;
                                Vector2? near = WormGrassNearPoint(wg, room, self.mainBodyChunk.pos);
                                if (near.HasValue) point = near.Value;
                                break;
                            }
                        }
                    }
                }
                if (held) holds.Add(new TentacleHold { WormGrass = wg, Point = point });
            }
        }

        internal static bool HasTentacleHold(Player self, AntiHazardConfig cfg)
        {
            if (self == null || cfg == null || !cfg.Enabled) return false;
            CollectTentacleHolds(self, cfg, TentacleHoldScratch);
            return TentacleHoldScratch.Count > 0;
        }

        private static bool IsHazardGrabber(Creature grabber, AntiHazardConfig cfg)
        {
            if (grabber == null) return false;
            if (cfg.PoleMimicEnabled && grabber is PoleMimic) return true;
            if (cfg.TentaclePlantCounterEnabled && grabber is TentaclePlant) return true;
            // release: DropBug ambush holds use the same fire/C/struggle/ward escape set.
            if (cfg.DropBugEnabled && grabber is DropBug) return true;
            return false;
        }

        /// <summary>
        /// release anti-grab counterplay split, extended in release to DaddyLongLegs tentacle grabs
        /// and DaddyCorruption leg/bulb pulls (neither appears in player.grabbedBy):
        ///  - Mouse0 press spends one loaded round and point-blank hits the grabber with the
        ///    current weapon's damage, then releases + stuns + pushes the player away;
        ///  - RightControl/E presses need strugglePressesRequired quick presses inside
        ///    struggleWindowSeconds to break free with zero ammo cost (each press shakes).
        /// A 1.2s (counterCooldownSeconds) protection ward now stays armed even while the player
        /// is free: any re-grab inside the window is auto-released without spending input/ammo.
        /// Triggering is edge-based (presses), not "hold forever".
        /// </summary>
        private static void TryCounterHazardGrasp(Player self, RWConfig config, RoomCamera camera)
        {
            AntiHazardConfig cfg = config.AntiHazard;
            // release: dead/stunned vultures and the per-player tusk ward are released every tick,
            // even when the generic counterplay switch is off. This runs before the counter gate
            // so a dead King Vulture can never keep a tusk anchored in the player.
            if (self != null && cfg != null && cfg.Enabled)
            {
                try
                {
                    TickKingTuskAutoRelease(self, cfg);
                }
                catch (Exception ex)
                {
                    RWProtoPlugin.LogErrorOnce("king-tusk-counter-tick", ex);
                }
            }
            if (!cfg.Enabled || !cfg.CounterEnabled) return;
            if (self.room == null || self.dead || !self.Consious) return;

            float now = Time.unscaledTime;
            float wardUntil;
            bool warded = (CounterWardUntil.TryGetValue(self, out wardUntil) && now < wardUntil)
                || PlayerCombat.IsBiteWarded(self);

            List<Creature.Grasp> hazardGrasps = null;
            List<Creature> hazardCreatures = null;
            List<Creature.Grasp> grabbedBy = self.grabbedBy;
            if (grabbedBy != null)
            {
                for (int i = 0; i < grabbedBy.Count; i++)
                {
                    Creature.Grasp grasp = grabbedBy[i];
                    if (grasp == null || grasp.grabber == null) continue;
                    if (!IsHazardGrabber(grasp.grabber, cfg)) continue;
                    if (hazardGrasps == null)
                    {
                        hazardGrasps = new List<Creature.Grasp>();
                        hazardCreatures = new List<Creature>();
                    }
                    hazardGrasps.Add(grasp);
                    if (!hazardCreatures.Contains(grasp.grabber)) hazardCreatures.Add(grasp.grabber);
                }
            }

            List<TentacleHold> holds = new List<TentacleHold>();
            CollectTentacleHolds(self, cfg, holds);
            bool hasGrasps = hazardGrasps != null && hazardGrasps.Count > 0;
            bool hasHolds = holds.Count > 0;
            if (!hasGrasps && !hasHolds)
            {
                // release: do NOT clear an unexpired ward just because the player is currently free;
                // that was why the old "1.2s window" never protected against a second grab.
                if (!warded) CounterWardUntil.Remove(self);
                return;
            }

            if (warded)
            {
                // Protection window: auto-release re-grabs without consuming ammo or input.
                ReleaseHazardHolds(self, hazardGrasps, hazardCreatures, holds, cfg, null, cfg.CounterStunFrames);
                LogAntiHazard(self, string.Format(CultureInfo.InvariantCulture,
                    "[antiHazard] event=ward_release grasps={0} tentacleHolds={1}",
                    hazardGrasps != null ? hazardGrasps.Count : 0, holds.Count));
                return;
            }

            PlayerArsenal arsenal = WeaponSystem.GetOrCreate(self);
            if (arsenal == null) return;

            // (1) Fire break-out: one loaded round, current weapon damage, no free shot.
            // The press edge is latched by WeaponSystem.TickGlobal every rendered frame.
            if (arsenal.FirePressLatched)
            {
                arsenal.FirePressLatched = false;
                arsenal.CounterHandledFrame = Time.frameCount;
                WeaponDef def;
                WeaponState state;
                if (WeaponSystem.TryConsumeCounterRound(self, out def, out state))
                {
                    LogAntiHazard(self, string.Format(CultureInfo.InvariantCulture,
                        "[antiHazard] event=fire_break_free grasps={0} tentacleHolds={1} weapon={2}",
                        hazardGrasps != null ? hazardGrasps.Count : 0, holds.Count, def != null ? def.Id : "?"));
                    BreakFreeWithShot(self, config, camera, cfg, hazardGrasps, hazardCreatures, holds, def);
                    return;
                }
                // Empty magazine: clear click + HUD hint, stay grabbed and do not start struggling
                // on the same press.
                WeaponSystem.NotifyEmpty(self);
                LogAntiHazard(self, string.Format(CultureInfo.InvariantCulture,
                    "[antiHazard] event=empty_while_held grasps={0} tentacleHolds={1}",
                    hazardGrasps != null ? hazardGrasps.Count : 0, holds.Count));
                return;
            }

            // (2) Quick-press struggle: zero ammo, three presses by default.
            if (arsenal.StrugglePressLatched)
            {
                arsenal.StrugglePressLatched = false;
                if (now - arsenal.LastStruggleTime > cfg.StruggleWindowSeconds) arsenal.StrugglePresses = 0;
                arsenal.LastStruggleTime = now;
                arsenal.StrugglePresses++;
                int required = Mathf.Max(1, cfg.StrugglePressesRequired);
                if (arsenal.StrugglePresses < required)
                {
                    TryStruggleShake(self);
                    if (cfg.StruggleSoundVolume > 0f)
                    {
                        self.room.PlaySound(SoundID.Slugcat_Regain_Footing, self.mainBodyChunk, false,
                            Mathf.Clamp01(cfg.StruggleSoundVolume), 1.1f);
                    }
                    LogAntiHazard(self, string.Format(CultureInfo.InvariantCulture,
                        "[antiHazard] event=struggle_press presses={0}/{1} grasps={2} tentacleHolds={3}",
                        arsenal.StrugglePresses, required, hazardGrasps != null ? hazardGrasps.Count : 0, holds.Count));
                    HudPanel.Toast(ModText.ForOnGuiFormat("toast.struggle",
                        arsenal.StrugglePresses, required), RWConfig.Current.Hud.WarningColor, 0.7f);
                    return;
                }

                arsenal.StrugglePresses = 0;
                Vector2 center = HazardCenter(self, hazardCreatures, holds);
                ReleaseHazardHolds(self, hazardGrasps, hazardCreatures, holds, cfg, "struggle_escape",
                    cfg.StruggleStunFrames);
                if (hazardCreatures != null)
                {
                    for (int i = 0; i < hazardCreatures.Count; i++)
                    {
                        Creature creature = hazardCreatures[i];
                        if (creature == null) continue;
                        try
                        {
                            if (cfg.StruggleStunFrames > 0) creature.Stun(cfg.StruggleStunFrames);
                            if (creature is PoleMimic && cfg.PoleMimicEnabled)
                            {
                                RevealPoleMimic((PoleMimic)creature, cfg);
                            }
                        }
                        catch (Exception ex)
                        {
                            RWProtoPlugin.LogErrorOnce("struggle-stun", ex);
                        }
                    }
                }
                TryStruggleShake(self);
                if (camera != null) HudFx.SpawnHit(camera, center, Vector2.up, true);
                if (cfg.StruggleSoundVolume > 0f)
                {
                    self.room.PlaySound(SoundID.Slugcat_Regain_Footing, self.mainBodyChunk, false,
                        Mathf.Clamp01(cfg.StruggleSoundVolume), 1f);
                }
                LogAntiHazard(self, string.Format(CultureInfo.InvariantCulture,
                    "[antiHazard] event=struggle_break_free presses={0} grasps={1} tentacleHolds={2}",
                    required, hazardGrasps != null ? hazardGrasps.Count : 0, holds.Count));
                PushPlayerAway(self, cfg, center);
                CounterWardUntil[self] = now + cfg.CounterCooldownSeconds;
                PlayerCombat.ArmBiteWard(self, cfg.CounterCooldownSeconds);
                HudPanel.Toast(ModText.ForOnGui("toast.broke_free"), RWConfig.Current.Hud.AccentColor, 0.9f);
            }
        }

        private static Vector2 HazardCenter(Player self, List<Creature> creatures, List<TentacleHold> holds)
        {
            Vector2 center = Vector2.zero;
            int count = 0;
            if (creatures != null)
            {
                for (int i = 0; i < creatures.Count; i++)
                {
                    if (creatures[i] != null)
                    {
                        center += creatures[i].mainBodyChunk.pos;
                        count++;
                    }
                }
            }
            if (holds != null)
            {
                for (int i = 0; i < holds.Count; i++)
                {
                    if (holds[i] != null)
                    {
                        center += holds[i].Point;
                        count++;
                    }
                }
            }
            if (count == 0) return self != null ? self.mainBodyChunk.pos : Vector2.zero;
            return center / (float)count;
        }

        private static void PushPlayerAway(Player self, AntiHazardConfig cfg, Vector2 hazardCenter)
        {
            Vector2 away = self.mainBodyChunk.pos - hazardCenter;
            if (away.sqrMagnitude < 0.001f) away = Vector2.up;
            away.Normalize();
            Vector2 pushVelocity = away * cfg.CounterPush + Vector2.up * cfg.CounterPushUp;
            if (self.bodyChunks[0] != null) self.bodyChunks[0].vel = pushVelocity;
            if (self.bodyChunks.Length > 1 && self.bodyChunks[1] != null) self.bodyChunks[1].vel = pushVelocity * 0.8f;
            self.standing = false;
        }

        private static void TryStruggleShake(Player self)
        {
            try
            {
                Vector2 jitter = new Vector2(UnityEngine.Random.Range(-1f, 1f), UnityEngine.Random.Range(-0.4f, 0.8f)) * 1.35f;
                if (self.bodyChunks[0] != null) self.bodyChunks[0].vel += jitter;
                if (self.bodyChunks.Length > 1 && self.bodyChunks[1] != null) self.bodyChunks[1].vel += jitter * 0.7f;
                RoomCamera camera = FindCamera(self);
                if (camera != null) HudFx.SpawnHit(camera, self.mainBodyChunk.pos, Vector2.up, false);
            }
            catch (Exception ex)
            {
                RWProtoPlugin.LogErrorOnce("struggle-shake", ex);
            }
        }

        private static void BreakFreeWithShot(Player self, RWConfig config, RoomCamera camera, AntiHazardConfig cfg,
            List<Creature.Grasp> hazardGrasps, List<Creature> hazardCreatures, List<TentacleHold> holds, WeaponDef def)
        {
            Vector2 center = HazardCenter(self, hazardCreatures, holds);
            Vector2 toCenter = center - self.mainBodyChunk.pos;
            if (toCenter.sqrMagnitude < 0.001f) toCenter = Vector2.up;
            toCenter.Normalize();

            Vector2 muzzle;
            float fallbackOffset = config.Gun.MuzzleOffset;
            if (!GunVisual.TryGetMuzzleWorld(self, camera, toCenter, def, fallbackOffset, out muzzle))
            {
                muzzle = self.mainBodyChunk.pos + toCenter * fallbackOffset;
            }

            ReleaseHazardHolds(self, hazardGrasps, hazardCreatures, holds, cfg, "fire_escape",
                cfg.CounterStunFrames);
            if (hazardCreatures != null)
            {
                for (int i = 0; i < hazardCreatures.Count; i++)
                {
                    Creature creature = hazardCreatures[i];
                    if (creature == null || creature.room != self.room) continue;
                    Vector2 point = creature.mainBodyChunk.pos;
                    Vector2 direction = point - self.mainBodyChunk.pos;
                    if (direction.sqrMagnitude < 0.001f) direction = toCenter;
                    direction.Normalize();
                    BodyChunk hitChunk = creature.bodyChunks != null && creature.bodyChunks.Length > 0
                        ? creature.bodyChunks[0]
                        : null;
                    try
                    {
                        ApplyBulletDamage(self, creature, hitChunk, direction, def, cfg);
                        if (cfg.CounterStunFrames > 0 && !creature.dead) creature.Stun(cfg.CounterStunFrames);
                    }
                    catch (Exception ex)
                    {
                        RWProtoPlugin.LogErrorOnce("counter-shot-damage", ex);
                    }
                    try
                    {
                        if (camera != null)
                        {
                            TracerFx.Spawn(camera, muzzle, point, config.Gun.TracerFadeSeconds,
                                config.Gun.TracerAlpha, config.Gun.TracerThickness);
                            HudFx.SpawnHit(camera, point, -direction, true);
                        }
                        if (creature.room != null)
                        {
                            PlayHitSound(creature.room, true, point);
                            if (creature is PoleMimic)
                            {
                                creature.room.PlaySound(SoundID.Pole_Mimic_Unstick, point, cfg.CounterSoundVolume, 1f);
                            }
                        }
                    }
                    catch (Exception ex)
                    {
                        RWProtoPlugin.LogErrorOnce("counter-shot-fx", ex);
                    }
                }
            }

            // release: point-blank shots at DLL tentacle holds / corruption legs. One hit per DLL
            // even if several tentacles hold the player at once. Corruption has no health/Die,
            // so it only gets release + retreat (already done in ReleaseHazardHolds) and FX.
            if (holds != null)
            {
                HashSet<DaddyLongLegs> shotDaddies = new HashSet<DaddyLongLegs>();
                HashSet<DaddyCorruption> shotCorruptions = new HashSet<DaddyCorruption>();
                HashSet<object> shotWormGrass = new HashSet<object>();
                HashSet<Vulture> shotVultures = new HashSet<Vulture>();
                for (int i = 0; i < holds.Count; i++)
                {
                    TentacleHold hold = holds[i];
                    if (hold == null) continue;
                    if (hold.KingTusk != null)
                    {
                        // release: the fire break-out spends one round and point-blank hits the
                        // King Vulture that impaled the player (one hit per vulture).
                        Vulture vulture = hold.KingVulture;
                        if (vulture == null || !shotVultures.Add(vulture)) continue;
                        if (vulture.dead || vulture.room != self.room) continue;
                        Vector2 point = hold.Point;
                        Vector2 direction = point - self.mainBodyChunk.pos;
                        if (direction.sqrMagnitude < 0.001f) direction = toCenter;
                        direction.Normalize();
                        BodyChunk hitChunk = vulture.bodyChunks != null && vulture.bodyChunks.Length > 0
                            ? vulture.bodyChunks[0]
                            : null;
                        try
                        {
                            ApplyBulletDamage(self, vulture, hitChunk, direction, def, cfg);
                            if (cfg.CounterStunFrames > 0 && !vulture.dead)
                            {
                                vulture.Stun(cfg.CounterStunFrames);
                            }
                        }
                        catch (Exception ex)
                        {
                            RWProtoPlugin.LogErrorOnce("counter-shot-king-vulture", ex);
                        }
                        try
                        {
                            if (camera != null)
                            {
                                TracerFx.Spawn(camera, muzzle, point, config.Gun.TracerFadeSeconds,
                                    config.Gun.TracerAlpha, config.Gun.TracerThickness);
                                HudFx.SpawnHit(camera, point, -direction, true);
                            }
                            if (self.room != null) PlayHitSound(self.room, true, point);
                        }
                        catch (Exception ex)
                        {
                            RWProtoPlugin.LogErrorOnce("counter-shot-king-vulture-fx", ex);
                        }
                        continue;
                    }
                    if (hold.Daddy != null)
                    {
                        DaddyLongLegs dll = hold.Daddy;
                        if (!shotDaddies.Add(dll)) continue;
                        if (dll.dead || dll.room != self.room) continue;
                        Vector2 point = hold.Point;
                        Vector2 direction = point - self.mainBodyChunk.pos;
                        if (direction.sqrMagnitude < 0.001f) direction = toCenter;
                        direction.Normalize();
                        try
                        {
                            ApplyBulletDamage(self, dll, null, direction, def, cfg, hold.Tentacle);
                            if (cfg.CounterStunFrames > 0 && !dll.dead)
                            {
                                dll.stun = Mathf.Max(dll.stun, cfg.CounterStunFrames);
                            }
                        }
                        catch (Exception ex)
                        {
                            RWProtoPlugin.LogErrorOnce("counter-shot-daddy", ex);
                        }
                        try
                        {
                            if (camera != null)
                            {
                                TracerFx.Spawn(camera, muzzle, point, config.Gun.TracerFadeSeconds,
                                    config.Gun.TracerAlpha, config.Gun.TracerThickness);
                                HudFx.SpawnHit(camera, point, -direction, true);
                            }
                            if (self.room != null) PlayHitSound(self.room, true, point);
                        }
                        catch (Exception ex)
                        {
                            RWProtoPlugin.LogErrorOnce("counter-shot-daddy-fx", ex);
                        }
                    }
                    else if (hold.Corruption != null)
                    {
                        try
                        {
                            Vector2 point = hold.Point;
                            if (shotCorruptions.Add(hold.Corruption))
                            {
                                float pressure;
                                RegisterCorruptionHit(self, hold.Corruption, def, cfg, point, out pressure);
                            }
                            if (camera != null)
                            {
                                TracerFx.Spawn(camera, muzzle, point, config.Gun.TracerFadeSeconds,
                                    config.Gun.TracerAlpha, config.Gun.TracerThickness);
                                HudFx.SpawnCorruptionHit(camera, point, -toCenter, cfg);
                            }
                            if (self.room != null) PlayCorruptionHitSound(self.room, point, cfg);
                        }
                        catch (Exception ex)
                        {
                            RWProtoPlugin.LogErrorOnce("counter-shot-corruption-fx", ex);
                        }
                    }
                    else if (hold.WormGrass != null)
                    {
                        try
                        {
                            Vector2 point = hold.Point;
                            if (shotWormGrass.Add(hold.WormGrass))
                            {
                                bool extended;
                                SuppressWormGrassNear(self, hold.WormGrass, point, cfg, out extended);
                            }
                            if (camera != null)
                            {
                                TracerFx.Spawn(camera, muzzle, point, config.Gun.TracerFadeSeconds,
                                    config.Gun.TracerAlpha, config.Gun.TracerThickness);
                                HudFx.SpawnHit(camera, point, -toCenter, true);
                            }
                            if (self.room != null) PlayHitSound(self.room, true, point);
                        }
                        catch (Exception ex)
                        {
                            RWProtoPlugin.LogErrorOnce("counter-shot-wormgrass-fx", ex);
                        }
                    }
                }
            }

            GunVisual.NotifyShot();
            WeaponFx.Spawn(camera, self, toCenter, def);
            WeaponAudio.PlayShot(def, self.room, muzzle);
            EcoAi.EmitGunshotNoise(self, muzzle);
            HudFx.Kick();
            PushPlayerAway(self, cfg, center);
            CounterWardUntil[self] = Time.unscaledTime + cfg.CounterCooldownSeconds;
            PlayerCombat.ArmBiteWard(self, cfg.CounterCooldownSeconds);
            HudPanel.Toast(ModText.ForOnGui("toast.shot_free"), RWConfig.Current.Hud.AccentColor, 0.9f);
        }

        // ------------------------------------------------------------------ release Leech clear / regrab ward

        private static bool IsLeechAttachedTo(Leech leech, Player player)
        {
            if (leech == null || player == null) return false;
            try
            {
                if (player.grabbedBy != null)
                {
                    for (int i = 0; i < player.grabbedBy.Count; i++)
                    {
                        Creature.Grasp grasp = player.grabbedBy[i];
                        if (grasp != null && ReferenceEquals(grasp.grabber, leech)) return true;
                    }
                }
                if (leech.grasps != null)
                {
                    for (int i = 0; i < leech.grasps.Length; i++)
                    {
                        Creature.Grasp grasp = leech.grasps[i];
                        if (grasp != null && ReferenceEquals(grasp.grabbed, player)) return true;
                    }
                }
            }
            catch (Exception ex)
            {
                RWProtoPlugin.LogErrorOnce("leech-attached-check", ex);
            }
            return false;
        }

        /// <summary>
        /// release: while the per-Player LeechWardUntil window (default 1.5s) is active, detach
        /// every Leech that is attached or within leechRegrabWardRadiusPx and push it away. The
        /// window lives in PlayerCombatRuntime (ConditionalWeakTable), never in a single-player
        /// static field.
        /// </summary>
        private static void TickLeechWard(Player self, AntiHazardConfig ah)
        {
            if (self == null || self.room == null || self.dead || !self.Consious) return;
            if (ah == null || !ah.Enabled || !ah.LeechEnabled) return;
            if (!PlayerCombat.IsLeechWarded(self)) return;
            Room room = self.room;
            if (room.physicalObjects == null || self.mainBodyChunk == null) return;
            Vector2 origin = self.mainBodyChunk.pos;
            for (int layer = 0; layer < room.physicalObjects.Length; layer++)
            {
                List<PhysicalObject> objects = room.physicalObjects[layer];
                if (objects == null) continue;
                for (int i = 0; i < objects.Count; i++)
                {
                    Leech leech = objects[i] as Leech;
                    if (leech == null || leech.dead || leech.room != room || leech.mainBodyChunk == null) continue;
                    Vector2 point = leech.mainBodyChunk.pos;
                    bool attached = IsLeechAttachedTo(leech, self);
                    float radius = ah.LeechRegrabWardRadiusPx + leech.mainBodyChunk.rad;
                    if (!attached && Vector2.Distance(origin, point) > radius) continue;
                    try
                    {
                        leech.LoseAllGrasps();
                        leech.ReleaseGrasp(0);
                        leech.Stun(10);
                        Vector2 away = point - origin;
                        if (away.sqrMagnitude < 0.0001f) away = Vector2.up;
                        away.Normalize();
                        leech.mainBodyChunk.vel += away * (Mathf.Max(0f, ah.LeechClearKnockback) * 0.5f);
                    }
                    catch (Exception ex)
                    {
                        RWProtoPlugin.LogErrorOnce("leech-ward-push", ex);
                    }
                }
            }
        }

        private static void LogLeechClear(Player self, PlayerCombatRuntime state, MeleeConfig cfg, int count)
        {
            if (RWProtoPlugin.Log == null) return;
            float now = Time.unscaledTime;
            float interval = cfg != null ? Mathf.Max(0f, cfg.LogIntervalSeconds) : 0.25f;
            if (state != null && interval > 0f && now - state.LeechLogTime < interval) return;
            if (state != null) state.LeechLogTime = now;
            RWProtoPlugin.Log.LogInfo(string.Format(CultureInfo.InvariantCulture,
                "[melee] event=leech_clear count={0}", count));
        }

        /// <summary>
        /// release: clears attached Leeches plus every Leech in the melee cone or within
        /// antiHazard.leechMeleeRadiusPx (default 72px). Each Leech loses every grasp, takes the
        /// configured damage (1.0 one-shots the base Leech because baseDamageResistance=0.1 and
        /// instantDeathDamageLimit=1.0), is knocked away, and is stunned 60 ticks. A successful
        /// clear arms the per-Player 1.5s regrab ward.
        /// </summary>
        private static int ClearLeeches(Player self, MeleeConfig cfg, AntiHazardConfig ah,
            PlayerCombatRuntime state, Vector2 origin, Vector2 direction, bool useCone, RoomCamera camera,
            out Vector2 firstPoint)
        {
            firstPoint = origin;
            if (self == null || self.room == null || ah == null || !ah.Enabled || !ah.LeechEnabled) return 0;
            Room room = self.room;
            if (room.physicalObjects == null) return 0;
            int count = 0;
            bool hasPoint = false;
            for (int layer = 0; layer < room.physicalObjects.Length; layer++)
            {
                List<PhysicalObject> objects = room.physicalObjects[layer];
                if (objects == null) continue;
                for (int i = 0; i < objects.Count; i++)
                {
                    Leech leech = objects[i] as Leech;
                    if (leech == null || leech.dead || leech.room != room || leech.mainBodyChunk == null) continue;
                    Vector2 point = leech.mainBodyChunk.pos;
                    float radius = ah.LeechMeleeRadiusPx + leech.mainBodyChunk.rad;
                    bool attached = IsLeechAttachedTo(leech, self);
                    bool near = Vector2.Distance(origin, point) <= radius;
                    bool cone = useCone && MeleeConeContains(origin, direction, cfg, point, leech.mainBodyChunk.rad);
                    if (!attached && !near && !cone) continue;
                    try
                    {
                        leech.LoseAllGrasps();
                        leech.ReleaseGrasp(0);
                        Vector2 away = point - origin;
                        if (away.sqrMagnitude < 0.0001f) away = direction;
                        if (away.sqrMagnitude < 0.0001f) away = Vector2.up;
                        away.Normalize();
                        float knockback = Mathf.Max(0f, ah.LeechClearKnockback);
                        leech.mainBodyChunk.vel += away * knockback + Vector2.up * 1.5f;
                        leech.Stun(Mathf.Max(0, ah.LeechClearStunTicks));
                        leech.Violence(self.mainBodyChunk, away * knockback, leech.mainBodyChunk, null,
                            Creature.DamageType.Blunt, Mathf.Max(0f, ah.LeechClearDamage), 0f);
                        count++;
                        if (!hasPoint)
                        {
                            firstPoint = point;
                            hasPoint = true;
                        }
                    }
                    catch (Exception ex)
                    {
                        RWProtoPlugin.LogErrorOnce("leech-clear", ex);
                    }
                }
            }
            if (count > 0)
            {
                PlayerCombat.ArmLeechWard(self, ah.LeechRegrabWardSeconds);
                LogLeechClear(self, state, cfg, count);
                if (camera != null && hasPoint)
                {
                    HudFx.SpawnHit(camera, firstPoint, -direction, true, null, null, -1f, -1f, 6);
                }
            }
            return count;
        }

        // ------------------------------------------------------------------ melee cone helpers (used by Combat quick melee)

        private static bool MeleeConeContains(Vector2 origin, Vector2 direction, MeleeConfig cfg, Vector2 point,
            float radius)
        {
            if (cfg == null) return false;
            Vector2 delta = point - origin;
            float distance = delta.magnitude;
            if (distance > cfg.RadiusPx + Mathf.Max(0f, radius)) return false;
            if (distance < 0.001f) return true;
            return Vector2.Angle(direction, delta) <= cfg.ArcHalfAngleDegrees;
        }

        private static bool MeleeTentacleInCone(Vector2 origin, Vector2 direction, MeleeConfig cfg, Tentacle tentacle,
            out Vector2 point, out float distance)
        {
            point = origin;
            distance = float.MaxValue;
            bool found = false;
            if (tentacle == null || tentacle.tChunks == null) return false;
            for (int i = 0; i < tentacle.tChunks.Length; i++)
            {
                Tentacle.TentacleChunk chunk = tentacle.tChunks[i];
                if (chunk == null) continue;
                if (!MeleeConeContains(origin, direction, cfg, chunk.pos, chunk.rad)) continue;
                float d = Vector2.Distance(origin, chunk.pos);
                if (d < distance)
                {
                    distance = d;
                    point = chunk.pos;
                    found = true;
                }
            }
            return found;
        }

        private static bool MeleeCorruptionLegInCone(Vector2 origin, Vector2 direction, MeleeConfig cfg,
            DaddyCorruption.LittleLeg leg, out Vector2 point)
        {
            point = origin;
            if (leg == null || leg.segments == null) return false;
            int count = leg.segments.GetLength(0);
            bool found = false;
            float best = float.MaxValue;
            float radius = Mathf.Max(1f, leg.conRad + 4f);
            for (int i = 0; i < count; i++)
            {
                Vector2 pos = leg.segments[i, 0];
                if (!MeleeConeContains(origin, direction, cfg, pos, radius)) continue;
                float d = Vector2.Distance(origin, pos);
                if (d < best)
                {
                    best = d;
                    point = pos;
                    found = true;
                }
            }
            return found;
        }

        private static void LogMelee(Player self, PlayerCombatRuntime state, MeleeConfig cfg, string message, bool force)
        {
            if (RWProtoPlugin.Log == null) return;
            float now = Time.unscaledTime;
            if (!force && state != null && cfg != null && cfg.LogIntervalSeconds > 0f
                && now - state.MeleeLogTime < cfg.LogIntervalSeconds)
            {
                return;
            }
            if (state != null) state.MeleeLogTime = now;
            RWProtoPlugin.Log.LogInfo(message);
        }

        // ------------------------------------------------------------------ release King Vulture tusk release

        /// <summary>
        /// release per-tick King Vulture tusk guard. Decompiled KingTusks.Tusk.Update only clears
        /// impaleChunk inside the `vulture.Consious` branch (dead vultures / stun > 0 never reach
        /// it) while the rope-pull branch keeps dragging `impaleChunk` every tick. For every
        /// vulture in the room:
        ///  - dead / slated for deletion / stunned (or otherwise not conscious) tusks are
        ///    force-detached with zero stun and logged dead_vulture / stunned_vulture;
        ///  - inside the per-player KingTuskWardUntil window a live impale is force-detached,
        ///    the vulture is stunned and the ward is refreshed (logged stunned_vulture).
        /// Tusk.impaleChunk is nulled and the tusk switched to Mode.Dangling, which removes the
        /// rope target from the player and lets vanilla retract it later.
        /// </summary>
        internal static void TickKingTuskAutoRelease(Player self, AntiHazardConfig cfg)
        {
            if (self == null || self.room == null || self.dead || cfg == null || !cfg.Enabled) return;
            Room room = self.room;
            if (room.abstractRoom == null || room.abstractRoom.creatures == null) return;
            bool warded = PlayerCombat.IsKingTuskWarded(self);
            List<AbstractCreature> creatures = room.abstractRoom.creatures;
            for (int i = 0; i < creatures.Count; i++)
            {
                AbstractCreature ac = creatures[i];
                if (ac == null) continue;
                Vulture vulture;
                try
                {
                    vulture = ac.realizedCreature as Vulture;
                }
                catch (Exception ex)
                {
                    RWProtoPlugin.LogErrorOnce("king-tusk-tick-scan", ex);
                    continue;
                }
                if (vulture == null || vulture.room != room || vulture.kingTusks == null
                    || vulture.kingTusks.tusks == null) continue;
                bool dead = false;
                bool slated = false;
                float stun = 0f;
                bool conscious = true;
                try
                {
                    dead = vulture.dead;
                    slated = vulture.slatedForDeletetion;
                    stun = vulture.stun;
                    conscious = vulture.Consious;
                }
                catch (Exception ex)
                {
                    RWProtoPlugin.LogErrorOnce("king-tusk-tick-state", ex);
                    continue;
                }
                bool forcedByState = dead || slated || stun > 0f || !conscious;
                if (!forcedByState && !warded) continue;
                string reason = KingTuskGuard.ReleaseReason(dead, slated, stun, warded);
                if (string.IsNullOrEmpty(reason)) reason = "stunned_vulture";
                if (dead || slated) reason = "dead_vulture";
                // A live vulture released by the ward is stunned; an already stunned/dead one
                // needs no extra stun.
                int stunTicks = dead || slated || stun > 0f ? 0 : cfg.CounterStunFrames;
                KingTusks.Tusk[] tusks = vulture.kingTusks.tusks;
                for (int t = 0; t < tusks.Length; t++)
                {
                    KingTusks.Tusk tusk = tusks[t];
                    if (tusk == null) continue;
                    bool impaled;
                    try
                    {
                        impaled = tusk.impaleChunk != null && ReferenceEquals(tusk.impaleChunk.owner, self);
                    }
                    catch (Exception ex)
                    {
                        RWProtoPlugin.LogErrorOnce("king-tusk-tick-impale", ex);
                        continue;
                    }
                    if (!KingTuskGuard.ForceRelease(impaled, dead, slated, stun, warded)) continue;
                    Vector2 point;
                    ReleaseKingTuskHold(self, vulture, tusk, stunTicks, cfg.CounterCooldownSeconds, reason,
                        out point);
                }
            }
        }

        /// <summary>
        /// release: called by the health buffer / invulnerability / anti-den-drag paths. Scans all
        /// King Vultures in the player's room and forcibly detaches every tusk that impales the
        /// player: impaleChunk is cleared, the tusk switches to Dangling, the vulture is stunned
        /// for stunTicks, and the per-player ward is armed for at least wardSeconds.
        /// </summary>
        internal static void ReleaseKingTuskImpales(Player self, int stunTicks, float wardSeconds)
        {
            ReleaseKingTuskImpales(self, stunTicks, wardSeconds, "lethal_buffer");
        }

        internal static void ReleaseKingTuskImpales(Player self, int stunTicks, float wardSeconds, string reason)
        {
            if (self == null || self.room == null) return;
            Room room = self.room;
            if (room.abstractRoom == null || room.abstractRoom.creatures == null) return;
            List<AbstractCreature> creatures = room.abstractRoom.creatures;
            for (int i = 0; i < creatures.Count; i++)
            {
                AbstractCreature ac = creatures[i];
                if (ac == null) continue;
                Vulture vulture;
                try
                {
                    vulture = ac.realizedCreature as Vulture;
                }
                catch (Exception ex)
                {
                    RWProtoPlugin.LogErrorOnce("king-tusk-release-scan", ex);
                    continue;
                }
                if (vulture == null || vulture.kingTusks == null || vulture.kingTusks.tusks == null) continue;
                KingTusks.Tusk[] tusks = vulture.kingTusks.tusks;
                for (int t = 0; t < tusks.Length; t++)
                {
                    KingTusks.Tusk tusk = tusks[t];
                    if (tusk == null) continue;
                    try
                    {
                        if (tusk.impaleChunk == null || !ReferenceEquals(tusk.impaleChunk.owner, self)) continue;
                    }
                    catch (Exception ex)
                    {
                        RWProtoPlugin.LogErrorOnce("king-tusk-release-impale", ex);
                        continue;
                    }
                    Vector2 point;
                    ReleaseKingTuskHold(self, vulture, tusk, stunTicks, wardSeconds, reason, out point);
                }
            }
        }

        /// <summary>
        /// release: one tusk release. Verified against KingTusks.Tusk.SwitchMode: switching to any
        /// mode other than StuckInCreature clears impaleChunk; Dangling has attached=0 and only
        /// retracts through vanilla's modeCounter &gt; 80 path. The rope target in Tusk.Update is
        /// `impaleChunk != null ? impaleChunk.pos : chunkPoints[1, 0]`, so clearing it stops the
        /// player from being pulled. Any Creature.Grasp the vulture still has on the player is
        /// released as well. Returns true only when an actual player impale was cleared.
        /// </summary>
        private static bool ReleaseKingTuskHold(Player self, Vulture vulture, KingTusks.Tusk tusk,
            int stunTicks, float wardSeconds, string reason, out Vector2 point)
        {
            point = self != null && self.mainBodyChunk != null ? self.mainBodyChunk.pos : Vector2.zero;
            if (self == null || tusk == null) return false;
            BodyChunk impale;
            try
            {
                impale = tusk.impaleChunk;
            }
            catch (Exception ex)
            {
                RWProtoPlugin.LogErrorOnce("king-tusk-detach-read", ex);
                return false;
            }
            if (impale == null || !ReferenceEquals(impale.owner, self)) return false;
            try
            {
                point = impale.pos;
            }
            catch
            {
            }
            try
            {
                // Clear the impale target FIRST so even if SwitchMode fails the rope-pull
                // branch in Tusk.Update has no player chunk to drag this tick.
                tusk.impaleChunk = null;
            }
            catch (Exception ex)
            {
                RWProtoPlugin.LogErrorOnce("king-tusk-detach-clear", ex);
                return false;
            }
            try
            {
                tusk.SwitchMode(KingTusks.Tusk.Mode.Dangling);
            }
            catch (Exception ex)
            {
                // Dangling is only a convenience: StuckInCreature + null impaleChunk already
                // falls back to Dangling on the next Tusk.Update (decompiled line 556).
                RWProtoPlugin.LogErrorOnce("king-tusk-detach-mode", ex);
            }
            try
            {
                if (tusk.impaleChunk != null) tusk.impaleChunk = null;
            }
            catch
            {
            }
            ReleaseVultureGraspsOnPlayer(self, vulture);
            if (vulture != null && stunTicks > 0 && !vulture.dead)
            {
                try
                {
                    vulture.Stun(stunTicks);
                }
                catch (Exception ex)
                {
                    RWProtoPlugin.LogErrorOnce("king-tusk-stun-vulture", ex);
                }
            }
            PlayerCombat.ArmKingTuskWard(self, wardSeconds);
            string resolved = ResolveKingTuskReason(vulture, reason);
            LogKingTuskRelease(self, vulture, tusk, resolved);
            return true;
        }

        private static void ReleaseVultureGraspsOnPlayer(Player self, Vulture vulture)
        {
            if (self == null || vulture == null || self.grabbedBy == null) return;
            try
            {
                for (int i = self.grabbedBy.Count - 1; i >= 0; i--)
                {
                    if (i >= self.grabbedBy.Count) continue;
                    Creature.Grasp grasp = self.grabbedBy[i];
                    if (grasp == null || !ReferenceEquals(grasp.grabber, vulture)) continue;
                    int slot = grasp.graspUsed;
                    try
                    {
                        vulture.ReleaseGrasp(slot);
                    }
                    catch (Exception ex)
                    {
                        RWProtoPlugin.LogErrorOnce("king-tusk-release-grasp", ex);
                        try
                        {
                            if (!grasp.discontinued) grasp.Release();
                        }
                        catch (Exception inner)
                        {
                            RWProtoPlugin.LogErrorOnce("king-tusk-release-grasp-direct", inner);
                        }
                    }
                }
            }
            catch (Exception ex)
            {
                RWProtoPlugin.LogErrorOnce("king-tusk-release-grasps", ex);
            }
        }

        private static string ResolveKingTuskReason(Vulture vulture, string requested)
        {
            if (!string.IsNullOrEmpty(requested)) return requested;
            if (vulture == null) return "dead_vulture";
            try
            {
                return KingTuskGuard.ReleaseReason(vulture.dead, vulture.slatedForDeletetion, vulture.stun, false)
                    ?? "stunned_vulture";
            }
            catch
            {
                return "stunned_vulture";
            }
        }

        private static void LogKingTuskRelease(Player self, Vulture vulture, KingTusks.Tusk tusk, string reason)
        {
            if (RWProtoPlugin.Log == null || self == null || self.room == null) return;
            PlayerCombatRuntime state = PlayerCombat.GetOrCreate(self);
            float now = Time.unscaledTime;
            if (state != null)
            {
                if (now - state.KingTuskLogTime < 0.25f) return;
                state.KingTuskLogTime = now;
            }
            string roomName = self.room.abstractRoom != null && !string.IsNullOrEmpty(self.room.abstractRoom.name)
                ? self.room.abstractRoom.name
                : "none";
            string vultureType = vulture != null ? vulture.GetType().Name : "Vulture";
            int side = -1;
            bool dead = false;
            float stun = 0f;
            try
            {
                if (tusk != null) side = tusk.side;
                if (vulture != null)
                {
                    dead = vulture.dead;
                    stun = vulture.stun;
                }
            }
            catch
            {
            }
            RWProtoPlugin.Log.LogInfo(string.Format(CultureInfo.InvariantCulture,
                "[antiHazard] event=king_tusk_release reason={0} room={1} vulture={2}(side={3},dead={4},stun={5:0.0})",
                reason ?? "stunned_vulture", roomName, vultureType, side,
                dead ? "true" : "false", stun));
        }

        private static void ReleaseHazardGrasps(List<Creature.Grasp> grasps, List<Creature> creatures)
        {
            if (grasps != null)
            {
                for (int i = 0; i < grasps.Count; i++)
                {
                    Creature.Grasp grasp = grasps[i];
                    if (grasp == null) continue;
                    try
                    {
                        if (!grasp.discontinued) grasp.Release();
                    }
                    catch (Exception ex)
                    {
                        RWProtoPlugin.LogErrorOnce("hazard-grasp-release", ex);
                    }
                }
            }
            if (creatures != null)
            {
                for (int i = 0; i < creatures.Count; i++)
                {
                    Creature creature = creatures[i];
                    if (creature == null) continue;
                    try
                    {
                        creature.ReleaseGrasp(0);
                    }
                    catch (Exception ex)
                    {
                        RWProtoPlugin.LogErrorOnce("hazard-grasp-release-creature", ex);
                    }
                }
            }
        }

        /// <summary>
        /// release: release both Creature.Grasp hazards and DLL/corruption tentacle holds. DLL
        /// tentacles are stunned and switched back to Locomotion; corruption legs are retracted
        /// and the player is removed from eatCreatures/eatChunk. No-op if lists are null.
        /// </summary>
        private static void ReleaseHazardHolds(Player self, List<Creature.Grasp> grasps, List<Creature> creatures,
            List<TentacleHold> holds, AntiHazardConfig cfg, string kingTuskReason, int kingTuskStunTicks)
        {
            ReleaseHazardGrasps(grasps, creatures);
            if (holds != null)
            {
                for (int i = 0; i < holds.Count; i++)
                {
                    TentacleHold hold = holds[i];
                    if (hold == null) continue;
                    try
                    {
                        // release: King Vulture tusk hold. ReleaseKingTuskHold nulls impaleChunk,
                        // switches to Dangling, stuns the vulture, arms the tusk ward and logs
                        // `[antiHazard] event=king_tusk_release reason=...`.
                        if (hold.KingTusk != null)
                        {
                            Vector2 tuskPoint;
                            int stun = kingTuskStunTicks;
                            float ward = cfg != null ? cfg.CounterCooldownSeconds : 1.2f;
                            ReleaseKingTuskHold(self, hold.KingVulture, hold.KingTusk, stun, ward,
                                kingTuskReason, out tuskPoint);
                        }
                        if (hold.Daddy != null)
                        {
                            ReleaseDaddyTentacle(hold.Daddy, hold.Tentacle, cfg.DaddyTentacleStunFrames);
                        }
                        if (hold.Corruption != null)
                        {
                            if (hold.Leg != null)
                            {
                                ReleaseCorruptionLeg(hold.Corruption, hold.Leg, self, cfg.DaddyCorruptionLegStunFrames);
                            }
                            else
                            {
                                RemovePlayerFromCorruption(hold.Corruption, self);
                            }
                        }
                        if (hold.WormGrass != null)
                        {
                            ReleaseWormGrassPlayer(self, hold.WormGrass, cfg, hold.Point);
                        }
                    }
                    catch (Exception ex)
                    {
                        RWProtoPlugin.LogErrorOnce("hazard-hold-release", ex);
                    }
                }
            }
            if (self != null) self.GrabbedByDaddyCorruption = false;
        }
    }
}
