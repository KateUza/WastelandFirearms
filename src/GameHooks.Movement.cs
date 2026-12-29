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
    /// Rain World gameplay hooks (partial): Player.Update movement trunk, UpdateBodyMode, Jump,
    /// sprint / dash-jump, ledge and pole assist, zero-gravity paddling and pickup reach.
    /// </summary>
    internal static partial class GameHooks
    {
        // ------------------------------------------------------------------ Player.Update

        private static void PlayerUpdate(On.Player.orig_Update orig, Player self, bool eu)
        {
            bool tune = IsTunablePlayer(self);
            if (tune)
            {
                // release: run the anti-den-drag guard BEFORE the vanilla tick. Player.Update
                // calls GameOver(dangerGrasp) at dangerGraspTime == 60 (Player.decompiled.cs:5159),
                // so a post-tick-only hook would be too late.
                try
                {
                    WeaponSystem.TickAntiDenDrag(self, RWConfig.Current);
                }
                catch (Exception ex)
                {
                    RWProtoPlugin.LogErrorOnce("anti-den-pre", ex);
                }
                // Extended fly auto-grab runs before the vanilla tick so the vanilla auto-grab
                // (which still has its 0.5 story-mode penalty) does not double-grab.
                try
                {
                    TryExtendedFlyGrab(self, RWConfig.Current.Grab);
                }
                catch (Exception ex)
                {
                    RWProtoPlugin.LogErrorOnce("fly-grab", ex);
                }
            }

            if (tune)
            {
                // release: feed the target horizontal speed BEFORE Player.Update calls
                // base.Update (PhysicalObject.Update), which integrates both body chunks
                // (Player.decompiled.cs:5789; BodyChunk.Update pos += vel at BodyChunk.cs:247).
                // release only wrote after the tick, so the first sprint tick was stale and any
                // chunk asymmetry was visible to the rod connection for a whole frame.
                try
                {
                    ApplySprintBeforeIntegration(self, RWConfig.Current);
                }
                catch (Exception ex)
                {
                    RWProtoPlugin.LogErrorOnce("sprint-pre", ex);
                }
            }

            orig(self, eu);

            if (!tune) return;

            try
            {
                PruneHazardState(Time.time);
            }
            catch (Exception ex)
            {
                RWProtoPlugin.LogErrorOnce("hazard-prune", ex);
            }
            RWConfig config = RWConfig.Current;
            try
            {
                // release: killing the crouch charge is a post-tick reset of the public counter.
                // The vanilla tick only checks superLaunchJump >= 20 on the frame the charge is
                // released, so clearing it every tick prevents the charge from ever maturing.
                if (config.Movement.Enabled && config.Movement.DisableCrouchChargeJump
                    && self.superLaunchJump > 0)
                {
                    self.superLaunchJump = 0;
                }
            }
            catch (Exception ex)
            {
                RWProtoPlugin.LogErrorOnce("crouch-charge", ex);
            }
            RoomCamera camera = FindCamera(self);
            try
            {
                // release: also run after the vanilla tick; the same-grabber hold state is keyed
                // by the per-Player ConditionalWeakTable runtime, and the pre-tick pass above
                // prevents the dangerGrasp GameOver from ever being reached.
                WeaponSystem.TickAntiDenDrag(self, config);
            }
            catch (Exception ex)
            {
                RWProtoPlugin.LogErrorOnce("anti-den-post", ex);
            }
            try
            {
                TryCounterHazardGrasp(self, config, camera);
            }
            catch (Exception ex)
            {
                RWProtoPlugin.LogErrorOnce("hazard-counter", ex);
            }
            try
            {
                ApplyGroundMovement(self, config, camera);
            }
            catch (Exception ex)
            {
                RWProtoPlugin.LogErrorOnce("movement", ex);
            }
            try
            {
                // release: Five Pebbles zero-G paddling. Runs after the vanilla tick and after
                // the ground mover so the projection cap is the last word for this frame.
                // release: movement.enabled is the master switch for movement, jump, sprint,
                // zero-G and ledge assists; off restores the vanilla parameters.
                if (config.Movement.Enabled) ApplyZeroGThrust(self, config);
            }
            catch (Exception ex)
            {
                RWProtoPlugin.LogErrorOnce("zero-g", ex);
            }
            try
            {
                LogSprintTelemetry(self, config);
            }
            catch (Exception ex)
            {
                RWProtoPlugin.LogErrorOnce("sprint-log", ex);
            }
            try
            {
                // release: the movement master switch also disables the custom ledge/pole
                // assist so disabling it restores vanilla grabbing behavior.
                if (config.Movement.Enabled) ApplyLedgeAssist(self, config.Ledge);
            }
            catch (Exception ex)
            {
                RWProtoPlugin.LogErrorOnce("ledge", ex);
            }
            try
            {
                WeaponSystem.TickPlayer(self, config, camera);
            }
            catch (Exception ex)
            {
                RWProtoPlugin.LogErrorOnce("weapons", ex);
            }
            try
            {
                // release: zero-ammo quick melee / plant cutting / hazard escape.
                MeleeTick(self, config, camera);
            }
            catch (Exception ex)
            {
                RWProtoPlugin.LogErrorOnce("melee", ex);
            }
            try
            {
                // release: keep Leeches out of the 1.5s regrab ward armed by a melee clear.
                TickLeechWard(self, config.AntiHazard);
            }
            catch (Exception ex)
            {
                RWProtoPlugin.LogErrorOnce("leech-ward", ex);
            }
            try
            {
                // release: hold-melee corpse carving. Runs after MeleeTick so a press edge still
                // swings immediately; only the held key starts the carve ring after the delay.
                // release: normal mode (weapons off) cancels the carve ring as well.
                CorpseCarving.Tick(self, config, camera, WeaponSystem.WeaponsActive);
            }
            catch (Exception ex)
            {
                RWProtoPlugin.LogErrorOnce("corpse-carving", ex);
            }
            try
            {
                // release: remember the last stable, safe ground point for the abyss rescue.
                WeaponSystem.UpdateSafeGround(self, config.Health);
            }
            catch (Exception ex)
            {
                RWProtoPlugin.LogErrorOnce("pit-safe-ground", ex);
            }
        }

        private static void PlayerUpdateBodyMode(On.Player.orig_UpdateBodyMode orig, Player self)
        {
            orig(self);
            try
            {
                ApplySprintSpeedCap(self, RWConfig.Current.Movement);
            }
            catch (Exception ex)
            {
                RWProtoPlugin.LogErrorOnce("sprint-cap", ex);
            }
        }

        // ------------------------------------------------------------------ SU_A43 air wall

        /// <summary>
        /// release: lift the SU_A43 "super jump only" tutorial air wall. The decompiled
        /// RoomSpecificScript.SU_A43SuperJumpOnly.Update (RoomSpecificScript.cs:342-397) only
        /// raises allowPassage to 40 when player.superLaunchJump &gt;= 20, and otherwise pushes
        /// both body chunks back to the left. While disableCrouchChargeJump clears the charge
        /// every tick the threshold is never reached, so the opening room becomes a soft lock.
        /// Setting allowPassage BEFORE orig keeps the passage open for the whole tick; the
        /// vanilla Update then still runs its own passage-destroy / once-per-room cleanup.
        /// </summary>
        private static void SuperJumpWallUpdate(
            On.RoomSpecificScript.SU_A43SuperJumpOnly.orig_Update orig,
            RoomSpecificScript.SU_A43SuperJumpOnly self, bool eu)
        {
            if (self == null) return;
            try
            {
                RWConfig config = RWConfig.Current;
                bool movementEnabled = config != null
                    && config.Movement != null
                    && config.Movement.Enabled;
                self.allowPassage = SuperJumpWallRules.ResolveAllowPassage(
                    movementEnabled, self.allowPassage);
            }
            catch (Exception ex)
            {
                RWProtoPlugin.LogErrorOnce("superjump-wall", ex);
            }
            orig(self, eu);
        }

        // ------------------------------------------------------------------ movement

        /// <summary>
        /// release: vanilla ground locomotion is BodyModeIndex.Stand (Player.MovementUpdate
        /// 12189-12201 sets Stand when feet touch the floor and the body is upright; Crawl when
        /// low). Default is the airborne/other branch. The release gates only accepted Default,
        /// so every grounded sprint tick returned before raising dynamicRunSpeed.
        /// </summary>
        private static bool IsGroundLocomotionMode(Player self)
        {
            return self.bodyMode == Player.BodyModeIndex.Default
                || self.bodyMode == Player.BodyModeIndex.Stand;
        }

        /// <summary>
        /// release sprint eligibility shared by the pre-integration write, the UpdateBodyMode
        /// dynamicRunSpeed override and the telemetry line. Upright ground sprint (Stand/Default)
        /// already worked in release; the remaining clamp was the crawl / stand-up window: a pipe
        /// exit leaves the player in Crawl (or StandUp) until W is pressed, while the old gate
        /// required animation == None and input.y == 0. We accept Crawl/CrawlTurn/StandUp/
        /// DownOnFours/LedgeCrawl while the ceiling leaves room to stand and S is not held, and
        /// still reject CorridorClimb (pipes), ClimbingOnBeam + beam tiles (poles), WallClimb,
        /// LedgeGrab, water, heavy carry and slowMovementStun. W (input.y &gt; 0) is the normal way
        /// to stand up after a pipe, so it must not cancel the sprint; S is the crouch/stealth
        /// intent and is always excluded.
        /// </summary>
        private static bool CanSprintOnGround(Player self, MovementConfig cfg, int direction, int inputY, bool grounded)
        {
            if (!cfg.Enabled || !cfg.SprintEnabled) return false;
            if (self == null || self.room == null || self.dead || !self.Consious) return false;
            if (self.slugcatStats == null || self.bodyChunks == null || self.bodyChunks.Length < 2) return false;
            if (direction == 0) return false;
            if (inputY < 0) return false;
            if (self.slowMovementStun > 0) return false;
            if (self.room.gravity == 0f) return false;
            if (self.bodyChunks[0].submersion > 0.01f || self.bodyChunks[1].submersion > 0.01f) return false;
            if (self.grasps[0] != null && self.HeavyCarry(self.grasps[0].grabbed)) return false;
            if (self.grasps[1] != null && self.HeavyCarry(self.grasps[1].grabbed)) return false;
            if (!grounded) return false;
            if (!IsSprintBodyMode(self)) return false;
            if (!IsSprintAnimationAllowed(self.animation)) return false;
            if (IsOnBeamTile(self)) return false;
            if (IsForwardBlocked(self, direction)) return false;
            if (IsSprintCrouchedOrTransition(self) && !HasHeadroomToStand(self)) return false;
            return true;
        }

        private static bool IsSprintBodyMode(Player self)
        {
            return self.bodyMode == Player.BodyModeIndex.Default
                || self.bodyMode == Player.BodyModeIndex.Stand
                || self.bodyMode == Player.BodyModeIndex.Crawl;
        }

        private static bool IsSprintAnimationAllowed(Player.AnimationIndex animation)
        {
            return animation == Player.AnimationIndex.None
                || animation == Player.AnimationIndex.CrawlTurn
                || animation == Player.AnimationIndex.StandUp
                || animation == Player.AnimationIndex.DownOnFours
                || animation == Player.AnimationIndex.LedgeCrawl;
        }

        private static bool IsSprintCrouchedOrTransition(Player self)
        {
            return self.bodyMode == Player.BodyModeIndex.Crawl
                || self.animation == Player.AnimationIndex.CrawlTurn
                || self.animation == Player.AnimationIndex.StandUp
                || self.animation == Player.AnimationIndex.DownOnFours
                || self.animation == Player.AnimationIndex.LedgeCrawl;
        }

        /// <summary>
        /// Vanilla UpdateAnimation(StandUp) only lets the body rise when the tile above the head
        /// chunk is free (Player.decompiled.cs:7556-7572). Low crawl spaces therefore stay on
        /// vanilla crawl speed; open ground with a free tile above the head can stand and sprint.
        /// </summary>
        private static bool HasHeadroomToStand(Player self)
        {
            return !self.IsTileSolid(0, 0, 1);
        }

        private static bool IsOnBeamTile(Player self)
        {
            Room room = self.room;
            if (room == null) return true;
            for (int i = 0; i < 2; i++)
            {
                Room.Tile tile = room.GetTile(self.bodyChunks[i].pos);
                if (tile.verticalBeam || tile.horizontalBeam) return true;
            }
            return false;
        }

        private static bool IsForwardBlocked(Player self, int direction)
        {
            Room room = self.room;
            if (room == null) return true;
            for (int i = 0; i < 2; i++)
            {
                BodyChunk chunk = self.bodyChunks[i];
                if (chunk == null) continue;
                IntVector2 tile = room.GetTilePosition(chunk.pos);
                Room.Tile ahead = room.GetTile(tile.x + direction, tile.y);
                // Wall / step / shortcut mouth directly ahead: leave the last step to vanilla
                // collision and pipe entry instead of shoving the body into it.
                if (ahead.Solid) return true;
                if (ahead.Terrain == Room.Tile.TerrainType.ShortcutEntrance) return true;
            }
            return false;
        }

        private static float GroundRunSpeed(Player self, MovementConfig cfg, bool sprinting)
        {
            // release: high-mobility characters (Rivulet runspeedFac 1.75) get the same multiplier
            // chain but a soft compression above 2.5x base run speed, so sprinting/jumping cannot
            // stack past the terrain-impact physical thresholds.
            return MobilityRules.ResolveGroundSpeed(cfg.BaseRunSpeed, self.slugcatStats.runspeedFac,
                Mathf.Lerp(1f, 1.5f, self.Adrenaline), cfg.MoveSpeedMultiplier,
                cfg.SprintSpeedMultiplier, sprinting);
        }

        private static void ApplySprintVelocity(Player self, int direction, float targetSpeed)
        {
            float target = direction * targetSpeed;
            for (int i = 0; i < self.bodyChunks.Length && i < 2; i++)
            {
                BodyChunk chunk = self.bodyChunks[i];
                if (chunk == null) continue;
                // Synchronize both spheres; never fight a faster sprint-jump launch.
                if (direction > 0)
                {
                    if (chunk.vel.x < target) chunk.vel.x = target;
                }
                else if (chunk.vel.x > target)
                {
                    chunk.vel.x = target;
                }
            }
        }

        /// <summary>
        /// release: runs BEFORE orig(Player.Update). Player.Update calls base.Update (the
        /// PhysicalObject.Update chunk integration, Player.decompiled.cs:5789) before
        /// MovementUpdate (5812), so release's post-tick write was one tick late for the very first
        /// sprint tick. Reading the live Shift/direction keys here puts the target velocity into
        /// both body chunks before that integration; the normal collision path still applies, so
        /// walls and pipes are never bypassed.
        /// </summary>
        private static void ApplySprintBeforeIntegration(Player self, RWConfig config)
        {
            MovementConfig cfg = config.Movement;
            if (!cfg.Enabled || !cfg.SprintEnabled) return;
            ControlsConfig controls = config.Controls;
            if (!controls.Sprint.AnyHeld()) return;

            int direction;
            int inputY;
            if (controls.OverrideEnabled && (self.input == null || self.input.Length == 0 || !self.input[0].gamePad))
            {
                direction = 0;
                if (controls.MoveLeft.AnyHeld()) direction--;
                if (controls.MoveRight.AnyHeld()) direction++;
                inputY = 0;
                if (controls.MoveUp.AnyHeld()) inputY++;
                if (controls.MoveDown.AnyHeld()) inputY--;
            }
            else
            {
                direction = self.input[0].x;
                inputY = self.input[0].y;
            }
            if (!CanSprintOnGround(self, cfg, direction, inputY, IsGroundedForJump(self))) return;
            ApplySprintVelocity(self, direction, GroundRunSpeed(self, cfg, true));
        }

        /// <summary>
        /// release real-sprint cap override. Player.MovementUpdate calls UpdateBodyMode() and then
        /// clamps bodyChunks[].vel.x back to +-dynamicRunSpeed (Player.decompiled.cs:12633-12642),
        /// so raising the private dynamicRunSpeed array at the end of UpdateBodyMode is the only
        /// point that survives the vanilla clamp on the same tick. The cap uses baseRunSpeed x
        /// runspeedFac x moveSpeedMultiplier x sprintSpeedMultiplier (MovementUpdate multiplies by
        /// Lerp(1, 1.5, Adrenaline) afterwards at 12594-12595, hence no Adrenaline here).
        /// release: the same relaxed crawl/stand-up eligibility now feeds this cap too, otherwise
        /// the clamp would drag the pipe-exit sprint back to crawl speed on the very next tick.
        /// </summary>
        private static void ApplySprintSpeedCap(Player self, MovementConfig cfg)
        {
            if (self == null || self.room == null || self.dead || !self.Consious) return;
            if (self.slugcatStats == null || self.bodyChunks == null || self.bodyChunks.Length < 2) return;
            if (self.input == null || self.input.Length == 0) return;
            if (!RWConfig.Current.Controls.Sprint.AnyHeld()) return;
            int direction = self.input[0].x;
            if (direction == 0) return;
            if (!CanSprintOnGround(self, cfg, direction, self.input[0].y, IsGroundedForJump(self))) return;
            if (DynamicRunSpeedField == null) return;

            float[] dynamicRunSpeed = DynamicRunSpeedField.GetValue(self) as float[];
            if (dynamicRunSpeed == null || dynamicRunSpeed.Length < 2) return;
            // release: use the same soft-capped target as GroundRunSpeed. Vanilla MovementUpdate
            // multiplies dynamicRunSpeed by Lerp(1, 1.5, Adrenaline) after UpdateBodyMode, so the
            // written value is divided by that factor here to keep the post-multiply cap exact.
            float adrenalineFactor = Mathf.Max(0.01f, Mathf.Lerp(1f, 1.5f, self.Adrenaline));
            float sprintCap = GroundRunSpeed(self, cfg, true) / adrenalineFactor;
            for (int i = 0; i < 2; i++)
            {
                if (dynamicRunSpeed[i] > 0f && dynamicRunSpeed[i] < sprintCap)
                {
                    dynamicRunSpeed[i] = sprintCap;
                }
            }
        }

        private static void ApplyGroundMovement(Player self, RWConfig config, RoomCamera camera)
        {
            MovementConfig cfg = config.Movement;
            if (!cfg.Enabled || self.room == null || self.dead || !self.Consious) return;
            if (self.slugcatStats == null || self.bodyChunks == null || self.bodyChunks.Length < 2) return;
            if (self.input == null || self.input.Length == 0) return;
            if (self.slowMovementStun > 0) return;
            if (self.bodyChunks[0].submersion > 0.01f || self.bodyChunks[1].submersion > 0.01f) return;
            if (self.room.gravity == 0f) return;
            if (self.grasps[0] != null && self.HeavyCarry(self.grasps[0].grabbed)) return;
            if (self.grasps[1] != null && self.HeavyCarry(self.grasps[1].grabbed)) return;

            bool grounded = IsGroundedForJump(self);
            int direction = self.input[0].x;
            int inputY = self.input[0].y;
            bool sprinting = cfg.SprintEnabled && direction != 0
                && config.Controls.Sprint.AnyHeld()
                && CanSprintOnGround(self, cfg, direction, inputY, grounded);

            if (sprinting)
            {
                // release: both chunks are written after the tick as well, so the next tick's
                // PhysicalObject.Update integrates them in lockstep and the body rod has no
                // velocity asymmetry to correct. The pre-orig pass covers the current tick.
                ApplySprintVelocity(self, direction, GroundRunSpeed(self, cfg, true));
                // Leaving a pipe / releasing S leaves the player in Crawl. With headroom and a
                // sprint command, stand up naturally instead of sitting at crawl speed until W.
                if (self.bodyMode == Player.BodyModeIndex.Crawl && !self.standing && HasHeadroomToStand(self))
                {
                    self.standing = true;
                }
                SpawnSprintDust(self, direction, camera, config.SprintFx);
                return;
            }

            SprintFrameCounter[self] = 0;
            if (!IsGroundLocomotionMode(self)) return;
            if (self.animation != Player.AnimationIndex.None) return;
            if (inputY != 0) return;
            if (!grounded) return;

            // Normal run target keeps the release baseline (1.35x vanilla at defaults). Sprint is
            // a separate 1.5x on top of that base, i.e. the 1.45-1.55x gap this release targets.
            float targetSpeed = GroundRunSpeed(self, cfg, false);
            float accelerationMultiplier = cfg.AccelerationMultiplier;
            float vanillaStep = cfg.BaseGroundAcceleration * cfg.GroundFriction;
            float extraAccel = vanillaStep * Mathf.Max(0f, accelerationMultiplier - 1f);
            float extraBrake = vanillaStep * Mathf.Max(0f, cfg.BrakeMultiplier - 1f);

            for (int i = 0; i < self.bodyChunks.Length && i < 2; i++)
            {
                BodyChunk chunk = self.bodyChunks[i];
                if (chunk == null) continue;

                if (direction != 0)
                {
                    if (extraAccel <= 0f) continue;
                    float target = direction * targetSpeed;
                    if (direction > 0)
                    {
                        if (chunk.vel.x < target)
                        {
                            chunk.vel.x = Mathf.Min(target, chunk.vel.x + extraAccel);
                        }
                    }
                    else if (chunk.vel.x > target)
                    {
                        chunk.vel.x = Mathf.Max(target, chunk.vel.x - extraAccel);
                    }
                }
                else if (extraBrake > 0f)
                {
                    chunk.vel.x = Mathf.MoveTowards(chunk.vel.x, 0f, extraBrake);
                }
            }
        }

        /// <summary>
        /// release: gentle zero-G paddling. Reads the 8-way WASD/direction input and adds a
        /// projection-limited push to both body chunks. If a chunk is already moving along the
        /// input faster than swimMaxSpeed (e.g. a wall kick of 6-10+), nothing is touched; the
        /// push itself never moves the projection past swimMaxSpeed. No global velocity clamp.
        /// Excluded in pipes, pole grabs, water and while grabbed by a creature/tentacle.
        /// </summary>
        private static void ApplyZeroGThrust(Player self, RWConfig config)
        {
            ZeroGConfig cfg = config.ZeroG;
            if (!cfg.Enabled || self == null || self.room == null || self.dead || !self.Consious) return;
            // release: the void sea has its own scripted swimming/diving physics. Do not add the
            // custom paddling there (SB_L01 or any room hosting a VoidSea.VoidSeaScene).
            if (IsZeroGVoidSeaExcluded(self)) return;
            if (self.room.gravity > cfg.MaxRoomGravity) return;
            if (self.bodyChunks == null || self.bodyChunks.Length < 2) return;
            if (self.bodyChunks[0] == null || self.bodyChunks[1] == null) return;
            if (self.grabbedBy != null && self.grabbedBy.Count > 0) return;
            if (HasTentacleHold(self, config.AntiHazard)) return;
            if (self.bodyChunks[0].submersion > 0.01f || self.bodyChunks[1].submersion > 0.01f) return;
            if (IsZeroGPoleOrPipe(self)) return;
            if (self.input == null || self.input.Length == 0) return;

            Vector2 dir = new Vector2(self.input[0].x, self.input[0].y);
            if (dir.sqrMagnitude < 0.0001f) dir = self.input[0].analogueDir;
            if (dir.sqrMagnitude > 0.0001f) dir.Normalize();

            float maxSpeed = cfg.SwimMaxSpeed;
            float proj0 = Vector2.Dot(self.bodyChunks[0].vel, dir);
            float proj1 = Vector2.Dot(self.bodyChunks[1].vel, dir);
            if (dir.sqrMagnitude > 0.0001f && cfg.SwimAccel > 0f)
            {
                for (int i = 0; i < self.bodyChunks.Length && i < 2; i++)
                {
                    BodyChunk chunk = self.bodyChunks[i];
                    if (chunk == null) continue;
                    float projection = Vector2.Dot(chunk.vel, dir);
                    if (projection >= maxSpeed) continue;
                    float add = Mathf.Min(cfg.SwimAccel, maxSpeed - projection);
                    if (add > 0f) chunk.vel += dir * add;
                }
            }

            float now = Time.unscaledTime;
            float last;
            if (ZeroGLogTime.TryGetValue(self, out last) && now - last < Mathf.Max(0.05f, cfg.LogIntervalSeconds))
            {
                return;
            }
            ZeroGLogTime[self] = now;
            if (RWProtoPlugin.Log == null) return;
            BodyChunk c0 = self.bodyChunks[0];
            BodyChunk c1 = self.bodyChunks[1];
            RWProtoPlugin.Log.LogInfo(string.Format(CultureInfo.InvariantCulture,
                "[zerog] gravity={0:0.000} input=({1},{2}) dir=({3:0.00},{4:0.00}) c0v=({5:0.00},{6:0.00}) c1v=({7:0.00},{8:0.00}) proj0={9:0.00} proj1={10:0.00} max={11:0.00} accel={12:0.00} bodyMode={13} anim={14} grounded={15}",
                self.room.gravity, self.input[0].x, self.input[0].y, dir.x, dir.y,
                c0.vel.x, c0.vel.y, c1.vel.x, c1.vel.y, proj0, proj1, maxSpeed, cfg.SwimAccel,
                self.bodyMode, self.animation, IsGroundedForJump(self)));
        }

        /// <summary>
        /// release: exclude the void-sea rooms from the custom zero-G paddling so vanilla swimming
        /// and diving keep full control. Matches SB_L01 case-insensitively, any
        /// VoidSea.VoidSeaScene registered in the room's updateList, the VoidSea room effect, and
        /// the player's own in-void-sea flags (VoidSpawn sets them on the scripted dive).
        /// </summary>
        private static bool IsZeroGVoidSeaExcluded(Player self)
        {
            if (self == null) return false;
            Room room = self.room;
            if (room == null) return false;
            if (self.inVoidSea || self.timeInVoidSeaRoom > 0) return true;
            string name = room.abstractRoom != null ? room.abstractRoom.name : null;
            if (!string.IsNullOrEmpty(name) && string.Equals(name, "SB_L01", StringComparison.OrdinalIgnoreCase))
            {
                return true;
            }
            List<UpdatableAndDeletable> list = room.updateList;
            if (list != null)
            {
                for (int i = 0; i < list.Count; i++)
                {
                    if (list[i] is VoidSea.VoidSeaScene) return true;
                }
            }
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
                RWProtoPlugin.LogErrorOnce("zerog-voidsea-effect", ex);
            }
            return false;
        }

        private static bool IsZeroGPoleOrPipe(Player self)
        {
            Player.BodyModeIndex bodyMode = self.bodyMode;
            if (bodyMode == Player.BodyModeIndex.CorridorClimb
                || bodyMode == Player.BodyModeIndex.ClimbIntoShortCut
                || bodyMode == Player.BodyModeIndex.ClimbingOnBeam
                || bodyMode == Player.BodyModeIndex.Swimming)
            {
                return true;
            }
            Player.AnimationIndex animation = self.animation;
            return animation == Player.AnimationIndex.ZeroGPoleGrab
                || animation == Player.AnimationIndex.ClimbOnBeam
                || animation == Player.AnimationIndex.HangFromBeam
                || animation == Player.AnimationIndex.GetUpOnBeam
                || animation == Player.AnimationIndex.StandOnBeam
                || animation == Player.AnimationIndex.BeamTip
                || animation == Player.AnimationIndex.GetUpToBeamTip
                || animation == Player.AnimationIndex.HangUnderVerticalBeam
                || animation == Player.AnimationIndex.VineGrab;
        }

        /// <summary>
        /// release telemetry: one throttled line while Shift + horizontal input are held, even if
        /// the movement gates reject the tick — this makes a silent clamp immediately visible.
        /// </summary>
        private static void LogSprintTelemetry(Player self, RWConfig config)
        {
            MovementConfig cfg = config.Movement;
            if (self == null || self.room == null || self.dead || !self.Consious) return;
            if (!cfg.Enabled || !cfg.SprintEnabled) return;
            if (self.bodyChunks == null || self.bodyChunks.Length < 2) return;
            if (!config.Controls.Sprint.AnyHeld()) return;
            if (self.input == null || self.input.Length == 0) return;
            int direction = self.input[0].x;
            if (direction == 0) return;
            float now = Time.unscaledTime;
            float last;
            if (SprintLogTime.TryGetValue(self, out last)
                && now - last < Mathf.Max(0.05f, cfg.SprintLogIntervalSeconds))
            {
                return;
            }
            SprintLogTime[self] = now;

            // release: targetVx / eligible use the same relaxed ground-sprint gate as the mover.
            float targetVx = direction * GroundRunSpeed(self, cfg, true);
            bool grounded = IsGroundedForJump(self);
            bool eligible = CanSprintOnGround(self, cfg, direction, self.input[0].y, grounded);
            BodyChunk c0 = self.bodyChunks[0];
            BodyChunk c1 = self.bodyChunks[1];
            // Actual per-tick displacement (BodyChunk.Update set lastPos before pos += vel).
            float dx = c1.pos.x - c1.lastPos.x;
            string message = string.Format(CultureInfo.InvariantCulture,
                "[sprint] bodyMode={0} anim={1} grounded={2} standing={3} targetVx={4:0.00} vx={5:0.00} c0vx={6:0.00} c1vx={7:0.00} eligible={8} vx0={9:0.00} vx1={10:0.00} dx={11:0.00} y={12}",
                self.bodyMode, self.animation, grounded, self.standing, targetVx, c1.vel.x, c0.vel.x, c1.vel.x,
                eligible, c0.vel.x, c1.vel.x, dx, self.input[0].y);
            if (RWProtoPlugin.Log != null) RWProtoPlugin.Log.LogInfo(message);
        }

        private static void SpawnSprintDust(Player self, int direction, RoomCamera camera, SprintFxConfig fx)
        {
            if (fx == null || !fx.Enabled || camera == null || self.bodyChunks.Length < 2) return;
            int frames;
            SprintFrameCounter.TryGetValue(self, out frames);
            frames++;
            int interval = Mathf.Max(1, fx.IntervalFrames);
            if (frames < interval)
            {
                SprintFrameCounter[self] = frames;
                return;
            }
            SprintFrameCounter[self] = 0;
            int dots = UnityEngine.Random.Range(Mathf.Max(0, fx.DotsMin), fx.DotsMax + 1);
            if (dots <= 0) return;
            for (int i = 0; i < dots; i++)
            {
                BodyChunk foot = self.bodyChunks[1];
                Vector2 pos = foot.pos + new Vector2(
                    -direction * UnityEngine.Random.Range(3f, 9f),
                    -UnityEngine.Random.Range(1f, 3f));
                Vector2 vel = new Vector2(
                    -direction * fx.BackSpeed * UnityEngine.Random.Range(0.4f, 1f),
                    fx.UpSpeed * UnityEngine.Random.Range(0.2f, 1f)) + foot.vel * 0.15f;
                float life = fx.LifeSeconds * UnityEngine.Random.Range(0.7f, 1.2f);
                float size = fx.SizePx * UnityEngine.Random.Range(0.7f, 1.3f);
                Color color = new Color(fx.Color.r, fx.Color.g, fx.Color.b,
                    fx.Alpha * UnityEngine.Random.Range(0.7f, 1f));
                HudFx.SpawnDust(camera, pos, vel, life, size, color, fx.Gravity, fx.Drag);
            }
        }

        private static bool IsGroundedForJump(Player self)
        {
            return self.standing
                || self.bodyChunks[0].ContactPoint.y < 0
                || self.bodyChunks[1].ContactPoint.y < 0;
        }

        /// <summary>
        /// Vanilla's hold-jump loop (Player.decompiled.cs:12203-12212): while jumpBoost > 0,
        /// decrement by 1.5 and add (jumpBoost + 1) * 0.3 to both chunks. At boost 8 this totals
        /// 6.75 vertical velocity per chunk, which is the "sticky" part. Return that full total
        /// so release can pay it upfront for a crisp fixed-height single press.
        /// </summary>
        private static float HoldBoostTotal(float jumpBoost)
        {
            float total = 0f;
            float boost = jumpBoost;
            int guard = 0;
            while (boost > 0f && guard++ < 64)
            {
                boost -= 1.5f;
                total += (boost + 1f) * 0.3f;
            }
            return Mathf.Max(0f, total);
        }

        private static void PlayerJump(On.Player.orig_Jump orig, Player self)
        {
            MovementConfig cfg = RWConfig.Current.Movement;
            bool tune = IsTunablePlayer(self) && self.room != null && !self.dead && cfg.Enabled;
            bool sprintJump = false;
            bool regularGroundJump = false;
            bool hasInput = self.input != null && self.input.Length > 0;
            // release: capture the exact values vanilla Jump() branches on BEFORE orig runs.
            // The post-orig log used to only show animation=None/bodyMode=Stand/standing=True,
            // which are the values Jump() itself normalizes, so two different pre-states looked
            // identical in the log.
            Player.BodyModeIndex preBodyMode = self.bodyMode;
            Player.AnimationIndex preAnimation = self.animation;
            bool preStanding = self.standing;
            bool preGrounded = self.bodyChunks != null && self.bodyChunks.Length >= 2 && IsGroundedForJump(self);
            int preInputY = hasInput ? self.input[0].y : 0;
            int preCanJump = self.canJump;
            int preWantToJump = self.wantToJump;
            if (tune && self.Consious)
            {
                if (cfg.SprintEnabled && IsGroundLocomotionMode(self) && hasInput
                    && self.input[0].x != 0 && self.input[0].y == 0 && self.slowMovementStun <= 0
                    && self.room.gravity != 0f && RWConfig.Current.Controls.Sprint.AnyHeld())
                {
                    // release: grounded upright running is Stand (not Default); accept both so
                    // flat-ground sprint-jump keeps its 4.6 horizontal boost and 0.94 vertical
                    // multiplier. CorridorClimb and ClimbOnBeam are still rejected so pipe
                    // traversal and pole grabbing keep their vanilla jump rules.
                    sprintJump = preGrounded;
                }
                // release root-cause fix: release gated the instant conversion on input[0].y == 0
                // and animation == None evaluated BEFORE orig(self). standing is set true by
                // pressing W (Player.cs:12242-12247) and persists after W is released, so
                // holding W made input.y == 1 while the logged standing stayed True; Jump()
                // also rewrites animation to None (Player.cs:13141). That is why the identical
                // post-orig log "standing=True bodyMode=Stand anim=None grounded=True" flipped
                // between instantBoost=6.75 and 0.00. Ground body mode + groundedness are the
                // only pre-orig gates now; post-orig jumpBoost > 0 confirms vanilla took a
                // ground branch (wall jump / pole jump / slide set no jumpBoost).
                // release: vanilla Jump() has no StandOnBeam branch; it falls through to the
                // `standing` branch (Player.decompiled.cs:13142-13190) and sets jumpBoost=8 with
                // vel.y=4/3*num, the same numbers as a flat stand jump. Convert that hold boost
                // exactly like a ground jump so standing on a horizontal beam keeps flat jump
                // height. ClimbOnBeam (12905-12966) sets jumpBoost=0 / returns and HangFromBeam
                // is deliberately left on its vanilla branch, so only StandOnBeam is matched here.
                bool beamStandingJump = preBodyMode == Player.BodyModeIndex.ClimbingOnBeam
                    && preAnimation == Player.AnimationIndex.StandOnBeam;
                if (cfg.InstantJumpEnabled
                    && ((IsGroundLocomotionMode(self) && preGrounded) || beamStandingJump))
                {
                    regularGroundJump = true;
                }
            }

            if (!tune)
            {
                orig(self);
                return;
            }

            BodyChunk c0 = self.bodyChunks[0];
            BodyChunk c1 = self.bodyChunks[1];
            float y0 = c0.vel.y;
            float y1 = c1.vel.y;
            orig(self);

            try
            {
                bool jumped = c0.vel.y > y0 + 0.01f || c1.vel.y > y1 + 0.01f;
                if (!jumped) return;

                float mult = cfg.JumpVelocityMultiplier;
                if (sprintJump) mult *= cfg.SprintJumpVertMultiplier;

                float boostAfterOrig = self.jumpBoost;
                float instantHoldBoost = 0f;
                if (regularGroundJump && cfg.InstantJumpEnabled && boostAfterOrig > 0f)
                {
                    instantHoldBoost = HoldBoostTotal(boostAfterOrig) * Mathf.Max(0f, cfg.InstantJumpBoostMultiplier);
                    self.jumpBoost = 0f;
                }

                // Only the jump delta (vanilla impulse + converted hold bonus) is scaled. The
                // velocity that existed before this jump is added back untouched (no y0*mult).
                // release: high-mobility characters additionally cap the resulting upward speed
                // at 5x base run speed, so repeated slide/wall jumps cannot stack past 21 px/tick.
                float d0 = Mathf.Max(0f, c0.vel.y - y0);
                float d1 = Mathf.Max(0f, c1.vel.y - y1);
                if (d0 > 0f || instantHoldBoost > 0f)
                {
                    c0.vel.y = MobilityRules.CapJumpSpeed(
                        y0 + (d0 + instantHoldBoost) * mult, y0, cfg.BaseRunSpeed,
                        self.slugcatStats.runspeedFac);
                }
                if (d1 > 0f || instantHoldBoost > 0f)
                {
                    c1.vel.y = MobilityRules.CapJumpSpeed(
                        y1 + (d1 + instantHoldBoost) * mult, y1, cfg.BaseRunSpeed,
                        self.slugcatStats.runspeedFac);
                }

                if (sprintJump && cfg.SprintJumpHorizBoost > 0f)
                {
                    int dir = self.input[0].x;
                    if (dir != 0)
                    {
                        float boost = dir * cfg.SprintJumpHorizBoost;
                        c0.vel.x += boost;
                        c1.vel.x += boost;
                    }
                }

                // release throttled jump diagnostic. 1.0s per player is enough to verify the F8
                // values actually reached the runtime without spamming every hop. pre* fields
                // are what actually selected the vanilla branch; post fields are what the log
                // used to show only.
                float now = Time.unscaledTime;
                float last;
                if (!JumpLogTime.TryGetValue(self, out last) || now - last >= 1f)
                {
                    JumpLogTime[self] = now;
                    if (RWProtoPlugin.Log != null)
                    {
                        RWProtoPlugin.Log.LogInfo(string.Format(CultureInfo.InvariantCulture,
                            "[jump] velBefore=({0:0.00},{1:0.00}) velAfter=({2:0.00},{3:0.00}) jumpBoost={4:0.0} instantBoost={5:0.00} mult={6:0.00} vela={7:0.00} boosta={8:0.00} sprint={9} instant={10} standing={11} bodyMode={12} anim={13} grounded={14} preStanding={15} preBodyMode={16} preAnim={17} preGrounded={18} inputY={19} canJump={20} wantToJump={21}",
                            y0, y1, c0.vel.y, c1.vel.y, boostAfterOrig, instantHoldBoost, mult,
                            cfg.JumpVelocityMultiplier, cfg.InstantJumpBoostMultiplier, sprintJump,
                            cfg.InstantJumpEnabled, self.standing, self.bodyMode, self.animation,
                            IsGroundedForJump(self), preStanding, preBodyMode, preAnimation, preGrounded,
                            preInputY, preCanJump, preWantToJump));
                    }
                }
            }
            catch (Exception ex)
            {
                RWProtoPlugin.LogErrorOnce("jump", ex);
            }
        }

        // ------------------------------------------------------------------ ledge assist

        private static void ApplyLedgeAssist(Player self, LedgeConfig cfg)
        {
            if (!cfg.Enabled || self.room == null || self.dead || !self.Consious) return;
            bool upHeld = cfg.UpKeyEnabled && RWConfig.Current.Controls.MoveUp.AnyHeld();

            // W/UpArrow pole assistance runs even while already in ClimbingOnBeam, so it is
            // handled before the Default-body-mode guard used by the ledge logic.
            if (upHeld) ApplyPoleAssist(self, cfg);

            if (self.bodyMode != Player.BodyModeIndex.Default) return;
            if (self.animation == Player.AnimationIndex.LedgeGrab
                || self.animation == Player.AnimationIndex.LedgeCrawl
                || self.animation == Player.AnimationIndex.Dead)
            {
                return;
            }
            if (self.slowMovementStun > 0) return;
            if (self.standing && !upHeld) return;

            BodyChunk head = self.bodyChunks[0];
            BodyChunk feet = self.bodyChunks[1];
            if (head.submersion > 0.01f || self.room.gravity == 0f) return;

            IntVector2 headTile = self.room.GetTilePosition(head.pos);
            if (self.room.GetTile(headTile.x, headTile.y).Solid) return;

            int dir = self.input[0].x;
            if (dir != 0)
            {
                TryLedgeGrab(self, cfg, upHeld, head, feet, dir, headTile);
                return;
            }
            if (!upHeld) return;

            // W-only tolerance: check the facing side first, then the opposite side.
            int facing = self.flipDirection >= 0 ? 1 : -1;
            if (!TryLedgeGrab(self, cfg, true, head, feet, facing, headTile))
            {
                TryLedgeGrab(self, cfg, true, head, feet, -facing, headTile);
            }
        }

        private static bool TryLedgeGrab(Player self, LedgeConfig cfg, bool upHeld,
            BodyChunk head, BodyChunk feet, int dir, IntVector2 headTile)
        {
            if (dir == 0) return false;
            Room room = self.room;
            if (!room.GetTile(headTile.x + dir, headTile.y).Solid) return false;
            if (room.GetTile(headTile.x + dir, headTile.y + 1).Solid) return false;

            float topY = (headTile.y + 1) * 20f;
            if (feet.pos.y > topY) return false;

            float distanceBelowTop = topY - head.pos.y;
            float grabWindow = upHeld ? cfg.UpGrabWindowPixels : cfg.GrabWindowPixels;
            float assistWindow = upHeld ? cfg.UpAssistWindowPixels : cfg.AssistWindowPixels;
            float assistVelocity = upHeld ? cfg.UpClimbAssistVelocity : cfg.ClimbAssistVelocity;
            float wallPush = upHeld ? cfg.UpClimbAssistWallPush : cfg.ClimbAssistWallPush;

            if (distanceBelowTop <= grabWindow)
            {
                // Relaxed LedgeGrab entry: no wall ContactPoint requirement, window is measured
                // from the platform top instead of the tile middle.
                self.animation = Player.AnimationIndex.LedgeGrab;
                self.bodyMode = Player.BodyModeIndex.Default;
                self.flipDirection = dir;
                if (LedgeGrabCounterField != null)
                {
                    LedgeGrabCounterField.SetValue(self, 0);
                }
                head.vel.x += dir * 0.5f;
                if (head.vel.y < 0f) head.vel.y *= 0.5f;
                feet.vel.x += dir * 0.25f;
                if (feet.vel.y < 0f) feet.vel.y *= 0.5f;
                return true;
            }

            if (distanceBelowTop <= assistWindow)
            {
                // Just below the grab window: lift the body toward the ledge while the player
                // keeps holding the direction toward the wall (or W for the wider window).
                if (assistVelocity > 0f)
                {
                    if (head.vel.y < assistVelocity) head.vel.y = assistVelocity;
                    float feetTarget = assistVelocity * 0.5f;
                    if (feet.vel.y < feetTarget) feet.vel.y = feetTarget;
                }
                if (wallPush > 0f)
                {
                    head.vel.x += dir * wallPush;
                    feet.vel.x += dir * wallPush * 0.5f;
                }
                return true;
            }
            return false;
        }

        /// <summary>
        /// release W/UpArrow vertical-pole tolerance. Verified pole geometry is the room tile
        /// flag RoomTile.verticalBeam (Player.cs GrabVerticalPole / wantToGrab). We only nudge
        /// the player toward a nearby beam and add a small upward lift; we never replace the
        /// vanilla GrabVerticalPole logic itself.
        /// </summary>
        private static void ApplyPoleAssist(Player self, LedgeConfig cfg)
        {
            if (self.room == null || self.room.gravity == 0f) return;
            BodyChunk head = self.bodyChunks[0];
            if (head.submersion > 0.01f) return;

            if (self.animation == Player.AnimationIndex.ClimbOnBeam)
            {
                if (cfg.PoleClimbAssistVelocity > 0f && self.input[0].y > 0)
                {
                    head.vel.y += cfg.PoleClimbAssistVelocity;
                }
                return;
            }
            if (self.animation == Player.AnimationIndex.HangFromBeam
                || self.animation == Player.AnimationIndex.GetUpOnBeam
                || self.animation == Player.AnimationIndex.StandOnBeam
                || self.animation == Player.AnimationIndex.GetUpToBeamTip
                || self.animation == Player.AnimationIndex.BeamTip
                || self.animation == Player.AnimationIndex.HangUnderVerticalBeam
                || self.animation == Player.AnimationIndex.LedgeGrab
                || self.animation == Player.AnimationIndex.LedgeCrawl
                || self.animation == Player.AnimationIndex.VineGrab)
            {
                return;
            }
            if (self.bodyMode != Player.BodyModeIndex.Default
                && self.bodyMode != Player.BodyModeIndex.Stand
                && self.bodyMode != Player.BodyModeIndex.Crawl
                && self.bodyMode != Player.BodyModeIndex.ClimbingOnBeam)
            {
                return;
            }
            if (self.slowMovementStun > 0) return;

            IntVector2 tile = self.room.GetTilePosition(head.pos);
            for (int dy = 0; dy <= 1; dy++)
            {
                for (int dx = -1; dx <= 1; dx++)
                {
                    IntVector2 probe = new IntVector2(tile.x + dx, tile.y + dy);
                    if (!self.room.GetTile(probe).verticalBeam) continue;

                    float beamX = self.room.MiddleOfTile(probe).x;
                    float delta = beamX - head.pos.x;
                    if (Mathf.Abs(delta) > cfg.PoleGrabWindowPixels) continue;
                    int inputX = self.input[0].x;
                    if (inputX != 0 && Mathf.Abs(delta) > 0.5f && Math.Sign(inputX) != Math.Sign(delta))
                    {
                        continue;
                    }

                    if (cfg.PolePullSpeed > 0f && Mathf.Abs(delta) > 0.5f)
                    {
                        head.vel.x += Mathf.Sign(delta) * cfg.PolePullSpeed;
                    }
                    if (cfg.PoleClimbAssistVelocity > 0f)
                    {
                        head.vel.y += cfg.PoleClimbAssistVelocity;
                        self.bodyChunks[1].vel.y += cfg.PoleClimbAssistVelocity * 0.5f;
                    }
                    return;
                }
            }
        }

        // ------------------------------------------------------------------ fly / item grab

        private static void TryExtendedFlyGrab(Player self, GrabConfig cfg)
        {
            if (!cfg.Enabled || self.room == null || self.room.game == null) return;
            if (self.dead || !self.Consious) return;
            if ((cfg.FlyGrabRadius <= 0f) && (cfg.FlyGrabNarrowRadius <= 0f)) return;
            if (self.room.fliesRoomAi == null || self.room.fliesRoomAi.flies == null) return;
            if (self.grasps[0] != null && self.grasps[1] != null) return;
            if (self.FoodInStomach >= self.MaxFoodInStomach) return;

            if (DontGrabStuffField != null)
            {
                object raw = DontGrabStuffField.GetValue(self);
                if (raw is int && (int)raw > 0) return;
            }

            bool storyPenalty = !cfg.RemoveStorySwarmPenalty && IsStoryNonSwarmRoom(self.room);
            List<Fly> flies = self.room.fliesRoomAi.flies;
            for (int i = 0; i < flies.Count; i++)
            {
                Fly fly = flies[i];
                if (fly == null || fly.room != self.room) continue;
                if (!fly.PlayerAutoGrabable || fly.grabbedBy.Count != 0) continue;

                bool narrow = self.room.aimap != null
                    && self.room.aimap.getAItile(fly.DangerPos).narrowSpace;
                float radius = narrow ? cfg.FlyGrabNarrowRadius : cfg.FlyGrabRadius;
                if (storyPenalty) radius *= 0.5f;
                if (radius <= 0f) continue;

                if (Custom.DistLess(self.mainBodyChunk.pos, fly.mainBodyChunk.pos, radius))
                {
                    self.Collide(fly, 0, 0);
                    break;
                }
            }
        }

        private static PhysicalObject PlayerPickupCandidate(On.Player.orig_PickupCandidate orig, Player self, float favorSpears)
        {
            PhysicalObject result = orig(self, favorSpears);
            try
            {
                GrabConfig cfg = RWConfig.Current.Grab;
                if (result == null && cfg.Enabled && cfg.ItemGrabExtraRadius > 0f
                    && IsTunablePlayer(self) && self.room != null)
                {
                    result = FindWidenedPickup(self, favorSpears, cfg.ItemGrabExtraRadius);
                }
            }
            catch (Exception ex)
            {
                RWProtoPlugin.LogErrorOnce("pickup-candidate", ex);
            }
            return result;
        }

        /// <summary>Mirror of Player.PickupCandidate with both vanilla radii widened by extraRadius.</summary>
        private static PhysicalObject FindWidenedPickup(Player self, float favorSpears, float extraRadius)
        {
            PhysicalObject result = null;
            float bestScore = float.MaxValue;
            Vector2 selfPos = self.bodyChunks[0].pos;
            List<PhysicalObject>[] layers = self.room.physicalObjects;

            for (int i = 0; i < layers.Length; i++)
            {
                List<PhysicalObject> layer = layers[i];
                if (layer == null) continue;
                for (int j = 0; j < layer.Count; j++)
                {
                    PhysicalObject obj = layer[j];
                    if (obj == null || obj.abstractPhysicalObject == null) continue;

                    AbstractPhysicalObject abstractObj = obj.abstractPhysicalObject;
                    if (!(abstractObj.rippleLayer == self.abstractPhysicalObject.rippleLayer
                          || abstractObj.rippleBothSides
                          || self.abstractPhysicalObject.rippleBothSides))
                    {
                        continue;
                    }

                    PlayerCarryableItem carryable = obj as PlayerCarryableItem;
                    if (carryable != null && carryable.forbiddenToPlayer >= 1) continue;

                    BodyChunk otherChunk = obj.bodyChunks[0];
                    Vector2 otherPos = otherChunk.pos;
                    if (!Custom.DistLess(selfPos, otherPos, otherChunk.rad + 40f + extraRadius)) continue;
                    if (!Custom.DistLess(selfPos, otherPos, otherChunk.rad + 20f + extraRadius)
                        && !self.room.VisualContact(selfPos, otherPos))
                    {
                        continue;
                    }
                    if (!self.CanIPickThisUp(obj)) continue;

                    float score = Vector2.Distance(selfPos, otherPos);
                    if (obj is Spear) score -= favorSpears;
                    if ((otherPos.x < selfPos.x) == (self.flipDirection < 0)) score -= 10f;
                    if (score < bestScore)
                    {
                        bestScore = score;
                        result = obj;
                    }
                }
            }
            return result;
        }
    }
}
