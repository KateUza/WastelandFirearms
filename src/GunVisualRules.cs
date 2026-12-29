namespace AIGame2.RWProto
{
    /// <summary>
    /// release: pure gun-visual lifecycle decisions.
    ///
    ///  - Player.cs:8809-8813 reuses BodyModeIndex.CorridorClimb for zero-G narrowSpace tiles
    ///    (the OE_TREETOP canopy branches), so hideInTunnels must not treat that as a pipe.
    ///  - AboveCloudsView / RoofTopView / PinkSky background elements are added to RoomCamera's
    ///    "Water" FContainer (index 9, BackgroundScene.cs:53-64), which draws above the
    ///    "Foreground" layer (5). The gun therefore moves to "GrabShaders" (10) in those rooms.
    ///  - Region warps may unload/reload atlases; EnsureAssets verifies the body element still
    ///    exists before trusting an initialized root.
    /// </summary>
    internal static class GunVisualRules
    {
        internal const string DefaultLayer = "Foreground";
        internal const string SkyBackgroundLayer = "GrabShaders";

        internal static bool ShouldHideInTunnel(bool hideInTunnels, bool enteringShortcut,
            bool climbingIntoShortcut, bool corridorClimb, float effectiveRoomGravity)
        {
            if (!hideInTunnels) return false;
            if (enteringShortcut || climbingIntoShortcut) return true;
            // Zero-G narrowSpace also reports CorridorClimb; only real-gravity corridors are
            // actual pipes. Climbing zero-G branches must keep the gun visible.
            return corridorClimb && effectiveRoomGravity > 0.1f;
        }

        internal static string ResolveLayer(bool hasSkyBackgroundScene)
        {
            return hasSkyBackgroundScene ? SkyBackgroundLayer : DefaultLayer;
        }

        internal static bool AtlasStillReady(bool initialized, bool rootPresent,
            bool signatureMatches, bool bodyElementExists)
        {
            return initialized && rootPresent && signatureMatches && bodyElementExists;
        }
    }
}
