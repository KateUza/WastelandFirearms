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
    /// Rain World gameplay hooks (partial): hazard and ecosystem hooks / counterplay for
    /// DaddyCorruption, DaddyLongLegs, PoleMimic, TentaclePlant, WormGrass, SporePlant,
    /// Centipede.Shock and LizardAI.Update, plus the related gun-hit helpers.
    /// </summary>
    internal static partial class GameHooks
    {
        /// <summary>
        /// release DaddyLongLegs gun handling. The template's 200x damage resistance means the
        /// vanilla Violence path cannot be depleted by a gun's ammo load, so core/tentacle hits
        /// subtract from a separate suppression pool. Violence is still called with damage 0 so
        /// the game keeps knockback, hit reactions and the kill tag; the tentacle path also
        /// decrements DaddyState.tentacleHealth (the appendage-style bookkeeping) and clears the
        /// tentacle grab. When the pool reaches 0 Die() is called explicitly because vanilla
        /// quickDeath is probabilistic and only fires on health < 0.
        /// </summary>
        private static void HandleDaddyHit(Player self, DaddyLongLegs daddy, BodyChunk hitChunk,
            DaddyTentacle tentacle, Vector2 direction, WeaponDef weapon, AntiHazardConfig cfg, float falloff = 1f)
        {
            if (self == null || daddy == null || daddy.dead) return;
            PruneDaddyCorePool(Time.unscaledTime);
            bool tentacleHit = tentacle != null;
            float scale = tentacleHit ? cfg.DaddyTentacleDamageScale : cfg.DaddyCoreDamageScale;
            float incoming = Mathf.Max(0f, weapon.Damage) * Mathf.Max(0f, scale) * Mathf.Max(0f, falloff);
            float remaining;
            if (!DaddyCorePool.TryGetValue(daddy, out remaining) || remaining <= 0f)
            {
                remaining = Mathf.Max(0.1f, cfg.DaddyCoreHealth);
            }

            if (tentacleHit)
            {
                try
                {
                    DaddyLongLegs.DaddyState state = daddy.State as DaddyLongLegs.DaddyState;
                    if (state != null && state.tentacleHealth != null
                        && tentacle.tentacleNumber >= 0 && tentacle.tentacleNumber < state.tentacleHealth.Length)
                    {
                        float divider = daddy.SizeClass ? 2.2f : 1.7f;
                        float tentacleDamage = Mathf.Max(0f, weapon.Damage) * Mathf.Max(0f, cfg.DaddyTentacleDamageScale)
                            * Mathf.Max(0f, falloff) / divider;
                        state.tentacleHealth[tentacle.tentacleNumber] =
                            Mathf.Max(0f, state.tentacleHealth[tentacle.tentacleNumber] - tentacleDamage);
                    }
                }
                catch (Exception ex)
                {
                    RWProtoPlugin.LogErrorOnce("daddy-tentacle-health", ex);
                }
                ReleaseDaddyTentacle(daddy, tentacle, cfg.DaddyTentacleStunFrames);
                daddy.stun = Mathf.Max(daddy.stun, cfg.DaddyTentacleBodyStunFrames);
                daddy.eyesClosed = Mathf.Max(daddy.eyesClosed, 15);
            }
            else
            {
                daddy.stun = Mathf.Max(daddy.stun, cfg.DaddyCoreStunFrames);
                daddy.eyesClosed = Mathf.Max(daddy.eyesClosed, 25);
            }

            try
            {
                // Zero damage keeps the 200x resistance out of the equation. The hit chunk gives
                // vanilla knockback for a core shot; a tentacle hit only staggers the body.
                BodyChunk knockChunk = tentacleHit ? null : (hitChunk != null ? hitChunk : daddy.mainBodyChunk);
                daddy.Violence(self.mainBodyChunk, direction * weapon.Knockback, knockChunk, null,
                    Creature.DamageType.Blunt, 0f, 0f);
            }
            catch (Exception ex)
            {
                RWProtoPlugin.LogErrorOnce("daddy-violence", ex);
            }
            // Vanilla DLL.Stun zeroes/divides the stagger for SizeClass; set the field again after
            // Violence so the light gun stagger is visible for every variant.
            daddy.stun = Mathf.Max(daddy.stun, tentacleHit ? cfg.DaddyTentacleBodyStunFrames : cfg.DaddyCoreStunFrames);

            remaining -= incoming;
            bool killed = remaining <= 0f;
            if (killed)
            {
                DaddyCorePool.Remove(daddy);
                try
                {
                    if (!daddy.dead) daddy.Die();
                }
                catch (Exception ex)
                {
                    RWProtoPlugin.LogErrorOnce("daddy-kill", ex);
                }
            }
            else
            {
                DaddyCorePool[daddy] = remaining;
            }
            // If another damage source already drove the real HealthState to <= 0, finish it
            // deterministically instead of waiting for the quickDeath random roll.
            try
            {
                HealthState health = daddy.State as HealthState;
                if (!daddy.dead && health != null && health.health <= 0f) daddy.Die();
            }
            catch (Exception ex)
            {
                RWProtoPlugin.LogErrorOnce("daddy-health-finish", ex);
            }

            LogAntiHazardHit(self, string.Format(CultureInfo.InvariantCulture,
                "[antiHazard] event=daddy_hit kind={0} tentacle={1} damage={2:0.00} pool={3:0.00} stun={4} killed={5} hpState={6:0.00}",
                tentacleHit ? "tentacle" : "core",
                tentacleHit ? tentacle.tentacleNumber : -1,
                incoming, killed ? 0f : remaining, daddy.stun, killed,
                daddy.State is HealthState ? ((HealthState)daddy.State).health : -1f), killed);
        }

        private static void PruneDaddyCorePool(float now)
        {
            if (now < _daddyNextPruneTime) return;
            _daddyNextPruneTime = now + 2f;
            if (DaddyCorePool.Count == 0) return;
            List<Creature> dead = null;
            foreach (KeyValuePair<Creature, float> pair in DaddyCorePool)
            {
                if (pair.Key == null || pair.Key.dead || pair.Key.room == null)
                {
                    if (dead == null) dead = new List<Creature>();
                    dead.Add(pair.Key);
                }
            }
            if (dead == null) return;
            for (int i = 0; i < dead.Count; i++) DaddyCorePool.Remove(dead[i]);
        }

        private static void ReleaseDaddyTentacle(DaddyLongLegs daddy, DaddyTentacle tentacle, int stunFrames)
        {
            if (tentacle == null) return;
            try
            {
                bool hadGrab = tentacle.grabChunk != null;
                Vector2 soundPos = tentacle.connectedChunk != null ? tentacle.connectedChunk.pos : Vector2.zero;
                try
                {
                    if (tentacle.tChunks != null && tentacle.tChunks.Length > 0)
                    {
                        soundPos = tentacle.Tip.pos;
                    }
                }
                catch
                {
                }
                if (hadGrab) tentacle.grabChunk = null;
                tentacle.stun = Mathf.Max(tentacle.stun, Mathf.Max(0, stunFrames));
                tentacle.SwitchTask(DaddyTentacle.Task.Locomotion);
                if (hadGrab && daddy != null && daddy.room != null)
                {
                    daddy.room.PlaySound(SoundID.Daddy_And_Bro_Tentacle_Release_Creature, soundPos, 0.7f, 1f);
                }
            }
            catch (Exception ex)
            {
                RWProtoPlugin.LogErrorOnce("daddy-tentacle-release", ex);
            }
        }

        /// <summary>
        /// release: release one DaddyCorruption leg (non-Creature, no health/Die). Clears any
        /// GrabbedByDaddyCorruption flag, retracts segments, and removes the player from the
        /// corruption's eatCreatures list and any bulb eatChunk that still points at them.
        /// </summary>
        private static void ReleaseCorruptionLeg(DaddyCorruption corruption, DaddyCorruption.LittleLeg leg,
            Player self, int stunFrames)
        {
            if (leg == null) return;
            try
            {
                BodyChunk grabbed = leg.grabChunk;
                if (grabbed != null)
                {
                    if (grabbed.owner is Creature && grabbed.owner != null)
                    {
                        ((Creature)grabbed.owner).GrabbedByDaddyCorruption = false;
                    }
                    leg.grabChunk = null;
                }
                leg.moveCounter = Mathf.Max(leg.moveCounter, Mathf.Max(0, stunFrames));
                if (leg.segments != null)
                {
                    Vector2 retractTo = leg.myBulb != null ? leg.myBulb.stuckPos : corruption != null ? corruption.room.MiddleOfTile(corruption.bottomLeft) : Vector2.zero;
                    for (int i = 0; i < leg.segments.GetLength(0); i++)
                    {
                        Vector2 pos = leg.segments[i, 0];
                        Vector2 toward = retractTo - pos;
                        if (toward.sqrMagnitude > 0.01f) leg.segments[i, 2] += toward.normalized * 2.5f;
                    }
                }
                if (leg.myBulb != null)
                {
                    leg.myBulb.legReachPos = null;
                    if (self != null && leg.myBulb.eatChunk != null && leg.myBulb.eatChunk.owner == self)
                    {
                        leg.myBulb.eatChunk = null;
                    }
                }
            }
            catch (Exception ex)
            {
                RWProtoPlugin.LogErrorOnce("corruption-leg-release", ex);
            }
            if (self != null) RemovePlayerFromCorruption(corruption, self);
        }

        private static void RemovePlayerFromCorruption(DaddyCorruption corruption, Player self)
        {
            if (corruption == null || self == null) return;
            try
            {
                if (corruption.eatCreatures != null)
                {
                    for (int i = corruption.eatCreatures.Count - 1; i >= 0; i--)
                    {
                        DaddyCorruption.EatenCreature eaten = corruption.eatCreatures[i];
                        if (eaten != null && eaten.creature == self) corruption.eatCreatures.RemoveAt(i);
                    }
                }
                List<DaddyCorruption.Bulb>[,] bulbs = corruption.bulbs;
                bool stillLegHeld = false;
                if (bulbs != null)
                {
                    for (int x = 0; x < bulbs.GetLength(0); x++)
                    {
                        for (int y = 0; y < bulbs.GetLength(1); y++)
                        {
                            List<DaddyCorruption.Bulb> list = bulbs[x, y];
                            if (list == null) continue;
                            for (int k = 0; k < list.Count; k++)
                            {
                                DaddyCorruption.Bulb bulb = list[k];
                                if (bulb == null) continue;
                                if (bulb.leg != null && bulb.leg.grabChunk != null && bulb.leg.grabChunk.owner == self)
                                {
                                    stillLegHeld = true;
                                }
                                if (bulb.eatChunk != null && bulb.eatChunk.owner == self)
                                {
                                    bulb.eatChunk = null;
                                }
                            }
                        }
                    }
                }
                // Keep the game's flag true if another leg of the same corruption still holds
                // the player; CollectTentacleHolds uses it as the cheap leg-scan gate.
                self.GrabbedByDaddyCorruption = stillLegHeld;
            }
            catch (Exception ex)
            {
                RWProtoPlugin.LogErrorOnce("corruption-clear-player", ex);
            }
        }

        private static void ApplyCorruptionBulletHit(Player self, DaddyCorruption corruption,
            DaddyCorruption.Bulb bulb, DaddyCorruption.LittleLeg leg, Vector2 direction, WeaponDef weapon,
            AntiHazardConfig cfg, Vector2 hitPoint, float distanceAlongRay = 0f)
        {
            if (corruption == null) return;
            bool legHit = leg != null;
            bool bulbHit = !legHit && bulb != null;
            if (legHit)
            {
                try
                {
                    ReleaseCorruptionLeg(corruption, leg, self, cfg.DaddyCorruptionLegStunFrames);
                }
                catch (Exception ex)
                {
                    RWProtoPlugin.LogErrorOnce("corruption-leg-hit", ex);
                }
            }
            else if (bulbHit)
            {
                try
                {
                    // Public Bulb fields: close the eye and flash the body for this hit.
                    bulb.closed = Mathf.Max(bulb.closed, 1f);
                    bulb.light = Mathf.Max(bulb.light, 1f);
                }
                catch (Exception ex)
                {
                    RWProtoPlugin.LogErrorOnce("corruption-bulb-hit", ex);
                }
            }

            // release: every hit (bulb body or LittleLeg) feeds the per-instance hit pressure.
            float pressure;
            RegisterCorruptionHit(self, corruption, weapon, cfg, hitPoint, out pressure, distanceAlongRay);
            CorruptionSuppressState state;
            bool suppressed = false;
            if (CorruptionSuppressStates.TryGetValue(corruption, out state))
            {
                suppressed = Time.time < state.SuppressUntil;
            }
            if (legHit)
            {
                LogAntiHazardHit(self, string.Format(CultureInfo.InvariantCulture,
                    "[antiHazard] event=corruption_leg_hit stun={0} segments={1} pressure={2:0.00} suppressed={3}",
                    cfg.DaddyCorruptionLegStunFrames, leg.segments != null ? leg.segments.GetLength(0) : 0,
                    pressure, suppressed), false);
            }
            else if (bulbHit)
            {
                LogAntiHazardHit(self, string.Format(CultureInfo.InvariantCulture,
                    "[antiHazard] event=corruption_bulb_hit pressure={0:0.00} threshold={1:0.00} suppressed={2}",
                    pressure, cfg.DaddyCorruptionSuppressThreshold, suppressed), false);
            }
        }

        /// <summary>
        /// release: accumulate weapon damage per DaddyCorruption instance inside a short window.
        /// Once the threshold is reached, every leg retracts, all holds/eatChunks/eatCreatures
        /// are cleared, and reaching/grabbing is suppressed for daddyCorruptionSuppressSeconds.
        /// </summary>
        private static bool RegisterCorruptionHit(Player self, DaddyCorruption corruption, WeaponDef weapon,
            AntiHazardConfig cfg, Vector2 hitPoint, out float pressure, float distanceAlongRay = 0f)
        {
            pressure = 0f;
            if (corruption == null || cfg == null || !cfg.Enabled || !cfg.DaddyEnabled) return false;
            float now = Time.time;
            CorruptionSuppressState state;
            if (!CorruptionSuppressStates.TryGetValue(corruption, out state))
            {
                state = new CorruptionSuppressState();
                CorruptionSuppressStates[corruption] = state;
            }
            float window = Mathf.Max(0.05f, cfg.DaddyCorruptionSuppressWindowSeconds);
            if (state.LastHitTime <= 0f || now - state.LastHitTime > window)
            {
                state.Pressure = 0f;
                state.HitCount = 0;
            }
            state.LastHitTime = now;
            state.Pressure += weapon != null
                ? Mathf.Max(0f, weapon.Damage) * WeaponSystem.DamageFalloffMultiplier(weapon, distanceAlongRay)
                : 0f;
            state.HitCount++;
            pressure = state.Pressure;
            if (!cfg.DaddyCorruptionSuppressEnabled) return false;
            if (state.Pressure + 0.0001f < cfg.DaddyCorruptionSuppressThreshold) return false;

            int hits = state.HitCount;
            bool extending = now < state.SuppressUntil;
            state.SuppressUntil = Mathf.Max(state.SuppressUntil,
                now + Mathf.Max(0.1f, cfg.DaddyCorruptionSuppressSeconds));
            state.Pressure = 0f;
            state.HitCount = 0;
            int legs;
            int bulbs;
            ApplyCorruptionSuppression(corruption, cfg, self, out legs, out bulbs);
            LogAntiHazardHit(self, string.Format(CultureInfo.InvariantCulture,
                "[antiHazard] event=corruption_suppressed corruption={0} hits={1} threshold={2:0.00} seconds={3:0.0} extended={4} legs={5} bulbs={6} point=({7:0},{8:0})",
                corruption.GetHashCode(), hits, cfg.DaddyCorruptionSuppressThreshold,
                cfg.DaddyCorruptionSuppressSeconds, extending, legs, bulbs, hitPoint.x, hitPoint.y), true);
            return true;
        }

        private static void ApplyCorruptionSuppression(DaddyCorruption corruption, AntiHazardConfig cfg,
            Player self, out int legs, out int bulbs)
        {
            legs = 0;
            bulbs = 0;
            if (corruption == null) return;
            try
            {
                List<DaddyCorruption.Bulb>[,] grid = corruption.bulbs;
                if (grid != null)
                {
                    for (int bx = 0; bx < grid.GetLength(0); bx++)
                    {
                        for (int by = 0; by < grid.GetLength(1); by++)
                        {
                            List<DaddyCorruption.Bulb> list = grid[bx, by];
                            if (list == null) continue;
                            for (int k = 0; k < list.Count; k++)
                            {
                                DaddyCorruption.Bulb bulb = list[k];
                                if (bulb == null) continue;
                                bulbs++;
                                bulb.legReachPos = null;
                                bulb.eatChunk = null;
                                bulb.closed = 1f;
                                bulb.light = 0f;
                                if (bulb.leg == null) continue;
                                legs++;
                                try
                                {
                                    ReleaseCorruptionLeg(corruption, bulb.leg, self, cfg.DaddyCorruptionLegStunFrames);
                                }
                                catch (Exception ex)
                                {
                                    RWProtoPlugin.LogErrorOnce("corruption-suppress-leg", ex);
                                }
                                RetractCorruptionLeg(bulb.leg, cfg.DaddyCorruptionSuppressRetractSpeed);
                            }
                        }
                    }
                }
            }
            catch (Exception ex)
            {
                RWProtoPlugin.LogErrorOnce("corruption-suppress-scan", ex);
            }
            try
            {
                if (corruption.eatCreatures != null) corruption.eatCreatures.Clear();
            }
            catch (Exception ex)
            {
                RWProtoPlugin.LogErrorOnce("corruption-suppress-eat", ex);
            }
            if (self != null)
            {
                RemovePlayerFromCorruption(corruption, self);
                self.GrabbedByDaddyCorruption = false;
            }
            try
            {
                HitFxConfig fx = RWConfig.Current.HitFx;
                Room room = corruption.room;
                if (room != null && fx.Enabled && fx.SoundEnabled)
                {
                    Vector2 point = self != null ? self.mainBodyChunk.pos : room.MiddleOfTile(corruption.bottomLeft);
                    room.PlaySound(SoundID.Daddy_React_To_Noise, point, 0.7f, 0.85f);
                }
            }
            catch (Exception ex)
            {
                RWProtoPlugin.LogErrorOnce("corruption-suppress-sound", ex);
            }
        }

        /// <summary>Per-tick hold while suppression is active: keep every leg pulled home and
        /// every grab/eat target cleared without letting vanilla re-establish a hold.</summary>
        private static void MaintainCorruptionSuppression(DaddyCorruption corruption, AntiHazardConfig cfg)
        {
            if (corruption == null || corruption.room == null) return;
            List<DaddyCorruption.Bulb>[,] grid = corruption.bulbs;
            if (grid != null)
            {
                for (int bx = 0; bx < grid.GetLength(0); bx++)
                {
                    for (int by = 0; by < grid.GetLength(1); by++)
                    {
                        List<DaddyCorruption.Bulb> list = grid[bx, by];
                        if (list == null) continue;
                        for (int k = 0; k < list.Count; k++)
                        {
                            DaddyCorruption.Bulb bulb = list[k];
                            if (bulb == null) continue;
                            bulb.legReachPos = null;
                            bulb.eatChunk = null;
                            bulb.closed = Mathf.Max(bulb.closed, 0.85f);
                            bulb.light = 0f;
                            if (bulb.leg != null)
                            {
                                ClearCorruptionLegGrab(bulb.leg);
                                RetractCorruptionLeg(bulb.leg, cfg.DaddyCorruptionSuppressRetractSpeed);
                            }
                        }
                    }
                }
            }
            try
            {
                if (corruption.eatCreatures != null) corruption.eatCreatures.Clear();
            }
            catch (Exception ex)
            {
                RWProtoPlugin.LogErrorOnce("corruption-maintain-eat", ex);
            }
        }

        private static void ClearCorruptionLegGrab(DaddyCorruption.LittleLeg leg)
        {
            if (leg == null) return;
            BodyChunk grabbed = leg.grabChunk;
            if (grabbed != null)
            {
                if (grabbed.owner is Creature)
                {
                    ((Creature)grabbed.owner).GrabbedByDaddyCorruption = false;
                }
                leg.grabChunk = null;
            }
            if (leg.myBulb != null)
            {
                leg.myBulb.legReachPos = null;
                leg.myBulb.eatChunk = null;
            }
        }

        /// <summary>
        /// Pull every segment toward the bulb root with a bounded inward velocity. The chain has
        /// a fixed segment count/spacing, so this coils it tightly against the wall instead of
        /// reaching into the room. Also keeps moveCounter positive so vanilla does not add the
        /// idle random wiggle.
        /// </summary>
        private static void RetractCorruptionLeg(DaddyCorruption.LittleLeg leg, float speed)
        {
            if (leg == null || leg.segments == null) return;
            Vector2 anchor;
            if (leg.myBulb != null)
            {
                anchor = leg.myBulb.stuckPos;
            }
            else if (leg.owner != null && leg.owner.room != null)
            {
                anchor = leg.owner.room.MiddleOfTile(leg.owner.bottomLeft);
            }
            else
            {
                return;
            }
            int count = leg.segments.GetLength(0);
            for (int i = 0; i < count; i++)
            {
                Vector2 pos = leg.segments[i, 0];
                Vector2 toAnchor = anchor - pos;
                float distance = toAnchor.magnitude;
                if (distance < 0.5f) continue;
                Vector2 dir = toAnchor / distance;
                float along = Vector2.Dot(leg.segments[i, 2], dir);
                if (along < speed) leg.segments[i, 2] += dir * (speed - along);
            }
            if (leg.moveCounter < 60) leg.moveCounter = 60;
        }

        private static void PruneCorruptionSuppressStates(float now)
        {
            if (now < _corruptionNextPruneTime) return;
            _corruptionNextPruneTime = now + 2f;
            if (CorruptionSuppressStates.Count == 0) return;
            List<DaddyCorruption> dead = null;
            foreach (KeyValuePair<DaddyCorruption, CorruptionSuppressState> pair in CorruptionSuppressStates)
            {
                DaddyCorruption corruption = pair.Key;
                CorruptionSuppressState state = pair.Value;
                if (corruption == null) continue;
                if (corruption.room == null
                    || (now > state.SuppressUntil && now - state.LastHitTime > 5f))
                {
                    if (dead == null) dead = new List<DaddyCorruption>();
                    dead.Add(corruption);
                }
            }
            if (dead == null) return;
            for (int i = 0; i < dead.Count; i++) CorruptionSuppressStates.Remove(dead[i]);
        }

        private static void CorruptionUpdate(On.DaddyCorruption.orig_Update orig, DaddyCorruption self, bool eu)
        {
            orig(self, eu);
            try
            {
                if (self == null || self.room == null) return;
                AntiHazardConfig cfg = RWConfig.Current.AntiHazard;
                if (!cfg.Enabled || !cfg.DaddyEnabled) return;
                float now = Time.time;
                PruneCorruptionSuppressStates(now);
                if (!cfg.DaddyCorruptionSuppressEnabled) return;
                CorruptionSuppressState state;
                if (CorruptionSuppressStates.TryGetValue(self, out state) && now < state.SuppressUntil)
                {
                    MaintainCorruptionSuppression(self, cfg);
                }
            }
            catch (Exception ex)
            {
                RWProtoPlugin.LogErrorOnce("corruption-suppress-update", ex);
            }
        }

        private static void CorruptionLittleLegUpdate(On.DaddyCorruption.LittleLeg.orig_Update orig,
            DaddyCorruption.LittleLeg self, bool eu)
        {
            bool suppressed = false;
            if (self != null && self.owner != null)
            {
                try
                {
                    AntiHazardConfig cfg = RWConfig.Current.AntiHazard;
                    CorruptionSuppressState state;
                    if (cfg.Enabled && cfg.DaddyEnabled && cfg.DaddyCorruptionSuppressEnabled
                        && CorruptionSuppressStates.TryGetValue(self.owner, out state)
                        && Time.time < state.SuppressUntil)
                    {
                        suppressed = true;
                        // Prefix: stop target-seeking and drop any hold before vanilla runs.
                        if (self.myBulb != null) self.myBulb.legReachPos = null;
                        ClearCorruptionLegGrab(self);
                    }
                }
                catch (Exception ex)
                {
                    RWProtoPlugin.LogErrorOnce("corruption-suppress-leg-pre", ex);
                }
            }
            orig(self, eu);
            if (suppressed)
            {
                try
                {
                    // Post: vanilla may have re-grabbed on the tip this tick; clear it before
                    // any other system sees the flag, then pull the leg home.
                    ClearCorruptionLegGrab(self);
                    RetractCorruptionLeg(self, RWConfig.Current.AntiHazard.DaddyCorruptionSuppressRetractSpeed);
                }
                catch (Exception ex)
                {
                    RWProtoPlugin.LogErrorOnce("corruption-suppress-leg-post", ex);
                }
            }
        }

        private static void PlayCorruptionHitSound(Room room, Vector2 point, AntiHazardConfig cfg)
        {
            if (cfg == null || room == null) return;
            HitFxConfig fx = RWConfig.Current.HitFx;
            if (!fx.Enabled || !fx.SoundEnabled) return;
            try
            {
                room.PlaySound(SoundID.Daddy_React_To_Tentacle_Touch, point,
                    Mathf.Clamp01(cfg.DaddyCorruptionHitSoundVolume),
                    Mathf.Clamp(cfg.DaddyCorruptionHitSoundPitch, 0.5f, 2f));
            }
            catch (Exception ex)
            {
                RWProtoPlugin.LogErrorOnce("corruption-hit-sound", ex);
            }
        }

        /// <summary>
        /// release: clears a SporePlant without entering vanilla HitByWeapon -> BeeTrigger ->
        /// ReleaseBees. Pacify first (stops bee spawning and aggro), destroy the free bees
        /// currently owned by the hive, drop the stalk, mark the abstract consumable consumed so the
        /// hive does not respawn, then remove both the abstract entity and the realized body.
        /// </summary>
        private static void ClearSporePlant(Player self, SporePlant plant, AntiHazardConfig cfg)
        {
            if (plant == null || plant.room == null) return;
            Room room = plant.room;
            Vector2 point = plant.firstChunk != null ? plant.firstChunk.pos : Vector2.zero;
            int bees = 0;
            bool hadBees = plant.bees != null && plant.bees.Count > 0;
            try
            {
                plant.Pacify();
                plant.Used = true;
                plant.canBeHitByWeapons = false;
                if (plant.bees != null)
                {
                    // Bee.Destroy() removes itself from owner.bees, so walk backwards.
                    for (int i = plant.bees.Count - 1; i >= 0; i--)
                    {
                        SporePlant.Bee bee = plant.bees[i];
                        if (bee == null) continue;
                        bee.Destroy();
                        bees++;
                    }
                    plant.bees.Clear();
                }
                if (plant.stalk != null) plant.stalk.Destroy();
                if (plant.AbstrSporePlant != null) plant.AbstrSporePlant.Consume();
                if (plant.abstractPhysicalObject != null) plant.abstractPhysicalObject.Destroy();
                plant.Destroy();
            }
            catch (Exception ex)
            {
                RWProtoPlugin.LogErrorOnce("sporeplant-clear-body", ex);
            }
            if (self != null)
            {
                LogAntiHazardHit(self, string.Format(CultureInfo.InvariantCulture,
                    "[antiHazard] event=sporeplant_cleared pos=({0:0},{1:0}) bees={2} hadBees={3} pad={4:0.0} room={5}",
                    point.x, point.y, bees, hadBees ? "true" : "false",
                    cfg != null ? cfg.SporePlantHitPadding : 0f,
                    room.abstractRoom != null ? room.abstractRoom.name : "room"), true);
            }
        }

        private static void PlaySporePlantPopSound(Room room, Vector2 point)
        {
            if (room == null) return;
            try
            {
                room.PlaySound(SoundID.Seed_Cob_Pop, point, 0.75f,
                    1.1f + UnityEngine.Random.value * 0.12f);
                room.PlaySound(SoundID.Spore_Bee_Spark, point, 0.3f, 1.35f);
            }
            catch (Exception ex)
            {
                RWProtoPlugin.LogErrorOnce("sporeplant-pop-sound", ex);
            }
        }

        /// <summary>
        /// Force the PoleMimic out of pole disguise and into an alerted, stunned state. Fields are
        /// verified public in §12.1 (mimic, mimicDelayCounter, tipAttached, angeredAndAggressive);
        /// Stun(int) also releases grasps[0] via PoleMimic.Stun.
        /// </summary>
        internal static void RevealPoleMimic(PoleMimic mimic, AntiHazardConfig cfg)
        {
            if (mimic == null) return;
            try
            {
                mimic.mimic = 0f;
                mimic.mimicDelayCounter = 0;
                mimic.tipAttached = false;
                if (cfg.PoleMimicAngerFrames > mimic.angeredAndAggressive)
                {
                    mimic.angeredAndAggressive = cfg.PoleMimicAngerFrames;
                }
                if (cfg.PoleMimicRevealStunFrames > 0)
                {
                    mimic.Stun(cfg.PoleMimicRevealStunFrames);
                }
            }
            catch (Exception ex)
            {
                RWProtoPlugin.LogErrorOnce("polemimic-reveal", ex);
            }
        }

        /// <summary>
        /// A HealthState at exactly 0 does not satisfy Creature.quickDeath's "health &lt; 0" check
        /// in this game build, and PoleMimic's own low-health path only retracts into the den.
        /// Finish an already-lethal hit so two 0.5-damage shots reliably kill the PoleMimic.
        /// </summary>
        internal static void FinishLethalPoleMimic(PoleMimic mimic)
        {
            if (mimic == null || mimic.dead) return;
            try
            {
                HealthState health = mimic.State as HealthState;
                if (health != null && health.health <= 0f)
                {
                    mimic.Die();
                }
            }
            catch (Exception ex)
            {
                RWProtoPlugin.LogErrorOnce("polemimic-finish", ex);
            }
        }

        // ------------------------------------------------------------------ release TentaclePlant gun counterplay

        private static bool TryGetTentaclePlantSuppression(TentaclePlant plant,
            out TentaclePlantSuppressState state)
        {
            state = null;
            if (plant == null) return false;
            if (!TentaclePlantSuppressions.TryGetValue(plant, out state) || state == null) return false;
            if (plant.dead || plant.room == null || Time.time >= state.SuppressUntil)
            {
                TentaclePlantSuppressions.Remove(plant);
                state = null;
                return false;
            }
            return true;
        }

        private static bool IsTentaclePlantSuppressed(TentaclePlant plant)
        {
            TentaclePlantSuppressState state;
            return TryGetTentaclePlantSuppression(plant, out state);
        }

        /// <summary>
        /// release: drives plant.extended from StartExtended to 0 over RetractSeconds so the
        /// tentacle's own retractFac pulls every tChunk smoothly back to the root. The chunks'
        /// pos/lastPos are never teleported by this mod; vanilla TentacleChunk.Update copies
        /// lastPos = pos before moving (Tentacle.decompiled.cs:156-158), and the safety pass
        /// below only trims a single-tick jump to 30px so DrawSprites cannot connect a long
        /// segment (anti-streak).
        /// </summary>
        private static void ApplyTentaclePlantSuppression(TentaclePlant plant, TentaclePlantSuppressState state)
        {
            if (plant == null || state == null) return;
            plant.attack = 0f;
            plant.canGrab = 0f;
            float retractSeconds = Mathf.Max(0.01f, state.RetractSeconds);
            float progress = Mathf.Clamp01((Time.time - state.StartTime) / retractSeconds);
            float target = Mathf.Lerp(state.StartExtended, 0f, progress);
            plant.extended = target;
            if (plant.tentacle != null) plant.tentacle.retractFac = 1f - target;
        }

        private static void KeepTentaclePlantChunksContinuous(TentaclePlant plant)
        {
            if (plant == null || plant.tentacle == null || plant.tentacle.tChunks == null) return;
            Tentacle.TentacleChunk[] chunks = plant.tentacle.tChunks;
            for (int i = 0; i < chunks.Length; i++)
            {
                Tentacle.TentacleChunk chunk = chunks[i];
                if (chunk == null) continue;
                Vector2 delta = chunk.pos - chunk.lastPos;
                if (delta.sqrMagnitude > 900f)
                {
                    chunk.lastPos = chunk.pos - Vector2.ClampMagnitude(delta, 30f);
                }
            }
        }

        private static void TentaclePlantUpdate(On.TentaclePlant.orig_Update orig, TentaclePlant self, bool eu)
        {
            TentaclePlantSuppressState state;
            bool suppressed = TryGetTentaclePlantSuppression(self, out state);
            if (suppressed) ApplyTentaclePlantSuppression(self, state);
            orig(self, eu);
            if (self == null) return;
            TentaclePlantSuppressState after;
            if (TryGetTentaclePlantSuppression(self, out after))
            {
                ApplyTentaclePlantSuppression(self, after);
                KeepTentaclePlantChunksContinuous(self);
            }
            if (self.dead || self.room == null) TentaclePlantSuppressions.Remove(self);
        }

        private static void TentaclePlantCollide(On.TentaclePlant.orig_Collide orig, TentaclePlant self,
            PhysicalObject otherObject, int myChunk, int otherChunk)
        {
            if (IsTentaclePlantSuppressed(self)) return;
            orig(self, otherObject, myChunk, otherChunk);
        }

        private static void HandleTentaclePlantHit(Player self, TentaclePlant plant, AntiHazardConfig cfg)
        {
            if (plant == null || cfg == null || !cfg.TentaclePlantGunEnabled) return;
            try
            {
                HealthState health = plant.State as HealthState;
                bool lethal = health != null && health.health <= 0f;
                plant.attack = 0f;
                plant.canGrab = 0f;
                try
                {
                    plant.ReleaseGrasp(0);
                }
                catch (Exception ex)
                {
                    RWProtoPlugin.LogErrorOnce("tentacle-plant-release", ex);
                }
                float now = Time.time;
                if (lethal)
                {
                    plant.extended = 0f;
                    if (plant.tentacle != null) plant.tentacle.retractFac = 1f;
                    TentaclePlantSuppressions.Remove(plant);
                    if (!plant.dead) plant.Die();
                    LogAntiHazardHit(self, string.Format(CultureInfo.InvariantCulture,
                        "[antiHazard] event=tentacle_plant_hit health={0:0.00} lethal=true stun={1} extended={2:0.00}",
                        health != null ? health.health : -1f, plant.stun, plant.extended), true);
                    return;
                }
                if (cfg.TentaclePlantHitStunFrames > 0)
                {
                    plant.stun = Mathf.Max(plant.stun, cfg.TentaclePlantHitStunFrames);
                }
                TentaclePlantSuppressState state;
                if (!TryGetTentaclePlantSuppression(plant, out state) || state == null)
                {
                    state = new TentaclePlantSuppressState
                    {
                        StartTime = now,
                        StartExtended = plant.extended,
                        SuppressUntil = now + Mathf.Max(0.01f, cfg.TentaclePlantSuppressSeconds),
                        RetractSeconds = Mathf.Max(0.01f, cfg.TentaclePlantRetractSeconds)
                    };
                    TentaclePlantSuppressions[plant] = state;
                }
                else
                {
                    // Repeated fire refreshes the 5s hold but must not restart the visible retract
                    // from the current extended value (which could let it pop back out).
                    state.SuppressUntil = now + Mathf.Max(0.01f, cfg.TentaclePlantSuppressSeconds);
                    state.StartTime = now;
                    state.StartExtended = plant.extended;
                    state.RetractSeconds = Mathf.Max(0.01f, cfg.TentaclePlantRetractSeconds);
                }
                ApplyTentaclePlantSuppression(plant, state);
                LogAntiHazardHit(self, string.Format(CultureInfo.InvariantCulture,
                    "[antiHazard] event=tentacleplant_suppressed health={0:0.00} stun={1} extended={2:0.00} retract={3:0.00}s suppress={4:0.00}s",
                    health != null ? health.health : -1f, plant.stun, plant.extended,
                    cfg.TentaclePlantRetractSeconds, cfg.TentaclePlantSuppressSeconds), false);
            }
            catch (Exception ex)
            {
                RWProtoPlugin.LogErrorOnce("tentacle-plant-hit", ex);
            }
        }

        // ------------------------------------------------------------------ release WormGrass bridge

        private static void PruneHazardState(float now)
        {
            if (now < _hazardNextPruneTime) return;
            _hazardNextPruneTime = now + 2f;
            if (WormGrassSuppressUntil.Count > 0)
            {
                List<object> expiredGrass = null;
                foreach (KeyValuePair<object, float> pair in WormGrassSuppressUntil)
                {
                    UpdatableAndDeletable ud = pair.Key as UpdatableAndDeletable;
                    // Keep the entry through the 0.50s restore animation; WormGrassIsSuppressed
                    // reports false as soon as the hold timer expires, but the entry is still
                    // needed for WormGrassIsRestoring / pruning bookkeeping.
                    if (pair.Key == null || ud == null || ud.room == null
                        || pair.Value + WormGrassRestoreSeconds() + 0.5f <= now)
                    {
                        if (expiredGrass == null) expiredGrass = new List<object>();
                        expiredGrass.Add(pair.Key);
                    }
                }
                if (expiredGrass != null)
                {
                    for (int i = 0; i < expiredGrass.Count; i++)
                    {
                        WormGrassSuppressUntil.Remove(expiredGrass[i]);
                        WormGrassSuppressStart.Remove(expiredGrass[i]);
                    }
                }
            }
            if (WormGrassWormAnimations.Count > 0)
            {
                List<object> staleWorms = null;
                foreach (KeyValuePair<object, WormGrassWormAnimation> pair in WormGrassWormAnimations)
                {
                    UpdatableAndDeletable ud = pair.Key as UpdatableAndDeletable;
                    if (pair.Key == null || ud == null || ud.room == null || ud.slatedForDeletetion)
                    {
                        if (staleWorms == null) staleWorms = new List<object>();
                        staleWorms.Add(pair.Key);
                    }
                }
                if (staleWorms != null)
                {
                    for (int i = 0; i < staleWorms.Count; i++) WormGrassWormAnimations.Remove(staleWorms[i]);
                }
            }
            if (TentaclePlantSuppressions.Count > 0)
            {
                List<TentaclePlant> expiredPlants = null;
                foreach (KeyValuePair<TentaclePlant, TentaclePlantSuppressState> pair in TentaclePlantSuppressions)
                {
                    if (pair.Key == null || pair.Value == null || pair.Key.room == null
                        || pair.Value.SuppressUntil <= now)
                    {
                        if (expiredPlants == null) expiredPlants = new List<TentaclePlant>();
                        expiredPlants.Add(pair.Key);
                    }
                }
                if (expiredPlants != null)
                {
                    for (int i = 0; i < expiredPlants.Count; i++) TentaclePlantSuppressions.Remove(expiredPlants[i]);
                }
            }
        }

        internal static bool IsWormGrassObject(object obj)
        {
            return obj != null && WormGrassType != null && WormGrassType.IsInstanceOfType(obj);
        }

        private static object WormGrassOwnerOfPatch(object patch)
        {
            if (patch == null || WormGrassPatchOwnerField == null) return null;
            return WormGrassPatchOwnerField.GetValue(patch);
        }

        private static object WormGrassOwnerOfWorm(object worm)
        {
            if (worm == null || WormGrassWormOwnerField == null) return null;
            return WormGrassWormOwnerField.GetValue(worm);
        }

        private static void WormGrassClearTracked(object patch)
        {
            IList tracked = GetList(WormGrassPatchTrackedField, patch);
            if (tracked != null) tracked.Clear();
        }

        private static bool WormGrassIsSuppressed(object wg)
        {
            if (wg == null) return false;
            float until;
            if (!WormGrassSuppressUntil.TryGetValue(wg, out until)) return false;
            return Time.time < until;
        }

        private static float WormGrassRestoreSeconds()
        {
            AntiHazardConfig cfg = RWConfig.Current != null ? RWConfig.Current.AntiHazard : null;
            return cfg != null ? Mathf.Max(0.05f, cfg.WormGrassRestoreSeconds) : 0.5f;
        }

        private static float WormGrassRetractSeconds()
        {
            AntiHazardConfig cfg = RWConfig.Current != null ? RWConfig.Current.AntiHazard : null;
            return cfg != null ? Mathf.Max(0.05f, cfg.WormGrassRetractSeconds) : 0.35f;
        }

        /// <summary>
        /// release post-hook for vanilla Worm.Reset (called whenever a culled worm returns to view
        /// and from WormGrass.Update when cosmetic worms are rebuilt, WormGrass.cs:162, :1017).
        /// If this worm's WormGrass is still suppressed and the retract window has elapsed, rewrite
        /// pos, lastPos and every segment/lastPos to the flattened body immediately, so DrawSprites
        /// cannot render one upright frame before the next Worm.Update.
        /// </summary>
        private static void SnapWormGrassReset(object worm)
        {
            if (worm == null) return;
            object wg = WormGrassOwnerOfWorm(worm);
            if (wg == null) return;
            float until;
            if (!WormGrassSuppressUntil.TryGetValue(wg, out until) || Time.time >= until) return;
            float start;
            if (!WormGrassSuppressStart.TryGetValue(wg, out start)) return;
            if (!WormGrassResetRules.ShouldSnapFlattened(true, Time.time, start, WormGrassRetractSeconds()))
            {
                return;
            }
            Vector2 basePos = GetReflectedVector2(WormGrassWormBasePosField, worm);
            Vector2 belowGround = GetReflectedVector2(WormGrassWormBelowGroundField, worm);
            if (belowGround == Vector2.zero) belowGround = basePos + new Vector2(0f, -10f);
            SetReflectedField(WormGrassWormPosField, worm, basePos);
            SetReflectedField(WormGrassWormLastPosField, worm, basePos);
            SetReflectedField(WormGrassWormVelField, worm, Vector2.zero);
            Array segments = GetArray(WormGrassWormSegmentsField, worm);
            if (segments == null) return;
            for (int i = 0; i < segments.Length; i++)
            {
                object segment = segments.GetValue(i);
                if (segment == null) continue;
                Vector2 position = WormGrassResetRules.SegmentPosition(i, segments.Length, basePos, belowGround);
                SetReflectedField(WormGrassSegmentPosField, segment, position);
                SetReflectedField(WormGrassSegmentLastPosField, segment, position);
            }
        }

        private static bool WormGrassIsRestoring(object wg)
        {
            if (wg == null) return false;
            float until;
            if (!WormGrassSuppressUntil.TryGetValue(wg, out until)) return false;
            float now = Time.time;
            return now >= until && now < until + WormGrassRestoreSeconds();
        }

        private static bool WormGrassIsActive(object wg)
        {
            return WormGrassIsSuppressed(wg) || WormGrassIsRestoring(wg);
        }

        private static bool WormGrassWormHasAnimation(object worm)
        {
            return worm != null && WormGrassWormAnimations.ContainsKey(worm);
        }

        private static int WormGrassWormCount(object wg)
        {
            int count = 0;
            IList worms = GetList(WormGrassWormsField, wg);
            if (worms != null) count += worms.Count;
            IList cosmetic = GetList(WormGrassCosmeticWormsField, wg);
            if (cosmetic != null) count += cosmetic.Count;
            return count;
        }

        private static void MaintainWormGrassSuppression(object wg)
        {
            if (wg == null) return;
            IList patches = GetList(WormGrassPatchesField, wg);
            if (patches != null)
            {
                for (int i = 0; i < patches.Count; i++)
                {
                    object patch = patches[i];
                    if (patch != null) WormGrassClearTracked(patch);
                }
            }
            IList worms = GetList(WormGrassWormsField, wg);
            if (worms != null)
            {
                for (int i = 0; i < worms.Count; i++) PrepareWormGrassWorm(worms[i], true);
            }
            IList cosmetic = GetList(WormGrassCosmeticWormsField, wg);
            if (cosmetic != null)
            {
                for (int i = 0; i < cosmetic.Count; i++) PrepareWormGrassWorm(cosmetic[i], true);
            }
        }

        /// <summary>
        /// release: clears gameplay state and snapshots the current body shape before vanilla
        /// moves the worm. No position is teleported here; AdvanceWormGrassWormAnimation does
        /// the actual 0.35s retract / 0.50s restore interpolation.
        /// </summary>
        private static void PrepareWormGrassWorm(object worm, bool suppressed)
        {
            if (worm == null) return;
            bool hasAnimation = WormGrassWormHasAnimation(worm);
            if (!suppressed && !hasAnimation) return;

            Vector2 basePos = GetReflectedVector2(WormGrassWormBasePosField, worm);
            WormGrassWormAnimation animation;
            if (!WormGrassWormAnimations.TryGetValue(worm, out animation))
            {
                animation = CaptureWormGrassAnimation(worm, suppressed);
                WormGrassWormAnimations[worm] = animation;
            }
            else if (animation.Retracting != suppressed || WormGrassWasExternallyMoved(worm, animation))
            {
                // A new suppression can arrive while the grass is still extending, the hold
                // timer can expire while it is retracted, or vanilla can Reset() a cosmetic
                // worm when the camera changes. Re-snapshot the live shape in all three cases.
                FillWormGrassAnimation(worm, animation, suppressed);
            }

            SetReflectedField(WormGrassWormAttachedField, worm, null);
            SetReflectedField(WormGrassWormFocusField, worm, null);
            SetReflectedField(WormGrassWormDragField, worm, 0f);
            SetReflectedField(WormGrassWormExcitementField, worm, 0f);
            SetReflectedField(WormGrassWormVelField, worm, Vector2.zero);
            try
            {
                // Warn the vanilla Update where the tip is heading, but keep our own
                // interpolated position authoritative in the post hook.
                SetReflectedField(WormGrassWormStuckField, worm, suppressed ? (object)basePos : null);
            }
            catch (Exception ex)
            {
                RWProtoPlugin.LogErrorOnce("wormgrass-stuck-field", ex);
            }
        }

        private static bool WormGrassWasExternallyMoved(object worm, WormGrassWormAnimation animation)
        {
            if (worm == null || animation == null) return false;
            Vector2 basePos = GetReflectedVector2(WormGrassWormBasePosField, worm);
            float length = Mathf.Max(0f, GetReflectedFloat(WormGrassWormLengthField, worm));
            Vector2 target = animation.Retracting
                ? basePos
                : basePos + new Vector2(0f, length);
            Vector2 expected = Vector2.Lerp(animation.StartPos, target, animation.Progress);
            Vector2 actual = GetReflectedVector2(WormGrassWormPosField, worm);
            return (actual - expected).sqrMagnitude > 36f;
        }

        private static WormGrassWormAnimation CaptureWormGrassAnimation(object worm, bool retracting)
        {
            WormGrassWormAnimation animation = new WormGrassWormAnimation();
            FillWormGrassAnimation(worm, animation, retracting);
            return animation;
        }

        private static void FillWormGrassAnimation(object worm, WormGrassWormAnimation animation, bool retracting)
        {
            AntiHazardConfig cfg = RWConfig.Current != null ? RWConfig.Current.AntiHazard : null;
            float seconds = retracting
                ? (cfg != null ? cfg.WormGrassRetractSeconds : 0.35f)
                : (cfg != null ? cfg.WormGrassRestoreSeconds : 0.5f);
            animation.Retracting = retracting;
            animation.Progress = 0f;
            animation.Ticks = Mathf.Max(1f, Mathf.Round(seconds * 40f));
            animation.StartPos = GetReflectedVector2(WormGrassWormPosField, worm);
            Array segments = GetArray(WormGrassWormSegmentsField, worm);
            if (segments == null)
            {
                animation.StartSegments = new Vector2[0];
                return;
            }
            animation.StartSegments = new Vector2[segments.Length];
            for (int i = 0; i < segments.Length; i++)
            {
                object seg = segments.GetValue(i);
                if (seg == null) continue;
                animation.StartSegments[i] = GetReflectedVector2(WormGrassSegmentPosField, seg);
            }
        }

        private static void AdvanceWormGrassWormAnimation(object worm, bool suppressed)
        {
            if (worm == null) return;
            WormGrassWormAnimation animation;
            if (!WormGrassWormAnimations.TryGetValue(worm, out animation)) return;
            if (animation.Retracting != suppressed)
            {
                // Defensive fallback; the pre hook normally re-snapshots the direction change.
                FillWormGrassAnimation(worm, animation, suppressed);
            }
            // release: the retract height comes from the hit timestamp, not a per-tick
            // accumulator. Returning to view after a camera switch makes vanilla
            // WormGrass.Worm.Reset() snap a cosmetic worm upright; a worm whose hit is
            // already older than retractSeconds now lands directly on the flattened height
            // (progress clamps to 1) instead of replaying the retract animation.
            float now = Time.time;
            object wg = WormGrassOwnerOfWorm(worm);
            float current;
            if (suppressed)
            {
                float startTime;
                if (wg != null && WormGrassSuppressStart.TryGetValue(wg, out startTime))
                {
                    current = WormGrassMotionRules.Progress(true, now, startTime, 0f,
                        WormGrassRetractSeconds(), WormGrassRestoreSeconds());
                }
                else
                {
                    // Defensive fallback for a suppression without a recorded timestamp.
                    current = Mathf.Min(1f, animation.Progress + 1f / Mathf.Max(1f, animation.Ticks));
                }
            }
            else
            {
                float until;
                if (wg != null && WormGrassSuppressUntil.TryGetValue(wg, out until))
                {
                    current = WormGrassMotionRules.Progress(false, now, 0f, until,
                        WormGrassRetractSeconds(), WormGrassRestoreSeconds());
                }
                else
                {
                    current = 1f;
                }
            }
            current = Mathf.Clamp01(current);
            // Progress is monotonic inside one animation; FillWormGrassAnimation resets it to 0
            // only when the direction changes or vanilla moved the worm, and the timestamp
            // target still decides the true height on that first post-switch frame.
            if (current < animation.Progress) current = animation.Progress;
            float previous = animation.Progress;
            animation.Progress = current;
            ApplyWormGrassAnimation(worm, animation, previous, current);
            if (!animation.Retracting && current >= 1f)
            {
                WormGrassWormAnimations.Remove(worm);
            }
        }

        private static void ApplyWormGrassAnimation(object worm, WormGrassWormAnimation animation,
            float previous, float current)
        {
            // release: when the timestamp target is already at the end of the timeline, snap
            // lastPos to the target too. Otherwise the 40 Hz DrawSprites interpolation would
            // show one frame stretched back to the pre-camera-reset upright shape.
            if (current >= 1f) previous = current;
            Vector2 basePos = GetReflectedVector2(WormGrassWormBasePosField, worm);
            Vector2 belowGround = GetReflectedVector2(WormGrassWormBelowGroundField, worm);
            if (belowGround == Vector2.zero) belowGround = basePos + new Vector2(0f, -10f);
            float length = Mathf.Max(0f, GetReflectedFloat(WormGrassWormLengthField, worm));
            Vector2 tipTarget = animation.Retracting
                ? basePos
                : basePos + new Vector2(0f, length);
            Vector2 previousTip = Vector2.Lerp(animation.StartPos, tipTarget, previous);
            Vector2 currentTip = Vector2.Lerp(animation.StartPos, tipTarget, current);
            SetReflectedField(WormGrassWormPosField, worm, currentTip);
            SetReflectedField(WormGrassWormLastPosField, worm, previousTip);

            Array segments = GetArray(WormGrassWormSegmentsField, worm);
            if (segments == null) return;
            int last = segments.Length - 1;
            for (int i = 0; i < segments.Length; i++)
            {
                object seg = segments.GetValue(i);
                if (seg == null) continue;
                Vector2 target;
                if (i == 0) target = tipTarget;
                else if (i == last) target = belowGround;
                else target = Vector2.Lerp(tipTarget, belowGround,
                    last > 0 ? (float)i / (float)last : 0f);
                Vector2 start = i < animation.StartSegments.Length
                    ? animation.StartSegments[i] : target;
                Vector2 previousSeg = Vector2.Lerp(start, target, previous);
                Vector2 currentSeg = Vector2.Lerp(start, target, current);
                SetReflectedField(WormGrassSegmentPosField, seg, currentSeg);
                SetReflectedField(WormGrassSegmentLastPosField, seg, previousSeg);
            }
        }

        internal static Vector2? WormGrassNearPoint(object wg, Room room, Vector2 point)
        {
            if (wg == null || room == null) return null;
            float bestSqr = float.MaxValue;
            Vector2 best = Vector2.zero;
            bool found = false;
            IList patches = GetList(WormGrassPatchesField, wg);
            if (patches != null)
            {
                for (int i = 0; i < patches.Count; i++)
                {
                    object patch = patches[i];
                    if (patch == null) continue;
                    IList tiles = GetList(WormGrassPatchTilesField, patch);
                    if (tiles == null) continue;
                    for (int k = 0; k < tiles.Count; k++)
                    {
                        if (!(tiles[k] is IntVector2)) continue;
                        Vector2 root = room.MiddleOfTile((IntVector2)tiles[k]) - new Vector2(0f, 10f);
                        float d = (root - point).sqrMagnitude;
                        if (d < bestSqr)
                        {
                            bestSqr = d;
                            best = root;
                            found = true;
                        }
                    }
                }
            }
            IList worms = GetList(WormGrassWormsField, wg);
            if (worms != null)
            {
                for (int i = 0; i < worms.Count; i++)
                {
                    object worm = worms[i];
                    if (worm == null) continue;
                    Vector2 basePos = GetReflectedVector2(WormGrassWormBasePosField, worm);
                    Vector2 pos = GetReflectedVector2(WormGrassWormPosField, worm);
                    float d = (basePos - point).sqrMagnitude;
                    if (d < bestSqr)
                    {
                        bestSqr = d;
                        best = basePos;
                        found = true;
                    }
                    d = (pos - point).sqrMagnitude;
                    if (d < bestSqr)
                    {
                        bestSqr = d;
                        best = pos;
                        found = true;
                    }
                }
            }
            IList cosmetic = GetList(WormGrassCosmeticWormsField, wg);
            if (cosmetic != null)
            {
                for (int i = 0; i < cosmetic.Count; i++)
                {
                    object worm = cosmetic[i];
                    if (worm == null) continue;
                    Vector2 basePos = GetReflectedVector2(WormGrassWormBasePosField, worm);
                    Vector2 pos = GetReflectedVector2(WormGrassWormPosField, worm);
                    float d = (basePos - point).sqrMagnitude;
                    if (d < bestSqr)
                    {
                        bestSqr = d;
                        best = basePos;
                        found = true;
                    }
                    d = (pos - point).sqrMagnitude;
                    if (d < bestSqr)
                    {
                        bestSqr = d;
                        best = pos;
                        found = true;
                    }
                }
            }
            return found ? (Vector2?)best : null;
        }

        private static bool WormGrassIsWithin(object wg, Room room, Vector2 point, float radius)
        {
            Vector2? near = WormGrassNearPoint(wg, room, point);
            return near.HasValue && Vector2.Distance(near.Value, point) <= radius;
        }

        private static void SuppressWormGrassInstance(object wg, float until, ref bool extended)
        {
            if (wg == null) return;
            float targetUntil = until;
            float now = Time.time;
            float start = now;
            float old;
            if (WormGrassSuppressUntil.TryGetValue(wg, out old))
            {
                if (old > now)
                {
                    extended = true;
                    // Extending an active suppression keeps the original hit timestamp, so the
                    // already-flattened grass does not replay its retract animation.
                    if (old > targetUntil) targetUntil = old;
                    float existingStart;
                    if (WormGrassSuppressStart.TryGetValue(wg, out existingStart)) start = existingStart;
                }
            }
            WormGrassSuppressUntil[wg] = targetUntil;
            WormGrassSuppressStart[wg] = start;
            MaintainWormGrassSuppression(wg);
        }

        private static int SuppressWormGrassNear(Player self, object direct, Vector2 point, AntiHazardConfig cfg,
            out bool extended)
        {
            extended = false;
            Room room = self != null ? self.room : null;
            if (room == null || cfg == null || !cfg.WormGrassEnabled) return 0;
            float now = Time.time;
            float duration = Mathf.Max(0.1f, cfg.WormGrassSuppressSeconds);
            float until = now + duration;
            float radius = Mathf.Max(0f, cfg.WormGrassSuppressRadiusPx);
            int grasses = 0;
            int worms = 0;
            bool directFound = false;
            if (room.updateList != null)
            {
                for (int i = 0; i < room.updateList.Count; i++)
                {
                    object wg = room.updateList[i];
                    if (!IsWormGrassObject(wg)) continue;
                    UpdatableAndDeletable ud = wg as UpdatableAndDeletable;
                    if (ud == null || ud.room != room) continue;
                    if (ReferenceEquals(wg, direct)) directFound = true;
                    if (!ReferenceEquals(wg, direct) && !WormGrassIsWithin(wg, room, point, radius)) continue;
                    SuppressWormGrassInstance(wg, until, ref extended);
                    grasses++;
                    worms += WormGrassWormCount(wg);
                }
            }
            if (direct != null && !directFound)
            {
                SuppressWormGrassInstance(direct, until, ref extended);
                grasses++;
                worms += WormGrassWormCount(direct);
            }
            if (grasses > 0)
            {
                LogAntiHazardHit(self, string.Format(CultureInfo.InvariantCulture,
                    "[antiHazard] event=wormgrass_suppressed grasses={0} worms={1} radius={2:0.0} seconds={3:0.0} extended={4} point=({5:0},{6:0})",
                    grasses, worms, radius, duration, extended, point.x, point.y), !extended);
            }
            return grasses;
        }

        private static void ReleaseWormGrassPlayer(Player self, object wg, AntiHazardConfig cfg, Vector2 point)
        {
            if (wg == null || self == null) return;
            try
            {
                IList worms = GetList(WormGrassWormsField, wg);
                if (worms != null)
                {
                    for (int i = 0; i < worms.Count; i++)
                    {
                        object worm = worms[i];
                        if (worm == null) continue;
                        BodyChunk attached = WormGrassWormAttachedField != null
                            ? WormGrassWormAttachedField.GetValue(worm) as BodyChunk : null;
                        if (attached == null || attached.owner != self) continue;
                        SetReflectedField(WormGrassWormAttachedField, worm, null);
                        SetReflectedField(WormGrassWormFocusField, worm, null);
                        SetReflectedField(WormGrassWormDragField, worm, 0f);
                        SetReflectedField(WormGrassWormExcitementField, worm, 0f);
                        SetReflectedField(WormGrassWormVelField, worm, Vector2.zero);
                        // release: do not teleport pos/underGroundStuckPos here; the
                        // suppression animation below (0.35s) retracts the body smoothly.
                    }
                }
                IList cosmetic = GetList(WormGrassCosmeticWormsField, wg);
                if (cosmetic != null)
                {
                    for (int i = 0; i < cosmetic.Count; i++)
                    {
                        object worm = cosmetic[i];
                        if (worm == null) continue;
                        BodyChunk attached = WormGrassWormAttachedField != null
                            ? WormGrassWormAttachedField.GetValue(worm) as BodyChunk : null;
                        if (attached == null || attached.owner != self) continue;
                        SetReflectedField(WormGrassWormAttachedField, worm, null);
                        SetReflectedField(WormGrassWormFocusField, worm, null);
                    }
                }
                IList patches = GetList(WormGrassPatchesField, wg);
                if (patches != null)
                {
                    for (int i = 0; i < patches.Count; i++)
                    {
                        object patch = patches[i];
                        if (patch == null) continue;
                        IList tracked = GetList(WormGrassPatchTrackedField, patch);
                        if (tracked == null) continue;
                        for (int k = tracked.Count - 1; k >= 0; k--)
                        {
                            object entry = tracked[k];
                            if (entry == null) continue;
                            object creature = WormGrassPullCreatureField != null
                                ? WormGrassPullCreatureField.GetValue(entry) : null;
                            if (ReferenceEquals(creature, self)) tracked.RemoveAt(k);
                        }
                    }
                }
                if (cfg != null)
                {
                    bool extended = false;
                    SuppressWormGrassInstance(wg, Time.time + Mathf.Max(0f, cfg.CounterCooldownSeconds), ref extended);
                }
            }
            catch (Exception ex)
            {
                RWProtoPlugin.LogErrorOnce("wormgrass-release", ex);
            }
        }

        /// <summary>release: postfix of LizardAI.Update for gun-hit fear/flee and stuck recovery.</summary>
        private static void LizardAIUpdate(On.LizardAI.orig_Update orig, LizardAI self)
        {
            orig(self);
            try
            {
                EcoAi.OnLizardAiUpdate(self);
            }
            catch (Exception ex)
            {
                RWProtoPlugin.LogErrorOnce("ecoai-update", ex);
            }
        }

        /// <summary>
        /// Mirrors Centipede.Shock (§22.1): AquaCenti deals 2.0 Electric (lethal), Small only
        /// stuns 120 ticks, and every other centipede calls Die() when the victim's TotalMass is
        /// below the centipede's. Only those two lethal branches are eligible for the buffer.
        /// </summary>
        private static bool WouldShockKillPlayer(Centipede centipede, Player player)
        {
            if (centipede == null || player == null) return false;
            if (centipede.AquaCenti) return true;
            if (centipede.Small) return false;
            return player.TotalMass < centipede.TotalMass;
        }

        private static void CentipedeShock(On.Centipede.orig_Shock orig, Centipede self, PhysicalObject shockObj)
        {
            Player player = shockObj as Player;
            if (self == null || player == null || !IsTunablePlayer(player))
            {
                orig(self, shockObj);
                return;
            }
            try
            {
                // release: while the 1.25s health invulnerability is running the entire shock
                // (including the Artificer PyroDeath branches for AquaCenti and heavier
                // Centiwing/centipede shocks) is swallowed before any damage or PyroDeath call.
                if (WeaponSystem.TryAbsorbLethalDuringInvuln(player, "centipede_shock")) return;
                PlayerCombatRuntime state;
                if (PlayerCombat.TryGet(player, out state) && state != null
                    && Time.unscaledTime < state.ShockWardUntil)
                {
                    // release 1.25s anti-consecutive-shock window: swallow the repeated shock.
                    return;
                }
                if (WouldShockKillPlayer(self, player) && WeaponSystem.TryBufferCentipedeShock(player, self))
                {
                    return;
                }
            }
            catch (Exception ex)
            {
                RWProtoPlugin.LogErrorOnce("centipede-shock-buffer", ex);
            }
            // Bracket the vanilla call so On.Player.Die knows a shock is resolving: a lethal shock
            // that was not buffered (last pip / disabled) must fall through to vanilla death and
            // not be turned into a generic held-violence buffer spend.
            WeaponSystem.BeginShockContext(player);
            try
            {
                orig(self, shockObj);
            }
            finally
            {
                WeaponSystem.EndShockContext(player);
            }
        }
    }
}
