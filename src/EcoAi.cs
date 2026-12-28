using System;
using System.Collections.Generic;
using System.Globalization;
using Noise;
using RWCustom;
using UnityEngine;

namespace AIGame2.RWProto
{
    /// <summary>
    /// release ecology glue. Three independent pieces:
    ///  - every shot emits a real <see cref="InGameNoise"/> at the muzzle (Room.InGameNoise);
    ///  - lizards that were shot below ecoAi.fleeHealthThreshold raise their fear of the player,
    ///    re-target away from the player and run (a lightweight overlay on LizardAI.Update);
    ///  - hunting/fleeing ground lizards that intend to move but stay nearly still for
    ///    ecoAi.unstuckIntentSeconds get a safe repath plus a small nudge and a rate-limited log.
    /// All tuning lives in rw_tuning.json.ecoAi.
    /// </summary>
    internal static class EcoAi
    {
        private sealed class State
        {
            internal bool GunHit;
            internal bool WeightsCaptured;
            internal float ThreatWeightBase = 1f;
            internal float PreyWeightBase = 1f;
            internal ThreatTracker ThreatOwner;
            internal ThreatTracker.ThreatPoint PlayerThreat;
            internal bool HasFleeDest;
            internal WorldCoordinate FleeDest;
            internal int FleeRoom = -1;
            internal float NextFleeRepath;
            internal float NextFleeLogAt;
            internal bool HasAnchor;
            internal Vector2 AnchorPos;
            internal float StationarySince;
            internal float NextUnstuckAt;
            internal float NextUnstuckLogAt;
        }

        private static readonly Dictionary<Creature, State> States = new Dictionary<Creature, State>();

        internal static void Reset()
        {
            foreach (State state in States.Values)
            {
                RemovePlayerThreat(state);
            }
            States.Clear();
        }

        internal static void NotifyDied(Creature creature)
        {
            if (creature == null) return;
            State state;
            if (States.TryGetValue(creature, out state) && state != null) RemovePlayerThreat(state);
            States.Remove(creature);
        }

        private static void RemovePlayerThreat(State state)
        {
            if (state == null) return;
            if (state.PlayerThreat != null && state.ThreatOwner != null)
            {
                try
                {
                    state.ThreatOwner.RemoveThreatPoint(state.PlayerThreat);
                }
                catch (Exception ex)
                {
                    RWProtoPlugin.LogErrorOnce("ecoai-threat-remove", ex);
                }
            }
            state.PlayerThreat = null;
            state.ThreatOwner = null;
        }

        private static void EnsurePlayerThreat(LizardAI ai, Lizard lizard, State state, Player player, EcoAiConfig cfg)
        {
            if (ai == null || ai.threatTracker == null || player == null || lizard == null || lizard.room == null) return;
            if (state.PlayerThreat == null || !ReferenceEquals(state.ThreatOwner, ai.threatTracker))
            {
                RemovePlayerThreat(state);
                state.ThreatOwner = ai.threatTracker;
                state.PlayerThreat = ai.threatTracker.AddThreatPoint(
                    player.abstractCreature.creatureTemplate,
                    lizard.room.GetWorldCoordinate(player.mainBodyChunk.pos),
                    cfg.FleeThreatPointSeverity);
            }
            if (state.PlayerThreat != null)
            {
                state.PlayerThreat.pos = lizard.room.GetWorldCoordinate(player.mainBodyChunk.pos);
                state.PlayerThreat.severity = cfg.FleeThreatPointSeverity;
            }
        }

        internal static void NotifyGunHit(Creature creature, Player shooter)
        {
            EcoAiConfig cfg = RWConfig.Current.EcoAi;
            if (!cfg.Enabled || creature == null || shooter == null) return;
            if (!(creature is Lizard)) return; // PoleMimic, TentaclePlant, WormGrass and other hazards are excluded
            State state = GetOrCreate(creature);
            state.GunHit = true;
        }

        /// <summary>Real noise event at the muzzle; Room.InGameNoise wakes every creature in the room.</summary>
        internal static void EmitGunshotNoise(Player shooter, Vector2 muzzle)
        {
            EcoAiConfig cfg = RWConfig.Current.EcoAi;
            if (!cfg.Enabled || shooter == null || shooter.room == null) return;
            if (cfg.GunshotNoiseStrength <= 0f) return;
            try
            {
                shooter.room.InGameNoise(new InGameNoise(muzzle, cfg.GunshotNoiseStrength, shooter,
                    cfg.GunshotNoiseInteresting));
            }
            catch (Exception ex)
            {
                RWProtoPlugin.LogErrorOnce("ecoai-noise", ex);
            }
        }

        /// <summary>Postfix of On.LizardAI.Update (called by GameHooks right after the vanilla AI tick).</summary>
        internal static void OnLizardAiUpdate(LizardAI ai)
        {
            EcoAiConfig cfg = RWConfig.Current.EcoAi;
            if (ai == null || ai.creature == null) return;
            Lizard lizard = ai.creature.realizedCreature as Lizard;
            if (lizard == null || lizard.dead || lizard.room == null || lizard.State == null)
            {
                if (lizard != null)
                {
                    State old;
                    if (States.TryGetValue(lizard, out old) && old != null) RemovePlayerThreat(old);
                    States.Remove(lizard);
                }
                return;
            }
            State state = GetOrCreate(lizard);
            if (!cfg.Enabled)
            {
                RemovePlayerThreat(state);
                return;
            }
            LizardState lizardState = lizard.State as LizardState;
            float now = Time.unscaledTime;
            bool wounded = state.GunHit && lizardState != null && lizardState.health < cfg.FleeHealthThreshold;

            Player player = wounded && cfg.FleeOnGunHitEnabled
                ? NearestPlayerInRoom(lizard.room, lizard.mainBodyChunk.pos) : null;
            if (player != null)
            {
                EnsurePlayerThreat(ai, lizard, state, player, cfg);
                ApplyFleeWeights(ai, state, cfg);
                Vector2 playerPos = player.mainBodyChunk.pos;
                float radius = cfg.FleeTriggerRadiusPx;
                if (radius <= 0f || Vector2.Distance(lizard.mainBodyChunk.pos, playerPos) <= radius)
                {
                    WorldCoordinate destination;
                    bool repath = !state.HasFleeDest || state.FleeRoom != lizard.room.abstractRoom.index
                        || now >= state.NextFleeRepath
                        || !ai.pathFinder.CoordinateViable(state.FleeDest);
                    if (repath)
                    {
                        destination = PickFleeDestination(ai, lizard, player, state, cfg);
                        state.FleeDest = destination;
                        state.HasFleeDest = true;
                        state.FleeRoom = lizard.room.abstractRoom.index;
                        state.NextFleeRepath = now + Mathf.Max(0.05f, cfg.FleeRepathSeconds);
                        if (now >= state.NextFleeLogAt)
                        {
                            state.NextFleeLogAt = now + 2f;
                            Log("flee", lizard, ai, " hp=" + lizardState.health.ToString("0.00", CultureInfo.InvariantCulture)
                                + " dist=" + Vector2.Distance(lizard.mainBodyChunk.pos, playerPos).ToString("0", CultureInfo.InvariantCulture)
                                + " dest=" + destination.x + "," + destination.y);
                        }
                    }
                    if (state.HasFleeDest)
                    {
                        ai.creature.abstractAI.SetDestination(state.FleeDest);
                    }
                    // Match the vanilla Flee branch closely enough that the Hunt bite/animation
                    // paths stop treating the player as prey this tick, while still running away.
                    ai.fear = Mathf.Max(ai.fear, 1f);
                    ai.panic = Mathf.Max(ai.panic, 40);
                    ai.runSpeed = Mathf.Max(ai.runSpeed, cfg.FleeRunSpeed);
                    if (ai.threatTracker != null)
                    {
                        ai.focusCreature = ai.threatTracker.mostThreateningCreature;
                    }
                    ai.behavior = LizardAI.Behavior.Flee;
                }
            }
            else
            {
                RemovePlayerThreat(state);
            }

            if (cfg.UnstuckEnabled) ApplyUnstuck(ai, lizard, state, cfg);
        }

        private static State GetOrCreate(Creature creature)
        {
            State state;
            if (States.TryGetValue(creature, out state) && state != null) return state;
            state = new State();
            States[creature] = state;
            return state;
        }

        private static void ApplyFleeWeights(LizardAI ai, State state, EcoAiConfig cfg)
        {
            if (ai.utilityComparer == null || ai.threatTracker == null) return;
            UtilityComparer.UtilityTracker threat =
                ai.utilityComparer.GetUtilityTracker(ai.threatTracker);
            UtilityComparer.UtilityTracker prey = ai.preyTracker != null
                ? ai.utilityComparer.GetUtilityTracker(ai.preyTracker) : null;
            if (!state.WeightsCaptured)
            {
                state.WeightsCaptured = true;
                state.ThreatWeightBase = threat != null ? threat.weight : 1f;
                state.PreyWeightBase = prey != null ? prey.weight : 0.6f;
            }
            if (threat != null)
            {
                threat.weight = state.ThreatWeightBase * Mathf.Max(1f, cfg.FleeThreatWeightMultiplier);
            }
            if (prey != null)
            {
                prey.weight = state.PreyWeightBase * Mathf.Clamp01(cfg.FleePreyWeightMultiplier);
            }
        }

        private static Player NearestPlayerInRoom(Room room, Vector2 around)
        {
            if (room == null || room.game == null || room.game.Players == null) return null;
            Player best = null;
            float bestDistance = float.MaxValue;
            for (int i = 0; i < room.game.Players.Count; i++)
            {
                AbstractCreature abstractCreature = room.game.Players[i];
                if (abstractCreature == null) continue;
                Player player = abstractCreature.realizedCreature as Player;
                if (player == null || player.isNPC || player.dead || !ReferenceEquals(player.room, room)) continue;
                float distance = Vector2.Distance(around, player.mainBodyChunk.pos);
                if (distance < bestDistance)
                {
                    bestDistance = distance;
                    best = player;
                }
            }
            return best;
        }

        private static WorldCoordinate PickFleeDestination(LizardAI ai, Lizard lizard, Player player,
            State state, EcoAiConfig cfg)
        {
            Room room = lizard.room;
            Vector2 playerPos = player.mainBodyChunk.pos;
            WorldCoordinate best = ai.creature.pos;
            float bestScore = float.MinValue;
            bool found = false;
            int samples = Mathf.Clamp(cfg.FleeSampleCount, 1, 64);
            int width = Mathf.Max(1, room.TileWidth);
            int height = Mathf.Max(1, room.TileHeight);
            IntVector2 selfTile = ai.creature.pos.Tile;
            for (int i = 0; i < samples; i++)
            {
                int tx = UnityEngine.Random.Range(0, width);
                int ty = UnityEngine.Random.Range(0, height);
                WorldCoordinate candidate = new WorldCoordinate(room.abstractRoom.index, tx, ty, -1);
                if (!ai.pathFinder.CoordinateViable(candidate)) continue;
                float distancePlayer = Vector2.Distance(room.MiddleOfTile(candidate), playerPos);
                int distanceSelf = Mathf.Abs(tx - selfTile.x) + Mathf.Abs(ty - selfTile.y);
                float score = distancePlayer - distanceSelf * 2f;
                if (score > bestScore)
                {
                    bestScore = score;
                    best = candidate;
                    found = true;
                }
            }
            if (!found && ai.threatTracker != null)
            {
                best = ai.threatTracker.FleeTo(ai.creature.pos, 5, 20, true);
            }
            return best;
        }

        private static void ApplyUnstuck(LizardAI ai, Lizard lizard, State state, EcoAiConfig cfg)
        {
            float now = Time.unscaledTime;
            bool hunting = ai.behavior == LizardAI.Behavior.Hunt || ai.behavior == LizardAI.Behavior.Flee;
            bool movingIntent = hunting && ai.runSpeed > 0.05f;
            bool grounded = false;
            if (lizard.bodyChunks != null)
            {
                for (int i = 0; i < lizard.bodyChunks.Length; i++)
                {
                    if (lizard.bodyChunks[i] != null && lizard.bodyChunks[i].ContactPoint.y < 0)
                    {
                        grounded = true;
                        break;
                    }
                }
            }
            bool eligible = movingIntent && grounded && !lizard.Stunned
                && lizard.Submersion < 0.5f && lizard.enteringShortCut == null;
            Vector2 pos = lizard.mainBodyChunk.pos;
            if (!eligible)
            {
                state.HasAnchor = true;
                state.AnchorPos = pos;
                state.StationarySince = now;
                return;
            }
            if (!state.HasAnchor)
            {
                state.HasAnchor = true;
                state.AnchorPos = pos;
                state.StationarySince = now;
                return;
            }
            float moved = Vector2.Distance(pos, state.AnchorPos);
            if (moved > Mathf.Max(1f, cfg.UnstuckMoveResetPx))
            {
                state.AnchorPos = pos;
                state.StationarySince = now;
                return;
            }
            if (now < state.NextUnstuckAt) return;
            float stationarySeconds = now - state.StationarySince;
            if (stationarySeconds < cfg.UnstuckIntentSeconds) return;

            Vector2 intended = Vector2.zero;
            Player player = NearestPlayerInRoom(lizard.room, pos);
            if (player != null)
            {
                intended = ai.behavior == LizardAI.Behavior.Hunt
                    ? player.mainBodyChunk.pos - pos : pos - player.mainBodyChunk.pos;
            }
            if (intended.sqrMagnitude < 0.01f) intended = Vector2.right;
            intended.Normalize();

            WorldCoordinate nearby = PickNearbyDestination(ai, lizard, intended, cfg, pos);
            ai.creature.abstractAI.SetDestination(nearby);

            Vector2 push = new Vector2(intended.x * cfg.UnstuckPushHorizontal, cfg.UnstuckPushUp);
            if (lizard.bodyChunks != null)
            {
                for (int i = 0; i < lizard.bodyChunks.Length && i < 2; i++)
                {
                    BodyChunk chunk = lizard.bodyChunks[i];
                    if (chunk == null) continue;
                    chunk.vel += i == 0 ? push : push * 0.7f;
                }
            }
            state.AnchorPos = pos;
            state.StationarySince = now;
            state.NextUnstuckAt = now + Mathf.Max(0.1f, cfg.UnstuckCooldownSeconds);
            if (now >= state.NextUnstuckLogAt)
            {
                state.NextUnstuckLogAt = now + Mathf.Max(0.1f, cfg.UnstuckLogIntervalSeconds);
                Log("unstuck", lizard, ai, " behavior=" + ai.behavior
                    + " stationary=" + stationarySeconds.ToString("0.00", CultureInfo.InvariantCulture) + "s"
                    + " dest=" + nearby.x + "," + nearby.y
                    + " push=" + push.x.ToString("0.00", CultureInfo.InvariantCulture) + ","
                    + push.y.ToString("0.00", CultureInfo.InvariantCulture));
            }
        }

        private static WorldCoordinate PickNearbyDestination(LizardAI ai, Lizard lizard, Vector2 intended,
            EcoAiConfig cfg, Vector2 pos)
        {
            Room room = lizard.room;
            IntVector2 origin = room.GetTilePosition(pos);
            WorldCoordinate best = ai.creature.pos;
            float bestScore = float.MinValue;
            bool found = false;
            int radius = Mathf.Clamp(cfg.UnstuckRepathRadiusTiles, 1, 40);
            for (int i = 0; i < 20; i++)
            {
                int tx = Mathf.Clamp(origin.x + UnityEngine.Random.Range(-radius, radius + 1), 0, room.TileWidth - 1);
                int ty = Mathf.Clamp(origin.y + UnityEngine.Random.Range(-radius, radius + 1), 0, room.TileHeight - 1);
                if (tx == origin.x && ty == origin.y) continue;
                WorldCoordinate candidate = new WorldCoordinate(room.abstractRoom.index, tx, ty, -1);
                if (!ai.pathFinder.CoordinateViable(candidate)) continue;
                Vector2 direction = room.MiddleOfTile(candidate) - pos;
                if (direction.sqrMagnitude < 0.01f) continue;
                direction.Normalize();
                float score = Vector2.Dot(direction, intended) * 4f - Vector2.Distance(pos, room.MiddleOfTile(candidate)) * 0.05f;
                if (score > bestScore)
                {
                    bestScore = score;
                    best = candidate;
                    found = true;
                }
            }
            return found ? best : ai.creature.pos;
        }

        private static void Log(string evt, Lizard lizard, LizardAI ai, string extra)
        {
            if (RWProtoPlugin.Log == null) return;
            IntVector2 tile = lizard.abstractCreature.pos.Tile;
            RWProtoPlugin.Log.LogInfo("[ecoai] event=" + evt + " creature=Lizard"
                + " room=" + lizard.room.abstractRoom.name
                + " tile=" + tile.x + "," + tile.y
                + " hp=" + (((lizard.State as LizardState) != null)
                    ? ((LizardState)lizard.State).health.ToString("0.00", CultureInfo.InvariantCulture) : "?")
                + (extra ?? ""));
        }
    }
}
