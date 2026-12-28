using UnityEngine;

namespace AIGame2.RWProto
{
    /// <summary>
    /// release: pure health / pip arithmetic shared by the runtime and the config self-test.
    /// Vanilla and the earlier HUD used CeilToInt, so 66.7 HP counted as a third full pip and a
    /// tiny positive remainder counted as a pip. Pips are now the number of complete segments
    /// above the current boundary: 100 -> 3, 66.667 -> 2, 33.333 -> 1, 0 -> 0.
    /// </summary>
    internal struct LethalResolution
    {
        internal bool Absorbed;
        internal bool Died;
        internal bool Buffered;
        internal float Health;
        internal int Pips;
    }

    internal static class HealthMath
    {
        internal const float Epsilon = 0.0001f;

        internal static int PipsFromHealth(float health, float maxHealth, int segments)
        {
            segments = Mathf.Max(1, segments);
            if (health <= 0f || maxHealth <= 0f) return 0;
            float perSegment = maxHealth / segments;
            if (perSegment <= Epsilon) return 0;
            if (health >= maxHealth - Epsilon) return segments;
            int pips = Mathf.FloorToInt((health + Epsilon) / perSegment);
            return Mathf.Clamp(pips, 0, segments);
        }

        internal static float HealthAfterPipLoss(float health, float maxHealth, int segments)
        {
            int pips = PipsFromHealth(health, maxHealth, segments);
            if (pips <= 0) return 0f;
            float perSegment = maxHealth / Mathf.Max(1, segments);
            return Mathf.Max(0f, (pips - 1) * perSegment);
        }

        /// <summary>
        /// Pure model of one lethal call. Invulnerability absorbs the call without spending a pip;
        /// a blacklisted call or a call with fewer than minPipsToBuffer pips resolves as death; a
        /// pip above that floor is buffered and lands exactly on the next segment boundary.
        /// </summary>
        internal static LethalResolution ResolveLethalHit(float health, float maxHealth, int segments,
            bool invulnerable, bool uninterceptable, int minPipsToBuffer = 2)
        {
            LethalResolution result = new LethalResolution();
            result.Health = health;
            int pips = PipsFromHealth(health, maxHealth, segments);
            result.Pips = pips;
            if (health <= 0f || pips <= 0)
            {
                result.Died = true;
                return result;
            }
            if (invulnerable && !uninterceptable)
            {
                result.Absorbed = true;
                return result;
            }
            if (uninterceptable || pips < Mathf.Max(1, minPipsToBuffer))
            {
                result.Died = true;
                return result;
            }
            float next = HealthAfterPipLoss(health, maxHealth, segments);
            result.Health = next;
            result.Pips = PipsFromHealth(next, maxHealth, segments);
            result.Buffered = true;
            return result;
        }
    }
}
