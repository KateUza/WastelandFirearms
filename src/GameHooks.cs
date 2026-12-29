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
    /// Rain World gameplay hooks (partial): shared state, the 24 On.* hook registrations and
    /// their uninstall path, plus generic camera/reflection/ray/cleanup/log helpers. Domain
    /// behaviour lives in the sibling GameHooks.*.cs partial files.
    /// </summary>
    internal static partial class GameHooks
    {
        private static readonly FieldInfo LedgeGrabCounterField =
            typeof(Player).GetField("ledgeGrabCounter", BindingFlags.Instance | BindingFlags.NonPublic);

        private static readonly FieldInfo DontGrabStuffField =
            typeof(Player).GetField("dontGrabStuff", BindingFlags.Instance | BindingFlags.NonPublic);

        private static readonly FieldInfo DynamicRunSpeedField =
            typeof(Player).GetField("dynamicRunSpeed", BindingFlags.Instance | BindingFlags.NonPublic);

        private static readonly Dictionary<Player, float> CounterWardUntil = new Dictionary<Player, float>();

        private static readonly Dictionary<Player, int> SprintFrameCounter = new Dictionary<Player, int>();

        private static readonly Dictionary<Player, float> SprintLogTime = new Dictionary<Player, float>();

        private static readonly Dictionary<Player, float> ZeroGLogTime = new Dictionary<Player, float>();

        private static readonly Dictionary<Player, float> JumpLogTime = new Dictionary<Player, float>();

        // release: gun-only core health pool for DaddyLongLegs variants. The vanilla template has
        // 200x damage resistance, so the normal Violence path can never be depleted by bullets.
        private static readonly Dictionary<Creature, float> DaddyCorePool = new Dictionary<Creature, float>();

        private static readonly Dictionary<Player, float> AntiHazardLogTime = new Dictionary<Player, float>();

        private static float _daddyNextPruneTime;

        // release: per-DaddyCorruption hit pressure (weapon damage accumulated inside a short
        // window) plus the deadline of the inactivity/suppression state it triggers.
        private sealed class CorruptionSuppressState
        {
            internal float Pressure;
            internal float LastHitTime;
            internal float SuppressUntil;
            internal int HitCount;
        }

        private static readonly Dictionary<DaddyCorruption, CorruptionSuppressState> CorruptionSuppressStates =
            new Dictionary<DaddyCorruption, CorruptionSuppressState>();

        private static float _corruptionNextPruneTime;

        // release: WormGrass / WormGrassPatch / Worm and CreatureAndPull are internal in
        // Assembly-CSharp (WormGrass.decompiled.cs:6,451-453), so their fields are read and
        // written through cached reflection metadata. The On.WormGrass hook delegates are
        // lambdas because this assembly cannot name the internal parameter type directly.
        private static readonly Type WormGrassType =
            typeof(UpdatableAndDeletable).Assembly.GetType("WormGrass");

        private static readonly Type WormGrassPatchType = WormGrassType != null
            ? WormGrassType.GetNestedType("WormGrassPatch", BindingFlags.Public | BindingFlags.NonPublic) : null;

        private static readonly Type WormGrassWormType = WormGrassType != null
            ? WormGrassType.GetNestedType("Worm", BindingFlags.Public | BindingFlags.NonPublic) : null;

        private static readonly Type WormGrassPullType = WormGrassPatchType != null
            ? WormGrassPatchType.GetNestedType("CreatureAndPull", BindingFlags.Public | BindingFlags.NonPublic) : null;

        private static readonly Type WormGrassSegmentType = WormGrassWormType != null
            ? WormGrassWormType.GetNestedType("Segment", BindingFlags.Public | BindingFlags.NonPublic) : null;

        private static readonly FieldInfo WormGrassPatchesField = FindInstanceField(WormGrassType, "patches");

        private static readonly FieldInfo WormGrassWormsField = FindInstanceField(WormGrassType, "worms");

        private static readonly FieldInfo WormGrassCosmeticWormsField = FindInstanceField(WormGrassType, "cosmeticWorms");

        private static readonly FieldInfo WormGrassPatchTilesField = FindInstanceField(WormGrassPatchType, "tiles");

        private static readonly FieldInfo WormGrassPatchSizesField = FindInstanceField(WormGrassPatchType, "sizes");

        private static readonly FieldInfo WormGrassPatchOwnerField = FindInstanceField(WormGrassPatchType, "wormGrass");

        private static readonly FieldInfo WormGrassPatchTrackedField = FindInstanceField(WormGrassPatchType, "trackedCreatures");

        private static readonly FieldInfo WormGrassWormOwnerField = FindInstanceField(WormGrassWormType, "wormGrass");

        private static readonly FieldInfo WormGrassWormBasePosField = FindInstanceField(WormGrassWormType, "basePos");

        private static readonly FieldInfo WormGrassWormPosField = FindInstanceField(WormGrassWormType, "pos");

        private static readonly FieldInfo WormGrassWormLastPosField = FindInstanceField(WormGrassWormType, "lastPos");

        private static readonly FieldInfo WormGrassWormVelField = FindInstanceField(WormGrassWormType, "vel");

        private static readonly FieldInfo WormGrassWormAttachedField = FindInstanceField(WormGrassWormType, "attachedChunk");

        private static readonly FieldInfo WormGrassWormFocusField = FindInstanceField(WormGrassWormType, "focusCreature");

        private static readonly FieldInfo WormGrassWormExcitementField = FindInstanceField(WormGrassWormType, "excitement");

        private static readonly FieldInfo WormGrassWormDragField = FindInstanceField(WormGrassWormType, "dragForce");

        private static readonly FieldInfo WormGrassWormStuckField = FindInstanceField(WormGrassWormType, "underGroundStuckPos");

        private static readonly FieldInfo WormGrassWormSegmentsField = FindInstanceField(WormGrassWormType, "segments");

        private static readonly FieldInfo WormGrassWormBelowGroundField = FindInstanceField(WormGrassWormType, "belowGroundPos");

        private static readonly FieldInfo WormGrassWormLengthField = FindInstanceField(WormGrassWormType, "length");

        private static readonly FieldInfo WormGrassPullCreatureField = FindInstanceField(WormGrassPullType, "creature");

        private static readonly FieldInfo WormGrassPullValueField = FindInstanceField(WormGrassPullType, "pull");

        private static readonly FieldInfo WormGrassPullBuryField = FindInstanceField(WormGrassPullType, "bury");

        private static readonly FieldInfo WormGrassSegmentPosField = FindInstanceField(WormGrassSegmentType, "pos");

        private static readonly FieldInfo WormGrassSegmentLastPosField = FindInstanceField(WormGrassSegmentType, "lastPos");

        private static readonly FieldInfo WormGrassSegmentRadField = FindInstanceField(WormGrassSegmentType, "rad");

        private static readonly Dictionary<object, float> WormGrassSuppressUntil = new Dictionary<object, float>();

        // release: time the current suppression (hit) started. The retract animation height is
        // derived from (now - start) / retractSeconds instead of a per-tick accumulator, so a
        // cosmetic worm that vanilla Worm.Reset() snaps upright on camera re-entry does not
        // replay the 0.35s retract animation when the hit is already older than that.
        private static readonly Dictionary<object, float> WormGrassSuppressStart = new Dictionary<object, float>();

        // release: per-worm retract/restore animation. The vanilla Worm.Update overwrites pos
        // and segment positions every tick (WormGrass.cs:120-195), so the animation is driven
        // from the worm's own On.WormGrass.Worm.Update pre/post hook: the pre hook snapshots the
        // current shape, the post hook writes an interpolated shape and keeps lastPos one tick
        // behind pos for the 40Hz DrawSprites timeStacker.
        private sealed class WormGrassWormAnimation
        {
            internal bool Retracting;
            internal float Progress;
            internal float Ticks;
            internal Vector2 StartPos;
            internal Vector2[] StartSegments;
        }

        private static readonly Dictionary<object, WormGrassWormAnimation> WormGrassWormAnimations =
            new Dictionary<object, WormGrassWormAnimation>();

        // release: per-plant suppression window. The tentacle retracts smoothly from StartExtended
        // to 0 over RetractSeconds, then stays at the root until SuppressUntil (5s default).
        private sealed class TentaclePlantSuppressState
        {
            internal float StartTime;
            internal float StartExtended;
            internal float SuppressUntil;
            internal float RetractSeconds;
        }

        private static readonly Dictionary<TentaclePlant, TentaclePlantSuppressState> TentaclePlantSuppressions =
            new Dictionary<TentaclePlant, TentaclePlantSuppressState>();

        private static float _hazardNextPruneTime;

        private static readonly On.WormGrass.hook_Update WormGrassUpdateHook = (orig, self, eu) =>
        {
            bool suppressed = false;
            try
            {
                suppressed = WormGrassIsSuppressed(self);
                if (suppressed) MaintainWormGrassSuppression(self);
            }
            catch (Exception ex)
            {
                RWProtoPlugin.LogErrorOnce("wormgrass-update-pre", ex);
            }
            orig(self, eu);
            if (!suppressed) return;
            try
            {
                MaintainWormGrassSuppression(self);
            }
            catch (Exception ex)
            {
                RWProtoPlugin.LogErrorOnce("wormgrass-update-post", ex);
            }
        };

        private static readonly On.WormGrass.WormGrassPatch.hook_Update WormGrassPatchUpdateHook = (orig, self) =>
        {
            try
            {
                object wg = WormGrassOwnerOfPatch(self);
                // Keep the patch inert during the 0.35s retraction, the 6s hold and the
                // 0.50s restore, so the grass cannot re-grab while its body is animating.
                if (WormGrassIsActive(wg))
                {
                    WormGrassClearTracked(self);
                    return;
                }
            }
            catch (Exception ex)
            {
                RWProtoPlugin.LogErrorOnce("wormgrass-patch-pre", ex);
            }
            orig(self);
        };

        // release: vanilla Worm.Reset rebuilds the body upright when a worm returns to view.
        // The post hook snaps an already-retracted suppressed worm back to the flattened shape,
        // so the first frame after the camera switch cannot flash upright before Worm.Update runs.
        private static readonly On.WormGrass.Worm.hook_Reset WormGrassWormResetHook =
            (orig, self, patch, newBasePos, iFac, reachHeight, lengthFac) =>
        {
            orig(self, patch, newBasePos, iFac, reachHeight, lengthFac);
            try
            {
                SnapWormGrassReset(self);
            }
            catch (Exception ex)
            {
                RWProtoPlugin.LogErrorOnce("wormgrass-reset", ex);
            }
        };

        private static readonly On.WormGrass.Worm.hook_Update WormGrassWormUpdateHook = (orig, self, eu) =>
        {
            bool suppressed = false;
            bool active = false;
            try
            {
                object wg = WormGrassOwnerOfWorm(self);
                suppressed = WormGrassIsSuppressed(wg);
                active = suppressed || WormGrassWormHasAnimation(self);
                // Capture the start shape BEFORE vanilla runs, otherwise its
                // underGroundStuckPos branch snaps pos to basePos on the first tick.
                if (active) PrepareWormGrassWorm(self, suppressed);
            }
            catch (Exception ex)
            {
                RWProtoPlugin.LogErrorOnce("wormgrass-worm-pre", ex);
            }
            orig(self, eu);
            if (!active) return;
            try
            {
                AdvanceWormGrassWormAnimation(self, suppressed);
            }
            catch (Exception ex)
            {
                RWProtoPlugin.LogErrorOnce("wormgrass-worm-post", ex);
            }
        };

        private static bool _installed;

        internal static void Install()
        {
            if (_installed) return;
            On.Player.Update += PlayerUpdate;
            On.Player.UpdateBodyMode += PlayerUpdateBodyMode;
            On.Player.PickupCandidate += PlayerPickupCandidate;
            On.Player.Jump += PlayerJump;
            On.Player.Die += PlayerDie;
            On.Player.PyroDeath += PlayerPyroDeath;
            On.Player.TerrainImpact += PlayerTerrainImpact;
            On.Creature.Violence += CreatureViolence;
            On.Creature.Die += CreatureDie;
            On.Creature.Update += CreatureUpdate;
            On.LizardAI.Update += LizardAIUpdate;
            On.Weapon.Thrown += WeaponThrown;
            On.RWInput.PlayerInput_int += PlayerInputHook;
            On.RWInput.CheckPauseButton_int_bool += PauseButtonHook;
            On.DaddyCorruption.Update += CorruptionUpdate;
            On.DaddyCorruption.LittleLeg.Update += CorruptionLittleLegUpdate;
            On.TentaclePlant.Update += TentaclePlantUpdate;
            On.TentaclePlant.Collide += TentaclePlantCollide;
            On.WormGrass.Update += WormGrassUpdateHook;
            On.WormGrass.WormGrassPatch.Update += WormGrassPatchUpdateHook;
            On.WormGrass.Worm.Update += WormGrassWormUpdateHook;
            On.WormGrass.Worm.Reset += WormGrassWormResetHook;
            On.Centipede.Shock += CentipedeShock;
            On.Room.Update += RoomUpdate;
            // release: keep the SU_A43 tutorial air wall open while the mod's movement is enabled.
            On.RoomSpecificScript.SU_A43SuperJumpOnly.Update += SuperJumpWallUpdate;
            _installed = true;
            HighAltitudeSunrise.Install();
            // release: scavenger headshot rendering hook (On.ScavengerGraphics.DrawSprites).
            ScavengerHeadshot.Install();
            // release: visual-only ThreatPulser dead-creature filter hook (Update + Draw).
            ThreatPulseFilter.Install();
            if (RWProtoPlugin.Log != null)
            {
                RWProtoPlugin.Log.LogInfo("[hooks] installed: Player.Update, Player.UpdateBodyMode, Player.Jump, Player.Die, Player.PyroDeath, Player.TerrainImpact, Creature.Violence, Creature.Die, Creature.Update, LizardAI.Update, Weapon.Thrown, RWInput.PlayerInput, RWInput.CheckPauseButton, DaddyCorruption.Update, DaddyCorruption.LittleLeg.Update, TentaclePlant.Update, TentaclePlant.Collide, WormGrass.Update, WormGrass.WormGrassPatch.Update, WormGrass.Worm.Update, WormGrass.Worm.Reset, Centipede.Shock, Room.Update, RoomSpecificScript.SU_A43SuperJumpOnly.Update, HighAltitudeSunrise (incl. RainWorldGame.ShutDownProcess), ScavengerGraphics.DrawSprites, MoreSlugcats.ThreatPulser.Update/Draw; F8/F6/F7 handled by plugin Update");
            }
        }

        internal static void Uninstall()
        {
            if (!_installed) return;
            On.Player.Update -= PlayerUpdate;
            On.Player.UpdateBodyMode -= PlayerUpdateBodyMode;
            On.Player.PickupCandidate -= PlayerPickupCandidate;
            On.Player.Jump -= PlayerJump;
            On.Player.Die -= PlayerDie;
            On.Player.PyroDeath -= PlayerPyroDeath;
            On.Player.TerrainImpact -= PlayerTerrainImpact;
            On.Creature.Violence -= CreatureViolence;
            On.Creature.Die -= CreatureDie;
            On.Creature.Update -= CreatureUpdate;
            On.LizardAI.Update -= LizardAIUpdate;
            On.Weapon.Thrown -= WeaponThrown;
            On.RWInput.PlayerInput_int -= PlayerInputHook;
            On.RWInput.CheckPauseButton_int_bool -= PauseButtonHook;
            On.DaddyCorruption.Update -= CorruptionUpdate;
            On.DaddyCorruption.LittleLeg.Update -= CorruptionLittleLegUpdate;
            On.TentaclePlant.Update -= TentaclePlantUpdate;
            On.TentaclePlant.Collide -= TentaclePlantCollide;
            On.WormGrass.Update -= WormGrassUpdateHook;
            On.WormGrass.WormGrassPatch.Update -= WormGrassPatchUpdateHook;
            On.WormGrass.Worm.Update -= WormGrassWormUpdateHook;
            On.WormGrass.Worm.Reset -= WormGrassWormResetHook;
            On.Centipede.Shock -= CentipedeShock;
            On.Room.Update -= RoomUpdate;
            On.RoomSpecificScript.SU_A43SuperJumpOnly.Update -= SuperJumpWallUpdate;
            CounterWardUntil.Clear();
            SprintFrameCounter.Clear();
            SprintLogTime.Clear();
            ZeroGLogTime.Clear();
            JumpLogTime.Clear();
            DaddyCorePool.Clear();
            AntiHazardLogTime.Clear();
            CorruptionSuppressStates.Clear();
            WormGrassSuppressUntil.Clear();
            WormGrassSuppressStart.Clear();
            WormGrassWormAnimations.Clear();
            TentaclePlantSuppressions.Clear();
            _hazardNextPruneTime = 0f;
            EcoAi.Reset();
            WeaponSystem.ResetAll();
            HighAltitudeSunrise.Uninstall();
            ScavengerHeadshot.Uninstall();
            ThreatPulseFilter.Uninstall();
            _installed = false;
        }

        private static bool IsTunablePlayer(Player player)
        {
            return player != null && !player.isNPC;
        }

        // ------------------------------------------------------------------ shared helpers

        private static RainWorldGame CurrentGame()
        {
            RainWorld rainWorld = Custom.rainWorld;
            if (rainWorld == null || rainWorld.processManager == null) return null;
            return rainWorld.processManager.currentMainLoop as RainWorldGame;
        }

        internal static bool IsGameplayActive()
        {
            RainWorldGame game = CurrentGame();
            if (game == null || game.GamePaused || game.world == null || game.cameras == null) return false;
            for (int i = 0; i < game.cameras.Length; i++)
            {
                RoomCamera camera = game.cameras[i];
                if (camera != null && camera.room != null) return true;
            }
            return false;
        }

        internal static bool TryGetLocalPlayerCamera(out Player player, out RoomCamera camera)
        {
            player = null;
            camera = null;
            RainWorldGame game = CurrentGame();
            if (game == null || game.cameras == null) return false;
            for (int i = 0; i < game.cameras.Length; i++)
            {
                RoomCamera candidate = game.cameras[i];
                if (candidate == null) continue;
                AbstractCreature followed = candidate.followAbstractCreature;
                Player followedPlayer = followed != null ? followed.realizedCreature as Player : null;
                if (followedPlayer == null || followedPlayer.isNPC) continue;
                player = followedPlayer;
                camera = candidate;
                return true;
            }
            return false;
        }

        private static bool IsStoryNonSwarmRoom(Room room)
        {
            StoryGameSession story = room.game.session as StoryGameSession;
            if (story == null) return false;
            if (room.world.singleRoomWorld) return false;
            if (room.abstractRoom.swarmRoom && room.world.regionState.SwarmRoomActive(room.abstractRoom.swarmRoomIndex))
            {
                return false;
            }
            return true;
        }

        internal static RoomCamera FindCamera(Player self)
        {
            if (self.room == null || self.room.game == null) return null;
            RainWorldGame game = self.room.game;
            RoomCamera fallback = null;
            for (int i = 0; i < game.cameras.Length; i++)
            {
                RoomCamera cam = game.cameras[i];
                if (cam == null || cam.room != self.room) continue;
                if (cam.followAbstractCreature == self.abstractCreature) return cam;
                if (fallback == null) fallback = cam;
            }
            return fallback;
        }

        private static void LogArmor(Player self, string message)
        {
            if (RWProtoPlugin.Log == null) return;
            ArmorConfig cfg = RWConfig.Current.Armor;
            PlayerCombatRuntime state = PlayerCombat.GetOrCreate(self);
            float now = Time.unscaledTime;
            if (state != null && cfg != null && cfg.LogIntervalSeconds > 0f
                && now - state.ArmorLogTime < cfg.LogIntervalSeconds)
            {
                return;
            }
            if (state != null) state.ArmorLogTime = now;
            RWProtoPlugin.Log.LogInfo(message);
        }

        private static void LogAntiHazardHit(Player self, string message, bool force)
        {
            if (RWProtoPlugin.Log == null) return;
            float now = Time.unscaledTime;
            float last;
            if (!force && self != null && AntiHazardLogTime.TryGetValue(self, out last) && now - last < 0.15f)
            {
                return;
            }
            if (self != null) AntiHazardLogTime[self] = now;
            RWProtoPlugin.Log.LogInfo(message);
        }

        private static float RayCorruptionBulbDistance(Vector2 start, Vector2 direction,
            DaddyCorruption.Bulb bulb, float padding, float maxDistance)
        {
            if (bulb == null) return -1f;
            float radius = Mathf.Max(0f, bulb.rad + padding);
            float best = -1f;
            // Visible body: DrawSprites centers the Futile_White sprite (scale rad/8) at
            // Lerp(lastPos, pos), so the body circle radius is Bulb.rad at Bulb.pos. The wall
            // root / black goo is anchored at Bulb.stuckPos, so test both circles.
            float tBody = RayChunkDistance(start, direction, bulb.pos, radius, maxDistance);
            if (tBody >= 0f) best = tBody;
            float tRoot = RayChunkDistance(start, direction, bulb.stuckPos, radius, maxDistance);
            if (tRoot >= 0f && (best < 0f || tRoot < best)) best = tRoot;
            return best;
        }

        private static void PlayHitSound(Room room, bool creature, Vector2 point)
        {
            HitFxConfig fx = RWConfig.Current.HitFx;
            if (!fx.Enabled || !fx.SoundEnabled || room == null) return;
            // release: the shotgun resolves 5 pellets in one frame; without this gate every
            // pellet stacked its own hit SFX at the same instant and clipped the mix bus.
            if (!WeaponAudio.AllowHitSoundThisFrame(room, creature, Time.frameCount)) return;
            try
            {
                if (creature)
                {
                    room.PlaySound(SoundID.Spear_Stick_In_Creature, point, fx.CreatureSoundVolume,
                        0.97f + UnityEngine.Random.value * 0.06f);
                }
                else
                {
                    room.PlaySound(SoundID.Rock_Hit_Wall, point, fx.WallSoundVolume,
                        0.95f + UnityEngine.Random.value * 0.1f);
                }
            }
            catch (Exception ex)
            {
                RWProtoPlugin.LogErrorOnce("hit-sound", ex);
            }
        }

        private static float RayChunkDistance(Vector2 start, Vector2 direction, Vector2 center, float radius, float maxDistance)
        {
            Vector2 relative = center - start;
            float projection = Vector2.Dot(relative, direction);
            if (projection + radius < 0f) return -1f;
            if (projection - radius > maxDistance) return -1f;

            float perpendicularSqr = relative.sqrMagnitude - projection * projection;
            float radiusSqr = radius * radius;
            if (perpendicularSqr > radiusSqr) return -1f;

            float halfChord = Mathf.Sqrt(Mathf.Max(0f, radiusSqr - perpendicularSqr));
            float t = projection - halfChord;
            if (t < 0f) t = 0f;
            if (t > maxDistance) return -1f;
            return t;
        }

        /// <summary>
        /// PoleMimic pole hit test (release §12.1): bodyChunks cover only the ends; the pole body
        /// is tentacle.tChunks. Sample each chunk circle plus intermediate points on the
        /// connecting segments (6px steps) so a disguised or exposed pole cannot be shot through.
        /// </summary>
        private static float RayPoleMimicTentacleDistance(Vector2 start, Vector2 direction,
            PoleMimic mimic, float padding, float maxDistance)
        {
            if (mimic == null || mimic.tentacle == null) return -1f;
            return RayTentacleDistance(start, direction, mimic.tentacle, padding, maxDistance, true);
        }

        /// <summary>
        /// Shared tentacle-segment hit test. Used by PoleMimic (its whole pole body is a tentacle)
        /// and by DaddyLongLegs (each tentacle in dll.tentacles). Chunks plus 6px segment samples
        /// keep fast bullets from passing through a thin tentacle.
        /// </summary>
        private static float RayTentacleDistance(Vector2 start, Vector2 direction, Tentacle tentacle,
            float padding, float maxDistance, bool sampleSegments)
        {
            if (tentacle == null) return -1f;
            Tentacle.TentacleChunk[] chunks = tentacle.tChunks;
            if (chunks == null || chunks.Length == 0) return -1f;

            float best = -1f;
            for (int i = 0; i < chunks.Length; i++)
            {
                if (chunks[i] == null) continue;
                float radius = Mathf.Max(0f, chunks[i].rad + padding);
                float t = RayChunkDistance(start, direction, chunks[i].pos, radius, maxDistance);
                if (t >= 0f && (best < 0f || t < best)) best = t;
            }
            if (!sampleSegments) return best;

            const float SampleStep = 6f;
            for (int i = 1; i < chunks.Length; i++)
            {
                if (chunks[i - 1] == null || chunks[i] == null) continue;
                Vector2 a = chunks[i - 1].pos;
                Vector2 b = chunks[i].pos;
                float length = Vector2.Distance(a, b);
                if (length < 0.01f) continue;
                int samples = Mathf.Clamp(Mathf.CeilToInt(length / SampleStep), 1, 64);
                for (int s = 1; s < samples; s++)
                {
                    float f = (float)s / (float)samples;
                    Vector2 point = Vector2.Lerp(a, b, f);
                    float radius = Mathf.Lerp(chunks[i - 1].rad, chunks[i].rad, f);
                    float t = RayChunkDistance(start, direction, point, Mathf.Max(0f, radius + padding), maxDistance);
                    if (t >= 0f && (best < 0f || t < best)) best = t;
                }
            }
            return best;
        }

        /// <summary>release: slab test used as the coarse DaddyLongLegs AABB prefilter.</summary>
        private static bool RayIntersectsAabb(Vector2 start, Vector2 direction, float maxDistance,
            Vector2 min, Vector2 max)
        {
            float tmin = 0f;
            float tmax = maxDistance;
            for (int axis = 0; axis < 2; axis++)
            {
                float origin = axis == 0 ? start.x : start.y;
                float delta = axis == 0 ? direction.x : direction.y;
                float low = axis == 0 ? min.x : min.y;
                float high = axis == 0 ? max.x : max.y;
                if (Mathf.Abs(delta) < 0.000001f)
                {
                    if (origin < low || origin > high) return false;
                    continue;
                }
                float inv = 1f / delta;
                float t1 = (low - origin) * inv;
                float t2 = (high - origin) * inv;
                if (t1 > t2)
                {
                    float swap = t1;
                    t1 = t2;
                    t2 = swap;
                }
                if (t1 > tmin) tmin = t1;
                if (t2 < tmax) tmax = t2;
                if (tmin > tmax) return false;
            }
            return tmax >= 0f;
        }

        private static bool RayIntersectsDaddyBox(Vector2 start, Vector2 direction, float maxDistance,
            DaddyLongLegs daddy, float padding)
        {
            if (daddy == null || daddy.bodyChunks == null || daddy.bodyChunks.Length == 0) return false;
            Vector2 min = new Vector2(float.MaxValue, float.MaxValue);
            Vector2 max = new Vector2(float.MinValue, float.MinValue);
            for (int i = 0; i < daddy.bodyChunks.Length; i++)
            {
                BodyChunk chunk = daddy.bodyChunks[i];
                if (chunk == null) continue;
                float r = chunk.rad + padding;
                min = Vector2.Min(min, chunk.pos - new Vector2(r, r));
                max = Vector2.Max(max, chunk.pos + new Vector2(r, r));
            }
            if (min.x > max.x) return false;
            float reach = 0f;
            if (daddy.tentacles != null)
            {
                for (int i = 0; i < daddy.tentacles.Length; i++)
                {
                    DaddyTentacle tentacle = daddy.tentacles[i];
                    if (tentacle == null) continue;
                    float length = tentacle.idealLength + padding;
                    if (length > reach) reach = length;
                }
            }
            min -= new Vector2(reach, reach);
            max += new Vector2(reach, reach);
            return RayIntersectsAabb(start, direction, maxDistance, min, max);
        }

        private static bool RayIntersectsCorruptionBox(Vector2 start, Vector2 direction, float maxDistance,
            Room room, DaddyCorruption corruption)
        {
            if (room == null || corruption == null) return false;
            if (corruption.bottomLeft.x > corruption.topRight.x || corruption.bottomLeft.y > corruption.topRight.y) return false;
            Vector2 a = room.MiddleOfTile(corruption.bottomLeft);
            Vector2 b = room.MiddleOfTile(corruption.topRight);
            Vector2 min = Vector2.Min(a, b);
            Vector2 max = Vector2.Max(a, b);
            // Legs reach out of the bulb region; 240px is a deliberately coarse prefilter only.
            const float CoarseReach = 240f;
            min -= new Vector2(CoarseReach, CoarseReach);
            max += new Vector2(CoarseReach, CoarseReach);
            return RayIntersectsAabb(start, direction, maxDistance, min, max);
        }

        private static Vector2 CorruptionLegTip(DaddyCorruption.LittleLeg leg)
        {
            if (leg == null || leg.segments == null) return Vector2.zero;
            int count = leg.segments.GetLength(0);
            if (count <= 0) return Vector2.zero;
            return leg.segments[count - 1, 0];
        }

        private static float RayCorruptionLegDistance(Vector2 start, Vector2 direction,
            DaddyCorruption.LittleLeg leg, float padding, float maxDistance)
        {
            if (leg == null || leg.segments == null) return -1f;
            int count = leg.segments.GetLength(0);
            if (count <= 0) return -1f;
            float radius = Mathf.Max(0f, leg.conRad + padding);
            float best = -1f;
            Vector2 previous = leg.segments[0, 0];
            float t0 = RayChunkDistance(start, direction, previous, radius, maxDistance);
            if (t0 >= 0f) best = t0;
            for (int i = 1; i < count; i++)
            {
                Vector2 current = leg.segments[i, 0];
                Vector2 segment = current - previous;
                float length = segment.magnitude;
                if (length > 0.01f)
                {
                    int samples = Mathf.Clamp(Mathf.CeilToInt(length / 6f), 1, 64);
                    for (int s = 0; s < samples; s++)
                    {
                        float f = (float)s / (float)samples;
                        Vector2 point = Vector2.Lerp(previous, current, f);
                        float t = RayChunkDistance(start, direction, point, radius, maxDistance);
                        if (t >= 0f && (best < 0f || t < best)) best = t;
                    }
                }
                float tc = RayChunkDistance(start, direction, current, radius, maxDistance);
                if (tc >= 0f && (best < 0f || tc < best)) best = tc;
                previous = current;
            }
            return best;
        }

        private static bool RayIntersectsTentaclePlantBox(Vector2 start, Vector2 direction, float maxDistance,
            TentaclePlant plant, float padding)
        {
            if (plant == null) return false;
            Vector2 center = plant.rootPos;
            float reach = Mathf.Max(20f, padding);
            if (plant.tentacle != null)
            {
                reach += Mathf.Max(0f, plant.tentacle.idealLength) * 2f;
            }
            if (plant.bodyChunks != null)
            {
                for (int i = 0; i < plant.bodyChunks.Length; i++)
                {
                    BodyChunk chunk = plant.bodyChunks[i];
                    if (chunk == null) continue;
                    float d = Vector2.Distance(center, chunk.pos) + chunk.rad;
                    if (d > reach) reach = d;
                }
            }
            reach += padding;
            Vector2 min = center - new Vector2(reach, reach);
            Vector2 max = center + new Vector2(reach, reach);
            return RayIntersectsAabb(start, direction, maxDistance, min, max);
        }

        private static readonly List<TentacleHold> TentacleHoldScratch = new List<TentacleHold>();

        private static FieldInfo FindInstanceField(Type type, string name)
        {
            if (type == null || string.IsNullOrEmpty(name)) return null;
            return type.GetField(name, BindingFlags.Instance | BindingFlags.Public | BindingFlags.NonPublic);
        }

        private static IList GetList(FieldInfo field, object target)
        {
            if (field == null || target == null) return null;
            try
            {
                return field.GetValue(target) as IList;
            }
            catch
            {
                return null;
            }
        }

        private static Array GetArray(FieldInfo field, object target)
        {
            if (field == null || target == null) return null;
            try
            {
                return field.GetValue(target) as Array;
            }
            catch
            {
                return null;
            }
        }

        private static float[,] GetArray2D(FieldInfo field, object target)
        {
            if (field == null || target == null) return null;
            try
            {
                return field.GetValue(target) as float[,];
            }
            catch
            {
                return null;
            }
        }

        private static Vector2 GetReflectedVector2(FieldInfo field, object target)
        {
            if (field == null || target == null) return Vector2.zero;
            try
            {
                object value = field.GetValue(target);
                return value is Vector2 ? (Vector2)value : Vector2.zero;
            }
            catch
            {
                return Vector2.zero;
            }
        }

        private static float GetReflectedFloat(FieldInfo field, object target)
        {
            if (field == null || target == null) return 0f;
            try
            {
                object value = field.GetValue(target);
                return value is float ? (float)value : 0f;
            }
            catch
            {
                return 0f;
            }
        }

        private static void SetReflectedField(FieldInfo field, object target, object value)
        {
            if (field == null || target == null) return;
            field.SetValue(target, value);
        }

        private static void ScanWormBodiesForRay(Vector2 start, Vector2 direction, float maxDistance,
            IList worms, float padding, ref float best)
        {
            if (worms == null) return;
            for (int i = 0; i < worms.Count; i++)
            {
                object worm = worms[i];
                if (worm == null) continue;
                Vector2 pos = GetReflectedVector2(WormGrassWormPosField, worm);
                float t = RayChunkDistance(start, direction, pos, 4f + padding, maxDistance);
                if (t >= 0f && (best < 0f || t < best)) best = t;
                Array segments = GetArray(WormGrassWormSegmentsField, worm);
                if (segments == null) continue;
                for (int k = 0; k < segments.Length; k++)
                {
                    object seg = segments.GetValue(k);
                    if (seg == null) continue;
                    Vector2 segPos = GetReflectedVector2(WormGrassSegmentPosField, seg);
                    float rad = 2f;
                    try
                    {
                        object value = WormGrassSegmentRadField != null
                            ? WormGrassSegmentRadField.GetValue(seg) : null;
                        if (value is float) rad = (float)value;
                    }
                    catch
                    {
                    }
                    t = RayChunkDistance(start, direction, segPos, Mathf.Max(0f, rad + padding), maxDistance);
                    if (t >= 0f && (best < 0f || t < best)) best = t;
                }
            }
        }

        private static float RayWormGrassDistance(Vector2 start, Vector2 direction, float maxDistance,
            object wg, Room room, float padding)
        {
            if (wg == null || room == null) return -1f;
            float best = -1f;
            IList patches = GetList(WormGrassPatchesField, wg);
            if (patches != null)
            {
                for (int i = 0; i < patches.Count; i++)
                {
                    object patch = patches[i];
                    if (patch == null) continue;
                    IList tiles = GetList(WormGrassPatchTilesField, patch);
                    if (tiles == null) continue;
                    float[,] sizes = GetArray2D(WormGrassPatchSizesField, patch);
                    for (int k = 0; k < tiles.Count; k++)
                    {
                        if (!(tiles[k] is IntVector2)) continue;
                        Vector2 mid = room.MiddleOfTile((IntVector2)tiles[k]);
                        float height = sizes != null && k < sizes.GetLength(0) ? sizes[k, 0] * 30f : 0f;
                        Vector2 min = new Vector2(mid.x - 10f - padding, mid.y - 12f - padding);
                        Vector2 max = new Vector2(mid.x + 10f + padding, mid.y + height + padding);
                        float t = RayAabbDistance(start, direction, maxDistance, min, max);
                        if (t >= 0f && (best < 0f || t < best)) best = t;
                    }
                }
            }
            ScanWormBodiesForRay(start, direction, maxDistance, GetList(WormGrassWormsField, wg), padding, ref best);
            ScanWormBodiesForRay(start, direction, maxDistance, GetList(WormGrassCosmeticWormsField, wg), padding, ref best);
            return best;
        }

        private static float RayAabbDistance(Vector2 start, Vector2 direction, float maxDistance,
            Vector2 min, Vector2 max)
        {
            float tmin = 0f;
            float tmax = maxDistance;
            for (int axis = 0; axis < 2; axis++)
            {
                float origin = axis == 0 ? start.x : start.y;
                float delta = axis == 0 ? direction.x : direction.y;
                float low = axis == 0 ? min.x : min.y;
                float high = axis == 0 ? max.x : max.y;
                if (Mathf.Abs(delta) < 0.000001f)
                {
                    if (origin < low || origin > high) return -1f;
                    continue;
                }
                float inv = 1f / delta;
                float t1 = (low - origin) * inv;
                float t2 = (high - origin) * inv;
                if (t1 > t2)
                {
                    float swap = t1;
                    t1 = t2;
                    t2 = swap;
                }
                if (t1 > tmin) tmin = t1;
                if (t2 < tmax) tmax = t2;
                if (tmin > tmax) return -1f;
            }
            return tmax >= 0f ? tmin : -1f;
        }

        private static void LogAntiHazard(Player self, string message)
        {
            if (RWProtoPlugin.Log != null) RWProtoPlugin.Log.LogInfo(message);
        }

        private static void RoomUpdate(On.Room.orig_Update orig, Room self)
        {
            try
            {
                CorpsePassThrough.Tick(self);
            }
            catch (Exception ex)
            {
                RWProtoPlugin.LogErrorOnce("corpse-tick", ex);
            }
            orig(self);
        }
    }
}
