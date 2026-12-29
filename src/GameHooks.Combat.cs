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
    /// Rain World gameplay hooks (partial): ray/ballistics, armor interactions, melee swings,
    /// health/death buffering, Creature/Weapon hooks, and scavenger headshot / corpse carving glue.
    /// </summary>
    internal static partial class GameHooks
    {
        // ------------------------------------------------------------------ mouse aim / gun / throw

        private static Vector2 GetAimDirection(Player self, RoomCamera camera)
        {
            return AimMath.DirectionFromPlayer(self, camera);
        }

        /// <summary>release per-pellet hitscan. Range/knockback/stun/damage come from the current WeaponDef.</summary>
        internal static void FireRay(Player self, RoomCamera camera, Vector2 direction, GunConfig cfg,
            WeaponDef weapon, Vector2 start)
        {
            Room room = self.room;
            if (room == null) return;
            float range = weapon != null && weapon.Range > 0f ? weapon.Range : cfg.Range;
            AntiHazardConfig antiHazard = RWConfig.Current.AntiHazard;
            Vector2 end = start + direction * range;
            float wallDistance = range;
            Vector2 traceEnd = end;
            bool wallHit = false;
            Vector2 wallPoint = end;

            Vector2? terrainHit = SharedPhysics.ExactTerrainRayTracePos(room, start, end);
            if (terrainHit.HasValue)
            {
                wallHit = true;
                wallPoint = terrainHit.Value;
                wallDistance = Mathf.Clamp(Vector2.Distance(start, wallPoint), 0f, range);
                traceEnd = wallPoint;
            }

            Creature hitCreature = null;
            BodyChunk hitChunk = null;
            DaddyTentacle hitTentacle = null;
            DaddyCorruption hitCorruption = null;
            DaddyCorruption.LittleLeg hitLeg = null;
            DaddyCorruption.Bulb hitBulb = null;
            object hitWormGrass = null;
            SporePlant hitSporePlant = null;
            float hitDistanceAlongRay = wallDistance;
            Vector2 hitPoint = traceEnd;

            List<PhysicalObject>[] layers = room.physicalObjects;
            for (int i = 0; i < layers.Length; i++)
            {
                List<PhysicalObject> layer = layers[i];
                if (layer == null) continue;
                for (int j = 0; j < layer.Count; j++)
                {
                    PhysicalObject obj = layer[j];
                    if (obj == null || ReferenceEquals(obj, self)) continue;
                    Creature creature = obj as Creature;
                    if (creature == null || creature.dead || creature is Player || creature.room != room) continue;

                    // release: coarse AABB prefilter for DaddyLongLegs variants. The box covers the
                    // body chunks plus the longest tentacle reach, so a non-matching ray skips the
                    // whole tentacle segment scan (and the body chunk loop) for every DLL in the
                    // room. When daddyEnabled is off we fall through to the vanilla body loop.
                    DaddyLongLegs daddy = creature as DaddyLongLegs;
                    bool daddySpecial = daddy != null && antiHazard.Enabled && antiHazard.DaddyEnabled;
                    if (daddySpecial && !RayIntersectsDaddyBox(start, direction, wallDistance, daddy, antiHazard.DaddyHitPadding))
                    {
                        continue;
                    }

                    // release: coarse AABB prefilter for TentaclePlant (root + body chunks + rope
                    // reach) before sampling its thin tentacle tChunks.
                    TentaclePlant plant = creature as TentaclePlant;
                    bool plantSpecial = plant != null && antiHazard.Enabled && antiHazard.TentaclePlantGunEnabled;
                    if (plantSpecial && !RayIntersectsTentaclePlantBox(
                            start, direction, wallDistance, plant, antiHazard.TentaclePlantHitPadding))
                    {
                        continue;
                    }

                    BodyChunk[] chunks = creature.bodyChunks;
                    if (chunks == null) continue;
                    for (int k = 0; k < chunks.Length; k++)
                    {
                        BodyChunk chunk = chunks[k];
                        if (chunk == null) continue;
                        // Wall distance is the hard cut-off: nothing behind the first solid tile can be hit.
                        float t = RayChunkDistance(start, direction, chunk.pos, chunk.rad, wallDistance);
                        if (t >= 0f && t < hitDistanceAlongRay)
                        {
                            hitDistanceAlongRay = t;
                            hitCreature = creature;
                            hitChunk = chunk;
                            hitTentacle = null;
                            hitPoint = start + direction * t;
                        }
                    }

                    // release: head-priority test for a living Scavenger. bodyChunks[2] is the head
                    // (rad 5); give it headHitPadPx extra radius and let that head hit replace a
                    // body-chunk hit on the same scavenger. The hitChunk is merely passed to the
                    // vanilla Violence, which already applies the x13 / King x2.6 head multiplier
                    // and the forced Die; no extra damage multiplier is applied here.
                    Scavenger scavenger = creature as Scavenger;
                    if (scavenger != null
                        && ScavengerHeadshot.TryPreferHeadChunk(scavenger, start, direction, wallDistance,
                            out BodyChunk headChunk, out float headT)
                        && (ReferenceEquals(hitCreature, scavenger) || headT < hitDistanceAlongRay))
                    {
                        hitDistanceAlongRay = headT;
                        hitCreature = scavenger;
                        hitChunk = headChunk;
                        hitTentacle = null;
                        hitPoint = start + direction * headT;
                    }

                    // release: Leeches are small (rad 4) and may be clamped on the player. Test every
                    // Leech with extra padding, and treat an attached Leech within the point-blank
                    // radius as a t=0 hit even if it sits behind the muzzle. Water does not filter
                    // the ray, so shallow submerged Leeches are covered by the same test.
                    Leech leech = creature as Leech;
                    if (leech != null && antiHazard != null && antiHazard.Enabled && antiHazard.LeechEnabled
                        && leech.mainBodyChunk != null)
                    {
                        bool attached = IsLeechAttachedTo(leech, self);
                        float pad = Mathf.Max(0f, antiHazard.LeechGunHitPadding)
                            + (attached ? Mathf.Max(0f, antiHazard.LeechGunAttachedPadding) : 0f);
                        float tLeech = RayChunkDistance(start, direction, leech.mainBodyChunk.pos,
                            leech.mainBodyChunk.rad + pad, wallDistance);
                        if (attached && Vector2.Distance(start, leech.mainBodyChunk.pos)
                            <= Mathf.Max(0f, antiHazard.LeechGunPointBlankRadiusPx))
                        {
                            tLeech = 0f;
                        }
                        if (tLeech >= 0f && tLeech < hitDistanceAlongRay)
                        {
                            hitDistanceAlongRay = tLeech;
                            hitCreature = creature;
                            hitChunk = leech.mainBodyChunk;
                            hitTentacle = null;
                            hitPoint = start + direction * tLeech;
                        }
                    }

                    // PoleMimic's pole body is its tentacle (verified in §12.1): bodyChunks only
                    // cover the two ends, so sample every tChunk and the segments in between.
                    if (creature is PoleMimic && antiHazard.Enabled && antiHazard.PoleMimicEnabled)
                    {
                        float tPole = RayPoleMimicTentacleDistance(
                            start, direction, (PoleMimic)creature, antiHazard.PoleMimicHitPadding, wallDistance);
                        if (tPole >= 0f && tPole < hitDistanceAlongRay)
                        {
                            hitDistanceAlongRay = tPole;
                            hitCreature = creature;
                            hitChunk = chunks.Length > 0 ? chunks[0] : null;
                            hitTentacle = null;
                            hitPoint = start + direction * tPole;
                        }
                    }

                    // release: TentaclePlant's visible body is tentacle.tChunks (bodyChunks only
                    // hold root/tip). Sample every chunk plus the 6px segment line so shots at the
                    // middle of the plant are not passed through.
                    if (plantSpecial && plant.tentacle != null)
                    {
                        float tPlant = RayTentacleDistance(start, direction, plant.tentacle,
                            antiHazard.TentaclePlantHitPadding, wallDistance, true);
                        if (tPlant >= 0f && tPlant < hitDistanceAlongRay)
                        {
                            hitDistanceAlongRay = tPlant;
                            hitCreature = creature;
                            hitChunk = chunks.Length > 0 ? chunks[0] : null;
                            hitTentacle = null;
                            hitPoint = start + direction * tPlant;
                        }
                    }

                    // release: DLL tentacle segments. A tentacle hit is different from a body hit
                    // in vanilla (DaddyLongLegs.Violence only damages tentacleHealth when a
                    // hitAppendage is supplied), so remember which tentacle was hit.
                    if (daddySpecial && daddy.tentacles != null)
                    {
                        for (int ti = 0; ti < daddy.tentacles.Length; ti++)
                        {
                            DaddyTentacle tentacle = daddy.tentacles[ti];
                            if (tentacle == null) continue;
                            float tTentacle = RayTentacleDistance(
                                start, direction, tentacle, antiHazard.DaddyHitPadding, wallDistance, true);
                            if (tTentacle >= 0f && tTentacle < hitDistanceAlongRay)
                            {
                                hitDistanceAlongRay = tTentacle;
                                hitCreature = creature;
                                hitChunk = null;
                                hitTentacle = tentacle;
                                hitPoint = start + direction * tTentacle;
                            }
                        }
                    }
                }
            }

            // release: DaddyCorruption is an UpdatableAndDeletable, not a Creature, so its legs
            // are not in room.physicalObjects. Scan room.updateList after the creature loop; a
            // closer leg hit overrides a farther creature hit. The region tile bounds plus a
            // coarse margin are used as an AABB prefilter.
            if (antiHazard.Enabled && antiHazard.DaddyEnabled && room.updateList != null)
            {
                for (int i = 0; i < room.updateList.Count; i++)
                {
                    DaddyCorruption corruption = room.updateList[i] as DaddyCorruption;
                    if (corruption == null || corruption.room != room) continue;
                    if (!RayIntersectsCorruptionBox(start, direction, wallDistance, room, corruption)) continue;
                    List<DaddyCorruption.Bulb>[,] bulbs = corruption.bulbs;
                    if (bulbs == null) continue;
                    for (int bx = 0; bx < bulbs.GetLength(0); bx++)
                    {
                        for (int by = 0; by < bulbs.GetLength(1); by++)
                        {
                            List<DaddyCorruption.Bulb> list = bulbs[bx, by];
                            if (list == null) continue;
                            for (int k = 0; k < list.Count; k++)
                            {
                                DaddyCorruption.Bulb bulb = list[k];
                                if (bulb == null) continue;
                                if (bulb.leg != null)
                                {
                                    float tLeg = RayCorruptionLegDistance(start, direction, bulb.leg,
                                        antiHazard.DaddyCorruptionLegHitPadding, wallDistance);
                                    if (tLeg >= 0f && tLeg < hitDistanceAlongRay)
                                    {
                                        hitDistanceAlongRay = tLeg;
                                        hitCreature = null;
                                        hitChunk = null;
                                        hitTentacle = null;
                                        hitCorruption = corruption;
                                        hitLeg = bulb.leg;
                                        hitBulb = null;
                                        hitPoint = start + direction * tLeg;
                                    }
                                }
                                // release: the wall-hugging rot body itself was never a hit target
                                // (only LittleLeg segments were), so shots at the visible blue
                                // mushroom passed through and only hit the wall behind it. Test
                                // the bulb body circle(s) at Bulb.pos/stuckPos with Bulb.rad.
                                float tBulb = RayCorruptionBulbDistance(start, direction, bulb,
                                    antiHazard.DaddyCorruptionBulbHitPadding, wallDistance);
                                if (tBulb >= 0f && tBulb < hitDistanceAlongRay)
                                {
                                    hitDistanceAlongRay = tBulb;
                                    hitCreature = null;
                                    hitChunk = null;
                                    hitTentacle = null;
                                    hitCorruption = corruption;
                                    hitLeg = null;
                                    hitBulb = bulb;
                                    hitPoint = start + direction * tBulb;
                                }
                            }
                        }
                    }
                }
            }

            // release: WormGrass is an UpdatableAndDeletable (not a Creature), so scan updateList
            // for its patch columns and worm bodies. The nearest grass hit truncates the shot
            // and burns everything within WormGrassSuppressRadiusPx.
            if (antiHazard.Enabled && antiHazard.WormGrassEnabled && room.updateList != null)
            {
                for (int i = 0; i < room.updateList.Count; i++)
                {
                    object wg = room.updateList[i];
                    if (!IsWormGrassObject(wg)) continue;
                    UpdatableAndDeletable ud = wg as UpdatableAndDeletable;
                    if (ud == null || ud.room != room) continue;
                    float tGrass = RayWormGrassDistance(start, direction, wallDistance, wg, room,
                        antiHazard.WormGrassHitPaddingPx);
                    if (tGrass >= 0f && tGrass < hitDistanceAlongRay)
                    {
                        hitDistanceAlongRay = tGrass;
                        hitCreature = null;
                        hitChunk = null;
                        hitTentacle = null;
                        hitCorruption = null;
                        hitLeg = null;
                        hitBulb = null;
                        hitWormGrass = wg;
                        hitPoint = start + direction * tGrass;
                    }
                }
            }

            // release: SporePlant (bee hive) is a Weapon/PhysicalObject, not a Creature, so the
            // creature loop above never tests it. Shoot the hive body directly from outside its
            // aggro radius; a hit clears it without running HitByWeapon/BeeTrigger/ReleaseBees.
            if (antiHazard.Enabled && antiHazard.SporePlantEnabled && room.updateList != null)
            {
                for (int i = 0; i < room.updateList.Count; i++)
                {
                    SporePlant plant = room.updateList[i] as SporePlant;
                    if (plant == null || plant.room != room || plant.slatedForDeletetion || plant.Used) continue;
                    if (!plant.canBeHitByWeapons || plant.grabbedBy == null || plant.grabbedBy.Count > 0) continue;
                    BodyChunk hive = plant.firstChunk;
                    if (hive == null) continue;
                    float tHive = RayChunkDistance(start, direction, hive.pos,
                        Mathf.Max(0f, hive.rad + antiHazard.SporePlantHitPadding), wallDistance);
                    if (tHive >= 0f && tHive < hitDistanceAlongRay)
                    {
                        hitDistanceAlongRay = tHive;
                        hitCreature = null;
                        hitChunk = null;
                        hitTentacle = null;
                        hitCorruption = null;
                        hitLeg = null;
                        hitBulb = null;
                        hitWormGrass = null;
                        hitSporePlant = plant;
                        hitPoint = start + direction * tHive;
                    }
                }
            }

            bool anyHit = hitCreature != null || hitCorruption != null || hitWormGrass != null
                || hitSporePlant != null;
            if (hitCreature != null)
            {
                try
                {
                    ApplyBulletDamage(self, hitCreature, hitChunk, direction, weapon, antiHazard, hitTentacle,
                        hitDistanceAlongRay, hitPoint);
                }
                catch (Exception ex)
                {
                    RWProtoPlugin.LogErrorOnce("gun-violence", ex);
                }
            }
            else if (hitCorruption != null)
            {
                try
                {
                    ApplyCorruptionBulletHit(self, hitCorruption, hitBulb, hitLeg, direction, weapon, antiHazard, hitPoint,
                        hitDistanceAlongRay);
                }
                catch (Exception ex)
                {
                    RWProtoPlugin.LogErrorOnce("corruption-hit", ex);
                }
            }
            else if (hitWormGrass != null)
            {
                try
                {
                    bool extended;
                    SuppressWormGrassNear(self, hitWormGrass, hitPoint, antiHazard, out extended);
                }
                catch (Exception ex)
                {
                    RWProtoPlugin.LogErrorOnce("wormgrass-hit", ex);
                }
            }
            else if (hitSporePlant != null)
            {
                try
                {
                    ClearSporePlant(self, hitSporePlant, antiHazard);
                }
                catch (Exception ex)
                {
                    RWProtoPlugin.LogErrorOnce("sporeplant-clear", ex);
                }
            }

            Vector2 tracerStart = start;
            Vector2 tracerEnd = anyHit ? hitPoint : traceEnd;
            TracerFx.Spawn(camera, tracerStart, tracerEnd, cfg.TracerFadeSeconds, cfg.TracerAlpha, cfg.TracerThickness);
            HudFx.Kick();

            if (anyHit)
            {
                Vector2 normal = hitChunk != null ? hitPoint - hitChunk.pos : -direction;
                if (hitCorruption != null)
                {
                    // release: the tracer already ends at the bulb/leg hit point (never inside
                    // the wall); give the rot its own purple-blue flash/sparks and sound.
                    HudFx.SpawnCorruptionHit(camera, hitPoint, normal, antiHazard);
                    PlayCorruptionHitSound(room, hitPoint, antiHazard);
                }
                else if (hitSporePlant != null)
                {
                    // release: dry pop + spark on the hive, never the bee-release audio.
                    HudFx.SpawnHit(camera, hitPoint, normal, true);
                    PlaySporePlantPopSound(room, hitPoint);
                }
                else
                {
                    HudFx.SpawnHit(camera, hitPoint, normal, true);
                    PlayHitSound(room, true, hitPoint);
                }
            }
            else if (wallHit)
            {
                HudFx.SpawnHit(camera, wallPoint, -direction, false);
                PlayHitSound(room, false, wallPoint);
            }
        }

        /// <summary>
        /// Shared bullet damage resolution used by both the per-pellet ray and the close-range
        /// mimic break-out shot. PoleMimic still takes antiHazard.poleMimicDamageMultiplier so a
        /// pistol round is not a guaranteed one-shot (§13.1); other creatures take weapon damage.
        /// The hit is registered before Violence so On.Creature.Die can award kill ammo.
        /// release adds an optional hitTentacle for DaddyLongLegs: a tentacle hit uses the reduced
        /// tentacle scale and the vanilla appendage-style tentacleHealth/stun path.
        /// </summary>
        internal static void ApplyBulletDamage(Player self, Creature creature, BodyChunk hitChunk,
            Vector2 direction, WeaponDef weapon, AntiHazardConfig antiHazard, DaddyTentacle hitTentacle = null,
            float distanceAlongRay = 0f, Vector2? hitPointOverride = null)
        {
            if (self == null || creature == null || creature.dead || weapon == null) return;
            ArmorConfig armor = RWConfig.Current.Armor;
            float falloff = WeaponSystem.DamageFalloffMultiplier(weapon, distanceAlongRay);
            // release: a gun hit on a Leech always releases every attachment, applies at least
            // leechGunDamage (1.0 -> 10x the 0.1 baseDamageResistance, over the 1.0 instant-death
            // limit), stuns it and knocks it back. The ray never targets the firing Player, so
            // this cannot damage the player.
            Leech leech = creature as Leech;
            if (leech != null && antiHazard != null && antiHazard.Enabled && antiHazard.LeechEnabled)
            {
                WeaponSystem.RegisterBulletHit(creature, self, weapon);
                try
                {
                    leech.LoseAllGrasps();
                    leech.ReleaseGrasp(0);
                }
                catch (Exception ex)
                {
                    RWProtoPlugin.LogErrorOnce("leech-shot-release", ex);
                }
                try
                {
                    float leechDamage = Mathf.Max(Mathf.Max(0f, weapon.Damage * falloff),
                        Mathf.Max(0f, antiHazard.LeechGunDamage));
                    float leechStun = Mathf.Max(weapon.StunBonus, antiHazard.LeechClearStunTicks);
                    leech.Violence(self.mainBodyChunk, direction * Mathf.Max(weapon.Knockback, antiHazard.LeechClearKnockback),
                        leech.mainBodyChunk, null, Creature.DamageType.Blunt, leechDamage, leechStun);
                    if (!leech.dead) leech.Stun(Mathf.Max(0, antiHazard.LeechClearStunTicks));
                }
                catch (Exception ex)
                {
                    RWProtoPlugin.LogErrorOnce("leech-shot-violence", ex);
                }
                EcoAi.NotifyGunHit(leech, self);
                return;
            }
            DaddyLongLegs daddy = creature as DaddyLongLegs;
            if (daddy != null && antiHazard.Enabled && antiHazard.DaddyEnabled)
            {
                WeaponSystem.RegisterBulletHit(creature, self, weapon);
                HandleDaddyHit(self, daddy, hitChunk, hitTentacle, direction, weapon, antiHazard, falloff);
                return;
            }
            float damage = weapon.Damage * falloff;
            float stunBonus = weapon.StunBonus;
            Vector2 hitPoint = hitPointOverride ?? (hitChunk != null ? hitChunk.pos : creature.mainBodyChunk.pos);
            if (antiHazard.Enabled && antiHazard.PoleMimicEnabled && creature is PoleMimic)
            {
                damage *= antiHazard.PoleMimicDamageMultiplier;
            }

            // release armor / body-part reactions, grounded in the decompiled conditions (§22.1):
            //  - Lizard.HitHeadShield: front head hits (not mouth) are absorbed by the skull plate;
            //  - Vulture.DropMask: masked Vulture head chunk 4 drops the mask at the damage threshold;
            //  - CentipedeState.shells: each shelled segment has durability and breaks to full damage.
            Lizard lizard = creature as Lizard;
            bool lizardHeadHit = false;
            float lizardOldHeadShieldAngle = 0f;
            Vulture vulture = creature as Vulture;
            Vulture.VultureState vultureState = null;
            bool vultureMasked = false;
            bool vultureDrop = false;
            Centipede centipede = creature as Centipede;
            Centipede.CentipedeState centiState = null;
            bool shellHit = false;
            bool shellBroke = false;
            int shellChunk = -1;
            float shellRemaining = 0f;
            if (armor != null && armor.Enabled)
            {
                if (lizard != null && hitChunk != null && hitChunk.index == 0
                    && lizard.bodyChunks != null && lizard.bodyChunks.Length > 0
                    && lizard.lizardParams != null && LizardHeadShield(lizard, direction))
                {
                    lizardHeadHit = true;
                    damage *= armor.LizardHeadDamageMultiplier;
                    stunBonus *= armor.LizardHeadStunMultiplier;
                    lizardOldHeadShieldAngle = lizard.lizardParams.headShieldAngle;
                }
                if (vulture != null && hitChunk != null && hitChunk.index == 4 && !vulture.IsMiros)
                {
                    vultureState = vulture.State as Vulture.VultureState;
                    if (vultureState != null && vultureState.mask)
                    {
                        CreatureArmorState state = CreatureArmor.GetOrCreate(vulture);
                        if (state != null)
                        {
                            vultureMasked = true;
                            state.VultureMaskDamage += Mathf.Max(0f, weapon.Damage * falloff);
                            bool closeShotgun = armor.VultureMaskCloseShotgunDrop && weapon.Pellets > 1
                                && distanceAlongRay <= weapon.FalloffStartPx;
                            vultureDrop = closeShotgun
                                || state.VultureMaskDamage + 0.0001f >= armor.VultureMaskDropThreshold;
                        }
                    }
                }
                if (centipede != null && !centipede.Small && hitChunk != null)
                {
                    centiState = centipede.CentiState;
                    if (centiState != null && centiState.shells != null
                        && hitChunk.index >= 0 && hitChunk.index < centiState.shells.Length
                        && centiState.shells[hitChunk.index])
                    {
                        shellHit = true;
                        shellChunk = hitChunk.index;
                        float shellDamage = Mathf.Max(0f, weapon.Damage * falloff);
                        CreatureArmorState state = CreatureArmor.GetOrCreate(centipede);
                        if (state != null)
                        {
                            int count = centiState.shells.Length;
                            if (state.ShellDurability == null || state.ShellDurability.Length != count)
                            {
                                state.ShellDurability = new float[count];
                                for (int i = 0; i < count; i++)
                                {
                                    state.ShellDurability[i] = armor.CentipedeShellDurability;
                                }
                            }
                            if (state.ShellDurability[shellChunk] <= 0f)
                            {
                                state.ShellDurability[shellChunk] = armor.CentipedeShellDurability;
                            }
                            state.ShellDurability[shellChunk] -= shellDamage;
                            shellRemaining = state.ShellDurability[shellChunk];
                            shellBroke = shellRemaining <= 0f;
                        }
                        damage *= armor.CentipedeShellDamageMultiplier;
                    }
                }
            }

            if (damage > 0f) WeaponSystem.RegisterBulletHit(creature, self, weapon);
            // release: sample alive/dead before Violence so the scavenger headshot gore callback can
            // require a true wasAlive -> dead transition and respect the King armor shell.
            bool wasAliveBeforeViolence = !creature.dead;
            // Temporarily hide our handled armor state from the vanilla Violence branch so its
            // own reduction (Lizard 0.1x / Vulture mask drop roll / Red shell 0.05x) does not stack.
            if (lizardHeadHit) lizard.lizardParams.headShieldAngle = -1000f;
            if (vultureMasked) vultureState.mask = false;
            if (shellHit) centiState.shells[shellChunk] = false;
            try
            {
                creature.Violence(
                    self.mainBodyChunk,
                    direction * weapon.Knockback,
                    hitChunk,
                    null,
                    Creature.DamageType.Blunt,
                    damage,
                    stunBonus);
            }
            finally
            {
                if (lizardHeadHit && lizard != null && lizard.lizardParams != null)
                {
                    lizard.lizardParams.headShieldAngle = lizardOldHeadShieldAngle;
                }
                if (vultureMasked && !vultureDrop) vultureState.mask = true;
                if (shellHit && !shellBroke) centiState.shells[shellChunk] = true;
            }
            // release: scalar gore trigger after the vanilla Violence has already applied the
            // head multiplier, forced Die and elite VultureMask drop. Only a real head kill
            // (or a King with no armorPieces left) passes the helper's checks.
            Scavenger scavengerHit = creature as Scavenger;
            if (scavengerHit != null)
            {
                try
                {
                    ScavengerHeadshot.NotifyGunHit(self, scavengerHit, hitChunk, wasAliveBeforeViolence,
                        direction, weapon, hitPoint);
                }
                catch (Exception ex)
                {
                    RWProtoPlugin.LogErrorOnce("headshot-notify", ex);
                }
            }
            Room armorRoom = creature.room;
            RoomCamera armorCamera = FindCamera(self);
            if (lizardHeadHit)
            {
                bool closeShotgun = weapon.Pellets > 1 && distanceAlongRay <= weapon.FalloffStartPx;
                if (closeShotgun && armor.LizardHeadShotgunCloseStunTicks > 0 && !lizard.dead)
                {
                    // Stun() is a max-assign, so a 5-pellet close shotgun would only ever keep
                    // one pellet's bonus. Add directly so the volley stacks the extra flip stagger.
                    lizard.stun = Mathf.Min(400, lizard.stun + armor.LizardHeadShotgunCloseStunTicks);
                }
                if (armorRoom != null)
                {
                    armorRoom.PlaySound(SoundID.Lizard_Head_Shield_Deflect, hitPoint, 0.45f, 1f);
                }
                SpawnArmorHit(armorCamera, hitPoint, -direction, armor.LizardRicochetColor,
                    armor.LizardRicochetFlashColor, armor.LizardRicochetParticles);
                if (armorRoom != null)
                {
                    armorRoom.PlaySound(SoundID.Spear_Bounce_Off_Wall, hitPoint, 0.35f, 1.25f);
                }
                float angle = lizard != null && lizard.bodyChunks != null && lizard.bodyChunks.Length > 0
                    ? Vector2.Angle(direction, -lizard.bodyChunks[0].Rotation) : -1f;
                LogArmor(self, string.Format(CultureInfo.InvariantCulture,
                    "[armor] event=lizard_ricochet chunk=0 angle={0:0.0}deg closeShotgun={1} dmgMult={2:0.00} stunMult={3:0.00}",
                    angle, closeShotgun, armor.LizardHeadDamageMultiplier, armor.LizardHeadStunMultiplier));
            }
            if (vultureDrop && vulture != null && vultureState != null)
            {
                try
                {
                    vultureState.mask = true;
                    vulture.DropMask(direction * 1.5f + Custom.RNV() * 2f);
                }
                catch (Exception ex)
                {
                    RWProtoPlugin.LogErrorOnce("vulture-drop-mask", ex);
                }
                if (armorRoom != null)
                {
                    armorRoom.PlaySound(SoundID.Lizard_Head_Shield_Deflect, hitPoint, 0.4f, 0.9f);
                    armorRoom.PlaySound(SoundID.Spear_Bounce_Off_Wall, hitPoint, 0.35f, 0.85f);
                }
                SpawnArmorHit(armorCamera, hitPoint, -direction, armor.VultureMaskRicochetColor,
                    armor.VultureMaskRicochetFlashColor, armor.VultureMaskRicochetParticles);
                LogArmor(self, string.Format(CultureInfo.InvariantCulture,
                    "[armor] event=vulture_mask_drop chunk=4 accumulated={0:0.00} threshold={1:0.00} closeShotgun={2}",
                    vultureState != null ? CreatureMaskDamage(vulture) : 0f,
                    armor.VultureMaskDropThreshold, weapon.Pellets > 1 && distanceAlongRay <= weapon.FalloffStartPx));
            }
            if (shellHit)
            {
                SpawnArmorHit(armorCamera, hitPoint, -direction, armor.CentipedeShellBreakColor,
                    armor.CentipedeShellBreakFlashColor,
                    shellBroke ? armor.CentipedeShellBreakParticles : Mathf.Max(1, armor.CentipedeShellBreakParticles / 2));
                if (armorRoom != null)
                {
                    armorRoom.PlaySound(SoundID.Spear_Bounce_Off_Creauture_Shell, hitPoint, 0.35f, shellBroke ? 0.9f : 1.15f);
                    if (shellBroke)
                    {
                        armorRoom.PlaySound(SoundID.Red_Centipede_Shield_Falloff, hitPoint, 0.6f, 1f);
                    }
                }
                if (shellBroke)
                {
                    LogArmor(self, string.Format(CultureInfo.InvariantCulture,
                        "[armor] event=centipede_shell_break chunk={0} durability={1:0.00} dmgMult={2:0.00}",
                        shellChunk, shellRemaining, armor.CentipedeShellDamageMultiplier));
                }
            }

            EcoAi.NotifyGunHit(creature, self);
            if (antiHazard.Enabled && antiHazard.PoleMimicEnabled && creature is PoleMimic)
            {
                RevealPoleMimic((PoleMimic)creature, antiHazard);
                FinishLethalPoleMimic((PoleMimic)creature);
            }
            if (antiHazard.Enabled && antiHazard.TentaclePlantGunEnabled && creature is TentaclePlant)
            {
                HandleTentaclePlantHit(self, (TentaclePlant)creature, antiHazard);
            }
        }

        private static float CreatureMaskDamage(Vulture vulture)
        {
            CreatureArmorState state;
            return vulture != null && CreatureArmor.TryGet(vulture, out state) && state != null
                ? state.VultureMaskDamage : 0f;
        }

        private static void SpawnArmorHit(RoomCamera camera, Vector2 point, Vector2 normal, Color sparkColor,
            Color flashColor, int particles)
        {
            if (camera == null) return;
            HudFx.SpawnHit(camera, point, normal, true, sparkColor, flashColor, -1f, -1f, particles);
        }

        /// <summary>Replica of the private Lizard.HitHeadShield / HitInMouth (§22.1).</summary>
        private static bool LizardHeadShield(Lizard lizard, Vector2 direction)
        {
            if (lizard == null || lizard.bodyChunks == null || lizard.bodyChunks.Length == 0
                || lizard.lizardParams == null || lizard.bodyChunks[0] == null) return false;
            if (LizardHitInMouth(lizard, direction)) return false;
            float angle = Vector2.Angle(direction, -lizard.bodyChunks[0].Rotation);
            return angle < lizard.lizardParams.headShieldAngle + 20f * lizard.JawOpen;
        }

        private static bool LizardHitInMouth(Lizard lizard, Vector2 direction)
        {
            if (lizard == null || lizard.bodyChunks == null || lizard.bodyChunks.Length == 0
                || lizard.bodyChunks[0] == null) return false;
            if (direction.y > 0f) return false;
            direction = Vector3.Slerp(direction, new Vector2(0f, 1f), 0.1f);
            return Mathf.Abs(Vector2.Angle(direction, -lizard.bodyChunks[0].Rotation))
                < Mathf.Lerp(-15f, 11f, lizard.JawOpen);
        }

        // ------------------------------------------------------------------ release quick melee

        /// <summary>
        /// release idle-key melee. A press either escapes the plant/DropBug hold family or swings a
        /// zero-ammo cone following the mouse aim (player facing synced to the aim side).
        /// </summary>
        private static void MeleeTick(Player self, RWConfig config, RoomCamera camera)
        {
            MeleeConfig cfg = config.Melee;
            if (cfg == null || !cfg.Enabled) return;
            // release: normal mode suppresses melee together with fire/reload/wheel/switching.
            if (!WeaponModeRules.AllowsMelee(WeaponSystem.WeaponsActive)) return;
            if (self == null || self.room == null || self.dead || !self.Consious) return;
            PlayerCombatRuntime state = PlayerCombat.GetOrCreate(self);
            if (state == null) return;
            bool pressed = state.MeleePressLatched;
            state.MeleePressLatched = false;
            if (!pressed || DebugSpawner.PanelOpen) return;
            float now = Time.unscaledTime;

            AntiHazardConfig ah = config.AntiHazard;
            List<Creature.Grasp> hazardGrasps = null;
            List<Creature> hazardCreatures = null;
            List<Creature.Grasp> grabbedBy = self.grabbedBy;
            if (grabbedBy != null)
            {
                for (int i = 0; i < grabbedBy.Count; i++)
                {
                    Creature.Grasp grasp = grabbedBy[i];
                    if (grasp == null || grasp.grabber == null) continue;
                    if (!IsHazardGrabber(grasp.grabber, ah)) continue;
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
            CollectTentacleHolds(self, ah, holds);
            bool held = (hazardGrasps != null && hazardGrasps.Count > 0) || holds.Count > 0;
            // A held player may always cut free immediately, even if a swing was just used;
            // the 1.2s ward (and the cooldown for the next swing) still limit the follow-up.
            if (!held && now < state.NextMeleeTime) return;

            Vector2 direction = camera != null ? AimMath.DirectionFromPlayer(self, camera) : Vector2.zero;
            if (direction == Vector2.zero) direction = new Vector2(self.flipDirection == 0 ? 1f : self.flipDirection, 0f);
            if (direction == Vector2.zero) direction = Vector2.right;
            self.flipDirection = direction.x >= 0f ? 1 : -1;

            state.NextMeleeTime = now + Mathf.Max(0.05f, cfg.CooldownSeconds);
            if (held)
            {
                MeleeEscape(self, cfg, ah, state, camera, hazardGrasps, hazardCreatures, holds, direction);
                return;
            }
            MeleeSwing(self, cfg, ah, state, camera, direction);
        }

        private static void MeleeEscape(Player self, MeleeConfig cfg, AntiHazardConfig ah, PlayerCombatRuntime state,
            RoomCamera camera, List<Creature.Grasp> grasps, List<Creature> creatures, List<TentacleHold> holds,
            Vector2 direction)
        {
            float now = Time.unscaledTime;
            Vector2 center = HazardCenter(self, creatures, holds);
            ReleaseHazardHolds(self, grasps, creatures, holds, ah, "melee_escape", cfg.PlantStunTicks);
            if (creatures != null)
            {
                for (int i = 0; i < creatures.Count; i++)
                {
                    Creature creature = creatures[i];
                    if (creature == null) continue;
                    try
                    {
                        if (creature is PoleMimic && ah.PoleMimicEnabled)
                        {
                            RevealPoleMimic((PoleMimic)creature, ah);
                        }
                        if (creature is TentaclePlant && ah.TentaclePlantGunEnabled)
                        {
                            HandleTentaclePlantHit(self, (TentaclePlant)creature, ah);
                        }
                        int stun = creature is DropBug ? Mathf.Max(cfg.PlantStunTicks, ah.DropBugStunTicks)
                            : cfg.PlantStunTicks;
                        if (stun > 0 && !creature.dead) creature.Stun(stun);
                    }
                    catch (Exception ex)
                    {
                        RWProtoPlugin.LogErrorOnce("melee-escape-creature", ex);
                    }
                }
            }
            PushPlayerAway(self, ah, center);
            // release: an escape swing also clears any attached/nearby Leeches.
            Vector2 leechPoint;
            int leechHits = ClearLeeches(self, cfg, ah, state, self.mainBodyChunk.pos, direction, false,
                camera, out leechPoint);
            // Unified 1.2s (antiHazard.counterCooldownSeconds) anti-regrab ward, plus the new
            // per-Player bite ward held in the ConditionalWeakTable.
            CounterWardUntil[self] = now + ah.CounterCooldownSeconds;
            PlayerCombat.ArmBiteWard(self, ah.CounterCooldownSeconds);
            MeleeFx.Play(self, camera, self.mainBodyChunk.pos, direction, cfg.RadiusPx, cfg);
            if (self.room != null)
            {
                self.room.PlaySound(SoundID.Lizard_Jaws_Shut_Miss_Creature, self.mainBodyChunk, false,
                    Mathf.Clamp01(cfg.SwingSoundVolume), 1.35f);
            }
            LogMelee(self, state, cfg, string.Format(CultureInfo.InvariantCulture,
                "[melee] event=escape grasps={0} holds={1} leech={2} ward={3:0.00}s stun={4}t ammo=0",
                grasps != null ? grasps.Count : 0, holds != null ? holds.Count : 0, leechHits,
                ah.CounterCooldownSeconds, cfg.PlantStunTicks), true);
            HudPanel.Toast(ModText.ForOnGui("toast.melee_escape"), RWConfig.Current.Hud.AccentColor, 0.8f);
        }

        private static void MeleeSwing(Player self, MeleeConfig cfg, AntiHazardConfig ah, PlayerCombatRuntime state,
            RoomCamera camera, Vector2 direction)
        {
            Room room = self.room;
            Vector2 origin = self.mainBodyChunk.pos;
            MeleeFx.Play(self, camera, origin, direction, cfg.RadiusPx, cfg);
            if (room != null)
            {
                room.PlaySound(SoundID.Lizard_Jaws_Shut_Miss_Creature, self.mainBodyChunk, false,
                    Mathf.Clamp01(cfg.SwingSoundVolume), 1.35f);
            }
            int creatureHits = 0;
            int plantHits = 0;
            Vector2? firstHit = null;
            if (room != null && room.physicalObjects != null)
            {
                for (int layerIndex = 0; layerIndex < room.physicalObjects.Length; layerIndex++)
                {
                    List<PhysicalObject> layer = room.physicalObjects[layerIndex];
                    if (layer == null) continue;
                    for (int i = 0; i < layer.Count; i++)
                    {
                        Creature creature = layer[i] as Creature;
                        if (creature == null || creature.dead || creature is Player
                            || ReferenceEquals(creature, self) || creature.room != room) continue;
                        // release: Leeches are handled by the dedicated attached/72px clear below,
                        // so do not apply the generic melee cone damage twice.
                        if (creature is Leech && ah != null && ah.Enabled && ah.LeechEnabled) continue;
                        BodyChunk hitChunk = null;
                        Vector2 hitPoint = origin;
                        float bestDistance = float.MaxValue;
                        BodyChunk[] chunks = creature.bodyChunks;
                        if (chunks != null)
                        {
                            for (int k = 0; k < chunks.Length; k++)
                            {
                                BodyChunk chunk = chunks[k];
                                if (chunk == null) continue;
                                if (!MeleeConeContains(origin, direction, cfg, chunk.pos, chunk.rad)) continue;
                                float distance = Vector2.Distance(origin, chunk.pos);
                                if (distance < bestDistance)
                                {
                                    bestDistance = distance;
                                    hitChunk = chunk;
                                    hitPoint = chunk.pos;
                                }
                            }
                        }
                        if (creature is PoleMimic)
                        {
                            PoleMimic mimic = (PoleMimic)creature;
                            Vector2 tPoint;
                            float tDistance;
                            if (MeleeTentacleInCone(origin, direction, cfg, mimic.tentacle, out tPoint, out tDistance)
                                && tDistance < bestDistance)
                            {
                                bestDistance = tDistance;
                                hitChunk = chunks != null && chunks.Length > 0 ? chunks[0] : creature.mainBodyChunk;
                                hitPoint = tPoint;
                            }
                        }
                        if (creature is TentaclePlant)
                        {
                            TentaclePlant plant = (TentaclePlant)creature;
                            Vector2 tPoint;
                            float tDistance;
                            if (MeleeTentacleInCone(origin, direction, cfg, plant.tentacle, out tPoint, out tDistance)
                                && tDistance < bestDistance)
                            {
                                bestDistance = tDistance;
                                hitChunk = chunks != null && chunks.Length > 0 ? chunks[0] : creature.mainBodyChunk;
                                hitPoint = tPoint;
                            }
                        }
                        bool daddyTentacleHit = false;
                        if (creature is DaddyLongLegs && ah != null && ah.Enabled && ah.DaddyEnabled)
                        {
                            DaddyLongLegs daddy = (DaddyLongLegs)creature;
                            if (daddy.tentacles != null)
                            {
                                for (int ti = 0; ti < daddy.tentacles.Length; ti++)
                                {
                                    DaddyTentacle tentacle = daddy.tentacles[ti];
                                    Vector2 tPoint;
                                    float tDistance;
                                    if (!MeleeTentacleInCone(origin, direction, cfg, tentacle, out tPoint, out tDistance))
                                    {
                                        continue;
                                    }
                                    daddyTentacleHit = true;
                                    plantHits++;
                                    if (tDistance < bestDistance)
                                    {
                                        bestDistance = tDistance;
                                        hitPoint = tPoint;
                                    }
                                    ReleaseDaddyTentacle(daddy, tentacle, ah.DaddyTentacleStunFrames);
                                    if (firstHit == null) firstHit = tPoint;
                                }
                            }
                        }
                        if (hitChunk == null && !daddyTentacleHit) continue;
                        if (hitChunk != null)
                        {
                            try
                            {
                                creature.Violence(self.mainBodyChunk, direction * cfg.Knockback, hitChunk, null,
                                    Creature.DamageType.Blunt, cfg.Damage, 0f);
                                if (cfg.StunTicks > 0 && !creature.dead) creature.Stun(cfg.StunTicks);
                            }
                            catch (Exception ex)
                            {
                                RWProtoPlugin.LogErrorOnce("melee-victim", ex);
                            }
                            try
                            {
                                if (creature is PoleMimic && ah != null && ah.PoleMimicEnabled)
                                {
                                    RevealPoleMimic((PoleMimic)creature, ah);
                                }
                                if (creature is TentaclePlant && ah != null && ah.TentaclePlantGunEnabled)
                                {
                                    HandleTentaclePlantHit(self, (TentaclePlant)creature, ah);
                                    plantHits++;
                                }
                            }
                            catch (Exception ex)
                            {
                                RWProtoPlugin.LogErrorOnce("melee-plant", ex);
                            }
                            creatureHits++;
                            if (firstHit == null) firstHit = hitPoint;
                            if (camera != null) HudFx.SpawnHit(camera, hitPoint, -direction, true, null, null, -1f, -1f, 6);
                        }
                        else if (daddyTentacleHit)
                        {
                            creatureHits++;
                            if (camera != null) HudFx.SpawnHit(camera, hitPoint, -direction, true, null, null, -1f, -1f, 6);
                        }
                    }
                }
            }
            // release: attached Leeches and any Leech in the swing cone or within 72px die and are
            // knocked away; a successful clear arms the per-Player 1.5s regrab ward.
            Vector2 leechPoint;
            int leechHits = ClearLeeches(self, cfg, ah, state, origin, direction, true, camera, out leechPoint);
            creatureHits += leechHits;
            if (leechHits > 0 && firstHit == null) firstHit = leechPoint;
            // DaddyCorruption legs (not Creatures; live in updateList). Cutting a leg retracts it
            // and clears any hold/eat state, matching the gun counterplay suppression path.
            if (room != null && ah != null && ah.Enabled && ah.DaddyEnabled && room.updateList != null)
            {
                for (int i = 0; i < room.updateList.Count; i++)
                {
                    DaddyCorruption corruption = room.updateList[i] as DaddyCorruption;
                    if (corruption == null || corruption.room != room || corruption.bulbs == null) continue;
                    bool hitAny = false;
                    Vector2 legPoint = origin;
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
                                Vector2 point;
                                if (!MeleeCorruptionLegInCone(origin, direction, cfg, bulb.leg, out point)) continue;
                                ReleaseCorruptionLeg(corruption, bulb.leg, self, ah.DaddyCorruptionLegStunFrames);
                                hitAny = true;
                                legPoint = point;
                                if (firstHit == null) firstHit = point;
                            }
                        }
                    }
                    if (hitAny)
                    {
                        plantHits++;
                        if (camera != null) HudFx.SpawnHit(camera, legPoint, -direction, true, null, null, -1f, -1f, 6);
                    }
                }
            }
            // WormGrass contains no Creature/Grasp; cut the nearest patch column and suppress it.
            if (room != null && ah != null && ah.Enabled && ah.WormGrassEnabled && room.updateList != null)
            {
                for (int i = 0; i < room.updateList.Count; i++)
                {
                    object wg = room.updateList[i];
                    if (!IsWormGrassObject(wg)) continue;
                    UpdatableAndDeletable ud = wg as UpdatableAndDeletable;
                    if (ud == null || ud.room != room) continue;
                    Vector2? near = WormGrassNearPoint(wg, room, origin);
                    if (!near.HasValue) continue;
                    if (!MeleeConeContains(origin, direction, cfg, near.Value, 0f)) continue;
                    bool extended;
                    int suppressed = SuppressWormGrassNear(self, wg, near.Value, ah, out extended);
                    if (suppressed <= 0) continue;
                    plantHits++;
                    if (firstHit == null) firstHit = near.Value;
                    if (camera != null) HudFx.SpawnHit(camera, near.Value, -direction, true, null, null, -1f, -1f, 6);
                }
            }
            if (firstHit.HasValue && room != null)
            {
                room.PlaySound(SoundID.Rock_Hit_Creature, firstHit.Value,
                    Mathf.Clamp01(cfg.HitSoundVolume), 1.15f);
            }
            LogMelee(self, state, cfg, string.Format(CultureInfo.InvariantCulture,
                "[melee] event=swing dir=({0:0.0},{1:0.0}) radius={2:0.0} creatures={3} plants={4} ammo=0",
                direction.x, direction.y, cfg.RadiusPx, creatureHits, plantHits), false);
        }

        // ------------------------------------------------------------------ health buffer / kill rewards

        /// <summary>
        /// release: prefix of Creature.Update. Player.Update calls Creature.Update internally, so
        /// this is the only safe place to intercept the out-of-room death before vanilla Die()
        /// and Destroy() run (Creature.decompiled.cs:600-622). Non-Player creatures and the
        /// untunable NPC players pass straight through.
        /// </summary>
        private static void CreatureUpdate(On.Creature.orig_Update orig, Creature self, bool eu)
        {
            Player player = self as Player;
            if (player != null && IsTunablePlayer(player))
            {
                try
                {
                    WeaponSystem.TryPitRescue(player);
                }
                catch (Exception ex)
                {
                    RWProtoPlugin.LogErrorOnce("pit-rescue", ex);
                }
            }
            orig(self, eu);
        }

        private static void CreatureViolence(On.Creature.orig_Violence orig, Creature self, BodyChunk source,
            Vector2? directionAndMomentum, BodyChunk hitChunk, PhysicalObject.Appendage.Pos hitAppendage,
            Creature.DamageType type, float damage, float stunBonus)
        {
            Player player = self as Player;
            if (player != null && IsTunablePlayer(player))
            {
                try
                {
                    if (WeaponSystem.HandlePlayerViolence(player, source, directionAndMomentum, type, damage))
                    {
                        return;
                    }
                }
                catch (Exception ex)
                {
                    RWProtoPlugin.LogErrorOnce("health-violence", ex);
                }
            }
            orig(self, source, directionAndMomentum, hitChunk, hitAppendage, type, damage, stunBonus);
        }

        private static void CreatureDie(On.Creature.orig_Die orig, Creature self)
        {
            if (self != null && !(self is Player))
            {
                try
                {
                    WeaponSystem.TryAwardKill(self);
                }
                catch (Exception ex)
                {
                    RWProtoPlugin.LogErrorOnce("kill-ammo", ex);
                }
                try
                {
                    EcoAi.NotifyDied(self);
                }
                catch (Exception ex)
                {
                    RWProtoPlugin.LogErrorOnce("ecoai-died", ex);
                }
                DaddyCorePool.Remove(self);
            }
            orig(self);
            // release: start the corpse pass-through timer after the vanilla death transition. The
            // creature's body chunks keep their terrain collision; only object collision is
            // cleared later by CorpsePassThrough.Tick once the open/tunnel delay elapses.
            try
            {
                CorpsePassThrough.NotifyDied(self);
            }
            catch (Exception ex)
            {
                RWProtoPlugin.LogErrorOnce("corpse-died", ex);
            }
        }

        private static void PlayerTerrainImpact(On.Player.orig_TerrainImpact orig, Player self, int chunk,
            IntVector2 direction, float speed, bool firstContact)
        {
            bool tune = IsTunablePlayer(self);
            float effectiveSpeed = speed;
            if (tune)
            {
                try
                {
                    // The context always records the original speed for the health/death log and
                    // the fall-impact buffer; only the speed handed to vanilla may be clamped.
                    WeaponSystem.BeginFallImpactContext(self, speed, direction, firstContact);
                }
                catch (Exception ex)
                {
                    RWProtoPlugin.LogErrorOnce("health-fall-begin", ex);
                }
                try
                {
                    // release: raise the non-lethal TerrainImpact stun threshold by the active
                    // movement/jump modifiers (sprint multiplier while sprinting). Self-inflicted
                    // wall/ceiling/landing impacts are clamped to the vanilla stun threshold, while
                    // genuine high falls above the raised threshold and lethal falls (>60/80)
                    // still reach vanilla unchanged.
                    RWConfig config = RWConfig.Current;
                    MovementConfig movement = config != null ? config.Movement : null;
                    if (movement != null && movement.Enabled && firstContact)
                    {
                        bool gourmand = self.isGourmand;
                        bool sprinting = movement.SprintEnabled
                            && config.Controls != null && config.Controls.Sprint.AnyHeld();
                        float raised = MobilityRules.StunThreshold(gourmand, direction,
                            movement.MoveSpeedMultiplier, movement.JumpVelocityMultiplier,
                            movement.SprintSpeedMultiplier, sprinting);
                        effectiveSpeed = MobilityRules.ResolveImpactSpeed(speed, raised,
                            MobilityRules.BaseStun(gourmand), MobilityRules.LethalSpeed(gourmand));
                    }
                }
                catch (Exception ex)
                {
                    RWProtoPlugin.LogErrorOnce("terrain-impact-threshold", ex);
                }
            }
            try
            {
                orig(self, chunk, direction, effectiveSpeed, firstContact);
            }
            finally
            {
                if (tune)
                {
                    try
                    {
                        WeaponSystem.EndFallImpactContext(self);
                    }
                    catch (Exception ex)
                    {
                        RWProtoPlugin.LogErrorOnce("health-fall-end", ex);
                    }
                }
            }
        }

        /// <summary>
        /// release: Player.PyroDeath (Player.cs:3317-3351) creates the explosion and then calls Die().
        /// This hook sits in front of that method: the health invulnerability window absorbs a
        /// repeated call, otherwise with at least two pips the whole explosion is cancelled,
        /// one pip is spent and the Artificer overheat / self-explosion counters are cleared.
        /// The final pip, rain, story rooms and no-return abyss falls fall through to vanilla.
        /// </summary>
        private static void PlayerPyroDeath(On.Player.orig_PyroDeath orig, Player self)
        {
            bool tune = IsTunablePlayer(self);
            if (tune)
            {
                try
                {
                    if (WeaponSystem.TryAbsorbLethalDuringInvuln(self, "pyro_death")) return;
                }
                catch (Exception ex)
                {
                    RWProtoPlugin.LogErrorOnce("health-pyro-invuln", ex);
                }
                try
                {
                    if (WeaponSystem.TryBufferPyroDeath(self)) return;
                }
                catch (Exception ex)
                {
                    RWProtoPlugin.LogErrorOnce("health-pyro-buffer", ex);
                }
                WeaponSystem.BeginPyroDeathContext(self);
            }
            try
            {
                orig(self);
            }
            finally
            {
                if (tune)
                {
                    try
                    {
                        WeaponSystem.EndPyroDeathContext(self);
                    }
                    catch (Exception ex)
                    {
                        RWProtoPlugin.LogErrorOnce("health-pyro-context", ex);
                    }
                }
            }
        }

        private static void PlayerDie(On.Player.orig_Die orig, Player self)
        {
            bool tune = IsTunablePlayer(self);
            string reason = "unbuffered";
            if (tune)
            {
                // release: the health invulnerability timer is the very first gate. A second lethal
                // call inside the 1.25s window (same spear explosion, repeat PyroDeath, drowning
                // that keeps calling Die, repeated shock) is absorbed without HP or pip loss.
                // This is what ends the "one spear, two pips" and "0.02s in water, three pips at
                // invuln=1.23s" patterns from LogOutput L119-120 / L223-224 / L674-677.
                try
                {
                    if (WeaponSystem.TryAbsorbLethalDuringInvuln(self, "death")) return;
                }
                catch (Exception ex)
                {
                    RWProtoPlugin.LogErrorOnce("health-invuln-gate", ex);
                }
                // release: vanilla TerrainImpact's lethal fall branch calls Die() directly. The
                // context bracket set by PlayerTerrainImpact lets this hook catch exactly that
                // call. release keeps each context's dedicated prompt/log, then falls through to the
                // universal lethal buffer when that specific buffer declines.
                bool fallImpact = false;
                try
                {
                    fallImpact = WeaponSystem.IsFallImpactContext(self);
                }
                catch (Exception ex)
                {
                    RWProtoPlugin.LogErrorOnce("health-fall-context", ex);
                }
                bool shockContext = false;
                try
                {
                    shockContext = WeaponSystem.IsShockContext(self);
                }
                catch (Exception ex)
                {
                    RWProtoPlugin.LogErrorOnce("health-shock-context", ex);
                }
                bool pyroContext = false;
                try
                {
                    pyroContext = WeaponSystem.IsPyroDeathContext(self);
                }
                catch (Exception ex)
                {
                    RWProtoPlugin.LogErrorOnce("health-pyro-context-check", ex);
                }
                HealthConfig healthCfg = RWConfig.Current.Health;
                bool universal = healthCfg != null && healthCfg.Enabled
                    && healthCfg.UniversalLethalBufferEnabled;
                bool blacklisted = false;
                string blacklistReason = null;
                if (universal)
                {
                    try
                    {
                        blacklisted = WeaponSystem.IsUniversalLethalBlacklisted(self, out blacklistReason);
                    }
                    catch (Exception ex)
                    {
                        RWProtoPlugin.LogErrorOnce("health-blacklist", ex);
                    }
                }
                if (blacklisted)
                {
                    // Explicit blacklist: last pip, lethal rain, void-sea/AI story rooms, or an
                    // abyss death without a legal in-room return point. Let vanilla resolve it.
                    reason = "blacklist:" + (blacklistReason ?? "unknown");
                }
                else if (fallImpact)
                {
                    try
                    {
                        if (WeaponSystem.TryBufferFallImpact(self))
                        {
                            return;
                        }
                    }
                    catch (Exception ex)
                    {
                        RWProtoPlugin.LogErrorOnce("health-fall-death", ex);
                    }
                    if (universal)
                    {
                        try
                        {
                            if (WeaponSystem.TryUniversalLethalBuffer(self, "fall_impact"))
                            {
                                return;
                            }
                        }
                        catch (Exception ex)
                        {
                            RWProtoPlugin.LogErrorOnce("health-universal-fall", ex);
                        }
                    }
                    reason = "fall-unbuffered";
                }
                else if (shockContext)
                {
                    // release: a lethal Centipede.Shock that reached Die() was either disabled or
                    // arrived with the last pip. release lets the universal buffer catch it only
                    // when the shock-specific buffer is disabled/declined and at least 2 pips
                    // remain; otherwise it still falls through to vanilla electric death.
                    if (universal)
                    {
                        try
                        {
                            if (WeaponSystem.TryUniversalLethalBuffer(self, "centipede_shock"))
                            {
                                return;
                            }
                        }
                        catch (Exception ex)
                        {
                            RWProtoPlugin.LogErrorOnce("health-universal-shock", ex);
                        }
                    }
                    reason = "shock-unbuffered";
                }
                else
                {
                    bool dropBugAmbush = false;
                    try
                    {
                        dropBugAmbush = WeaponSystem.IsDropBugAmbush(self);
                    }
                    catch (Exception ex)
                    {
                        RWProtoPlugin.LogErrorOnce("health-dropbug-check", ex);
                    }
                    if (dropBugAmbush)
                    {
                        try
                        {
                            if (WeaponSystem.TryBufferDropBug(self))
                            {
                                return;
                            }
                        }
                        catch (Exception ex)
                        {
                            RWProtoPlugin.LogErrorOnce("health-dropbug-death", ex);
                        }
                        if (universal)
                        {
                            try
                            {
                                if (WeaponSystem.TryUniversalLethalBuffer(self, "dropbug_ambush"))
                                {
                                    return;
                                }
                            }
                            catch (Exception ex)
                            {
                                RWProtoPlugin.LogErrorOnce("health-universal-dropbug", ex);
                            }
                        }
                        reason = "dropbug-unbuffered";
                    }
                    else if (universal)
                    {
                        try
                        {
                            if (WeaponSystem.TryUniversalLethalBuffer(self, null))
                            {
                                return;
                            }
                        }
                        catch (Exception ex)
                        {
                            reason = "error";
                            RWProtoPlugin.LogErrorOnce("health-universal", ex);
                        }
                        reason = "unbuffered";
                    }
                    else
                    {
                        try
                        {
                            if (WeaponSystem.TryInterceptDeath(self, out reason))
                            {
                                return;
                            }
                        }
                        catch (Exception ex)
                        {
                            reason = "error";
                            RWProtoPlugin.LogErrorOnce("health-death", ex);
                        }
                    }
                }
                // release: normalize the final reason so the death log distinguishes pyro_death /
                // centipede_shock / drown / abyss_destroy from generic unbuffered deaths.
                try
                {
                    reason = WeaponSystem.ClassifyDeathReason(self, reason, fallImpact, shockContext,
                        pyroContext);
                }
                catch (Exception ex)
                {
                    RWProtoPlugin.LogErrorOnce("health-classify-death", ex);
                }
            }
            // release: this call was not intercepted and vanilla death is about to proceed. Zero the
            // mod's HP before orig(Die) so the death-screen HUD shows HP 0/100 and an empty bar
            // instead of the frozen remainder (e.g. 33/100 at "last-pip").
            if (tune)
            {
                try
                {
                    WeaponSystem.ZeroHealthForDeathHud(self);
                }
                catch (Exception ex)
                {
                    RWProtoPlugin.LogErrorOnce("health-death-hud-zero", ex);
                }
            }
            bool wasDead = self != null && self.dead;
            orig(self);
            if (tune && !wasDead && self.dead)
            {
                try
                {
                    WeaponSystem.LogPlayerDeath(self, reason);
                }
                catch (Exception ex)
                {
                    RWProtoPlugin.LogErrorOnce("health-death-log", ex);
                }
                try
                {
                    WeaponSystem.LogDeathSummary(self);
                }
                catch (Exception ex)
                {
                    RWProtoPlugin.LogErrorOnce("death-summary-log", ex);
                }
                try
                {
                    if (self.bodyChunks != null && self.bodyChunks.Length > 0 && self.bodyChunks[0] != null
                        && self.bodyChunks[0].pos.y < 0f)
                    {
                        WeaponSystem.LogPitDeathBypass(self, reason);
                    }
                }
                catch (Exception ex)
                {
                    RWProtoPlugin.LogErrorOnce("pit-bypass-log", ex);
                }
            }
        }

        private static void WeaponThrown(
            On.Weapon.orig_Thrown orig,
            Weapon self,
            Creature thrownBy,
            Vector2 thrownPos,
            Vector2? firstFrameTraceFromPos,
            IntVector2 throwDir,
            float frc,
            bool eu)
        {
            orig(self, thrownBy, thrownPos, firstFrameTraceFromPos, throwDir, frc, eu);

            try
            {
                // release: normal mode (weapons off) blocks the 360-degree mouse redirect so
                // vanilla throws keep their original cardinal direction.
                if (!WeaponModeRules.AllowsThrowRedirection(WeaponSystem.WeaponsActive)) return;
                if (!RWConfig.Current.Throw.Aim360Enabled) return;
                Player player = thrownBy as Player;
                if (self == null || !IsTunablePlayer(player) || player.room == null || self.room == null) return;
                if (self.firstChunk == null) return;

                RoomCamera camera = FindCamera(player);
                if (camera == null) return;

                ThrowConfig throwCfg = RWConfig.Current.Throw;
                Vector2 direction = GetAimDirection(player, camera);
                if (direction == Vector2.zero) return;

                // release: near-horizontal aim snaps to pure (+/-1, 0). Vanilla Spear wall-stick
                // requires firstChunk.ContactPoint == throwDir and a solid tile at throwDir
                // (Spear.decompiled.cs:516), so a diagonal cardinal would miss the stick check.
                // 0 disables the snap and keeps the full 360-degree throw.
                if (throwCfg.HorizontalSnapDegrees > 0f && Mathf.Abs(direction.x) > 0.0001f)
                {
                    float horizontalAngle = Mathf.Abs(Mathf.Atan2(direction.y, Mathf.Abs(direction.x)))
                        * Mathf.Rad2Deg;
                    if (horizontalAngle <= throwCfg.HorizontalSnapDegrees)
                    {
                        direction = new Vector2(Mathf.Sign(direction.x), 0f);
                    }
                }

                // Keep the internal (integer) throwDir cardinal so vanilla wall-stick checks still
                // work, but send the weapon along the exact mouse direction through Weapon.Shoot's
                // float-vector entry point, then overwrite the speed with the 360 degree vector.
                int sx = Math.Sign(direction.x);
                int sy = Math.Sign(direction.y);
                IntVector2 snapped = Mathf.Abs(direction.x) >= Mathf.Abs(direction.y)
                    ? new IntVector2(sx, 0)
                    : new IntVector2(0, sy);
                if (snapped.x == 0 && snapped.y == 0) return;

                self.Shoot(thrownBy, thrownPos, snapped.ToVector2(), frc, eu);
                self.firstChunk.vel = direction * (40f * frc);
                self.setRotation = direction;
            }
            catch (Exception ex)
            {
                RWProtoPlugin.LogErrorOnce("throw360", ex);
            }
        }
    }
}
