using System;
using System.Runtime.CompilerServices;
using UnityEngine;

namespace AIGame2.RWProto
{
    /// <summary>
    /// release per-player combat runtime: melee cooldown/press latch and the shock / ambush
    /// protection windows. Stored per Player instance in a ConditionalWeakTable so a future
    /// Rain Meadow multiplayer session does not share single-player globals. Old weapon/HUD
    /// storage (WeaponSystem.Arsenals etc.) is intentionally left untouched.
    /// </summary>
    internal sealed class PlayerCombatRuntime
    {
        internal bool MeleePressLatched;
        internal float NextMeleeTime;
        internal float MeleeLogTime;
        // Frames (unscaled time) during which an electric shock is ignored after the player
        // buffered one (centipede shock buffer).
        internal float ShockWardUntil;
        // Frames (unscaled time) during which a DropBug ambush hold is auto-released after the
        // player buffered/escaped one.
        internal float BiteWardUntil;
        internal int ShockContextDepth;
        // release: Player.PyroDeath brackets its vanilla call so On.Player.Die can label the
        // resulting death as pyro_death instead of a generic unknown death.
        internal int PyroDeathContextDepth;
        // release: rate limit for [health] event=invuln_absorb so a multi-hit explosion does not
        // flood the log while the 1.25s invulnerability window absorbs every lethal call.
        internal float LastInvulnAbsorbLogTime = -999f;
        internal float ArmorLogTime;
        // release: per-player Leech regrab ward (armed by a successful melee clear) and the
        // rate-limit timestamp for the [melee] event=leech_clear log.
        internal float LeechWardUntil;
        internal float LeechLogTime;
        // release: per-player anti-den-drag bookkeeping. The same hostile grabber must hold the
        // player continuously for antiDenDragHoldSeconds before the escape triggers.
        internal Creature AntiDenGrabber;
        internal float AntiDenHoldStart;
        // release: most recent creature whose Creature.Violence hit this player, used by the
        // universal lethal buffer to stun the attacker even if it is not currently grasping.
        internal Creature LastAttacker;
        // release: per-player King Vulture tusk re-impale protection window. While now <
        // KingTuskWardUntil every tusk that impales this player is force-detached (the vulture
        // is stunned), mirroring the Leech/Bite wards. Unscaled time, like the other wards.
        internal float KingTuskWardUntil;
        // release: rate-limit timestamp for [antiHazard] event=king_tusk_release logs.
        internal float KingTuskLogTime = -999f;
        // release: per-player Vulture re-grab ward armed by the lethal buffer and by healing
        // while held. While now < VultureWardUntil any Vulture grasp on the player is released
        // and the vulture is stunned again (the Miros Vulture bite loop otherwise refreshes the
        // player's stun forever).
        internal float VultureWardUntil;
    }

    internal static class PlayerCombat
    {
        private static readonly ConditionalWeakTable<Player, PlayerCombatRuntime> States =
            new ConditionalWeakTable<Player, PlayerCombatRuntime>();

        internal static PlayerCombatRuntime GetOrCreate(Player player)
        {
            if (player == null) return null;
            return States.GetValue(player, key => new PlayerCombatRuntime());
        }

        internal static bool TryGet(Player player, out PlayerCombatRuntime state)
        {
            state = null;
            if (player == null) return false;
            return States.TryGetValue(player, out state);
        }

        internal static void ArmShockWard(Player player, float seconds)
        {
            PlayerCombatRuntime state = GetOrCreate(player);
            if (state == null) return;
            float until = Time.unscaledTime + Mathf.Max(0f, seconds);
            if (until > state.ShockWardUntil) state.ShockWardUntil = until;
        }

        internal static void ArmBiteWard(Player player, float seconds)
        {
            PlayerCombatRuntime state = GetOrCreate(player);
            if (state == null) return;
            float until = Time.unscaledTime + Mathf.Max(0f, seconds);
            if (until > state.BiteWardUntil) state.BiteWardUntil = until;
        }

        internal static bool IsShockWarded(Player player)
        {
            PlayerCombatRuntime state;
            return TryGet(player, out state) && state != null && Time.unscaledTime < state.ShockWardUntil;
        }

        internal static bool IsBiteWarded(Player player)
        {
            PlayerCombatRuntime state;
            return TryGet(player, out state) && state != null && Time.unscaledTime < state.BiteWardUntil;
        }

        internal static void ArmLeechWard(Player player, float seconds)
        {
            PlayerCombatRuntime state = GetOrCreate(player);
            if (state == null) return;
            float until = Time.time + Mathf.Max(0f, seconds);
            if (until > state.LeechWardUntil) state.LeechWardUntil = until;
        }

        internal static bool IsLeechWarded(Player player)
        {
            PlayerCombatRuntime state;
            return TryGet(player, out state) && state != null && Time.time < state.LeechWardUntil;
        }

        /// <summary>
        /// release: arm the per-player King Vulture tusk re-impale protection window. The window
        /// lives in PlayerCombatRuntime (ConditionalWeakTable), never in a global static field.
        /// </summary>
        internal static void ArmKingTuskWard(Player player, float seconds)
        {
            PlayerCombatRuntime state = GetOrCreate(player);
            if (state == null) return;
            float until = Time.unscaledTime + Mathf.Max(0f, seconds);
            if (until > state.KingTuskWardUntil) state.KingTuskWardUntil = until;
        }

        internal static bool IsKingTuskWarded(Player player)
        {
            PlayerCombatRuntime state;
            return TryGet(player, out state) && state != null && Time.unscaledTime < state.KingTuskWardUntil;
        }

        /// <summary>
        /// release: arm the per-player Vulture re-grab ward. The ward lives in the per-Player
        /// runtime (ConditionalWeakTable), never in a global static field.
        /// </summary>
        internal static void ArmVultureWard(Player player, float seconds)
        {
            PlayerCombatRuntime state = GetOrCreate(player);
            if (state == null) return;
            float until = Time.unscaledTime + Mathf.Max(0f, seconds);
            if (until > state.VultureWardUntil) state.VultureWardUntil = until;
        }

        internal static bool IsVultureWarded(Player player)
        {
            PlayerCombatRuntime state;
            return TryGet(player, out state) && state != null && Time.unscaledTime < state.VultureWardUntil;
        }

        internal static void SetLastAttacker(Player player, Creature creature)
        {
            PlayerCombatRuntime state = GetOrCreate(player);
            if (state == null) return;
            state.LastAttacker = creature;
        }

        internal static void ResetForSession()
        {
            // ConditionalWeakTable has no Clear() on net48; entries are keyed weakly by Player
            // and disappear with their owners. Nothing global needs to be cleared here.
        }
    }

    /// <summary>
    /// release pure release predicate for King Vulture tusks. Kept free of game types so the
    /// config/logic self-test can prove the dead/stunned/ward rules without a running game.
    /// The runtime feeds it the live vulture.dead / slatedForDeletetion / stun and the
    /// per-player ward window.
    /// </summary>
    internal static class KingTuskGuard
    {
        internal static bool WardActive(float wardUntil, float now)
        {
            return now < wardUntil;
        }

        /// <summary>
        /// A tusk impaling the player must be forced loose when the player is inside the
        /// re-impale ward OR the owning vulture is dead / slated for deletion / stunned.
        /// A living, conscious vulture outside the ward keeps its vanilla hold.
        /// </summary>
        internal static bool ForceRelease(bool impaled, bool vultureDead, bool vultureSlatedForDeletion,
            float vultureStun, bool warded)
        {
            if (!impaled) return false;
            return warded || vultureDead || vultureSlatedForDeletion || vultureStun > 0f;
        }

        /// <summary>
        /// Reason token for the king_tusk_release log. Dead/slated vultures use dead_vulture;
        /// any other forced release (stunned vulture, ward auto-release, or a living vulture
        /// that the release itself stuns) uses stunned_vulture.
        /// </summary>
        internal static string ReleaseReason(bool vultureDead, bool vultureSlatedForDeletion,
            float vultureStun, bool warded)
        {
            if (vultureDead || vultureSlatedForDeletion) return "dead_vulture";
            if (vultureStun > 0f || warded) return "stunned_vulture";
            return null;
        }
    }

    /// <summary>
    /// release per-Creature armor bookkeeping (vulture mask accumulated head damage, centipede
    /// per-segment shell durability). Keyed weakly by the creature instance.
    /// </summary>
    internal sealed class CreatureArmorState
    {
        internal float VultureMaskDamage;
        internal float[] ShellDurability;
    }

    internal static class CreatureArmor
    {
        private static readonly ConditionalWeakTable<Creature, CreatureArmorState> States =
            new ConditionalWeakTable<Creature, CreatureArmorState>();

        internal static CreatureArmorState GetOrCreate(Creature creature)
        {
            if (creature == null) return null;
            return States.GetValue(creature, key => new CreatureArmorState());
        }

        internal static bool TryGet(Creature creature, out CreatureArmorState state)
        {
            state = null;
            if (creature == null) return false;
            return States.TryGetValue(creature, out state);
        }
    }
}
