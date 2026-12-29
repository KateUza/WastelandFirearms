namespace AIGame2.RWProto
{
    /// <summary>
    /// release: pure rule behind the SU_A43 "super jump only" tutorial air wall fix.
    ///
    /// Evidence (read-only decompile, the decompiled RoomSpecificScript.cs):
    ///   * line 342-397: RoomSpecificScript.SU_A43SuperJumpOnly.Update grants 40 frames of
    ///     passage (allowPassage = 40) only when player.superLaunchJump &gt;= 20; otherwise it
    ///     pushes every body chunk back to the left (lines 389-393).
    ///   * line 472-477: the object is added to the SU_A43 room.
    /// With disableCrouchChargeJump=true the mod clears superLaunchJump every tick, so the
    /// charge never reaches 20 and the vanilla air wall would soft-lock the opening room.
    /// The hook keeps allowPassage at 40 while the mod's movement feature is enabled.
    /// </summary>
    internal static class SuperJumpWallRules
    {
        /// <summary>Vanilla SU_A43SuperJumpOnly allowance, frames (RoomSpecificScript.cs:377).</summary>
        internal const int AllowPassageFrames = 40;

        /// <summary>
        /// Returns the allowPassage value the SU_A43 script should start its tick with.
        /// Movement disabled leaves the vanilla value untouched so the patch is opt-out.
        /// </summary>
        internal static int ResolveAllowPassage(bool movementEnabled, int currentAllowPassage)
        {
            return movementEnabled ? AllowPassageFrames : currentAllowPassage;
        }
    }
}
