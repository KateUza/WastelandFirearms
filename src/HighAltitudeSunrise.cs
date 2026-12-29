using System;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.Reflection;
using System.Runtime.CompilerServices;
using UnityEngine;

namespace AIGame2.RWProto
{
    /// <summary>
    /// release / release / release high-altitude sunrise cycle.
    ///
    /// Reverse-engineered vanilla behaviour (the reverse-engineering notes):
    ///  - A room is "high altitude" when its updateList mounts AboveCloudsView or RoofTopView.
    ///    Both are BackgroundScene subclasses whose night/dusk/day plates are
    ///    Simple2DBackgroundIllustration elements at depth float.MaxValue.
    ///  - AboveCloudsView / RoofTopView Update only run the day-night code when
    ///    camera.effect_dayNight > 0 and rainCycle.timer >= cycleLength. The automatic trigger
    ///    uses dayNightCounter >= 2640 (1320 * 2), where the night sky plates are fully night.
    ///    RoomCamera's foreground palette is fully night from 1320 * 1.92 = 2534.4.
    ///  - The cloud shaders read `_PalTex(0,7)` (Sky), `_PalTex(1,7)` (Fog) and the global
    ///    `_AboveCloudsAtmosphereColor`; the cloud sprites' rgba is a parameter pack, NOT a
    ///    tint, so this module never touches CloseCloud/DistantCloud sprite.color.
    ///  - LevelColor builds its 2D depth shadows from the global `_lightDirAndPixelSize`, whose
    ///    xy is room.lightAngle and whose zw is the pixel-size factor. Vanilla only sets it on
    ///    room/camera change. This module smoothly rotates/shortens it during the sunrise.
    ///
    /// release rendering model:
    ///  - No painted sky gradients and no cloud highlight/shadow bars. The night -> dusk -> day
    ///    backdrop is the vanilla plate cross-fade (nightSky stays at its original alpha and the
    ///    baked moon is untouched); only daySky/duskSky alpha are driven.
    ///  - One runtime-generated 256x144 smooth sunrise scatter texture, one compact 128x128
    ///    circular soft sun texture and one 128x64 soft zenith diffuse texture (Bilinear + Clamp,
    ///    tiny dither) are cached globally. They are drawn with the vanilla `BackgroundAdditive` shader
    ///    (Blend SrcAlpha One + BackgroundClipVanilla) in a single injected element placed between
    ///    the sky plates and every distant building/cloud, so buildings and clouds read as
    ///    backlit silhouettes.
    ///  - release reorders the show into four arcs: cold dawn (0.00 -> 0.22), sunrise (0.20 ->
    ///    0.55), zenith noon (0.55 -> 0.78) and cooldown (0.78 -> 1.00). The sum of the plate
    ///    cross-fade and additive envelopes rises monotonically through 0.00 -> 0.65, the sun
    ///    emerges at 0.20, and the foreground stays locked in cold night until 0.30.
    ///  - All additive intensity and all custom view/palette colours fade to zero over the final
    ///    0.78 -> 1.0 cooldown; the final frame is exactly vanilla daytime.
    ///  - One RoomBinding per Room instance (not per view). LC_01A mounts AboveCloudsView and
    ///    RoofTopView at once: both views receive the sky cross-fade and global colours, but only
    ///    the topmost view receives the single additive scatter/sun/zenith set.
    /// </summary>
    internal static class HighAltitudeSunrise
    {
        // Vanilla dayNightCounter thresholds (AboveCloudsView/RoofTopView/RoomCamera decompile).
        internal const int NightCounterThreshold = 2640; // 1320 * 2 = sky plates fully night
        internal const int PaletteNightCounterThreshold = 2535; // ceil(1320 * 1.92) = full night palette

        private const float PreviewNightHoldFraction = 0.10f;

        // Four-stage visual progress arc (release).
        private const float StageDawnEnd = 0.22f;
        private const float StageSunriseEnd = 0.55f;
        private const float StageZenithEnd = 0.78f;

        // Logging phase boundaries follow the same four stages.
        private const float PhaseDawnEnd = StageDawnEnd;
        private const float PhaseSunriseEnd = StageSunriseEnd;
        private const float PhaseZenithEnd = StageZenithEnd;

        // Foreground palette: locked cold night until 0.30, a low-weight dusk graze peaking at
        // 0.38, then the room's own day palette arrives over 0.40 -> 0.62.
        private const float PaletteNightEnd = 0.30f;
        private const float PaletteDuskPeakAt = 0.38f;
        private const float PaletteDayStart = 0.40f;
        private const float PaletteDayEnd = 0.62f;
        private const float ForegroundDuskPeak = 0.28f;

        // Sun disc: emerges at 0.20, fully visible by 0.25, crosses the top edge over 0.62 -> 0.75.
        private const float SunRiseStart = 0.20f;
        private const float SunRiseFull = 0.25f;

        // Dynamic LevelColor shadow: noon lock starts at 0.62 and the native angle is back at 1.0.
        private const float NoonLockStart = 0.62f;
        private const float NoonLockEnd = 0.72f;

        // Runtime texture sizes / layout (texture-space, sun on the LEFT; mirrored for sun right).
        // release: scatter/zenith are now high resolution so the large additive glow fields stop
        // showing 8-bit concentric arcs during the slow 180s sunrise.
        private const int ScatterWidth = 683;
        private const int ScatterHeight = 384;
        private const int SunWidth = 128;
        private const int SunHeight = 128;
        private const int ZenithWidth = 342;
        private const int ZenithHeight = 192;
        private const float ScatterSunU = 0.24f;
        private const float ScatterSunV = 0.30f;

        // release: a light peak trim on the two large, low-alpha additive fields, plus an earlier
        // cross-fade into the native high-resolution daySky plate. Together with the 4x4 Bayer
        // dither these remove the visible upper-screen concentric banding.
        private const float ScatterPeakScale = 0.82f;
        private const float ZenithPeakScale = 0.85f;
        private const float DayAlphaStart = 0.16f;
        private const float DayAlphaEnd = 0.52f;

        // release: an automatic sunrise paused in an indoor/non-high-altitude room is kept alive for
        // this many seconds so walking through a short interior stretch resumes seamlessly.
        private const float CrossRoomPauseTimeoutSeconds = 20f;

        // ------------------------------------------------------------------ state

        private sealed class RoomBinding
        {
            internal Room Room;
            internal BackgroundScene Scene; // topmost high-altitude view (owns the additive pair)
            internal SkyElement Sky;
            internal bool MoonOnRight;
            internal bool Injected;
            // release: the room's own daylight colour baseline. DayAtmosphere is the value the view
            // exposes before its night override (captured live when the room is in daylight, with
            // the vanilla per-view default as fallback). DaySky/DayFog are the native day palette's
            // (0,7) sky and (1,7) fog rows, so the sunrise tail converges to the region's real
            // daylight instead of the hard-coded cold blue.
            internal Color DayAtmosphere = DefaultDayAtmosphere;
            internal Color DaySky = Rgb(12, 14, 22);
            internal Color DayFog = Rgb(12, 14, 22);
            internal bool HasDayPalette;
            // release: RoomCamera.UpdateDayNightPalette zeroes SkyAndLightBloom.amount during the
            // dusk transition once AboveCloudsView and SkyAndLightBloom are both mounted
            // (RoomCamera.cs:2984-2987) and never writes it back. Record the room's original
            // non-zero amount here so the daytime restore can put it back (LC_01A class rooms).
            internal bool HasSkyBloom;
            internal float SkyBloomAmount;
            internal readonly List<BackgroundScene> Views = new List<BackgroundScene>();
        }

        private sealed class ViewSnapshot
        {
            internal BackgroundScene Scene;
            internal Color Atmosphere;
            internal float DayAlpha;
            internal float DuskAlpha;
            internal float NightAlpha;
            internal float SpireLightsAlpha;
            internal float PebblesIntensity;
        }

        private sealed class SceneSnapshot
        {
            internal readonly List<ViewSnapshot> Views = new List<ViewSnapshot>();
            internal Vector4 AtmosphereGlobal;
            internal Vector4 MultiplyGlobal;
            internal Vector4 LightDir;
            internal int PaletteA;
            internal int PaletteB;
            internal float PaletteBlend;
            // release: pre-preview SkyAndLightBloom amount. Preview restore puts the exact
            // pre-preview value back (the binding original when the preview began in daylight,
            // vanilla's 0 when it began at night), so a preview abort can never leak bloom into
            // a night scene.
            internal bool HasSkyBloom;
            internal float SkyBloomAmount;
        }

        private sealed class Session
        {
            internal RoomCamera Camera;
            internal Room Room;
            internal RoomBinding Binding;
            internal bool Preview;
            // release: automatic sessions are bound to a (game, character, cycleNumber) key and may
            // pause in an indoor room / rebind to the next high-altitude room without losing
            // progress. Preview sessions stay strictly bound to their starting room.
            internal bool Paused;
            internal float PausedSeconds;
            internal int LastTickFrame = -1;
            internal RainWorldGame Game;
            internal SlugcatStats.Name Character;
            internal int CycleNumber = -1;
            internal float Duration;
            internal float Elapsed;
            internal float HoldFraction;
            internal float PaletteStrength;
            internal float NightStrength;
            internal float Progress;
            internal int Phase;
            internal SceneSnapshot Snapshot;
            internal Vector4 LightNative;
            // release: one-shot diagnostic probe (stage=pre) for the automatic sunrise end seam.
            internal bool CommitProbePreLogged;

            internal string ModeName
            {
                get { return Preview ? "preview" : "auto"; }
            }
        }

        private static bool _installed;
        private static Session _session;
        private static float _visualProgress;
        private static bool _visualDriving;

        // release: read-only commit diagnosis. After CommitAuto completes, the next tick of the same
        // camera logs stage=post so the pre (progress >= 0.995) and post frames can be compared.
        private static bool _commitProbePostPending;
        private static RoomCamera _commitProbePostCamera;

        private static ConditionalWeakTable<Room, RoomBinding> _roomBindings =
            new ConditionalWeakTable<Room, RoomBinding>();

        // Moon detection is per view plate; cache nothing beyond the binding.

        // release night-survival accumulation, keyed by (game, character, cycleNumber). The pure
        // accumulator is shared with the self-test; it pauses in indoor rooms and only clears on
        // death, hibernation/new cycle, game shutdown, daylight restoration or sunrise completion.
        private static NightWaitState _nightWait;
        private static RainWorldGame _countGame;
        private static SlugcatStats.Name _countCharacter;
        private static int _countCycleNumber = -1;
        private static bool _nightBeginLogged;

        // "Eternal night broken" marker for the legacy resetRainCycleOnComplete=false path only:
        // after a completed automatic sunrise the world stays day for the rest of the cycle,
        // including across region changes (which recreate RainCycle but copy dayNightCounter/timer).
        // release: the default reset path clears this marker instead of setting it.
        private static bool _committedDay;
        private static RainWorldGame _committedGame;
        private static SlugcatStats.Name _committedCharacter;
        private static int _committedCycleNumber;

        // release: per-room/region daylight baselines. ObservedDayAtmosphere remembers a day-state
        // atmosphereColor actually seen for a room (captured before any night override) so a later
        // reload of the same room at night still converges to the real day value. DayPaletteCache
        // holds the raw day half (row 15) of palettes/palette<id>.png. Both are tiny and cleared
        // on game shutdown / uninstall.
        private static readonly Dictionary<string, Color> ObservedDayAtmosphere =
            new Dictionary<string, Color>(StringComparer.Ordinal);
        private static readonly Dictionary<int, Color[]> DayPaletteCache =
            new Dictionary<int, Color[]>();

        // Dynamic LevelColor light direction. One baseline per room/camera; restored on room change,
        // completion, preview exit, feature disable, or plugin uninstall.
        private static Room _lightRoom;
        private static Vector4 _lightNative;
        private static bool _lightApplied;

        // Global texture / atlas cache (created once, never per room, so no texture leaks).
        private static Texture2D _scatterTexture;
        private static Texture2D _sunTexture;
        private static Texture2D _zenithTexture;
        private static FAtlas _scatterAtlas;
        private static FAtlas _sunAtlas;
        private static FAtlas _zenithAtlas;
        private static FAtlasElement _scatterElement;
        private static FAtlasElement _sunElement;
        private static FAtlasElement _zenithElement;

        private static readonly Dictionary<string, float> LogTimes = new Dictionary<string, float>();

        // release: RoomCamera's three palette textures are private fields. RestorePreview must not
        // call ChangeBothPalettes/ApplyFade after an echo transition destroys them (LogOutput
        // L3198-3206: Texture2D.GetPixel -> NRE in RoomCamera.ApplyFade -> AbortSession). Read the
        // fields through cached FieldInfos so the Unity destroyed-object check is explicit.
        private static readonly FieldInfo PaletteTextureField =
            typeof(RoomCamera).GetField("paletteTexture", BindingFlags.Instance | BindingFlags.NonPublic);
        private static readonly FieldInfo FadeTexAField =
            typeof(RoomCamera).GetField("fadeTexA", BindingFlags.Instance | BindingFlags.NonPublic);
        private static readonly FieldInfo FadeTexBField =
            typeof(RoomCamera).GetField("fadeTexB", BindingFlags.Instance | BindingFlags.NonPublic);
        // release: RoomCamera.DarkPalette is a private float property (RoomCamera.cs:388-405); the
        // commit_probe log reads it through this cached PropertyInfo (read-only).
        private static readonly PropertyInfo DarkPaletteProperty =
            typeof(RoomCamera).GetProperty("DarkPalette", BindingFlags.Instance | BindingFlags.NonPublic);

        // ------------------------------------------------------------------ colour keyframes

        // Shared key times: 0, cold-dawn end, foreground release, sunrise end, zenith peak, day.
        private static readonly float[] SceneKeyT = { 0f, 0.22f, 0.30f, 0.55f, 0.78f, 1f };

        private static readonly Color DefaultDayAtmosphere = Rgb(41, 59, 81);
        private static readonly Color WarmSky = Rgb(246, 214, 170);
        private static readonly Color WarmFog = Rgb(214, 190, 158);
        private static readonly Color ZenithWhite = Rgb(255, 244, 224); // #FFF4E0
        private static readonly Color DawnScatterTint = Rgb(255, 196, 132);

        // _AboveCloudsAtmosphereColor (release).
        // Early arc: the old 0.00..0.30 keys held the cloud-gap colour at #0C0E16 / #1E3557, which
        // sat far below the warmed cloud tops and produced the dark horizontal seam bands. Now the
        // night colour starts lifting at 0.12 and never returns to that dead dark during dawn.
        // Late arc: the 0.55 / 0.78 / 1.00 keys are derived from the current room's captured
        // daylight atmosphereColor instead of a hard-coded cold blue, so the sunrise tail has no
        // colour-temperature reversal and lands exactly on the native day value.
        private static readonly Color NightAtmosphere = Rgb(12, 14, 22);
        private static readonly Color DawnAtmosphereLift = Rgb(28, 33, 44);
        private static readonly Color DawnAtmosphereLow = Rgb(58, 64, 78);
        private static readonly Color DawnAtmosphereMid = Rgb(76, 84, 98);

        // _MultiplyColor: deep cold night (held until 0.30) -> soft warm gold -> warm white #FFF4E0
        // -> vanilla white at 1.0.
        private static readonly Color[] MultiplyKeys =
        {
            Rgb(20, 36, 54), Rgb(20, 36, 54), Rgb(20, 36, 54),
            Rgb(216, 200, 178), Rgb(255, 244, 224), Rgb(255, 255, 255)
        };

        private static Color Rgb(int r, int g, int b)
        {
            return new Color(r / 255f, g / 255f, b / 255f, 1f);
        }

        private static Color Eval(Color[] keys, float progress)
        {
            float t = Mathf.Clamp01(progress);
            for (int i = 1; i < SceneKeyT.Length; i++)
            {
                if (t <= SceneKeyT[i])
                {
                    float u = Mathf.InverseLerp(SceneKeyT[i - 1], SceneKeyT[i], t);
                    return Color.Lerp(keys[i - 1], keys[i], Mathf.SmoothStep(0f, 1f, u));
                }
            }
            return keys[keys.Length - 1];
        }

        private static float Smooth01(float a, float b, float x)
        {
            return Mathf.SmoothStep(0f, 1f, Mathf.InverseLerp(a, b, x));
        }

        // The vanilla night-only extras (spire lights / Pebbles lightning) leave as the sun clears
        // the sky and are fully off before the final frame.
        private static float NightExtrasFade(float progress)
        {
            return Smooth01(0.62f, 0.85f, progress);
        }

        // Native nightSky -> duskSky -> daySky plate cross-fade (nightSky alpha is never touched).
        // duskSky is capped by duskSkyPeakAlpha and returns to zero before daySky reaches 1.0, so
        // the full bright-pink dusk plate can never darken the rising day sky.
        private static float DuskAlpha(SunriseConfig cfg, float progress)
        {
            float peak = cfg != null ? Mathf.Clamp01(cfg.DuskSkyPeakAlpha) : 0.30f;
            return peak
                * Smooth01(0.04f, 0.22f, progress)
                * (1f - Smooth01(0.26f, 0.52f, progress));
        }

        private static float DayAlpha(float progress)
        {
            // release: start the native 1366x768 daySky plate slightly earlier (0.16 instead of
            // 0.25); its real resolution replaces the procedural glow's gradient sooner.
            return Smooth01(DayAlphaStart, DayAlphaEnd, progress);
        }

        // Sun-side scatter envelope: rises monotonically from cold dawn (0.55 at 0.20) to the
        // zenith peak at 0.78, then decays to exactly zero at 1.0. release trims the peak a little
        // so the large low-alpha additive field cannot bake visible 8-bit arcs into the sky.
        private static float ScatterAlpha(float progress)
        {
            float rise = Smooth01(0f, SunRiseStart, progress)
                * Mathf.Lerp(0.55f, 1f, Smooth01(SunRiseStart, StageZenithEnd, progress));
            return rise * (1f - Smooth01(StageZenithEnd, 1f, progress)) * ScatterPeakScale;
        }

        // Sun disc: hidden until 0.20, ramps to full brightness by 0.55, exits the top edge over
        // 0.62 -> 0.75 and is exactly zero from 0.75 onward.
        private static float SunAlpha(float progress)
        {
            float rise = Smooth01(SunRiseStart, SunRiseFull, progress)
                * Mathf.Lerp(0.80f, 1f, Smooth01(SunRiseFull, StageSunriseEnd, progress));
            return rise * (1f - Smooth01(NoonLockStart, 0.75f, progress));
        }

        // Warm-white top-of-sky diffuse glow, driven by zenithGlowStrength and fading to zero at 1.0.
        private static float ZenithGlowAlpha(SunriseConfig cfg, float progress)
        {
            float strength = cfg != null ? Mathf.Clamp(cfg.ZenithGlowStrength, 0f, 1.5f) : 0.55f;
            return strength * ZenithPeakScale
                * Smooth01(StageSunriseEnd, StageZenithEnd, progress)
                * (1f - Smooth01(StageZenithEnd, 1f, progress));
        }

        // (0,7) sky / (1,7) fog override amount. release: the early 0.00..0.35 ramp is slowed (later
        // start, lower floor) so the cloud top does not jump to warm white while the gaps are still
        // dark; the zenith white still arrives at 0.78 and hands back to the day palette at 1.0.
        private static float CloudWarmth(float progress)
        {
            float rise = Smooth01(0.04f, 0.34f, progress)
                * Mathf.Lerp(0.18f, 1f, Smooth01(0.34f, StageZenithEnd, progress));
            return rise * (1f - Smooth01(StageZenithEnd, 1f, progress));
        }

        private static Color CloudWarmthTarget(float progress)
        {
            return Color.Lerp(WarmSky, ZenithWhite, Smooth01(StageSunriseEnd, StageZenithEnd, progress));
        }

        private static Color CloudFogTarget(float progress)
        {
            return Color.Lerp(WarmFog, ZenithWhite, Smooth01(StageSunriseEnd, StageZenithEnd, progress));
        }

        private static Color DayAtmosphereMix(Color day, float whiteMix)
        {
            Color c = Color.Lerp(day, Color.white, Mathf.Clamp01(whiteMix));
            c.a = day.a;
            return c;
        }

        // release adaptive _AboveCloudsAtmosphereColor. 0.00..0.30 is the lifted dawn arc; the
        // 0.55/0.78 keys and the 1.0 endpoint are all derived from this room's own day colour.
        private static Color EvalAtmosphere(float progress, Color day)
        {
            float t = Mathf.Clamp01(progress);
            Color brightLow = DayAtmosphereMix(day, 0.30f);
            Color brightHigh = DayAtmosphereMix(day, 0.60f);
            if (t <= 0.12f) return Color.Lerp(NightAtmosphere, DawnAtmosphereLift, Smooth01(0f, 0.12f, t));
            if (t <= 0.22f) return Color.Lerp(DawnAtmosphereLift, DawnAtmosphereLow, Smooth01(0.12f, 0.22f, t));
            if (t <= 0.30f) return Color.Lerp(DawnAtmosphereLow, DawnAtmosphereMid, Smooth01(0.22f, 0.30f, t));
            if (t <= 0.55f) return Color.Lerp(DawnAtmosphereMid, brightLow, Smooth01(0.30f, 0.55f, t));
            if (t <= 0.78f) return Color.Lerp(brightLow, brightHigh, Smooth01(0.55f, 0.78f, t));
            return Color.Lerp(brightHigh, day, Smooth01(0.78f, 1f, t));
        }

        private static void EvalViewColors(float progress, RoomBinding binding, out Color atmosphere, out Color multiply)
        {
            Color day = binding != null ? binding.DayAtmosphere : DefaultDayAtmosphere;
            atmosphere = EvalAtmosphere(progress, day);
            multiply = Eval(MultiplyKeys, progress);
        }

        private static int PhaseIndex(float progress)
        {
            if (progress < PhaseDawnEnd) return 0;
            if (progress < PhaseSunriseEnd) return 1;
            if (progress < PhaseZenithEnd) return 2;
            return 3;
        }

        private static string PhaseName(int phase)
        {
            switch (phase)
            {
                case 0: return "dawn";
                case 1: return "sunrise";
                case 2: return "zenith";
                default: return "cooldown";
            }
        }

        // ------------------------------------------------------------------ install / uninstall

        internal static void Install()
        {
            if (_installed) return;
            try
            {
                On.BackgroundScene.Update += BackgroundSceneUpdate;
                On.RoomCamera.Update += RoomCameraUpdate;
                On.AboveCloudsView.Update += AboveCloudsViewUpdate;
                On.RoofTopView.Update += RoofTopViewUpdate;
                On.RainWorldGame.ShutDownProcess += RainWorldGameShutDown;
                _installed = true;
                RWProtoPlugin.InfoLog("[sunrise] hooks installed: BackgroundScene.Update, RoomCamera.Update (post-orig postfix), AboveCloudsView.Update, RoofTopView.Update, RainWorldGame.ShutDownProcess; additive layers use BackgroundAdditive");
            }
            catch (Exception ex)
            {
                RWProtoPlugin.LogErrorOnce("sunrise-install", ex);
            }
        }

        internal static void Uninstall()
        {
            if (!_installed) return;
            try
            {
                if (_lightApplied && _lightRoom != null)
                {
                    Shader.SetGlobalVector(RainWorld.ShadPropLightDirAndPixelSize, _lightNative);
                }
                On.BackgroundScene.Update -= BackgroundSceneUpdate;
                On.RoomCamera.Update -= RoomCameraUpdate;
                On.AboveCloudsView.Update -= AboveCloudsViewUpdate;
                On.RoofTopView.Update -= RoofTopViewUpdate;
                On.RainWorldGame.ShutDownProcess -= RainWorldGameShutDown;
            }
            catch (Exception ex)
            {
                RWProtoPlugin.LogErrorOnce("sunrise-uninstall", ex);
            }
            _session = null;
            _visualDriving = false;
            _visualProgress = 0f;
            ResetCount();
            _committedDay = false;
            _committedGame = null;
            _committedCharacter = null;
            _committedCycleNumber = 0;
            _lightRoom = null;
            _lightApplied = false;
            _commitProbePostPending = false;
            _commitProbePostCamera = null;
            _roomBindings = new ConditionalWeakTable<Room, RoomBinding>();
            ObservedDayAtmosphere.Clear();
            DayPaletteCache.Clear();
            LogTimes.Clear();
            _installed = false;
        }

        // ------------------------------------------------------------------ hooks

        private static void BackgroundSceneUpdate(On.BackgroundScene.orig_Update orig, BackgroundScene self, bool eu)
        {
            try
            {
                if (self is AboveCloudsView || self is RoofTopView)
                {
                    RoomBinding binding = EnsureRoomBinding(self.room);
                    // While no sunrise session is driving this room, refresh the cached native
                    // daylight atmosphere from a genuinely day-state view (pre-orig, before the
                    // view's own night branch can overwrite the field).
                    if (binding != null && self.room != null
                        && (_session == null || _session.Room != self.room)
                        && IsViewInDaylightState(self.room))
                    {
                        Color observed = ReadViewAtmosphere(self);
                        binding.DayAtmosphere = observed;
                        ObservedDayAtmosphere[DayAtmosphereKey(self.room)] = observed;
                    }
                }
            }
            catch (Exception ex)
            {
                RWProtoPlugin.LogErrorOnce("sunrise-binding", ex);
            }
            orig(self, eu);
        }

        private static void AboveCloudsViewUpdate(On.AboveCloudsView.orig_Update orig, AboveCloudsView self, bool eu)
        {
            orig(self, eu);
            try
            {
                ApplySceneVisuals(self);
            }
            catch (Exception ex)
            {
                RWProtoPlugin.LogErrorOnce("sunrise-sky", ex);
            }
        }

        private static void RoofTopViewUpdate(On.RoofTopView.orig_Update orig, RoofTopView self, bool eu)
        {
            orig(self, eu);
            try
            {
                ApplySceneVisuals(self);
            }
            catch (Exception ex)
            {
                RWProtoPlugin.LogErrorOnce("sunrise-sky", ex);
            }
        }

        private static void RoomCameraUpdate(On.RoomCamera.orig_Update orig, RoomCamera self)
        {
            orig(self);
            try
            {
                Tick(self);

                Session session = _session;
                if (session != null && !session.Paused && session.Camera == self && self.room != null
                    && session.Room == self.room)
                {
                    // Replay after vanilla UpdateDayNightPalette / ApplyFade / lightning palette writes.
                    ApplySessionPalette(self, session);
                    ApplyPaletteSkyOverride(self, session);
                }

                UpdateDynamicLight(self);
            }
            catch (Exception ex)
            {
                RWProtoPlugin.LogErrorOnce("sunrise-tick", ex);
            }
        }

        /// <summary>
        /// release: echoes, hibernation, death and return-to-menu all call
        /// RainWorldGame.ShutDownProcess before the process's cameras/HUD are torn down. Clear the
        /// session and committed-day markers unconditionally, without trying to touch palette
        /// textures that may already be gone.
        /// </summary>
        private static void RainWorldGameShutDown(On.RainWorldGame.orig_ShutDownProcess orig,
            RainWorldGame self)
        {
            try
            {
                OnGameShutDown(self);
            }
            catch (Exception ex)
            {
                RWProtoPlugin.LogErrorOnce("sunrise-game-shutdown", ex);
            }
            orig(self);
        }

        internal static void OnGameShutDown(RainWorldGame game)
        {
            Session session = _session;
            try
            {
                if (session != null)
                {
                    RestoreGlobalOverrides(session);
                    Log("abort", "mode=" + session.ModeName + " reason=game_shutdown room="
                        + RoomName(session.Room), 1f);
                }
            }
            catch (Exception ex)
            {
                RWProtoPlugin.LogErrorOnce("sunrise-game-shutdown-log", ex);
            }
            finally
            {
                ClearSession();
                ResetCount();
                _committedDay = false;
                _committedGame = null;
                _committedCharacter = null;
                _committedCycleNumber = 0;
                _lightRoom = null;
                _lightApplied = false;
                _commitProbePostPending = false;
                _commitProbePostCamera = null;
                _roomBindings = new ConditionalWeakTable<Room, RoomBinding>();
                ObservedDayAtmosphere.Clear();
                DayPaletteCache.Clear();
            }
        }

        // ------------------------------------------------------------------ scene binding (one per Room)

        private static BackgroundScene PrimaryView(Room room)
        {
            BackgroundScene result = null;
            if (room == null || room.updateList == null) return null;
            for (int i = 0; i < room.updateList.Count; i++)
            {
                BackgroundScene scene = room.updateList[i] as BackgroundScene;
                if (scene == null || scene.slatedForDeletetion) continue;
                if (scene is AboveCloudsView || scene is RoofTopView) result = scene;
            }
            return result;
        }

        private static void CollectViews(Room room, List<BackgroundScene> views)
        {
            if (room == null || room.updateList == null) return;
            for (int i = 0; i < room.updateList.Count; i++)
            {
                BackgroundScene scene = room.updateList[i] as BackgroundScene;
                if (scene == null || scene.slatedForDeletetion) continue;
                if (scene is AboveCloudsView || scene is RoofTopView) views.Add(scene);
            }
        }

        private static RoomBinding EnsureRoomBinding(Room room)
        {
            if (room == null) return null;
            RoomBinding binding;
            if (_roomBindings.TryGetValue(room, out binding) && binding != null) return binding;
            binding = CreateRoomBinding(room);
            try
            {
                _roomBindings.Add(room, binding);
            }
            catch
            {
                // Another path raced us; prefer the stored controller so we never inject twice.
                RoomBinding existing;
                if (_roomBindings.TryGetValue(room, out existing)) return existing;
                return binding;
            }
            return binding;
        }

        private static RoomBinding CreateRoomBinding(Room room)
        {
            RoomBinding binding = new RoomBinding();
            binding.Room = room;
            CollectViews(room, binding.Views);

            // The later view is added to the Water container last and therefore renders on top.
            // Injecting the additive pair there keeps one layer only and still places it between
            // the sky plates and the distant buildings/clouds (LC_01A has both views).
            binding.Scene = binding.Views.Count > 0 ? binding.Views[binding.Views.Count - 1] : null;
            if (binding.Scene == null) return binding;

            // release: capture this room's native daylight atmosphere (before any night override)
            // and the native day palette's (0,7)/(1,7) sky/fog rows before injecting anything.
            CaptureDayBaselines(room, binding);
            // release: remember the room's original SkyAndLightBloom amount (if any) before vanilla
            // can zero it in the dusk transition.
            CaptureSkyBloom(room, binding);
            binding.MoonOnRight = DetectMoonOnRight(NightSkyName(binding.Scene));

            float maxFinite = float.NegativeInfinity;
            bool any = false;
            if (binding.Scene.elements != null)
            {
                for (int i = 0; i < binding.Scene.elements.Count; i++)
                {
                    BackgroundScene.BackgroundSceneElement element = binding.Scene.elements[i];
                    if (element == null) continue;
                    if (element.depth < 1e30f)
                    {
                        maxFinite = Mathf.Max(maxFinite, element.depth);
                        any = true;
                    }
                }
            }
            float skyDepth = any ? maxFinite + 1f : 1000f;

            binding.Sky = new SkyElement(binding.Scene, binding, skyDepth);
            binding.Scene.elements.Add(binding.Sky);
            binding.Injected = true;

            Log("binding", "room=" + RoomName(room)
                + " kind=" + (binding.Scene is AboveCloudsView ? "AboveCloudsView" : "RoofTopView")
                + " views=" + binding.Views.Count
                + " moon=" + (binding.MoonOnRight ? "right" : "left")
                + " sun=" + (binding.MoonOnRight ? "left" : "right")
                + " depth=" + skyDepth.ToString("0.0", CultureInfo.InvariantCulture)
                + " dayAtmo=(" + ColorLog(binding.DayAtmosphere) + ")"
                + " daySky=(" + ColorLog(binding.DaySky) + ")"
                + " dayFog=(" + ColorLog(binding.DayFog) + ")", 2f);
            return binding;
        }

        private static string ColorLog(Color c)
        {
            return Mathf.RoundToInt(c.r * 255f).ToString(CultureInfo.InvariantCulture) + ","
                + Mathf.RoundToInt(c.g * 255f).ToString(CultureInfo.InvariantCulture) + ","
                + Mathf.RoundToInt(c.b * 255f).ToString(CultureInfo.InvariantCulture);
        }

        private static string DayAtmosphereKey(Room room)
        {
            string region = room != null && room.world != null && room.world.region != null
                && !string.IsNullOrEmpty(room.world.region.name) ? room.world.region.name : "?";
            return region + "/" + RoomName(room);
        }

        private static Color ReadViewAtmosphere(BackgroundScene scene)
        {
            AboveCloudsView above = scene as AboveCloudsView;
            if (above != null) return above.atmosphereColor;
            RoofTopView roof = scene as RoofTopView;
            if (roof != null) return roof.atmosphereColor;
            return DefaultDayAtmosphere;
        }

        private static Color NativeDayAtmosphere(BackgroundScene scene)
        {
            AboveCloudsView above = scene as AboveCloudsView;
            if (above != null && above.effect != null
                && above.effect.type == RoomSettings.RoomEffect.Type.PinkSky)
            {
                // AboveCloudsView.cs:617-620 sets this constructor day colour for PinkSky views.
                return new Color(0.682f, 0.286f, 0.529f, 1f);
            }
            // Both AboveCloudsView (cs:501) and RoofTopView (cs:498) default to (41,59,81).
            return DefaultDayAtmosphere;
        }

        private static bool IsViewInDaylightState(Room room)
        {
            if (room == null) return true;
            RainCycle cycle = room.world != null ? room.world.rainCycle : null;
            if (cycle == null) return true;
            // AboveCloudsView/RoofTopView.Update only overwrite atmosphereColor while the camera's
            // effect_dayNight is active and dayNightCounter has advanced beyond zero.
            if (cycle.timer < cycle.cycleLength) return true;
            if (cycle.dayNightCounter <= 0) return true;
            RoomCamera cam = FindRoomCamera(room);
            if (cam != null && cam.effect_dayNight <= 0.001f) return true;
            return false;
        }

        // Capture the live atmosphereColor when the room is genuinely in daylight (this runs in the
        // pre-orig BackgroundScene.Update hook, i.e. before the view's own night code can overwrite
        // it). If the room is only ever seen at night, fall back to the room cache and finally to
        // the vanilla per-view constructor default.
        private static void CaptureDayAtmosphere(Room room, RoomBinding binding, BackgroundScene scene)
        {
            if (binding == null || scene == null) return;
            string key = DayAtmosphereKey(room);
            if (IsViewInDaylightState(room))
            {
                Color observed = ReadViewAtmosphere(scene);
                binding.DayAtmosphere = observed;
                ObservedDayAtmosphere[key] = observed;
                return;
            }
            Color cached;
            if (ObservedDayAtmosphere.TryGetValue(key, out cached))
            {
                binding.DayAtmosphere = cached;
                return;
            }
            binding.DayAtmosphere = NativeDayAtmosphere(scene);
        }

        private static Color[] CaptureDayPaletteColors(int paletteId)
        {
            Color[] cached;
            if (DayPaletteCache.TryGetValue(paletteId, out cached)) return cached;
            Texture2D texture = null;
            Color[] result = null;
            try
            {
                string path = AssetManager.ResolveFilePath("palettes" + Path.DirectorySeparatorChar
                    + "palette" + paletteId.ToString(CultureInfo.InvariantCulture) + ".png");
                if (string.IsNullOrEmpty(path) || !File.Exists(path))
                {
                    path = AssetManager.ResolveFilePath("palettes" + Path.DirectorySeparatorChar
                        + "palette-1.png");
                }
                if (!string.IsNullOrEmpty(path) && File.Exists(path))
                {
                    texture = new Texture2D(2, 2, TextureFormat.RGBA32, false);
                    texture.hideFlags = HideFlags.HideAndDontSave;
                    if (texture.LoadImage(File.ReadAllBytes(path)) && texture.width >= 2 && texture.height >= 16)
                    {
                        // ApplyFade picks raw rows 8..15 at DarkPalette=0; row 15 becomes the live
                        // (0,7)/(1,7) sky/fog pair. Keep RGB and force alpha to 1 for the baseline.
                        Color sky = texture.GetPixel(0, texture.height - 1);
                        Color fog = texture.GetPixel(1, texture.height - 1);
                        result = new[]
                        {
                            new Color(sky.r, sky.g, sky.b, 1f),
                            new Color(fog.r, fog.g, fog.b, 1f)
                        };
                    }
                }
            }
            catch (Exception ex)
            {
                RWProtoPlugin.LogErrorOnce("sunrise-day-palette", ex);
            }
            finally
            {
                if (texture != null)
                {
                    try { UnityEngine.Object.Destroy(texture); } catch { }
                }
            }
            if (result != null) DayPaletteCache[paletteId] = result;
            return result;
        }

        private static void CaptureDayPalette(Room room, RoomBinding binding)
        {
            if (binding == null) return;
            RoomCamera cam = FindRoomCamera(room);
            RoomPaletteInfo info;
            if (cam != null)
            {
                info = PaletteInfo(cam);
            }
            else
            {
                info = new RoomPaletteInfo
                {
                    DayMain = room != null && room.roomSettings != null ? room.roomSettings.Palette : 0,
                    FadePalette = room != null && room.roomSettings != null ? room.roomSettings.Palette : 0,
                    Fade = 0f
                };
                if (room != null && room.roomSettings != null && room.roomSettings.fadePalette != null)
                {
                    info.FadePalette = room.roomSettings.fadePalette.palette;
                }
            }
            Color sky = DefaultDayAtmosphere;
            Color fog = DefaultDayAtmosphere;
            bool ok = false;
            Color[] main = CaptureDayPaletteColors(info.DayMain);
            if (main != null)
            {
                sky = main[0];
                fog = main[1];
                ok = true;
                if (info.Fade > 0.0001f && info.FadePalette != info.DayMain)
                {
                    Color[] fade = CaptureDayPaletteColors(info.FadePalette);
                    if (fade != null)
                    {
                        sky = Color.Lerp(sky, fade[0], info.Fade);
                        fog = Color.Lerp(fog, fade[1], info.Fade);
                    }
                }
            }
            else if (cam != null && cam.currentPalette.texture != null)
            {
                // Safe fallback: if the palette asset could not be read, borrow the camera's live
                // palette pair rather than leaving the old hard-coded cold blue in place.
                sky = cam.currentPalette.skyColor;
                fog = cam.currentPalette.fogColor;
                ok = cam.paletteA == info.DayMain;
            }
            binding.DaySky = new Color(sky.r, sky.g, sky.b, 1f);
            binding.DayFog = new Color(fog.r, fog.g, fog.b, 1f);
            binding.HasDayPalette = ok;
        }

        private static void CaptureDayBaselines(Room room, RoomBinding binding)
        {
            if (binding == null) return;
            CaptureDayAtmosphere(room, binding, binding.Scene);
            CaptureDayPalette(room, binding);
        }

        // release: RoomSettings.RoomEffect lookup shared by capture/restore. Returns null when the
        // room has no SkyAndLightBloom effect at all.
        private static RoomSettings.RoomEffect SkyBloomEffect(Room room)
        {
            if (room == null || room.roomSettings == null) return null;
            return room.roomSettings.GetEffect(RoomSettings.RoomEffect.Type.SkyAndLightBloom);
        }

        // Only record a non-zero original; a missing effect or an already-zero amount means there
        // is nothing for this module to restore.
        private static void CaptureSkyBloom(Room room, RoomBinding binding)
        {
            if (binding == null) return;
            binding.HasSkyBloom = false;
            binding.SkyBloomAmount = 0f;
            RoomSettings.RoomEffect bloom = SkyBloomEffect(room);
            if (bloom == null || bloom.amount == 0f) return;
            binding.HasSkyBloom = true;
            binding.SkyBloomAmount = bloom.amount;
        }

        // Put the recorded original back. Used by CommitAuto when the room returns to daylight so
        // LC_01A-style rooms keep their sky glow after the sunrise instead of staying at 0 from
        // the vanilla dusk transition.
        private static void RestoreSkyBloom(RoomBinding binding, Room room)
        {
            if (binding == null || !binding.HasSkyBloom) return;
            RoomSettings.RoomEffect bloom = SkyBloomEffect(room);
            if (bloom == null) return;
            bloom.amount = binding.SkyBloomAmount;
        }

        private static string NightSkyName(BackgroundScene scene)
        {
            AboveCloudsView above = scene as AboveCloudsView;
            if (above != null && above.nightSky != null) return above.nightSky.illustrationName;
            RoofTopView roof = scene as RoofTopView;
            if (roof != null && roof.nightSky != null) return roof.nightSky.illustrationName;
            return null;
        }

        /// <summary>
        /// Reads the night-sky plate's atlas texture and locates the moon (bright compact cluster) by
        /// counting high-luminance pixels per coarse cell. If the texture is unreadable or has no
        /// clear cluster, vanilla's layout (moon upper-right) is assumed so the sun rises on the left.
        /// </summary>
        private static bool DetectMoonOnRight(string illustrationName)
        {
            try
            {
                if (string.IsNullOrEmpty(illustrationName) || Futile.atlasManager == null) return true;
                FAtlasElement element = Futile.atlasManager.GetElementWithName(illustrationName);
                if (element == null || element.atlas == null || element.atlas.texture == null) return true;
                Texture2D texture = element.atlas.texture as Texture2D;
                if (texture == null) return true;
                int width = texture.width;
                int height = texture.height;
                if (width < 32 || height < 32) return true;
                Color32[] pixels = texture.GetPixels32();
                if (pixels == null || pixels.Length < width * height) return true;

                Rect uv = element.uvRect;
                int x0 = Mathf.Clamp(Mathf.RoundToInt(uv.x * width), 0, width - 1);
                int y0 = Mathf.Clamp(Mathf.RoundToInt(uv.y * height), 0, height - 1);
                int rw = Mathf.Clamp(Mathf.RoundToInt(uv.width * width), 1, width - x0);
                int rh = Mathf.Clamp(Mathf.RoundToInt(uv.height * height), 1, height - y0);

                const int cols = 14;
                const int rows = 8;
                int best = 0;
                int bestCol = -1;
                for (int gy = 0; gy < rows; gy++)
                {
                    int cy0 = y0 + gy * rh / rows;
                    int cy1 = y0 + (gy + 1) * rh / rows;
                    for (int gx = 0; gx < cols; gx++)
                    {
                        int cx0 = x0 + gx * rw / cols;
                        int cx1 = x0 + (gx + 1) * rw / cols;
                        int count = 0;
                        for (int y = cy0; y < cy1; y += 2)
                        {
                            int row = y * width;
                            for (int x = cx0; x < cx1; x += 2)
                            {
                                Color32 c = pixels[row + x];
                                if (c.r + c.g + c.b > 420) count++;
                            }
                        }
                        if (count > best)
                        {
                            best = count;
                            bestCol = gx;
                        }
                    }
                }
                if (best < 12 || bestCol < 0) return true;
                float centerX = (bestCol + 0.5f) / cols;
                return centerX >= 0.55f;
            }
            catch (Exception ex)
            {
                RWProtoPlugin.LogErrorOnce("sunrise-moon", ex);
                return true;
            }
        }

        // ------------------------------------------------------------------ per-frame state machine

        private static SunriseConfig Config
        {
            get
            {
                RWConfig cfg = RWConfig.Current;
                return cfg != null ? cfg.Sunrise : null;
            }
        }

        private static bool IsNight(RoomCamera cam)
        {
            if (cam == null || cam.room == null || cam.room.world == null) return false;
            RainCycle cycle = cam.room.world.rainCycle;
            if (cycle == null) return false;
            if (cam.effect_dayNight <= 0.01f) return false;
            if (cycle.timer < cycle.cycleLength) return false;
            return cycle.dayNightCounter >= NightCounterThreshold;
        }

        private static void ResetCount()
        {
            NightWaitLogic.Reset(ref _nightWait);
            _countGame = null;
            _countCharacter = null;
            _countCycleNumber = -1;
            _nightBeginLogged = false;
        }

        private static StoryCycleKey CurrentCycleKey(RainWorldGame game)
        {
            StoryGameSession story = game != null ? game.GetStorySession : null;
            int cycle = story != null && story.saveState != null ? story.saveState.cycleNumber : -1;
            return new StoryCycleKey
            {
                Game = game,
                Character = game != null ? game.StoryCharacter : null,
                CycleNumber = cycle
            };
        }

        private struct StoryCycleKey
        {
            internal RainWorldGame Game;
            internal SlugcatStats.Name Character;
            internal int CycleNumber;
        }

        private static bool IsCountKeyCurrent(RainWorldGame game)
        {
            StoryCycleKey key = CurrentCycleKey(game);
            return _countGame == key.Game && _countGame != null
                && _countCharacter == key.Character && _countCycleNumber == key.CycleNumber;
        }

        private static void SyncCountKey(RainWorldGame game)
        {
            StoryCycleKey key = CurrentCycleKey(game);
            if (_countGame == key.Game && _countGame != null
                && _countCharacter == key.Character && _countCycleNumber == key.CycleNumber)
            {
                return;
            }
            // A new game, character or cycleNumber starts a fresh night wait. This is the
            // hibernation/new-cycle clear required by release.
            NightWaitLogic.Reset(ref _nightWait);
            _countGame = key.Game;
            _countCharacter = key.Character;
            _countCycleNumber = key.CycleNumber;
            _nightBeginLogged = false;
        }

        private static bool IsQualifyingHighRoom(Room room, RoomCamera cam)
        {
            if (room == null || cam == null || cam.room != room) return false;
            if (cam.effect_dayNight <= 0.01f) return false;
            return PrimaryView(room) != null;
        }

        private static RoomCamera FindRoomCamera(Room room)
        {
            if (room == null || room.game == null || room.game.cameras == null) return null;
            for (int i = 0; i < room.game.cameras.Length; i++)
            {
                RoomCamera cam = room.game.cameras[i];
                if (cam != null && cam.room == room) return cam;
            }
            return null;
        }

        private static bool IsSessionKeyCurrent(Session session, RainWorldGame game)
        {
            if (session == null || game == null || session.Game != game) return false;
            if (game.StoryCharacter != session.Character) return false;
            StoryGameSession story = game.GetStorySession;
            int cycle = story != null && story.saveState != null ? story.saveState.cycleNumber : -1;
            return cycle == session.CycleNumber;
        }

        private static int RoomId(Room room)
        {
            return room == null ? 0 : RuntimeHelpers.GetHashCode(room);
        }

        private static void Tick(RoomCamera cam)
        {
            if (cam == null) return;
            RainWorldGame game = cam.game;
            if (game == null)
            {
                if (_session != null) AbortSession("no_game");
                return;
            }
            if (!game.processActive)
            {
                if (_session != null) AbortSession("game_inactive");
                return;
            }

            // release: stage=post of the commit probe is logged on the first tick of the same camera
            // after CommitAuto completed (vanilla RoomCamera.Update has already run once more).
            if (_commitProbePostPending)
            {
                RoomCamera probeCamera = _commitProbePostCamera;
                if (probeCamera == null || probeCamera.game != game)
                {
                    _commitProbePostPending = false;
                    _commitProbePostCamera = null;
                }
                else if (cam == probeCamera)
                {
                    _commitProbePostPending = false;
                    _commitProbePostCamera = null;
                    LogCommitProbe("post", cam);
                }
            }

            SyncLightRoom(cam.room);
            EnforceCommittedDay(game);

            Room room = cam.room;
            Player localPlayer = null;
            RoomCamera localCamera = null;
            bool hasLocal = GameHooks.TryGetLocalPlayerCamera(out localPlayer, out localCamera);
            float frameDt = Mathf.Min(0.1f, Time.unscaledDeltaTime);

            Session session = _session;
            if (session != null)
            {
                SunriseConfig liveCfg = Config;
                if (liveCfg == null || !liveCfg.Enabled)
                {
                    AbortSession("disabled");
                    return;
                }
                if (!IsSessionKeyCurrent(session, game))
                {
                    AbortSession("cycle_changed");
                    ResetCount();
                    return;
                }
                if (session.Preview)
                {
                    // release/release: preview stays strictly bound to its starting camera/room. It is
                    // non-destructive and never pauses or rebinds.
                    RoomCamera boundCamera = session.Camera;
                    string invalidReason = null;
                    if (boundCamera == null) invalidReason = "camera_destroyed";
                    else if (boundCamera.game == null || boundCamera.game != game) invalidReason = "game_changed";
                    else if (!boundCamera.game.processActive) invalidReason = "game_inactive";
                    else if (boundCamera.room == null) invalidReason = "camera_room_null";
                    else if (boundCamera.game.manager != null && boundCamera.game.manager.upcomingProcess != null)
                    {
                        invalidReason = "upcoming_process";
                    }
                    if (invalidReason != null)
                    {
                        AbortSession(invalidReason);
                        return;
                    }
                    if (session.Camera != cam)
                    {
                        if (hasLocal && localCamera == cam) AbortSession("camera_changed");
                        return;
                    }
                    if (room == null || session.Room != room || session.Binding == null
                        || session.Binding.Scene == null || session.Binding.Scene.room != room
                        || session.Binding.Scene.slatedForDeletetion
                        || !hasLocal || localCamera != cam || localPlayer == null
                        || localPlayer.room != room || localPlayer.dead)
                    {
                        string reason = room == null ? "no_room"
                            : session.Binding == null || session.Binding.Scene == null
                                || session.Binding.Scene.slatedForDeletetion ? "scene_gone"
                            : localPlayer == null || localPlayer.dead ? "player_dead"
                            : localPlayer.room != room || localCamera != cam ? "left_room"
                            : "camera_changed";
                        AbortSession(reason);
                        return;
                    }
                    AdvanceSession(cam, localPlayer);
                    return;
                }

                // ---- automatic session (release: cross-room capable) ----
                // Only the local player's camera advances the session once per Unity frame. Other
                // split-screen cameras must not double-advance Elapsed/PausedSeconds.
                if (hasLocal && localCamera != null && localCamera != cam) return;
                if (session.LastTickFrame == Time.frameCount) return;
                session.LastTickFrame = Time.frameCount;

                if (game.manager != null && game.manager.upcomingProcess != null)
                {
                    AbortSession("upcoming_process");
                    return;
                }
                if (hasLocal && localPlayer != null && localPlayer.dead)
                {
                    AbortSession("player_dead");
                    ResetCount();
                    return;
                }
                if (!hasLocal || localPlayer == null || localCamera == null || localPlayer.room == null)
                {
                    // Echo/room-loading frame: pause with a grace timeout instead of aborting.
                    if (!session.Paused) PauseAutoSession(session, "player_or_camera_missing");
                    session.PausedSeconds += frameDt;
                    if (session.PausedSeconds > CrossRoomPauseTimeoutSeconds)
                    {
                        AbortSession("cross_room_timeout");
                    }
                    return;
                }
                Room currentRoom = localPlayer.room;
                BackgroundScene scene = PrimaryView(currentRoom);
                bool qualifying = scene != null && localCamera.room == currentRoom
                    && localCamera.effect_dayNight > 0.01f;
                if (!qualifying)
                {
                    // Indoor / non-high-altitude room: stop visual overrides but remember progress.
                    if (!session.Paused) PauseAutoSession(session, "not_high_altitude");
                    session.PausedSeconds += frameDt;
                    if (session.PausedSeconds > CrossRoomPauseTimeoutSeconds)
                    {
                        AbortSession("cross_room_timeout");
                    }
                    return;
                }
                if (session.Paused || session.Room != currentRoom || session.Camera != localCamera
                    || session.Binding == null || session.Binding.Scene == null
                    || session.Binding.Scene.room != currentRoom
                    || session.Binding.Scene.slatedForDeletetion)
                {
                    RebindAutoSession(session, localCamera, currentRoom, scene);
                }
                AdvanceSession(localCamera, localPlayer);
                return;
            }

            SunriseConfig cfg = Config;
            if (cfg == null || !cfg.Enabled)
            {
                ResetCount();
                return;
            }
            // Only the local player's camera owns the night wait. Other cameras must never clear it.
            if (!hasLocal || localCamera != cam || localPlayer == null) return;
            if (localPlayer.dead)
            {
                ResetCount();
                return;
            }
            if (localPlayer.room != room)
            {
                // A room transition frame: the player may lead the camera by a frame. With the
                // cross-room timer on this is a pause; with it off the old reset-on-room semantics
                // still apply.
                if (!cfg.CrossRoomNightTimer) ResetCount();
                return;
            }
            if (_committedDay)
            {
                ResetCount();
                return;
            }
            SyncCountKey(game);

            bool highRoom = IsQualifyingHighRoom(room, cam);
            if (!highRoom)
            {
                // Pause and preserve accumulated seconds when crossRoomNightTimer is on; the pure
                // helper clears the state when crossRoomNightTimer is off.
                NightWaitLogic.Step(ref _nightWait, true, true, cfg.CrossRoomNightTimer, false, false,
                    RoomId(room), frameDt);
                return;
            }
            if (!IsNight(cam))
            {
                // Daylight is restored in a high-altitude room: the night wait is over.
                ResetCount();
                return;
            }

            EnsureRoomBinding(room);
            bool wasPaused = _nightWait.Paused;
            float before = _nightWait.Seconds;
            NightWaitLogic.Step(ref _nightWait, true, true, cfg.CrossRoomNightTimer, true, true,
                RoomId(room), frameDt);
            if (!_nightBeginLogged && _nightWait.Seconds > 0f)
            {
                _nightBeginLogged = true;
                RainCycle cycle = room.world != null ? room.world.rainCycle : null;
                Log("night_begin", "room=" + RoomName(room)
                    + " counter=" + (cycle != null ? cycle.dayNightCounter : -1)
                    + " threshold=" + NightCounterThreshold
                    + " survive=" + cfg.NightSurviveSeconds.ToString("0.0", CultureInfo.InvariantCulture) + "s", 5f);
            }
            else if (wasPaused && before > 0f)
            {
                Log("night_resume", "room=" + RoomName(room)
                    + " survive=" + _nightWait.Seconds.ToString("0.0", CultureInfo.InvariantCulture) + "s", 2f);
            }
            if (_nightWait.Seconds >= cfg.NightSurviveSeconds)
            {
                float survived = _nightWait.Seconds;
                // release: keep the wait state until the sunrise completes (or the session aborts);
                // it is no longer cleared at trigger time.
                StartSession(cam, localPlayer, PrimaryView(room), cfg, false);
                if (_session != null)
                {
                    Log("trigger", "mode=auto room=" + RoomName(room)
                        + " survived=" + survived.ToString("0.0", CultureInfo.InvariantCulture) + "s"
                        + " duration=" + cfg.SunriseDurationSeconds.ToString("0.0", CultureInfo.InvariantCulture) + "s", 1f);
                }
            }
        }

        private static void PauseAutoSession(Session session, string reason)
        {
            if (session == null || session.Paused) return;
            try
            {
                RestoreGlobalOverrides(session);
                RestoreNativeLight();
            }
            catch (Exception ex)
            {
                RWProtoPlugin.LogErrorOnce("sunrise-pause-restore", ex);
            }
            session.Paused = true;
            session.PausedSeconds = 0f;
            session.Binding = null;
            session.Snapshot = null;
            _visualDriving = false;
            Log("pause", "mode=auto reason=" + reason + " progress="
                + session.Progress.ToString("0.00", CultureInfo.InvariantCulture)
                + " room=" + RoomName(session.Room), 2f);
        }

        private static void RebindAutoSession(Session session, RoomCamera cam, Room room, BackgroundScene scene)
        {
            if (session == null || cam == null || room == null || scene == null) return;
            if (session.Binding != null && session.Binding.Scene != null)
            {
                // Direct high-altitude -> high-altitude move: give the old room's shader globals back
                // before capturing the new room's baseline. After a paused indoor stretch the
                // globals were already restored by PauseAutoSession and Binding is null.
                RestoreGlobalOverrides(session);
                RestoreNativeLight();
            }
            if (_lightRoom != room) SyncLightRoom(room);
            RoomBinding binding = EnsureRoomBinding(room);
            if (binding == null || binding.Scene == null) return;
            Room previous = session.Room;
            session.Camera = cam;
            session.Room = room;
            session.Binding = binding;
            session.Snapshot = CaptureSnapshot(cam, binding);
            session.Paused = false;
            session.PausedSeconds = 0f;
            float effect = cam.effect_dayNight;
            session.NightStrength = Mathf.Clamp01(effect > 0.01f ? effect : 1f) * 0.99f;
            session.LightNative = _lightNative;
            session.Snapshot.LightDir = session.LightNative;
            _visualDriving = true;
            Log("rebind", "mode=auto from=" + RoomName(previous) + " room=" + RoomName(room)
                + " progress=" + session.Progress.ToString("0.00", CultureInfo.InvariantCulture), 1f);
        }

        private static void AdvanceSession(RoomCamera cam, Player player)
        {
            Session session = _session;
            if (session == null) return;
            float dt = Mathf.Min(0.1f, Time.unscaledDeltaTime);
            session.Elapsed += dt;
            float t = session.Duration > 0f ? Mathf.Clamp01(session.Elapsed / session.Duration) : 1f;
            float hold = session.HoldFraction;
            // Linear progress after the short night baseline: each stage gets proportional time
            // (an 18s preview shows dawn / sunrise / zenith / cooldown for ~3.6 / 5.3 / 3.7 / 3.6s).
            float progress = t <= hold ? 0f : Mathf.InverseLerp(hold, 1f, t);
            session.Progress = progress;
            _visualProgress = progress;

            // release: one-shot read-only probe on the last automatic-sunrise frame before commit.
            if (!session.Preview && !session.CommitProbePreLogged && progress >= 0.995f && t < 1f)
            {
                session.CommitProbePreLogged = true;
                LogCommitProbe("pre", cam);
            }

            int phase = PhaseIndex(progress);
            if (phase > session.Phase)
            {
                session.Phase = phase;
                Log("phase", "mode=" + session.ModeName + " phase=" + PhaseName(phase)
                    + " progress=" + progress.ToString("0.00", CultureInfo.InvariantCulture)
                    + " room=" + RoomName(session.Room), 0.5f);
            }

            if (t >= 1f)
            {
                if (session.Preview)
                {
                    RestorePreview(cam, session);
                    Log("complete", "mode=preview room=" + RoomName(session.Room)
                        + " duration=" + session.Duration.ToString("0.0", CultureInfo.InvariantCulture) + "s", 1f);
                    ClearSession();
                }
                else
                {
                    CommitAuto(cam, player, session);
                }
            }
        }

        private static void AbortSession(string reason)
        {
            Session session = _session;
            try
            {
                if (session == null) return;
                try
                {
                    bool sameRoom = session.Camera != null && session.Camera.room == session.Room;
                    if (session.Preview && session.Snapshot != null && sameRoom
                        && session.Binding != null && session.Binding.Scene != null
                        && !session.Binding.Scene.slatedForDeletetion)
                    {
                        RestorePreview(session.Camera, session);
                    }
                    else if (sameRoom)
                    {
                        RestoreNativeLight();
                    }
                    Log("abort", "mode=" + session.ModeName + " reason=" + reason
                        + " progress=" + session.Progress.ToString("0.00", CultureInfo.InvariantCulture)
                        + " room=" + RoomName(session.Room), 1f);
                }
                catch (Exception ex)
                {
                    // The echo transition can destroy palette/fade textures before this abort
                    // runs (LogOutput L3198-3206). Log it, but always fall through to the finally
                    // block that clears the session and restores the global shader overrides.
                    RWProtoPlugin.LogErrorOnce("sunrise-abort-restore", ex);
                }
            }
            finally
            {
                RestoreGlobalOverrides(session);
                if (session != null && !session.Preview) ResetCount();
                ClearSession();
            }
        }

        private static void ClearSession()
        {
            _session = null;
            _visualDriving = false;
            _visualProgress = 0f;
        }

        /// <summary>
        /// release: reset the three global shader overrides this module writes. Uses the session's
        /// captured baseline when available, otherwise the room's native light direction. Safe to
        /// call after textures/scenes have been destroyed.
        /// </summary>
        private static void RestoreGlobalOverrides(Session session)
        {
            try
            {
                if (session != null && session.Snapshot != null)
                {
                    SceneSnapshot snapshot = session.Snapshot;
                    Shader.SetGlobalVector(RainWorld.ShadPropAboveCloudsAtmosphereColor,
                        snapshot.AtmosphereGlobal);
                    Shader.SetGlobalVector(RainWorld.ShadPropMultiplyColor, snapshot.MultiplyGlobal);
                    if (_lightRoom == session.Room)
                    {
                        Shader.SetGlobalVector(RainWorld.ShadPropLightDirAndPixelSize, snapshot.LightDir);
                        _lightApplied = false;
                    }
                }
                else
                {
                    RestoreNativeLight();
                }
            }
            catch (Exception ex)
            {
                RWProtoPlugin.LogErrorOnce("sunrise-global-restore", ex);
            }
        }

        private static void StartSession(RoomCamera cam, Player player, BackgroundScene scene, SunriseConfig cfg, bool preview)
        {
            if (cam == null || cam.room == null || scene == null || cam.game == null || !cam.game.processActive)
            {
                return;
            }
            RoomBinding binding = EnsureRoomBinding(cam.room);
            if (binding == null || binding.Scene == null) return;
            if (_lightRoom != cam.room) SyncLightRoom(cam.room);

            Session session = new Session();
            session.Camera = cam;
            session.Room = cam.room;
            session.Binding = binding;
            session.Preview = preview;
            session.Paused = false;
            session.PausedSeconds = 0f;
            StoryCycleKey key = CurrentCycleKey(cam.game);
            session.Game = key.Game;
            session.Character = key.Character;
            session.CycleNumber = key.CycleNumber;
            session.LastTickFrame = -1;
            session.Duration = Mathf.Max(1f, preview ? cfg.PreviewDurationSeconds : cfg.SunriseDurationSeconds);
            session.Elapsed = 0f;
            session.HoldFraction = preview ? PreviewNightHoldFraction : 0f;
            session.PaletteStrength = Mathf.Clamp(cfg.PaletteBlendStrength, 0.1f, 1f);
            float effect = cam.effect_dayNight;
            session.NightStrength = Mathf.Clamp01(effect > 0.01f ? effect : 1f) * 0.99f;
            session.LightNative = _lightNative;
            session.Progress = 0f;
            session.Phase = -1;
            // release: capture the baseline for automatic sessions too, so AbortSession can always
            // restore the shader globals even when the game tears down mid-session.
            session.Snapshot = CaptureSnapshot(cam, binding);
            // The light baseline is the room's native light vector, not whatever global another
            // room left behind.
            session.Snapshot.LightDir = session.LightNative;
            _session = session;
            _visualDriving = true;
            _visualProgress = 0f;
            if (preview)
            {
                Log("preview_start", "room=" + RoomName(cam.room)
                    + " duration=" + session.Duration.ToString("0.0", CultureInfo.InvariantCulture) + "s"
                    + " enabled=" + (cfg.Enabled ? "on" : "off"), 1f);
            }
        }

        // ------------------------------------------------------------------ preview entry point (F7)

        /// <summary>
        /// F7 PREVIEW SUNRISE. Returns false with "not_above_clouds" when the player's current room
        /// does not mount AboveCloudsView/RoofTopView. Preview never commits the world state; it
        /// snapshots the scene/camera and restores them when the demo ends or is aborted.
        /// </summary>
        internal static bool TryStartPreview(Player player, out string reason)
        {
            reason = null;
            if (player == null || player.room == null)
            {
                reason = "no_player";
                return false;
            }
            SunriseConfig cfg = Config;
            if (cfg == null || !cfg.Enabled)
            {
                reason = "disabled";
                Log("preview_blocked", "reason=disabled room=" + RoomName(player.room), 1f);
                return false;
            }
            if (_session != null)
            {
                if (IsSessionStillValid(_session))
                {
                    reason = "already_running";
                    Log("preview_blocked", "reason=already_running room=" + RoomName(player.room), 1f);
                    return false;
                }
                // A session whose camera/game was destroyed must never block future previews.
                AbortSession("stale_session");
            }
            Room room = player.room;
            BackgroundScene scene = PrimaryView(room);
            if (scene == null)
            {
                reason = "not_above_clouds";
                Log("preview_blocked", "reason=not_above_clouds room=" + RoomName(room), 1f);
                return false;
            }
            if (player.dead)
            {
                reason = "player_dead";
                return false;
            }
            RoomCamera camera = null;
            Player localPlayer;
            RoomCamera localCamera;
            if (GameHooks.TryGetLocalPlayerCamera(out localPlayer, out localCamera)
                && localCamera != null && localCamera.room == room)
            {
                camera = localCamera;
            }
            else if (room.game != null && room.game.cameras != null)
            {
                for (int i = 0; i < room.game.cameras.Length; i++)
                {
                    if (room.game.cameras[i] != null && room.game.cameras[i].room == room)
                    {
                        camera = room.game.cameras[i];
                        break;
                    }
                }
            }
            if (camera == null)
            {
                reason = "no_camera";
                return false;
            }
            if (camera.game == null || !camera.game.processActive || camera.room != room)
            {
                reason = "stale_camera";
                Log("preview_blocked", "reason=stale_camera room=" + RoomName(room), 1f);
                return false;
            }
            StartSession(camera, player, scene, cfg, true);
            return _session != null && _session.Preview;
        }

        /// <summary>
        /// release: true while a preview session is bound to a live game and room. Used by the F7
        /// panel so a second click stops the running preview instead of being blocked.
        /// </summary>
        internal static bool IsPreviewActive
        {
            get
            {
                Session session = _session;
                return session != null && session.Preview && IsSessionStillValid(session);
            }
        }

        internal static bool StopPreview(out string reason)
        {
            reason = null;
            Session session = _session;
            if (session == null || !session.Preview)
            {
                reason = "not_preview";
                return false;
            }
            AbortSession("preview_stopped");
            return true;
        }

        /// <summary>
        /// release/release: session validity check shared by Tick/TryStartPreview. An automatic session
        /// is valid as long as its (game, character, cycleNumber) key is alive, even while it is
        /// paused in an indoor room; a preview session additionally requires its exact camera/room.
        /// </summary>
        private static bool IsSessionStillValid(Session session)
        {
            if (session == null) return false;
            RainWorldGame game = session.Game;
            if (game == null || !game.processActive) return false;
            if (game.manager != null && game.manager.upcomingProcess != null) return false;
            if (!IsSessionKeyCurrent(session, game)) return false;
            if (session.Preview)
            {
                RoomCamera camera = session.Camera;
                if (camera == null || camera.game != game) return false;
                if (camera.room == null || camera.room != session.Room) return false;
            }
            return true;
        }

        // ------------------------------------------------------------------ HUD snapshot (release)

        /// <summary>
        /// release: lightweight read-only snapshot for HudPanel's map-key night/sunrise dot ring.
        /// Returns false when there is nothing to draw (no active sunrise and no accumulated night
        /// wait). While an automatic sunrise is paused indoors IsSunriseActive is false so the ring
        /// fades out, but the session keeps its progress and resumes when the player returns.
        /// </summary>
        internal static bool TryGetHudProgress(out SunriseHudState state)
        {
            state = default(SunriseHudState);
            Session session = _session;
            if (session != null)
            {
                if (session.Paused || !IsSessionStillValid(session)) return false;
                state.IsSunriseActive = true;
                state.IsPreview = session.Preview;
                state.Progress01 = Mathf.Clamp01(session.Progress);
                state.RemainingSeconds = Mathf.Max(0f, session.Duration - session.Elapsed);
                return true;
            }
            SunriseConfig cfg = Config;
            if (cfg == null || !cfg.Enabled) return false;
            if (_countGame == null || _nightWait.Seconds <= 0.0001f) return false;
            float threshold = Mathf.Max(0.01f, cfg.NightSurviveSeconds);
            state.IsNightWaiting = true;
            state.Progress01 = Mathf.Clamp01(_nightWait.Seconds / threshold);
            state.RemainingSeconds = Mathf.Max(0f, threshold - _nightWait.Seconds);
            return true;
        }

        // ------------------------------------------------------------------ foreground palette

        private static RoomPaletteInfo PaletteInfo(RoomCamera cam)
        {
            RoomPaletteInfo info = new RoomPaletteInfo();
            Room room = cam != null ? cam.room : null;
            if (room == null || room.roomSettings == null)
            {
                info.DayMain = cam != null ? cam.paletteA : 0;
                info.FadePalette = info.DayMain;
                info.Fade = 0f;
                return info;
            }
            info.DayMain = room.roomSettings.Palette;
            info.FadePalette = info.DayMain;
            RoomSettings.FadePalette fadePalette = room.roomSettings.fadePalette;
            if (fadePalette != null)
            {
                info.FadePalette = fadePalette.palette;
                if (fadePalette.fades != null && cam.currentCameraPosition >= 0
                    && cam.currentCameraPosition < fadePalette.fades.Length)
                {
                    info.Fade = Mathf.Clamp01(fadePalette.fades[cam.currentCameraPosition]);
                }
            }
            return info;
        }

        private struct RoomPaletteInfo
        {
            internal int DayMain;
            internal int FadePalette;
            internal float Fade;
        }

        private static void ApplySessionPalette(RoomCamera cam, Session session)
        {
            Room room = cam != null ? cam.room : null;
            if (room == null) return;
            RainCycle cycle = room.world != null ? room.world.rainCycle : null;
            if (cycle == null) return;
            int dusk = cycle.duskPalette;
            int night = cycle.nightPalette;
            RoomPaletteInfo info = PaletteInfo(cam);
            float p = Mathf.Clamp01(session.Progress);
            float nightStrength = Mathf.Clamp01(session.NightStrength);

            // Stage 1: freeze the foreground in the exact vanilla full-night pair/blend. The sky
            // and scatter may move, but the walls and towers must not turn yellow before dawn.
            if (p < PaletteNightEnd)
            {
                cam.ChangeBothPalettes(dusk, night, nightStrength);
                return;
            }

            // 0.30 -> 0.38: leave night with a deliberately tiny dusk graze. The old show blended
            // duskPalette in at full weight from progress 0; keep its peak at ForegroundDuskPeak.
            if (p < PaletteDayStart)
            {
                float blend = Mathf.Lerp(nightStrength, 1f - ForegroundDuskPeak,
                    Smooth01(PaletteNightEnd, PaletteDuskPeakAt, p));
                cam.ChangeBothPalettes(dusk, night, blend);
                return;
            }

            // 0.40 -> 0.62: the room's native day palette arrives. At the hand-over the day weight
            // starts at the small dusk weight that was just showing, so nothing jumps or dims.
            if (p < PaletteDayEnd)
            {
                float day = Mathf.Lerp(ForegroundDuskPeak, 1f,
                    Smooth01(PaletteDayStart, PaletteDayEnd, p));
                cam.ChangeBothPalettes(info.DayMain, night, 1f - day);
                return;
            }

            // 0.62 onward: finish the room's optional fade-palette blend, then use the exact
            // vanilla (Palette, fadePalette, fades[camPos]) triple. paletteBlendStrength keeps its
            // role as the foreground's final completion point (default 0.75).
            float fadeEnd = Mathf.Clamp(session.PaletteStrength, PaletteDayEnd + 0.08f, 0.95f);
            if (p < fadeEnd)
            {
                float fade = Smooth01(PaletteDayEnd, fadeEnd, p);
                cam.ChangeBothPalettes(info.DayMain, info.FadePalette,
                    Mathf.Lerp(0f, info.Fade, fade));
                return;
            }
            cam.ChangeBothPalettes(info.DayMain, info.FadePalette, info.Fade);
        }

        /// <summary>
        /// Replays the cloud colour inputs on the live 32x8 palette texture AFTER the vanilla
        /// UpdateDayNightPalette / ApplyFade work. (0,7) is the sky colour consumed by Cloud.shader
        /// and (1,7) is the fog colour. Stage 1 only slightly warms the sky, zenith pushes both
        /// towards clear warm white, and the override fades completely out over 0.78 -> 1.0. It is
        /// skipped during lightning flashes.
        /// release: over 0.55 -> 0.82 the base is handed from the live palette to the room's captured
        /// native day (0,7)/(1,7) pair, so the warm override returns to this region's real daylight
        /// cloud colours (SL grey-green, LC warm grey, UW cool blue, OE treetop, ...) with no jump.
        /// </summary>
        private static void ApplyPaletteSkyOverride(RoomCamera cam, Session session)
        {
            Room room = cam != null ? cam.room : null;
            if (room == null) return;
            float strength = CloudWarmth(session.Progress);
            if (strength <= 0.001f) return;
            if (LightningFlashActive(room)) return;
            Texture2D texture = cam.currentPalette.texture;
            if (texture == null) return;

            Color baseSky = texture.GetPixel(0, 7);
            Color baseFog = texture.GetPixel(1, 7);
            Color daySky = baseSky;
            Color dayFog = baseFog;
            RoomBinding binding = session.Binding;
            if (binding != null && binding.HasDayPalette)
            {
                daySky = binding.DaySky;
                dayFog = binding.DayFog;
            }
            float handover = Smooth01(0.55f, 0.82f, session.Progress);
            Color skyBase = Color.Lerp(baseSky, daySky, handover);
            Color fogBase = Color.Lerp(baseFog, dayFog, handover);
            Color sky = Color.Lerp(skyBase, CloudWarmthTarget(session.Progress), strength * 0.85f);
            Color fog = Color.Lerp(fogBase, CloudFogTarget(session.Progress), strength * 0.70f);
            sky.a = baseSky.a;
            fog.a = baseFog.a;
            texture.SetPixel(0, 7, sky);
            texture.SetPixel(1, 7, fog);
            texture.Apply(false);
        }

        private static bool LightningFlashActive(Room room)
        {
            if (room == null || room.lightning == null) return false;
            try
            {
                // CurrentLightLevel returns -1 (dark) .. 1 (full flash). Only stand down while the
                // glow is actually visible so the vanilla flash colour is preserved.
                return room.lightning.CurrentLightLevel(0f) > 0.08f;
            }
            catch
            {
                return true;
            }
        }

        private static void ClearCommittedMarkers()
        {
            _committedDay = false;
            _committedGame = null;
            _committedCharacter = null;
            _committedCycleNumber = -1;
        }

        /// <summary>
        /// release: start a genuinely new rain cycle after an automatic sunrise. Uses the vanilla
        /// GlobalRain.ResetRain clean path (GlobalRain.cs:508-528) and then fills the three fields
        /// it leaves alone (Intensity, bulletRainDensity, flood) and the RainCycle fields the
        /// constructor would have set. Room-owned water (originalWaterLevel, waterFlux, shelters)
        /// is never touched: only GlobalRain's dynamic flood/floodSpeed are reset, so permanent
        /// and special-room water returns to its original level.
        /// </summary>
        private static int ResetRainCycleForNewDay(Room room, RainCycle cycle, GlobalRain globalRain,
            out bool hadDeathRain)
        {
            hadDeathRain = globalRain != null && globalRain.deathRain != null;
            int newSunDown = cycle != null ? cycle.sunDownStartTime : -1;
            if (cycle == null) return newSunDown;

            if (globalRain != null)
            {
                bool canUseVanillaReset = room != null && room.game != null
                    && room.game.cameras != null && room.game.cameras.Length > 0
                    && room.game.world != null && room.game.world.rainCycle != null;
                if (canUseVanillaReset)
                {
                    try
                    {
                        // Stops DeathRain, nulls deathRain, clears forceSlowFlood, RumbleSound,
                        // MicroScreenShake, ScreenShake, sets ShaderLight=-1, floodSpeed=0,
                        // drainWorldFlood=0, timer=0, deathRainHasHit=false and calls
                        // cameras[0].hud.rainMeter.ResetHalfTime().
                        globalRain.ResetRain();
                    }
                    catch (Exception ex)
                    {
                        RWProtoPlugin.LogErrorOnce("sunrise-resetrain", ex);
                    }
                }
                // Defensive mirror of the same clean state in case ResetRain could not run (or
                // threw before finishing). No temporary / permanent room water is touched here.
                if (globalRain.deathRain != null)
                {
                    try
                    {
                        if (globalRain.deathRain.globalRain != null)
                        {
                            globalRain.deathRain.globalRain = null;
                        }
                    }
                    catch
                    {
                    }
                    globalRain.deathRain = null;
                }
                globalRain.forceSlowFlood = false;
                globalRain.RumbleSound = 0f;
                globalRain.MicroScreenShake = 0f;
                globalRain.ScreenShake = 0f;
                globalRain.ShaderLight = -1f;
                globalRain.Intensity = 0f;
                globalRain.bulletRainDensity = 0f;
                globalRain.floodSpeed = 0f;
                globalRain.flood = 0f;
                globalRain.drainWorldFlood = 0f;
                globalRain.preCycleRainPulse_Intensity = 0f;
                globalRain.preCycleRainPulse_Scale = 0f;
            }

            cycle.timer = 0;
            cycle.dayNightCounter = 0;
            cycle.deathRainHasHit = false;
            cycle.pause = 0;
            cycle.preTimer = 0;
            cycle.preCycleRainPulse_WaveA = 0f;
            cycle.preCycleRainPulse_WaveB = 0f;
            cycle.preCycleRainPulse_WaveC = 0f;

            // Vanilla RainCycle constructor (RainCycle.cs:326-330):
            // sunDownStartTime = (int)Lerp(baseCycleLength, setup.cycleTimeMax * 60, Range(0.02, 0.045)).
            // cycleLength/baseCycleLength are kept: ResetRain does not change them and the HUD
            // RainMeter's fixed number of circles stays valid.
            int cycleTimeMax = 0;
            if (room != null && room.game != null && room.game.rainWorld != null)
            {
                cycleTimeMax = room.game.rainWorld.setup.cycleTimeMax;
            }
            if (cycleTimeMax < 1)
            {
                // Safe fallback: the constructor's own input is baseCycleLength in tick units;
                // setup.cycleTimeMax is in seconds (baseCycleLength = seconds * 40).
                cycleTimeMax = Mathf.Max(1, cycle.baseCycleLength / 40);
            }
            float fraction = UnityEngine.Random.Range(0.02f, 0.045f);
            newSunDown = SunriseMath.ComputeNewSunDownStartTime(cycle.baseCycleLength, cycleTimeMax, fraction);
            cycle.sunDownStartTime = newSunDown;

            // Refresh the current camera's RainMeter (ResetRain only reaches cameras[0]).
            try
            {
                if (room != null && room.game != null && room.game.cameras != null)
                {
                    for (int i = 0; i < room.game.cameras.Length; i++)
                    {
                        RoomCamera c = room.game.cameras[i];
                        if (c != null && c.hud != null && c.hud.rainMeter != null)
                        {
                            c.hud.rainMeter.ResetHalfTime();
                        }
                    }
                }
            }
            catch (Exception ex)
            {
                RWProtoPlugin.LogErrorOnce("sunrise-rainmeter-reset", ex);
            }
            return newSunDown;
        }

        private static void CommitAuto(RoomCamera cam, Player player, Session session)
        {
            Room room = session.Room;
            RoomBinding binding = session.Binding;
            SunriseConfig cfg = Config;
            bool reset = cfg != null && cfg.ResetRainCycleOnComplete;
            bool reward = cfg != null && cfg.RewardFullPips;
            int prevTimer = -1;
            int cycleLength = -1;
            int newSunDown = -1;
            bool hadDeathRain = false;
            ApplyDayToBinding(binding, room);
            // release: the room is back in daylight; undo the vanilla dusk transition's
            // SkyAndLightBloom.amount = 0 for LC_01A-style rooms (AboveCloudsView + bloom).
            RestoreSkyBloom(binding, room);
            if (room != null && room.world != null)
            {
                RainCycle cycle = room.world.rainCycle;
                if (cycle != null)
                {
                    prevTimer = cycle.timer;
                    cycleLength = cycle.cycleLength;
                    if (reset)
                    {
                        // A real new rain cycle: no int.MaxValue lock, no committed-day marker.
                        newSunDown = ResetRainCycleForNewDay(room, cycle,
                            room.world.game != null ? room.world.game.globalRain : null, out hadDeathRain);
                        ClearCommittedMarkers();
                    }
                    else
                    {
                        // Legacy visual-only fallback (resetRainCycleOnComplete=false): keep the
                        // world day for the rest of this cycle by pushing sun-down out of reach.
                        cycle.dayNightCounter = 0;
                        cycle.sunDownStartTime = int.MaxValue;
                        MarkCommitted(cam);
                    }
                }
                else if (reset)
                {
                    ClearCommittedMarkers();
                }
                else
                {
                    MarkCommitted(cam);
                }
                if (room.roomSettings != null && cam != null)
                {
                    RoomPaletteInfo info = PaletteInfo(cam);
                    cam.ChangeBothPalettes(info.DayMain, info.FadePalette, info.Fade);
                }
            }
            RestoreNativeLight();
            // Sunrise completion always clears the night wait (design note: only death/new cycle/game
            // exit/daylight restore/completion clear it; completion is this point).
            ResetCount();

            HealthConfig health = RWConfig.Current != null ? RWConfig.Current.Health : null;
            Player localPlayer = player;
            RoomCamera localCamera;
            Player currentPlayer;
            if (GameHooks.TryGetLocalPlayerCamera(out currentPlayer, out localCamera) && currentPlayer != null)
            {
                localPlayer = currentPlayer;
            }
            if (reward && localPlayer != null && health != null)
            {
                PlayerArsenal arsenal = WeaponSystem.GetOrCreate(localPlayer);
                if (arsenal != null) arsenal.Health = health.MaxHealth;
            }
            HudConfig hud = RWConfig.Current != null ? RWConfig.Current.Hud : null;
            if (hud != null)
            {
                if (reset && reward)
                {
                    HudPanel.Toast(ModText.ForOnGui("toast.new_day_health"), hud.HealthColor, 1.8f);
                }
                else if (reset)
                {
                    HudPanel.Toast(ModText.ForOnGui("toast.new_day_cycle"), hud.AccentColor, 1.6f);
                }
                else if (reward)
                {
                    HudPanel.Toast(ModText.ForOnGui("toast.sunrise_health"), hud.HealthColor, 1.6f);
                }
            }
            Log("complete", "mode=auto room=" + RoomName(room)
                + " reward=" + (reward ? "true" : "false")
                + " reset=" + (reset ? "true" : "false")
                + " duration=" + session.Duration.ToString("0.0", CultureInfo.InvariantCulture) + "s"
                + " counter_reset=0", 1f);
            if (reset)
            {
                Log("cycle_reset", "room=" + RoomName(room)
                    + " prevTimer=" + prevTimer.ToString(CultureInfo.InvariantCulture)
                    + " cycleLength=" + cycleLength.ToString(CultureInfo.InvariantCulture)
                    + " newSunDown=" + newSunDown.ToString(CultureInfo.InvariantCulture)
                    + " hadDeathRain=" + (hadDeathRain ? "true" : "false"), 0f);
            }
            ClearSession();
            // release: the next tick of this camera logs stage=post (see Tick).
            _commitProbePostPending = true;
            _commitProbePostCamera = cam;
        }

        // ------------------------------------------------------------------ committed-day enforcement

        private static bool IsCommittedCycle(RainWorldGame game)
        {
            if (!_committedDay || game == null || _committedGame != game) return false;
            StoryGameSession story = game.GetStorySession;
            int cycle = story != null && story.saveState != null ? story.saveState.cycleNumber : -1;
            if (cycle != _committedCycleNumber) return false;
            if (story != null && game.StoryCharacter != _committedCharacter) return false;
            return true;
        }

        private static void MarkCommitted(RoomCamera cam)
        {
            _committedDay = true;
            _committedGame = cam != null ? cam.game : null;
            StoryGameSession story = _committedGame != null ? _committedGame.GetStorySession : null;
            _committedCycleNumber = story != null && story.saveState != null ? story.saveState.cycleNumber : -1;
            _committedCharacter = _committedGame != null ? _committedGame.StoryCharacter : null;
        }

        private static void EnforceCommittedDay(RainWorldGame game)
        {
            if (!_committedDay) return;
            if (game == null || _committedGame == null || _committedGame != game)
            {
                _committedDay = false;
                return;
            }
            StoryGameSession story = game.GetStorySession;
            int cycle = story != null && story.saveState != null ? story.saveState.cycleNumber : -1;
            if (cycle != _committedCycleNumber)
            {
                _committedDay = false;
                return;
            }
            if (story != null && game.StoryCharacter != _committedCharacter)
            {
                _committedDay = false;
                return;
            }
            World world = game.world;
            if (world == null) return;
            RainCycle rainCycle = world.rainCycle;
            if (rainCycle == null) return;
            // A timer that went back near the start of the cycle means a new cycle (hibernation or
            // death restart): stop forcing daylight.
            if (rainCycle.cycleLength > 0 && rainCycle.timer < rainCycle.cycleLength / 2)
            {
                _committedDay = false;
                return;
            }
            if (rainCycle.dayNightCounter != 0) rainCycle.dayNightCounter = 0;
            if (rainCycle.sunDownStartTime != int.MaxValue) rainCycle.sunDownStartTime = int.MaxValue;
        }

        // ------------------------------------------------------------------ scene visuals / snapshots

        /// <summary>
        /// Post-update replay for each AboveCloudsView / RoofTopView in the session room. Drives
        /// the native plate cross-fade, the atmosphere / multiply globals and the fade-out of the
        /// night-only spire lights. It never touches nightSky alpha or the baked moon.
        /// </summary>
        private static void ApplySceneVisuals(BackgroundScene scene)
        {
            if (!_visualDriving || _session == null) return;
            if (scene == null || scene.room == null || scene.room != _session.Room) return;

            float p = Mathf.Clamp01(_visualProgress);
            SunriseConfig cfg = Config;
            Color atmosphere;
            Color multiply;
            EvalViewColors(p, _session.Binding, out atmosphere, out multiply);
            float nightExtras = 1f - NightExtrasFade(p);

            SetSkyCrossfade(scene, p, cfg);
            AboveCloudsView above = scene as AboveCloudsView;
            RoofTopView roof = scene as RoofTopView;
            if (above != null)
            {
                above.atmosphereColor = atmosphere;
                if (above.spireLights != null)
                {
                    above.spireLights.alpha = Mathf.Min(above.spireLights.alpha, nightExtras);
                }
                if (above.pebblesLightning != null)
                {
                    above.pebblesLightning.intensityMultiplier =
                        Mathf.Min(above.pebblesLightning.intensityMultiplier, nightExtras);
                }
            }
            else if (roof != null)
            {
                roof.atmosphereColor = atmosphere;
            }

            Shader.SetGlobalVector(RainWorld.ShadPropAboveCloudsAtmosphereColor, atmosphere);
            Shader.SetGlobalVector(RainWorld.ShadPropMultiplyColor, multiply);
        }

        private static void SetSkyCrossfade(BackgroundScene scene, float progress, SunriseConfig cfg)
        {
            AboveCloudsView above = scene as AboveCloudsView;
            if (above != null)
            {
                if (above.daySky != null) above.daySky.alpha = DayAlpha(progress);
                if (above.duskSky != null) above.duskSky.alpha = DuskAlpha(cfg, progress);
                return;
            }
            RoofTopView roof = scene as RoofTopView;
            if (roof != null)
            {
                if (roof.daySky != null) roof.daySky.alpha = DayAlpha(progress);
                if (roof.duskSky != null) roof.duskSky.alpha = DuskAlpha(cfg, progress);
            }
        }

        private static void ApplyDayToBinding(RoomBinding binding, Room room)
        {
            Color day = binding != null ? binding.DayAtmosphere : DefaultDayAtmosphere;
            if (binding != null)
            {
                for (int i = 0; i < binding.Views.Count; i++)
                {
                    BackgroundScene scene = binding.Views[i];
                    if (scene == null || scene.slatedForDeletetion || (room != null && scene.room != room)) continue;
                    AboveCloudsView above = scene as AboveCloudsView;
                    RoofTopView roof = scene as RoofTopView;
                    if (above != null)
                    {
                        if (above.daySky != null) above.daySky.alpha = 1f;
                        if (above.duskSky != null) above.duskSky.alpha = 0f;
                        above.atmosphereColor = day;
                        if (above.spireLights != null) above.spireLights.alpha = 0f;
                        if (above.pebblesLightning != null) above.pebblesLightning.intensityMultiplier = 0f;
                    }
                    else if (roof != null)
                    {
                        if (roof.daySky != null) roof.daySky.alpha = 1f;
                        if (roof.duskSky != null) roof.duskSky.alpha = 0f;
                        roof.atmosphereColor = day;
                    }
                }
            }
            Shader.SetGlobalVector(RainWorld.ShadPropAboveCloudsAtmosphereColor, day);
            Shader.SetGlobalVector(RainWorld.ShadPropMultiplyColor, Color.white);
        }

        private static SceneSnapshot CaptureSnapshot(RoomCamera cam, RoomBinding binding)
        {
            SceneSnapshot snapshot = new SceneSnapshot();
            for (int i = 0; i < binding.Views.Count; i++)
            {
                BackgroundScene scene = binding.Views[i];
                if (scene == null) continue;
                ViewSnapshot view = new ViewSnapshot();
                view.Scene = scene;
                AboveCloudsView above = scene as AboveCloudsView;
                RoofTopView roof = scene as RoofTopView;
                if (above != null)
                {
                    view.Atmosphere = above.atmosphereColor;
                    view.DayAlpha = above.daySky != null ? above.daySky.alpha : 1f;
                    view.DuskAlpha = above.duskSky != null ? above.duskSky.alpha : 0f;
                    view.NightAlpha = above.nightSky != null ? above.nightSky.alpha : 1f;
                    view.SpireLightsAlpha = above.spireLights != null ? above.spireLights.alpha : 0f;
                    view.PebblesIntensity = above.pebblesLightning != null
                        ? above.pebblesLightning.intensityMultiplier : 0f;
                }
                else if (roof != null)
                {
                    view.Atmosphere = roof.atmosphereColor;
                    view.DayAlpha = roof.daySky != null ? roof.daySky.alpha : 1f;
                    view.DuskAlpha = roof.duskSky != null ? roof.duskSky.alpha : 0f;
                    view.NightAlpha = roof.nightSky != null ? roof.nightSky.alpha : 1f;
                }
                snapshot.Views.Add(view);
            }
            snapshot.AtmosphereGlobal = Shader.GetGlobalVector(RainWorld.ShadPropAboveCloudsAtmosphereColor);
            snapshot.MultiplyGlobal = Shader.GetGlobalVector(RainWorld.ShadPropMultiplyColor);
            snapshot.LightDir = Shader.GetGlobalVector(RainWorld.ShadPropLightDirAndPixelSize);
            snapshot.PaletteA = cam.paletteA;
            snapshot.PaletteB = cam.paletteB;
            snapshot.PaletteBlend = cam.paletteBlend;
            RoomSnapshotBloom(cam != null ? cam.room : null, snapshot);
            return snapshot;
        }

        private static void RoomSnapshotBloom(Room room, SceneSnapshot snapshot)
        {
            if (snapshot == null) return;
            RoomSettings.RoomEffect bloom = SkyBloomEffect(room);
            if (bloom == null) return;
            snapshot.HasSkyBloom = true;
            snapshot.SkyBloomAmount = bloom.amount;
        }

        private static void RestoreSnapshotBloom(Room room, SceneSnapshot snapshot, RoomBinding binding)
        {
            RoomSettings.RoomEffect bloom = SkyBloomEffect(room);
            if (bloom == null) return;
            if (snapshot != null && snapshot.HasSkyBloom)
            {
                bloom.amount = snapshot.SkyBloomAmount;
                return;
            }
            // No snapshot capture (older session / effect appeared late): fall back to the
            // room's recorded original so daylight rooms do not lose the glow.
            RestoreSkyBloom(binding, room);
        }

        private static void RestorePreview(RoomCamera cam, Session session)
        {
            try
            {
                if (cam == null || session == null || session.Snapshot == null) return;
                if (session.Room == null || session.Room != cam.room) return;
                SceneSnapshot snapshot = session.Snapshot;
                for (int i = 0; i < snapshot.Views.Count; i++)
                {
                    ViewSnapshot view = snapshot.Views[i];
                    BackgroundScene scene = view.Scene;
                    if (scene == null || scene.slatedForDeletetion) continue;
                    AboveCloudsView above = scene as AboveCloudsView;
                    RoofTopView roof = scene as RoofTopView;
                    if (above != null)
                    {
                        above.atmosphereColor = view.Atmosphere;
                        if (above.daySky != null) above.daySky.alpha = view.DayAlpha;
                        if (above.duskSky != null) above.duskSky.alpha = view.DuskAlpha;
                        if (above.nightSky != null) above.nightSky.alpha = view.NightAlpha;
                        if (above.spireLights != null) above.spireLights.alpha = view.SpireLightsAlpha;
                        if (above.pebblesLightning != null)
                        {
                            above.pebblesLightning.intensityMultiplier = view.PebblesIntensity;
                        }
                    }
                    else if (roof != null)
                    {
                        roof.atmosphereColor = view.Atmosphere;
                        if (roof.daySky != null) roof.daySky.alpha = view.DayAlpha;
                        if (roof.duskSky != null) roof.duskSky.alpha = view.DuskAlpha;
                        if (roof.nightSky != null) roof.nightSky.alpha = view.NightAlpha;
                    }
                }
                Shader.SetGlobalVector(RainWorld.ShadPropAboveCloudsAtmosphereColor, snapshot.AtmosphereGlobal);
                Shader.SetGlobalVector(RainWorld.ShadPropMultiplyColor, snapshot.MultiplyGlobal);
                if (_lightRoom == cam.room)
                {
                    Shader.SetGlobalVector(RainWorld.ShadPropLightDirAndPixelSize, snapshot.LightDir);
                    _lightApplied = false;
                }
                // release: restore the pre-preview SkyAndLightBloom amount (the binding original
                // when the preview began in daylight, vanilla's 0 when it began at night).
                RestoreSnapshotBloom(session.Room, snapshot, session.Binding);
                // release: an echo transition can destroy the camera's palette textures and
                // ChangeBothPalettes/ApplyFade would then call Texture2D.GetPixel on them
                // (LogOutput L3198-3206). Only write the snapshot palettes when the camera, its
                // game process, its room and all three textures are still alive.
                if (!CameraCanRestorePalette(cam)) return;
                if (snapshot.PaletteB == -1)
                {
                    cam.ChangeMainPalette(snapshot.PaletteA);
                }
                else
                {
                    cam.ChangeBothPalettes(snapshot.PaletteA, snapshot.PaletteB, snapshot.PaletteBlend);
                }
            }
            catch (Exception ex)
            {
                RWProtoPlugin.LogErrorOnce("sunrise-restore-preview", ex);
            }
            finally
            {
                // Never leave _session / _visualDriving set, even if the palette write threw.
                RestoreGlobalOverrides(session);
                ClearSession();
            }
        }

        private static bool CameraCanRestorePalette(RoomCamera cam)
        {
            if (cam == null || cam.game == null || !cam.game.processActive || cam.room == null)
            {
                return false;
            }
            Texture2D palette = ReadTextureField(cam, PaletteTextureField);
            Texture2D fadeA = ReadTextureField(cam, FadeTexAField);
            Texture2D fadeB = ReadTextureField(cam, FadeTexBField);
            return palette != null && fadeA != null && fadeB != null;
        }

        private static Texture2D ReadTextureField(RoomCamera cam, FieldInfo field)
        {
            if (cam == null || field == null) return null;
            try
            {
                return field.GetValue(cam) as Texture2D;
            }
            catch
            {
                return null;
            }
        }

        // ------------------------------------------------------------------ dynamic LevelColor shadows

        private static void SyncLightRoom(Room room)
        {
            if (room == _lightRoom) return;
            _lightRoom = room;
            _lightApplied = false;
            _lightNative = ReadNativeLight(room);
        }

        private static Vector4 ReadNativeLight(Room room)
        {
            if (room == null) return Vector4.zero;
            Vector4 current = Shader.GetGlobalVector(RainWorld.ShadPropLightDirAndPixelSize);
            float z = current.z > 0f ? current.z : 0.0007142857f;
            float w = current.w > 0f ? current.w : 0.00125f;
            return new Vector4(room.lightAngle.x, room.lightAngle.y, z, w);
        }

        private static void RestoreNativeLight()
        {
            if (_lightApplied && _lightRoom != null)
            {
                Shader.SetGlobalVector(RainWorld.ShadPropLightDirAndPixelSize, _lightNative);
            }
            _lightApplied = false;
        }

        private static void UpdateDynamicLight(RoomCamera cam)
        {
            Session session = _session;
            if (session != null)
            {
                if (session.Paused)
                {
                    if (_lightApplied) RestoreNativeLight();
                    return;
                }
                if (session.Camera != cam || session.Room != cam.room) return;
                ApplyDynamicLight(session);
                return;
            }
            if (_lightApplied)
            {
                if (_lightRoom != null && cam != null && cam.room == _lightRoom)
                {
                    Shader.SetGlobalVector(RainWorld.ShadPropLightDirAndPixelSize, _lightNative);
                }
                _lightApplied = false;
            }
        }

        private static void ApplyDynamicLight(Session session)
        {
            if (session == null || session.Room == null || _lightRoom != session.Room) return;
            SunriseConfig cfg = Config;
            if (cfg == null || !cfg.DynamicLightAngleEnabled)
            {
                if (_lightApplied) RestoreNativeLight();
                return;
            }

            float maxScale = Mathf.Clamp(cfg.MaxShadowOffsetScale, 1f, 2.5f);
            Vector4 native = session.LightNative;
            Vector2 nativeDir = new Vector2(native.x, native.y);
            float nativeLen = nativeDir.magnitude;
            if (nativeLen < 0.0001f)
            {
                nativeDir = new Vector2(0f, 1f);
                nativeLen = 1f;
            }
            Vector2 nativeUnit = nativeDir / nativeLen;

            // Sun is opposite the moon. Stage 1 holds the low-sun long shadow; sunrise rotates and
            // shortens it; 0.62 -> 0.72 locks the noontime shortest, near-vertical shadow; the
            // cooldown then interpolates only the direction back to room.lightAngle.
            float awayX = session.Binding != null && session.Binding.MoonOnRight ? 1f : -1f;
            float ySign = nativeUnit.y < 0f ? -1f : 1f;
            Vector2 lowDir = new Vector2(awayX, 0.45f * ySign);
            lowDir.Normalize();
            Vector2 noonDir = new Vector2(0f, ySign);

            float p = Mathf.Clamp01(session.Progress);
            Vector2 dir;
            float scale;
            if (p < SunRiseStart)
            {
                dir = lowDir;
                scale = maxScale;
            }
            else if (p < StageZenithEnd)
            {
                float rise;
                if (p < StageSunriseEnd)
                {
                    rise = Mathf.Lerp(0f, 0.55f, Smooth01(SunRiseStart, StageSunriseEnd, p));
                }
                else if (p < NoonLockStart)
                {
                    rise = Mathf.Lerp(0.55f, 0.86f, Smooth01(StageSunriseEnd, NoonLockStart, p));
                }
                else if (p < NoonLockEnd)
                {
                    rise = Mathf.Lerp(0.86f, 1f, Smooth01(NoonLockStart, NoonLockEnd, p));
                }
                else
                {
                    rise = 1f;
                }
                dir = Vector2.Lerp(lowDir, noonDir, rise);
                if (dir.sqrMagnitude < 0.000001f) dir = noonDir;
                dir.Normalize();
                scale = Mathf.Lerp(maxScale, 1f, rise);
            }
            else
            {
                float back = Smooth01(StageZenithEnd, 1f, p);
                dir = Vector2.Lerp(noonDir, nativeUnit, back);
                if (dir.sqrMagnitude < 0.000001f) dir = nativeUnit;
                dir.Normalize();
                scale = 1f;
            }

            Vector2 xy = dir * (nativeLen * scale);
            Shader.SetGlobalVector(RainWorld.ShadPropLightDirAndPixelSize,
                new Vector4(xy.x, xy.y, native.z, native.w));
            _lightApplied = true;
        }

        // ------------------------------------------------------------------ runtime textures

        private static FAtlasElement ScatterElement()
        {
            if (_scatterElement != null && _scatterTexture != null) return _scatterElement;
            _scatterTexture = BuildScatterTexture();
            _scatterAtlas = MakeAtlas("aigame2_sunrise_scatter", _scatterTexture, 9101);
            _scatterElement = _scatterAtlas.elements[0];
            _scatterElement.atlas = _scatterAtlas;
            _scatterElement.atlasIndex = _scatterAtlas.index;
            return _scatterElement;
        }

        private static FAtlasElement SunElement()
        {
            if (_sunElement != null && _sunTexture != null) return _sunElement;
            _sunTexture = BuildSunTexture();
            _sunAtlas = MakeAtlas("aigame2_sunrise_sun", _sunTexture, 9102);
            _sunElement = _sunAtlas.elements[0];
            _sunElement.atlas = _sunAtlas;
            _sunElement.atlasIndex = _sunAtlas.index;
            return _sunElement;
        }

        private static FAtlasElement ZenithElement()
        {
            if (_zenithElement != null && _zenithTexture != null) return _zenithElement;
            _zenithTexture = BuildZenithTexture();
            _zenithAtlas = MakeAtlas("aigame2_sunrise_zenith", _zenithTexture, 9103);
            _zenithElement = _zenithAtlas.elements[0];
            _zenithElement.atlas = _zenithAtlas;
            _zenithElement.atlasIndex = _zenithAtlas.index;
            return _zenithElement;
        }

        private static FAtlas MakeAtlas(string name, Texture2D texture, int fallbackIndex)
        {
            if (Futile.atlasManager != null)
            {
                // Register through the vanilla manager so the atlas gets a unique index. The
                // renderer batches by atlas.index, so a shared index would corrupt other sprites.
                FAtlas existing = Futile.atlasManager.GetAtlasWithName(name);
                if (existing != null) return existing;
                return Futile.atlasManager.LoadAtlasFromTexture(name, texture, false);
            }
            return new FAtlas(name, texture, fallbackIndex, false);
        }

        private static float Clamp01(float value)
        {
            return value < 0f ? 0f : (value > 1f ? 1f : value);
        }

        /// <summary>
        /// release: 683x384 high-resolution smooth, asymmetric dawn scatter. Bright golden-orange on
        /// the sun side at the horizon, arcing up and away into a cold, dim steel-blue; the far/top
        /// side is suppressed. A deterministic 4x4 Bayer ordered dither (+/-1.5/255 on R,G,B,A)
        /// breaks 8-bit banding without hash noise. The sun is authored on the LEFT at (0.24, 0.30);
        /// the sprite is mirrored for sun-right rooms.
        /// </summary>
        private static Texture2D BuildScatterTexture()
        {
            Texture2D texture = new Texture2D(ScatterWidth, ScatterHeight, TextureFormat.RGBA32, false);
            texture.filterMode = FilterMode.Bilinear;
            texture.wrapMode = TextureWrapMode.Clamp;
            Color[] pixels = new Color[ScatterWidth * ScatterHeight];
            for (int y = 0; y < ScatterHeight; y++)
            {
                float v = (y + 0.5f) / ScatterHeight;
                for (int x = 0; x < ScatterWidth; x++)
                {
                    float u = (x + 0.5f) / ScatterWidth;
                    float dx = u - ScatterSunU;
                    float dy = v - ScatterSunV;
                    float far = Clamp01((u - ScatterSunU) / 0.76f);
                    float high = Clamp01((v - ScatterSunV) / 0.70f);

                    float rx = dx / Mathf.Lerp(0.42f, 0.58f, far);
                    float ry = dy / Mathf.Lerp(0.30f, 0.18f, high);
                    float arc = Mathf.Exp(-(rx * rx + ry * ry) * 2.2f);
                    float band = Mathf.Exp(-(dy / 0.105f) * (dy / 0.105f))
                        * Mathf.Exp(-Mathf.Max(dx, 0f) / 0.62f * 1.1f)
                        * (dx < 0f ? Mathf.Exp(-Mathf.Abs(dx) / 0.14f) : 1f);

                    float glow = Clamp01(arc * 0.85f + band * 0.55f);
                    float cool = Clamp01(0.75f * high + 0.55f * far - 0.12f);
                    Color warm = Color.Lerp(Rgb(255, 186, 104), Rgb(255, 222, 154),
                        Clamp01(1f - Mathf.Abs(dx) / 0.5f));
                    Color cold = Rgb(70, 100, 150);
                    Color color = Color.Lerp(warm, cold, cool * 0.85f);
                    float alpha = glow * Mathf.Lerp(1f, 0.35f, Clamp01(high * 0.8f + far * 0.25f)) * 0.90f;

                    float d = SunriseMath.BayerOffset(x, y);
                    pixels[y * ScatterWidth + x] = new Color(
                        Clamp01(color.r + d), Clamp01(color.g + d), Clamp01(color.b + d),
                        Clamp01(alpha + d));
                }
            }
            texture.SetPixels(pixels);
            texture.Apply(false);
            return texture;
        }

        /// <summary>
        /// release: 128x128 circular sun. A clean radial falloff (no horizontal band, no heavy
        /// concentric rings): a compact near-white gaussian core on top of a smooth radial halo
        /// that reaches exactly zero at the inscribed-circle edge, so the sprite never shows a
        /// hard texture cut-off. It is tinted by the BackgroundAdditive vertex colour envelope.
        /// The sprite is drawn with equal width and height (1:1 scale) so the disc stays round.
        /// </summary>
        private static Texture2D BuildSunTexture()
        {
            Texture2D texture = new Texture2D(SunWidth, SunHeight, TextureFormat.RGBA32, false);
            texture.filterMode = FilterMode.Bilinear;
            texture.wrapMode = TextureWrapMode.Clamp;
            Color[] pixels = new Color[SunWidth * SunHeight];
            for (int y = 0; y < SunHeight; y++)
            {
                float v = (y + 0.5f) / SunHeight;
                for (int x = 0; x < SunWidth; x++)
                {
                    float u = (x + 0.5f) / SunWidth;
                    float dx = u - 0.5f;
                    float dy = v - 0.5f;

                    // Round radial sun shared with the offline self-test: compact bright core +
                    // smooth outer halo that is exactly 0 at the inscribed-circle edge r = 0.5.
                    float alpha = SunriseMath.SunDiscAlpha(dx, dy);

                    // Near-white core blending to a warm outer halo.
                    float white = SunriseMath.SunCoreWhiteness(dx, dy);
                    Color color = Color.Lerp(Rgb(255, 186, 112), Rgb(255, 250, 238), white);

                    float d = SunriseMath.BayerOffset(x, y);
                    pixels[y * SunWidth + x] = new Color(
                        Clamp01(color.r + d), Clamp01(color.g + d), Clamp01(color.b + d),
                        Clamp01(alpha + d));
                }
            }
            texture.SetPixels(pixels);
            texture.Apply(false);
            return texture;
        }

        /// <summary>
        /// release: 342x192 soft top-of-sky diffuse glow. It is deliberately featureless (no core,
        /// no rings) so that when stretched across the upper screen it reads as zenith-at-noon
        /// warm-white light (#FFF4E0) rather than a second sun. The vertex alpha envelope is
        /// zenithGlowStrength * zenith window, trimmed by ZenithPeakScale.
        /// </summary>
        private static Texture2D BuildZenithTexture()
        {
            Texture2D texture = new Texture2D(ZenithWidth, ZenithHeight, TextureFormat.RGBA32, false);
            texture.filterMode = FilterMode.Bilinear;
            texture.wrapMode = TextureWrapMode.Clamp;
            Color[] pixels = new Color[ZenithWidth * ZenithHeight];
            for (int y = 0; y < ZenithHeight; y++)
            {
                float v = (y + 0.5f) / ZenithHeight;
                for (int x = 0; x < ZenithWidth; x++)
                {
                    float u = (x + 0.5f) / ZenithWidth;
                    float dx = u - 0.5f;
                    float ry = (v - 0.42f) / 0.38f;
                    float rx = dx / 0.46f;
                    float dome = Mathf.Exp(-(rx * rx + ry * ry) * 2.0f);
                    float alpha = Clamp01(dome * 0.85f);

                    float d = SunriseMath.BayerOffset(x, y);
                    pixels[y * ZenithWidth + x] = new Color(
                        Clamp01(ZenithWhite.r + d), Clamp01(ZenithWhite.g + d),
                        Clamp01(ZenithWhite.b + d), Clamp01(alpha + d));
                }
            }
            texture.SetPixels(pixels);
            texture.Apply(false);
            return texture;
        }

        // ------------------------------------------------------------------ logging

        private static string RoomName(Room room)
        {
            if (room == null || room.abstractRoom == null) return "?";
            return string.IsNullOrEmpty(room.abstractRoom.name) ? "?" : room.abstractRoom.name;
        }

        private static void Log(string evt, string detail, float minInterval)
        {
            try
            {
                float now = Time.unscaledTime;
                float last;
                if (LogTimes.TryGetValue(evt, out last) && now - last < minInterval) return;
                LogTimes[evt] = now;
                string line = "[sunrise] event=" + evt;
                if (!string.IsNullOrEmpty(detail)) line += " " + detail;
                RWProtoPlugin.InfoLog(line);
            }
            catch
            {
            }
        }

        // release: one read-only line per stage, emitted through the normal Log() path:
        //   [sunrise] event=commit_probe stage=<pre|post> room=... palA=... palB=... blend=...
        //             darkPal=... sky=... fog=... darkness=... shaderLight=... dayNight=...
        // stage=pre is the last automatic frame (progress >= 0.995, before CommitAuto);
        // stage=post is the next tick of the same camera after CommitAuto completed. No visual
        // state is written here.
        private static void LogCommitProbe(string stage, RoomCamera cam)
        {
            try
            {
                Room room = cam != null ? cam.room : null;
                int palA = cam != null ? cam.paletteA : -1;
                int palB = cam != null ? cam.paletteB : -1;
                float blend = cam != null ? cam.paletteBlend : -1f;
                float darkPal = 0f;
                if (cam != null && DarkPaletteProperty != null)
                {
                    try
                    {
                        object value = DarkPaletteProperty.GetValue(cam, null);
                        if (value is float) darkPal = (float)value;
                    }
                    catch
                    {
                    }
                }
                RoomPalette palette = cam != null ? cam.currentPalette : default(RoomPalette);
                float shaderLight = -999f;
                if (room != null && room.world != null && room.world.game != null
                    && room.world.game.globalRain != null)
                {
                    shaderLight = room.world.game.globalRain.ShaderLight;
                }
                int dayNight = -1;
                if (room != null && room.world != null && room.world.rainCycle != null)
                {
                    dayNight = room.world.rainCycle.dayNightCounter;
                }
                Log("commit_probe",
                    "stage=" + stage
                    + " room=" + RoomName(room)
                    + " palA=" + palA.ToString(CultureInfo.InvariantCulture)
                    + " palB=" + palB.ToString(CultureInfo.InvariantCulture)
                    + " blend=" + blend.ToString("0.000", CultureInfo.InvariantCulture)
                    + " darkPal=" + darkPal.ToString("0.000", CultureInfo.InvariantCulture)
                    + " sky=(" + ColorLog(palette.skyColor) + ")"
                    + " fog=(" + ColorLog(palette.fogColor) + ")"
                    + " darkness=" + palette.darkness.ToString("0.000", CultureInfo.InvariantCulture)
                    + " shaderLight=" + shaderLight.ToString("0.000", CultureInfo.InvariantCulture)
                    + " dayNight=" + dayNight.ToString(CultureInfo.InvariantCulture),
                    0f);
            }
            catch (Exception ex)
            {
                RWProtoPlugin.LogErrorOnce("sunrise-commit-probe", ex);
            }
        }

        // ------------------------------------------------------------------ additive scatter / sun / zenith element

        private sealed class SkyElement : BackgroundScene.BackgroundSceneElement
        {
            private readonly RoomBinding _binding;
            private FSprite _scatter;
            private FSprite _sun;
            private FSprite _zenith;

            internal SkyElement(BackgroundScene scene, RoomBinding binding, float depth)
                : base(scene, Vector2.zero, depth)
            {
                _binding = binding;
            }

            public override void InitiateSprites(RoomCamera.SpriteLeaser sLeaser, RoomCamera rCam)
            {
                FShader shader = rCam != null && rCam.game != null && rCam.game.rainWorld != null
                    ? rCam.game.rainWorld.Shaders["BackgroundAdditive"]
                    : FShader.defaultShader;

                _scatter = new FSprite(ScatterElement());
                if (shader != null) _scatter.shader = shader;
                _scatter.anchorX = 0.5f;
                _scatter.anchorY = 0.5f;
                _scatter.isVisible = false;

                _sun = new FSprite(SunElement());
                if (shader != null) _sun.shader = shader;
                _sun.anchorX = 0.5f;
                _sun.anchorY = 0.5f;
                _sun.isVisible = false;

                _zenith = new FSprite(ZenithElement());
                if (shader != null) _zenith.shader = shader;
                _zenith.anchorX = 0.5f;
                _zenith.anchorY = 0.5f;
                _zenith.isVisible = false;

                sLeaser.sprites = new[] { _scatter, _sun, _zenith };
                AddToContainer(sLeaser, rCam, null);
            }

            public override void DrawSprites(RoomCamera.SpriteLeaser sLeaser, RoomCamera rCam,
                float timeStacker, Vector2 camPos)
            {
                if (sLeaser == null || sLeaser.sprites == null || _scatter == null || _sun == null
                    || _zenith == null)
                {
                    base.DrawSprites(sLeaser, rCam, timeStacker, camPos);
                    return;
                }
                if (!IsVisualActive(_binding))
                {
                    _scatter.isVisible = false;
                    _sun.isVisible = false;
                    _zenith.isVisible = false;
                    base.DrawSprites(sLeaser, rCam, timeStacker, camPos);
                    return;
                }

                Vector2 screen = rCam != null && rCam.game != null && rCam.game.rainWorld != null
                    ? rCam.game.rainWorld.screenSize
                    : new Vector2(1366f, 768f);
                float width = Mathf.Max(320f, screen.x);
                float height = Mathf.Max(240f, screen.y);
                float p = Mathf.Clamp01(_visualProgress);
                bool sunOnRight = _binding != null && !_binding.MoonOnRight;
                float zenithT = Smooth01(StageSunriseEnd, StageZenithEnd, p);

                float scatterAlpha = ScatterAlpha(p);
                if (scatterAlpha > 0.001f)
                {
                    // The bright region climbs and spreads as noon approaches, while the texture
                    // tint moves from dawn gold to the clear warm white keyed by the specification.
                    float scatterScale = 1f + 0.22f * zenithT;
                    _scatter.isVisible = true;
                    _scatter.x = width * 0.5f;
                    _scatter.y = height * 0.5f + height * 0.12f * zenithT;
                    _scatter.width = width * scatterScale;
                    _scatter.height = height * scatterScale;
                    if (sunOnRight) _scatter.scaleX = -_scatter.scaleX;
                    Color tint = Color.Lerp(DawnScatterTint, ZenithWhite, zenithT);
                    _scatter.color = new Color(
                        tint.r * scatterAlpha, tint.g * scatterAlpha, tint.b * scatterAlpha, 1f);
                }
                else
                {
                    _scatter.isVisible = false;
                }

                float sunAlpha = SunAlpha(p);
                if (sunAlpha > 0.001f)
                {
                    float rise = Smooth01(SunRiseStart, NoonLockStart, p);
                    float sunY = Mathf.Lerp(height * 0.16f, height * 0.92f, rise);
                    if (p > NoonLockStart)
                    {
                        sunY = Mathf.Lerp(height * 0.92f, height * 1.12f,
                            Smooth01(NoonLockStart, 0.75f, p));
                    }
                    float arc = Smooth01(SunRiseStart, 0.75f, p);
                    float sunFraction = Mathf.Lerp(ScatterSunU, ScatterSunU + 0.12f, arc);
                    float sunX = sunOnRight ? width * (1f - sunFraction) : width * sunFraction;
                    float displayWidth = Mathf.Max(140f, height * 0.32f);
                    _sun.isVisible = true;
                    _sun.x = sunX;
                    _sun.y = sunY;
                    // release: the 128x128 source is drawn at a 1:1 pixel scale (equal width and
                    // height), so scaleX == scaleY and the sun can never be flattened back into
                    // an ellipse by the sprite.
                    _sun.width = displayWidth;
                    _sun.height = displayWidth;
                    _sun.color = new Color(sunAlpha, sunAlpha, sunAlpha, 1f);
                }
                else
                {
                    _sun.isVisible = false;
                }

                float zenithAlpha = ZenithGlowAlpha(Config, p);
                if (zenithAlpha > 0.001f)
                {
                    _zenith.isVisible = true;
                    _zenith.x = width * 0.5f;
                    _zenith.y = height * 0.90f;
                    _zenith.width = width * 1.20f;
                    _zenith.height = height * 0.68f;
                    _zenith.color = new Color(
                        ZenithWhite.r * zenithAlpha, ZenithWhite.g * zenithAlpha,
                        ZenithWhite.b * zenithAlpha, 1f);
                }
                else
                {
                    _zenith.isVisible = false;
                }

                base.DrawSprites(sLeaser, rCam, timeStacker, camPos);
            }
        }

        private static bool IsVisualActive(RoomBinding binding)
        {
            return _visualDriving && _session != null && binding != null && _session.Binding == binding;
        }
    }

    /// <summary>release read-only snapshot consumed by HudPanel.DrawHud for the night-countdown ring.</summary>
    internal struct SunriseHudState
    {
        internal bool IsNightWaiting;
        internal bool IsSunriseActive;
        internal bool IsPreview;
        internal float Progress01;
        internal float RemainingSeconds;
    }
}
