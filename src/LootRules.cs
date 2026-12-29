using System;
using UnityEngine;

namespace AIGame2.RWProto
{
    /// <summary>
    /// release: pure CreatureHole guard for the mod's own LootDrop entity. Vanilla pearls and
    /// other physical objects are never touched; only the mod's lightweight pickup entity uses
    /// these rules.
    /// </summary>
    internal static class LootHoleRules
    {
        /// <summary>A drop that stays at the hole mouth this long is escaped or auto-awarded.</summary>
        internal const float EscapeSeconds = 1f;

        /// <summary>How far above the hole the standable exit search may look.</summary>
        internal const int MaxRiseTiles = 8;

        internal static bool IsCreatureHole(bool insideBounds, bool shortcutEntrance, string shortcutType)
        {
            return insideBounds && shortcutEntrance
                && string.Equals(shortcutType, "CreatureHole", StringComparison.Ordinal);
        }

        /// <summary>
        /// The hole's own tile plus the groove directly below/above it count as "at the hole
        /// mouth". Offsets are tile deltas from the drop's tile. Side-by-side ground tiles are
        /// deliberately excluded: a drop resting on the floor next to a wall burrow must still
        /// be picked up normally rather than auto-awarded.
        /// </summary>
        internal static bool IsHoleRecessOffset(int dx, int dy)
        {
            return dx == 0 && dy >= -2 && dy <= 1;
        }

        internal static bool ReachedTimeout(float holeSeconds, float thresholdSeconds = EscapeSeconds)
        {
            return holeSeconds >= thresholdSeconds;
        }

        /// <summary>A standable exit is an in-bounds, non-solid air tile with floor support.</summary>
        internal static bool IsStandableExit(bool insideBounds, bool solid, bool shortcutEntrance,
            bool airTerrain, bool supportBelow)
        {
            return insideBounds && !solid && !shortcutEntrance && airTerrain && supportBelow;
        }
    }

    /// <summary>
    /// release: near-field dwell pickup expansion for the mod's own LootDrop entity only.
    /// Normal movement keeps the configured base radius (38px default). After a short settle
    /// period a player who stays inside the 140px dwell circle without steadily moving away
    /// (small left/right adjustments or a jump stay inside the tolerance band) for 0.5s starts
    /// growing the effective radius linearly at 90px/s up to 140px. Resuming movement away or
    /// leaving the circle shrinks it back at 240px/s. Captures outside the base radius enter a
    /// short 0.15s terrain-ignoring pull.
    /// </summary>
    internal static class LootPickupRules
    {
        internal const float SettleSeconds = 0.35f;
        internal const float DwellRadiusPx = 140f;
        internal const float DwellSeconds = 0.5f;
        internal const float ExpandPxPerSecond = 90f;
        internal const float MaxRadiusPx = 140f;
        internal const float ShrinkPxPerSecond = 240f;
        internal const float PullSeconds = 0.15f;
        // Horizontal distance increase tolerated without treating the player as "moving away".
        // This keeps small left/right adjustments from resetting the dwell timer.
        internal const float LeaveSlackPx = 24f;
        // An in-place jump can briefly raise the radial distance above 140px without the player
        // going anywhere horizontally. Tolerate that excursion for this long before treating it
        // as actually leaving the circle (a real horizontal exit is immediate).
        internal const float OutOfCircleGraceSeconds = 0.3f;

        /// <summary>Expanded capture is only used outside the normal radius and inside the current one.</summary>
        internal static bool ShouldPull(float baseRadius, float effectiveRadius, float distance)
        {
            return distance > baseRadius && distance <= effectiveRadius;
        }

        internal static float PullProgress(float elapsedSeconds)
        {
            return Mathf.Clamp01(elapsedSeconds / Mathf.Max(0.0001f, PullSeconds));
        }
    }

    /// <summary>
    /// Per-drop dwell/radius state. Pure timing logic so RWProto.Tests can exercise the settle,
    /// expansion cap, away-shrink and jump/jitter tolerance without constructing a game entity.
    /// </summary>
    internal sealed class LootPickupRadiusState
    {
        private readonly float _baseRadius;
        private readonly float _maxRadius;
        private float _closestHorizontal = float.PositiveInfinity;
        private float _outOfCircleSeconds;
        private float _dwellSeconds;
        private bool _expanded;

        internal LootPickupRadiusState(float baseRadius, float maxRadius = LootPickupRules.MaxRadiusPx)
        {
            _baseRadius = Mathf.Max(0f, baseRadius);
            _maxRadius = Mathf.Max(_baseRadius, maxRadius);
            EffectiveRadius = _baseRadius;
        }

        internal float EffectiveRadius { get; private set; }
        internal bool Expanded { get { return _expanded; } }
        internal float DwellSeconds { get { return _dwellSeconds; } }

        internal void Tick(float ageSeconds, float distance, float horizontalDistance, float dt)
        {
            if (dt <= 0f) return;
            if (ageSeconds < LootPickupRules.SettleSeconds)
            {
                // The drop is still settling: never expand yet, keep the base radius.
                _dwellSeconds = 0f;
                _expanded = false;
                _closestHorizontal = horizontalDistance;
                _outOfCircleSeconds = 0f;
                Shrink(dt);
                return;
            }
            if (horizontalDistance > LootPickupRules.DwellRadiusPx)
            {
                // Horizontal exit is a real leave: reset the dwell and shrink fast.
                _dwellSeconds = 0f;
                _expanded = false;
                _closestHorizontal = horizontalDistance;
                _outOfCircleSeconds = 0f;
                Shrink(dt);
                return;
            }
            if (!(distance <= LootPickupRules.DwellRadiusPx))
            {
                // Radial exit without a horizontal exit can be an in-place jump. Keep the dwell
                // timer/radius frozen for a short grace period; only a sustained exit resets.
                _outOfCircleSeconds += dt;
                if (_outOfCircleSeconds >= LootPickupRules.OutOfCircleGraceSeconds)
                {
                    _dwellSeconds = 0f;
                    _expanded = false;
                    _closestHorizontal = horizontalDistance;
                    _outOfCircleSeconds = 0f;
                    Shrink(dt);
                }
                return;
            }
            _outOfCircleSeconds = 0f;
            if (float.IsInfinity(_closestHorizontal)) _closestHorizontal = horizontalDistance;
            if (horizontalDistance < _closestHorizontal) _closestHorizontal = horizontalDistance;
            if (horizontalDistance > _closestHorizontal + LootPickupRules.LeaveSlackPx)
            {
                // Moving away horizontally beyond the tolerance band. Sliding the baseline keeps
                // continuous away movement from re-triggering dwell, while stopping can resume.
                _dwellSeconds = 0f;
                _expanded = false;
                _closestHorizontal = horizontalDistance - LootPickupRules.LeaveSlackPx;
                Shrink(dt);
                return;
            }
            if (!_expanded)
            {
                _dwellSeconds += dt;
                if (_dwellSeconds >= LootPickupRules.DwellSeconds) _expanded = true;
            }
            if (_expanded)
            {
                EffectiveRadius = Mathf.Min(_maxRadius,
                    EffectiveRadius + LootPickupRules.ExpandPxPerSecond * dt);
            }
        }

        private void Shrink(float dt)
        {
            EffectiveRadius = Mathf.Max(_baseRadius,
                EffectiveRadius - LootPickupRules.ShrinkPxPerSecond * dt);
        }
    }
}
