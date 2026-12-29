using System;
using UnityEngine;

namespace AIGame2.RWProto
{
    /// <summary>
    /// release: pure decision helpers shared by the health-buffer paths and the self-test.
    /// A Miros Vulture's Vulture.Stun override calls LoseAllGrasps() (Vulture.cs:1654-1662),
    /// so a buffered grasp is only reported as released when the buffer releases the grasp
    /// BEFORE stunning the attacker. The runtime follows that order; these helpers keep the
    /// tick and push thresholds deterministic and testable without a running game.
    /// </summary>
    internal static class VultureBufferRules
    {
        internal static bool IsVultureTypeName(string typeName)
        {
            if (string.IsNullOrEmpty(typeName)) return false;
            return string.Equals(typeName, "Vulture", StringComparison.Ordinal)
                || string.Equals(typeName, "MirosVulture", StringComparison.Ordinal);
        }

        /// <summary>
        /// Extra stun ticks for a vulture escape. The configured vulture floor (60 ticks by
        /// default) is at least as long as the 1.25s invulnerability window at 40 Hz, so the
        /// bird cannot re-bite the instant invulnerability ends.
        /// </summary>
        internal static int StunTicks(bool vulture, int universalTicks, int vultureTicks)
        {
            int baseTicks = Mathf.Max(0, universalTicks);
            if (!vulture) return baseTicks;
            return Mathf.Max(baseTicks, Mathf.Max(0, vultureTicks));
        }

        internal static float Push(bool vulture, float push, float vulturePush)
        {
            float normal = Mathf.Max(0f, push);
            if (!vulture) return normal;
            return Mathf.Max(normal, Mathf.Max(0f, vulturePush));
        }

        internal static float PushUp(bool vulture, float pushUp, float vulturePushUp)
        {
            float normal = Mathf.Max(0f, pushUp);
            if (!vulture) return normal;
            return Mathf.Max(normal, Mathf.Max(0f, vulturePushUp));
        }
    }

    internal static class HealEscapeRules
    {
        /// <summary>
        /// A medkit press must be usable while grabbed or stunned. The old TickPlayer returned
        /// on !Consious and cleared HealPressLatched, swallowing the press entirely.
        /// </summary>
        internal static bool CanUseMedkit(bool dead, bool healthEnabled, bool hasMedkit, bool needsHeal)
        {
            return !dead && healthEnabled && hasMedkit && needsHeal;
        }

        /// <summary>
        /// Healing while held or stunned also forces every grasp loose, grants the short
        /// invulnerability window and pushes the player away.
        /// </summary>
        internal static bool ShouldBreakFree(bool grabbed, bool stunned)
        {
            return grabbed || stunned;
        }
    }
}
