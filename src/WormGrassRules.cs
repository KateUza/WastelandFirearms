using UnityEngine;

namespace AIGame2.RWProto
{
    /// <summary>
    /// release: timestamp-driven WormGrass animation progress. The old per-tick accumulator
    /// multiplied the retract duration on every camera re-entry because vanilla WormGrass.Worm
    /// Reset() snaps a cosmetic worm upright when it returns to view (WormGrass.cs:158-163).
    /// Progress is now derived from the suppression start / restore start timestamps, so a
    /// worm that has already been pressed for longer than retractSeconds snaps straight to the
    /// flattened height on its first post-camera Update instead of replaying the animation.
    /// </summary>
    internal static class WormGrassMotionRules
    {
        internal static float Progress(bool retracting, float now, float startTime, float until,
            float retractSeconds, float restoreSeconds)
        {
            float span = retracting
                ? Mathf.Max(0.01f, retractSeconds)
                : Mathf.Max(0.01f, restoreSeconds);
            float elapsed = retracting ? now - startTime : now - until;
            return Mathf.Clamp01(elapsed / span);
        }
    }

    /// <summary>
    /// release: pure rules for the WormGrass.Worm.Reset post hook. Vanilla Reset rebuilds the
    /// worm upright whenever a culled cosmetic worm returns to view (WormGrass.cs:88-118, called
    /// at :162 and :1017). Once the suppression retract animation has finished, the first frame
    /// after the camera switch must already show the flattened body, so the post hook overwrites
    /// pos/lastPos and every segment with the flat target instead of waiting for the next Update.
    /// </summary>
    internal static class WormGrassResetRules
    {
        internal static bool ShouldSnapFlattened(bool suppressed, float now, float startTime,
            float retractSeconds)
        {
            if (!suppressed) return false;
            return now - startTime >= Mathf.Max(0.01f, retractSeconds);
        }

        /// <summary>Deterministic flattened snake shape used by both Reset sync and the animation.</summary>
        internal static Vector2 SegmentPosition(int index, int count, Vector2 tip, Vector2 belowGround)
        {
            if (count <= 1 || index <= 0) return tip;
            if (index >= count - 1) return belowGround;
            return Vector2.Lerp(tip, belowGround, (float)index / (float)(count - 1));
        }
    }
}
