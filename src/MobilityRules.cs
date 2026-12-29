using RWCustom;
using UnityEngine;

namespace AIGame2.RWProto
{
    /// <summary>
    /// release: pure movement physics for high-mobility slugcats (Rivulet runspeedFac 1.75 in
    /// SlugcatStats.cs:218-228, malnourished 1.27 at :290-296). The mod's 1.35x run / 1.50x
    /// sprint / 1.25x jump stack on top of the vanilla character speed, so the combined target
    /// and jump velocities need a gentle soft cap, and Player.TerrainImpact's 35/60 speed
    /// thresholds (Player.cs:6547-6582) need to scale with the active modifiers.
    /// </summary>
    internal static class MobilityRules
    {
        // Only characters faster than the ordinary slugcat's 1.0 runspeed factor are compressed.
        // Rivulet (1.75) and the Expedition agility unlock qualify; Red/Artificer/Spear (1.2) and
        // malnourished Rivulet (1.27) do not.
        internal const float HighMobilityRunspeedFac = 1.5f;
        internal const float SoftStartRunFactor = 2.5f;
        internal const float SoftCompression = 0.5f;
        internal const float HardRunFactor = 3.2f;
        internal const float MaxJumpSpeedFactor = 5f;

        // Vanilla Player.TerrainImpact thresholds (Player.cs:6547-6549).
        internal const float BaseStunSpeed = 35f;
        internal const float BaseLethalSpeed = 60f;
        internal const float GourmandStunSpeed = 40f;
        internal const float GourmandLethalSpeed = 80f;

        internal static bool IsHighMobility(float runspeedFac)
        {
            return runspeedFac > HighMobilityRunspeedFac;
        }

        /// <summary>Linear compression above the soft start, bounded by the hard cap.</summary>
        internal static float SoftCap(float nominal, float softStart, float hardCap, float compression)
        {
            if (nominal <= softStart) return nominal;
            float compressed = softStart + (nominal - softStart) * Mathf.Clamp01(compression);
            return Mathf.Min(hardCap, compressed);
        }

        /// <summary>
        /// Effective ground target speed for run/sprint. Ordinary characters keep the exact
        /// configured multiplier chain; high-mobility characters are compressed only after the
        /// nominal speed passes 2.5x base run speed. Default Rivulet sprint 14.88 px/tick becomes
        /// ~12.69 px/tick (still well above an ordinary cat's 8.51 sprint target).
        /// </summary>
        internal static float ResolveGroundSpeed(float baseRunSpeed, float runspeedFac,
            float adrenalineFactor, float moveSpeedMultiplier, float sprintSpeedMultiplier, bool sprinting)
        {
            float nominal = baseRunSpeed * runspeedFac * Mathf.Max(0f, adrenalineFactor)
                * moveSpeedMultiplier * (sprinting ? sprintSpeedMultiplier : 1f);
            if (!IsHighMobility(runspeedFac)) return nominal;
            return SoftCap(nominal, baseRunSpeed * SoftStartRunFactor,
                baseRunSpeed * HardRunFactor, SoftCompression);
        }

        /// <summary>
        /// Cap stacked upward jump velocity for high-mobility characters. A jump from a normal
        /// 15.94 px/tick Rivulet launch is unchanged; repeated slide/wall jumps may not exceed
        /// 5x base run speed (21 px/tick at the default 4.2). A pre-existing launch already above
        /// the cap is not cut, so external knockback is never fought.
        /// </summary>
        internal static float CapJumpSpeed(float resultingSpeed, float previousSpeed,
            float baseRunSpeed, float runspeedFac)
        {
            if (!IsHighMobility(runspeedFac)) return resultingSpeed;
            if (resultingSpeed <= 0f) return resultingSpeed;
            float cap = baseRunSpeed * MaxJumpSpeedFactor;
            if (previousSpeed > cap) return resultingSpeed;
            return Mathf.Min(resultingSpeed, cap);
        }

        internal static float BaseStun(bool gourmand)
        {
            return gourmand ? GourmandStunSpeed : BaseStunSpeed;
        }

        internal static float LethalSpeed(bool gourmand)
        {
            return gourmand ? GourmandLethalSpeed : BaseLethalSpeed;
        }

        /// <summary>
        /// Non-lethal impact stun threshold raised by the active movement/jump modifiers.
        /// Vertical contacts (landing/ceiling) scale with the jump multiplier; horizontal wall
        /// contacts scale with the run multiplier and, while sprinting, the sprint multiplier.
        /// The lethal threshold is deliberately not changed here.
        /// </summary>
        internal static float StunThreshold(bool gourmand, IntVector2 direction,
            float moveSpeedMultiplier, float jumpVelocityMultiplier,
            float sprintSpeedMultiplier, bool sprinting)
        {
            float threshold = BaseStun(gourmand);
            float scale;
            if (direction.y != 0)
            {
                scale = Mathf.Max(1f, jumpVelocityMultiplier);
            }
            else if (direction.x != 0)
            {
                scale = Mathf.Max(1f, moveSpeedMultiplier);
                if (sprinting) scale *= Mathf.Max(1f, sprintSpeedMultiplier);
            }
            else
            {
                scale = 1f;
            }
            return threshold * scale;
        }

        /// <summary>
        /// Speed to pass into vanilla TerrainImpact. Genuine lethal falls keep their original
        /// speed (so Die / the fall-impact buffer still see them), genuine high falls above the
        /// raised stun threshold keep their speed too, and self-inflicted ordinary collisions are
        /// clamped to the vanilla stun threshold so no stun branch fires.
        /// </summary>
        internal static float ResolveImpactSpeed(float originalSpeed, float raisedStunThreshold,
            float baseStunThreshold, float lethalThreshold)
        {
            if (originalSpeed > lethalThreshold) return originalSpeed;
            if (originalSpeed > raisedStunThreshold) return originalSpeed;
            if (originalSpeed <= baseStunThreshold) return originalSpeed;
            return baseStunThreshold;
        }
    }
}
