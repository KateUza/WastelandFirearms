using System;
using System.Collections.Generic;
using System.Globalization;
using System.Runtime.CompilerServices;
using UnityEngine;

namespace AIGame2.RWProto
{
    /// <summary>
    /// release hold-melee corpse carving tuning. A short press still fires the normal immediate
    /// melee swing; holding the melee key for holdStartDelaySeconds starts the carve ring, and
    /// carveDurationSeconds later the corpse grants smallFoodGain or largeFoodGain (by TotalMass).
    /// </summary>
    internal sealed class CorpseCarvingConfig
    {
        internal bool Enabled = true;
        internal float HoldStartDelaySeconds = 0.20f;
        internal float CarveDurationSeconds = 0.85f;
        internal float CarveRadiusPx = 54.0f;
        internal float LargeMassThreshold = 2.5f;
        internal int SmallFoodGain = 1;
        internal int LargeFoodGain = 2;
        internal bool RespectDietRules = true;

        internal void Apply(Dictionary<string, object> s)
        {
            if (s == null) return;
            Enabled = JsonRead.Bool(s, "enabled", Enabled);
            HoldStartDelaySeconds = JsonRead.Float(s, "holdStartDelaySeconds", HoldStartDelaySeconds);
            CarveDurationSeconds = JsonRead.Float(s, "carveDurationSeconds", CarveDurationSeconds);
            CarveRadiusPx = JsonRead.Float(s, "carveRadiusPx", CarveRadiusPx);
            LargeMassThreshold = JsonRead.Float(s, "largeMassThreshold", LargeMassThreshold);
            SmallFoodGain = (int)JsonRead.Float(s, "smallFoodGain", SmallFoodGain);
            LargeFoodGain = (int)JsonRead.Float(s, "largeFoodGain", LargeFoodGain);
            RespectDietRules = JsonRead.Bool(s, "respectDietRules", RespectDietRules);
        }

        internal void Validate()
        {
            HoldStartDelaySeconds = Mathf.Clamp(HoldStartDelaySeconds, 0f, 3f);
            CarveDurationSeconds = Mathf.Clamp(CarveDurationSeconds, 0.1f, 5f);
            CarveRadiusPx = Mathf.Clamp(CarveRadiusPx, 8f, 200f);
            LargeMassThreshold = Mathf.Clamp(LargeMassThreshold, 0f, 20f);
            SmallFoodGain = Mathf.Clamp(SmallFoodGain, 1, 10);
            LargeFoodGain = Mathf.Clamp(LargeFoodGain, 1, 10);
            if (LargeFoodGain < SmallFoodGain) LargeFoodGain = SmallFoodGain;
        }

        internal string Describe()
        {
            return string.Format(CultureInfo.InvariantCulture,
                "corpseCarving[on={0} hold={1:0.00}s carve={2:0.00}s radius={3:0.0}px massCut={4:0.0} gain={5}/{6} diet={7}]",
                Enabled ? "on" : "off", HoldStartDelaySeconds, CarveDurationSeconds, CarveRadiusPx,
                LargeMassThreshold, SmallFoodGain, LargeFoodGain, RespectDietRules ? "rules" : "all");
        }
    }

    /// <summary>
    /// Pure carving predicates (no game objects) shared with the offline self-test.
    /// Diet intentionally does NOT call Player.CanEatMeat: vanilla rejects white/monk/rivulet
    /// meat eating, while this feature allows every normal slugcat and only blocks Saint and
    /// Spear Master when respectDietRules is on.
    /// </summary>
    internal static class CorpseCarvingRules
    {
        private static readonly HashSet<string> ExcludedTypeNames = new HashSet<string>(StringComparer.Ordinal)
        {
            "Player",
            "DaddyLongLegs", "BrotherLongLegs", "TerrorLongLegs", "HunterDaddy",
            "Overseer", "GarbageWorm", "PoleMimic", "TentaclePlant",
            "Fly", "Leech", "SeaLeech", "JungleLeech", "Hazer", "VultureGrub",
            "SmallCentipede", "StowawayBug", "SmallNeedleWorm"
        };

        internal static bool IsExcludedType(string typeName)
        {
            return !string.IsNullOrEmpty(typeName) && ExcludedTypeNames.Contains(typeName);
        }

        internal static bool DietAllows(string slugcatName, bool respectDietRules)
        {
            if (!respectDietRules) return true;
            if (string.IsNullOrEmpty(slugcatName)) return true;
            return !string.Equals(slugcatName, "Saint", StringComparison.Ordinal)
                && !string.Equals(slugcatName, "Spear", StringComparison.Ordinal);
        }

        internal static bool IsCorpseEligible(bool dead, bool slatedForDeletion, bool sameRoom, int meatPoints,
            int meatLeft, bool alreadyCarved, string typeName)
        {
            if (!dead || slatedForDeletion || !sameRoom) return false;
            if (meatPoints <= 0 || meatLeft <= 0) return false;
            if (alreadyCarved) return false;
            if (IsExcludedType(typeName)) return false;
            return true;
        }

        internal static int FoodGain(float totalMass, float largeMassThreshold, int smallFoodGain, int largeFoodGain)
        {
            return totalMass >= largeMassThreshold ? largeFoodGain : smallFoodGain;
        }
    }

    internal sealed class CarveRuntime
    {
        internal Creature Target;
        internal float HoldSeconds;
        internal float Progress;
        internal float LastToastTime = -999f;
    }

    internal sealed class CarvedState
    {
        internal bool Carved;
        internal float Time;
    }

    /// <summary>
    /// release hold-melee corpse carving. Per-player hold state (ConditionalWeakTable&lt;Player&gt;)
    /// and per-corpse carved state (ConditionalWeakTable&lt;Creature&gt;) never touch the save.
    /// The 24-segment pixel ring lives in the HUD container, anchored 24px above the target's
    /// main chunk using the same world-to-Futile conversion as HudFx/MeleeFx and clamped to the
    /// visible screen. Completion always goes through Player.AddFood.
    /// </summary>
    internal static class CorpseCarving
    {
        private const int RingSegments = 24;
        private const float RingRadiusPx = 17f;
        private const float RingAnchorOffsetPx = 24f;
        private const string PreferredElement = "pixel";
        private const string FallbackElement = "Futile_White";

        private static readonly ConditionalWeakTable<Player, CarveRuntime> Runtimes =
            new ConditionalWeakTable<Player, CarveRuntime>();
        private static readonly ConditionalWeakTable<Creature, CarvedState> Carved =
            new ConditionalWeakTable<Creature, CarvedState>();

        private static readonly Color RingSlotColor = new Color(0.06f, 0.04f, 0.04f, 0.88f);
        private static readonly Color RingFillNear = new Color(1f, 0.62f, 0.32f, 1f);
        private static readonly Color RingFillFar = new Color(0.91f, 0.35f, 0.31f, 1f);
        private static readonly Color MeatChipColor = new Color(0.62f, 0.09f, 0.09f, 1f);

        private static FContainer _ringRoot;
        private static FSprite[] _ringSlots;
        private static FSprite[] _ringFills;
        private static string _ringElement;

        internal static CarveRuntime GetOrCreate(Player player)
        {
            if (player == null) return null;
            return Runtimes.GetValue(player, key => new CarveRuntime());
        }

        internal static bool IsCarved(Creature creature)
        {
            if (creature == null) return false;
            CarvedState state;
            return Carved.TryGetValue(creature, out state) && state != null && state.Carved;
        }

        private static void MarkCarved(Creature creature)
        {
            if (creature == null) return;
            CarvedState state = Carved.GetValue(creature, key => new CarvedState());
            state.Carved = true;
            state.Time = Time.time;
        }

        // ------------------------------------------------------------------ per-tick glue

        /// <summary>
        /// Called from GameHooks.PlayerUpdate after Player.Update. Holds (not press edges) drive
        /// the carve; the existing short-press melee latch is untouched, so a tap still swings
        /// immediately and a hold starts the ring after holdStartDelaySeconds.
        /// </summary>
        internal static void Tick(Player player, RWConfig config, RoomCamera camera, bool weaponsActive)
        {
            if (player == null) return;
            CarveRuntime runtime = GetOrCreate(player);
            if (runtime == null) return;
            CorpseCarvingConfig cfg = config != null ? config.CorpseCarving : null;
            if (cfg == null || !cfg.Enabled || player.room == null || player.dead || !player.Consious
                || !weaponsActive)
            {
                Cancel(runtime);
                return;
            }

            if (!config.Controls.Melee.AnyHeld())
            {
                Cancel(runtime);
                return;
            }
            // Strict mutual exclusion with the vanilla eat-meat path: pckp is the mod's pickup
            // key, and holding it while gripping a corpse would otherwise double the reward.
            bool pckp = player.input != null && player.input.Length > 0 && player.input[0].pckp;
            if (pckp || player.eatMeat != 0)
            {
                Cancel(runtime);
                return;
            }
            if (player.stun > 0 || (player.grabbedBy != null && player.grabbedBy.Count > 0))
            {
                Cancel(runtime);
                return;
            }

            // Keep the current target while inside the cancel hysteresis, otherwise re-acquire
            // the nearest qualifying corpse within carveRadiusPx.
            if (runtime.Target != null && !IsReusableTarget(player, runtime.Target, cfg))
            {
                runtime.Target = null;
                runtime.Progress = 0f;
                runtime.HoldSeconds = 0f;
            }
            if (runtime.Target == null)
            {
                runtime.Target = FindNearestCorpse(player, cfg);
            }
            Creature target = runtime.Target;
            if (target == null)
            {
                runtime.HoldSeconds = 0f;
                runtime.Progress = 0f;
                HideRing();
                return;
            }

            float dt = Mathf.Clamp(Time.unscaledDeltaTime, 0f, 0.1f);
            runtime.HoldSeconds += dt;

            bool full = player.FoodInStomach >= player.MaxFoodInStomach;
            bool dietAllowed = CorpseCarvingRules.DietAllows(GetSlugcatName(player), cfg.RespectDietRules);
            if (full || !dietAllowed)
            {
                runtime.Progress = 0f;
                HideRing();
                if (runtime.HoldSeconds >= cfg.HoldStartDelaySeconds)
                {
                    ShowBlockedToast(runtime, full);
                }
                return;
            }

            if (runtime.HoldSeconds < cfg.HoldStartDelaySeconds)
            {
                runtime.Progress = 0f;
                HideRing();
                return;
            }

            runtime.Progress += dt / Mathf.Max(0.05f, cfg.CarveDurationSeconds);
            if (runtime.Progress >= 1f)
            {
                Complete(player, runtime, target, cfg, camera);
                return;
            }
            ShowRing(camera, target, runtime.Progress);
        }

        private static void Complete(Player player, CarveRuntime runtime, Creature target,
            CorpseCarvingConfig cfg, RoomCamera camera)
        {
            if (player == null || target == null || target.State == null) return;
            int gain = CorpseCarvingRules.FoodGain(target.TotalMass, cfg.LargeMassThreshold,
                cfg.SmallFoodGain, cfg.LargeFoodGain);
            // AddFood keeps the vanilla HUD plop, co-op host routing, totFood, quarter-food and
            // malnourished recovery. Never write foodInStomach directly.
            player.AddFood(gain);
            target.State.meatLeft = Math.Max(0, target.State.meatLeft - gain);
            MarkCarved(target);

            Room room = target.room;
            BodyChunk main = target.mainBodyChunk;
            Vector2 position = main != null ? main.pos : (target.bodyChunks != null && target.bodyChunks.Length > 0
                && target.bodyChunks[0] != null ? target.bodyChunks[0].pos : player.mainBodyChunk.pos);
            RoomCamera fxCamera = camera ?? FindCamera(room, player);
            if (fxCamera != null)
            {
                HudFx.SpawnHit(fxCamera, position, Vector2.up, true, MeatChipColor, null, -1f, -1f, 6);
            }
            if (room != null)
            {
                try
                {
                    room.PlaySound(SoundID.Slugcat_Eat_Meat_B, main != null ? main : player.mainBodyChunk);
                }
                catch (Exception ex)
                {
                    RWProtoPlugin.LogErrorOnce("carve-sound", ex);
                }
            }

            string roomName = room != null && room.abstractRoom != null ? room.abstractRoom.name : "room";
            int foodAfter = player.FoodInStomach;
            HudPanel.Toast("CARVED +" + gain + " FOOD",
                RWConfig.Current != null ? RWConfig.Current.Hud.AccentColor : Color.white, 0.9f);
            RWProtoPlugin.InfoLog(string.Format(CultureInfo.InvariantCulture,
                "[carve] room={0} creature={1} mass={2:0.00} gain={3} foodAfter={4}",
                roomName, target.GetType().Name, target.TotalMass, gain, foodAfter));

            runtime.Target = null;
            runtime.HoldSeconds = 0f;
            runtime.Progress = 0f;
            HideRing();
        }

        private static void Cancel(CarveRuntime runtime)
        {
            if (runtime != null)
            {
                runtime.Target = null;
                runtime.HoldSeconds = 0f;
                runtime.Progress = 0f;
            }
            HideRing();
        }

        // ------------------------------------------------------------------ target selection

        private static bool IsReusableTarget(Player player, Creature target, CorpseCarvingConfig cfg)
        {
            if (!IsEligibleCorpse(player, target)) return false;
            Vector2 playerPos = player.mainBodyChunk.pos;
            Vector2 targetPos = target.mainBodyChunk != null ? target.mainBodyChunk.pos : target.bodyChunks[0].pos;
            return Vector2.Distance(playerPos, targetPos) <= cfg.CarveRadiusPx + 18f;
        }

        private static Creature FindNearestCorpse(Player player, CorpseCarvingConfig cfg)
        {
            Room room = player.room;
            if (room == null || room.physicalObjects == null) return null;
            Vector2 origin = player.mainBodyChunk.pos;
            float radius = Mathf.Max(0f, cfg.CarveRadiusPx);
            float bestDistance = float.MaxValue;
            Creature best = null;
            for (int layer = 0; layer < room.physicalObjects.Length; layer++)
            {
                List<PhysicalObject> objects = room.physicalObjects[layer];
                if (objects == null) continue;
                for (int i = 0; i < objects.Count; i++)
                {
                    Creature creature = objects[i] as Creature;
                    if (creature == null || ReferenceEquals(creature, player)) continue;
                    if (!IsEligibleCorpse(player, creature)) continue;
                    BodyChunk main = creature.mainBodyChunk;
                    Vector2 center = main != null ? main.pos : (creature.bodyChunks != null
                        && creature.bodyChunks.Length > 0 && creature.bodyChunks[0] != null
                        ? creature.bodyChunks[0].pos : origin);
                    float distance = Vector2.Distance(origin, center);
                    if (distance > radius || distance >= bestDistance) continue;
                    bestDistance = distance;
                    best = creature;
                }
            }
            return best;
        }

        private static bool IsEligibleCorpse(Player player, Creature crit)
        {
            if (crit == null || player == null || crit is Player) return false;
            if (crit.room == null || player.room == null || crit.room != player.room) return false;
            if (crit.Template == null || crit.State == null) return false;
            string typeName = crit.GetType().Name;
            return CorpseCarvingRules.IsCorpseEligible(crit.dead, crit.slatedForDeletetion, true,
                crit.Template.meatPoints, crit.State.meatLeft, IsCarved(crit), typeName);
        }

        private static string GetSlugcatName(Player player)
        {
            if (player == null) return null;
            SlugcatStats.Name name = player.slugcatStats != null ? player.slugcatStats.name : player.SlugCatClass;
            return name != null ? name.value : null;
        }

        // ------------------------------------------------------------------ toasts

        private static void ShowBlockedToast(CarveRuntime runtime, bool full)
        {
            if (runtime == null) return;
            float now = Time.unscaledTime;
            if (now - runtime.LastToastTime < 1.2f) return;
            runtime.LastToastTime = now;
            HudPanel.Toast(full ? "FOOD FULL" : "CANNOT CARVE",
                RWConfig.Current != null ? RWConfig.Current.Hud.WarningColor : Color.white, 0.8f);
        }

        // ------------------------------------------------------------------ pixel ring

        private static bool EnsureRingRoot()
        {
            if (_ringRoot != null && _ringSlots != null && _ringFills != null
                && !string.IsNullOrEmpty(_ringElement))
            {
                return true;
            }
            if (Futile.stage == null || Futile.atlasManager == null) return false;
            string element = null;
            if (Futile.atlasManager.DoesContainElementWithName(PreferredElement)) element = PreferredElement;
            else if (Futile.atlasManager.DoesContainElementWithName(FallbackElement)) element = FallbackElement;
            if (element == null) return false;
            try
            {
                FContainer root = new FContainer();
                root.isVisible = false;
                FSprite[] slots = new FSprite[RingSegments];
                FSprite[] fills = new FSprite[RingSegments];
                for (int i = 0; i < RingSegments; i++)
                {
                    FSprite slot = new FSprite(element);
                    slot.anchorX = 0.5f;
                    slot.anchorY = 0.5f;
                    slot.width = 6f;
                    slot.height = 6f;
                    slot.color = new Color(RingSlotColor.r, RingSlotColor.g, RingSlotColor.b, 1f);
                    slot.alpha = RingSlotColor.a;
                    root.AddChild(slot);
                    slots[i] = slot;

                    FSprite fill = new FSprite(element);
                    fill.anchorX = 0.5f;
                    fill.anchorY = 0.5f;
                    fill.width = 3.6f;
                    fill.height = 3.6f;
                    Color c = Color.Lerp(RingFillNear, RingFillFar,
                        RingSegments > 1 ? (float)i / (float)(RingSegments - 1) : 0f);
                    fill.color = new Color(c.r, c.g, c.b, 1f);
                    fill.alpha = 1f;
                    fill.isVisible = false;
                    root.AddChild(fill);
                    fills[i] = fill;
                }
                _ringRoot = root;
                _ringSlots = slots;
                _ringFills = fills;
                _ringElement = element;
                return true;
            }
            catch (Exception ex)
            {
                _ringRoot = null;
                _ringSlots = null;
                _ringFills = null;
                _ringElement = null;
                RWProtoPlugin.LogErrorOnce("carve-ring-init", ex);
                return false;
            }
        }

        private static void ShowRing(RoomCamera camera, Creature target, float progress)
        {
            if (camera == null || camera.room == null || target == null || target.room != camera.room)
            {
                HideRing();
                return;
            }
            BodyChunk main = target.mainBodyChunk;
            if (main == null)
            {
                HideRing();
                return;
            }
            if (!EnsureRingRoot())
            {
                HideRing();
                return;
            }
            try
            {
                FContainer hud = camera.ReturnFContainer("HUD");
                if (hud == null)
                {
                    HideRing();
                    return;
                }
                if (!ReferenceEquals(_ringRoot.container, hud))
                {
                    if (_ringRoot.container != null) _ringRoot.RemoveFromContainer();
                    hud.AddChild(_ringRoot);
                }
                _ringRoot.MoveToFront();
            }
            catch (Exception ex)
            {
                HideRing();
                RWProtoPlugin.LogErrorOnce("carve-ring-container", ex);
                return;
            }

            // Anchor 24px above the corpse's main chunk in world space, then use the same
            // world -> Futile HUD conversion as HudFx/MeleeFx (world - camera.pos, doubled in
            // doubleZoom). Clamp the ring center so a corpse near a screen edge stays visible.
            Vector2 world = main.pos + Vector2.up * RingAnchorOffsetPx;
            Vector2 screen = WorldToScreen(camera, world);
            float width = Futile.screen != null ? Futile.screen.pixelWidth : 1366f;
            float height = Futile.screen != null ? Futile.screen.pixelHeight : 768f;
            float margin = RingRadiusPx + 6f;
            screen.x = Mathf.Clamp(screen.x, margin, Mathf.Max(margin, width - margin));
            screen.y = Mathf.Clamp(screen.y, margin, Mathf.Max(margin, height - margin));
            _ringRoot.SetPosition(screen.x, screen.y);

            float filled = Mathf.Clamp01(progress) * RingSegments;
            for (int i = 0; i < RingSegments; i++)
            {
                // 12 o'clock, then clockwise: y-up angle 90 - (i + 0.5) * 15 degrees.
                float angle = 90f - (i + 0.5f) * (360f / RingSegments);
                float radians = angle * Mathf.Deg2Rad;
                float x = Mathf.Cos(radians) * RingRadiusPx;
                float y = Mathf.Sin(radians) * RingRadiusPx;
                _ringSlots[i].SetPosition(x, y);
                _ringSlots[i].isVisible = true;
                float amount = Mathf.Clamp01(filled - i);
                _ringFills[i].SetPosition(x, y);
                _ringFills[i].isVisible = amount > 0.001f;
                _ringFills[i].alpha = amount;
            }
            _ringRoot.isVisible = true;
        }

        private static void HideRing()
        {
            if (_ringRoot != null)
            {
                _ringRoot.isVisible = false;
                if (_ringRoot.container != null) _ringRoot.RemoveFromContainer();
            }
        }

        internal static void Suspend()
        {
            HideRing();
        }

        internal static void Shutdown()
        {
            HideRing();
            if (_ringRoot != null)
            {
                _ringRoot.RemoveFromContainer();
                _ringRoot.RemoveAllChildren();
                _ringRoot = null;
            }
            _ringSlots = null;
            _ringFills = null;
            _ringElement = null;
        }

        private static Vector2 WorldToScreen(RoomCamera camera, Vector2 world)
        {
            if (camera == null) return Vector2.zero;
            return world * (RoomCamera.doubleZoomMode ? 2f : 1f) - camera.pos;
        }

        private static RoomCamera FindCamera(Room room, Player self)
        {
            if (room == null || room.game == null || room.game.cameras == null) return null;
            RoomCamera fallback = null;
            for (int i = 0; i < room.game.cameras.Length; i++)
            {
                RoomCamera candidate = room.game.cameras[i];
                if (candidate == null || candidate.room != room) continue;
                if (self != null && candidate.followAbstractCreature == self.abstractCreature) return candidate;
                if (fallback == null) fallback = candidate;
            }
            return fallback;
        }
    }
}
