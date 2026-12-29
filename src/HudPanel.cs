using System;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using RWCustom;
using UnityEngine;

namespace AIGame2.RWProto
{
    /// <summary>
    /// release native Rain World style HUD. Everything (bottom-left HUD, toast, weapon wheel and
    /// top-right inventory) is drawn in one OnGUI pass with the existing Screen.height / 768f
    /// reference scale; no Futile FLabel bitmap text is used anywhere. The visual language is
    /// vanilla FoodMeter / Remix-menu: a soft radial dark backing, off-white geometric health
    /// pips, a pure-white weapon silhouette, a 2px reload hairline, and charcoal menu plates
    /// with thin off-white borders and corner ticks. All procedural textures and weapon icon
    /// silhouettes are cached and destroyed in Shutdown; text is cached so repaint frames do
    /// not allocate. Hide gates for menus / pause / transitions / echoes / void sea / death
    /// screen are unchanged.
    /// </summary>
    internal static class HudPanel
    {
        // ------------------------------------------------------------------ palette

        private static readonly Color PipFullColor = new Color(0.9411765f, 0.9333333f, 0.9019608f, 1f); // #F0EEE6
        private static readonly Color PipRingColor = new Color(0.9019608f, 0.8941177f, 0.8627451f, 0.4f); // #E6E4DC66
        private static readonly Color PipLowColor = new Color(0.8509804f, 0.3254902f, 0.3098039f, 1f); // #D9534F
        private static readonly Color SilhouetteColor = new Color(0.9490196f, 0.9411765f, 0.9098039f, 1f); // #F2F0E8
        private static readonly Color AmmoLowColor = new Color(0.8784314f, 0.3529412f, 0.3333333f, 1f); // #E05A55
        private static readonly Color MenuFillColor = new Color(0.04705882f, 0.05490196f, 0.07058824f, 0.8470588f); // #0C0E12D8
        private static readonly Color MenuBorderColor = new Color(0.9176471f, 0.9098039f, 0.8784314f, 0.8f); // #EAE8E0CC
        private static readonly Color SlotFillColor = new Color(0.09f, 0.1f, 0.12f, 0.55f);
        private static readonly Color SlotHighlightBorderColor = new Color(1f, 1f, 1f, 0.95f);
        private static readonly Color SlotIdleBorderColor = new Color(0.9176471f, 0.9098039f, 0.8784314f, 0.28f);
        private static readonly Color SlotsWhite = new Color(0.96f, 0.955f, 0.93f, 1f);
        private static readonly Color MedDimColor = new Color(0.72f, 0.71f, 0.69f, 0.38f);
        private static readonly Color ReloadTrackColor = new Color(0f, 0f, 0f, 0.35f);

        private const int MaxPips = 12;
        private const int MaxWeaponRows = 3;
        private const float PipPopSeconds = 0.25f;
        private const float FadeOutSeconds = 0.6f;
        private const float FadeInSeconds = 0.12f;
        private const float ToastFadeInSeconds = 0.15f;
        private const float ToastFadeOutSeconds = 0.25f;
        // release: visible labels are ModText keys; ForOnGui() applies the CJK-font fallback.
        private const string ReloadTextKey = "hud.reload";
        private const string InventoryTitleKey = "hud.inventory";

        // release: the HUD silhouette is cropped to its visible pixels at load time and then
        // mapped by WeaponIconLayout (14 logical units tall, 56 units max width, pixel-snapped).
        // The bottom-left HUD, the weapon wheel and the inventory now share that one fitter, so
        // the wide shotgun silhouette (36x9 visible) is the same size and crispness in all three.
        // These are logical HUD units, multiplied by the existing Screen.height / 768 scale.
        private const float MainWeaponIconAreaWidth = 80f;
        private const float MainWeaponIconRowHeight = 34f;
        // release: caches below store localized text; reset them when the OnGUI language flips.
        private static bool _lastOnGuiChinese;

        // release: 12-dot night-wait / sunrise ring beside the bottom-left HUD. Reuses the cached
        // anti-aliased pip textures and the same Screen.height/768 scale as the rest of the HUD.
        private const int NightRingDots = 12;
        private const float NightRingFadeInSeconds = 0.22f;
        private const float NightRingFadeOutSeconds = 0.35f;
        private const float NightRingRadiusUnits = 30f;
        private const float NightRingDotUnits = 6f;
        private const float NightRingGapUnits = 12f;
        private static readonly Color NightRingSunriseColor = new Color(1f, 0.84705882f, 0.60784314f, 1f); // #FFD89B

        // ------------------------------------------------------------------ runtime state

        private static bool _guiVisible;
        private static bool _hudVisible;
        private static bool _inventoryOpen;
        private static bool _readyLogged;
        private static float _hudScale = 1f;
        private static Rect _hudRect;
        private static float _hudAlpha = 1f;
        // release: which bottom-left HUD rows are currently visible.
        private static bool _weaponsVisible = true;
        private static bool _healthVisible = true;

        // Last drawn model (references only, refreshed each UpdateInternal).
        private static PlayerArsenal _arsenal;
        private static WeaponDef _weaponDef;
        private static WeaponState _weaponState;
        private static HealthConfig _healthCfg;
        private static int _pips;
        private static int _segments = 3;
        private static WeaponIcon _currentIcon;

        // Activity / fade tracking.
        private static bool _activityInitialized;
        private static float _lastActivityTime;
        private static int _lastWeaponIndex = -1;
        private static float _lastHealth = -1f;
        private static int _lastMedkits = -1;
        private static int _lastMag = -1;
        private static int _lastReserve = -1;
        private static bool _lastReloading;

        // Health pip change pop.
        private static int _lastPips = -1;
        private static int _lastSegments = -1;
        private static readonly float[] _pipPopStart = NewPopArray();

        // Toast.
        private static string _toast;
        private static float _toastStart;
        private static float _toastUntil;
        private static Color _toastColor = Color.white;
        private static bool _toastVisible;
        private static string _toastText = "";
        private static float _toastAlpha;

        // release night-countdown ring state (snapshot refreshed each UpdateInternal).
        private static float _nightRingAlpha;
        private static float _nightRingTargetAlpha;
        private static bool _nightRingHasState;
        private static bool _nightRingMapHeld;
        private static SunriseHudState _nightRingState;
        private static string _nightRingCountdownText = "";
        private static int _nightRingCachedSeconds = int.MinValue;

        // Cached text (rebuilt only when the underlying value changes).
        private static bool _ammoCacheValid;
        private static int _ammoCacheMag = int.MinValue;
        private static int _ammoCacheReserve = int.MinValue;
        private static string _ammoMagText = "";
        private static string _ammoReserveText = "";
        private static string _ammoMeasureMag;
        private static string _ammoMeasureReserve;
        private static float _ammoMeasureFontPx = -1f;
        private static float _ammoMagWidth;
        private static float _ammoReserveWidth;
        private static bool _medCacheValid;
        private static int _medCache = int.MinValue;
        private static string _medText = "";
        private static string _medMeasureText;
        private static float _medMeasureFontPx = -1f;
        private static float _medMeasureWidth;

        private static readonly string[] _invRowText = { "", "", "" };
        private static readonly WeaponIcon[] _invIcons = new WeaponIcon[MaxWeaponRows];
        private static readonly string[] _invCacheName = new string[MaxWeaponRows];
        private static readonly int[] _invCacheMag = new int[MaxWeaponRows];
        private static readonly int[] _invCacheReserve = new int[MaxWeaponRows];
        private static readonly bool[] _invCacheCurrent = new bool[MaxWeaponRows];
        private static int _invCacheCount = -1;

        private static readonly string[] _wheelName = { "", "", "" };
        private static readonly string[] _wheelAmmo = { "", "", "" };
        private static readonly WeaponIcon[] _wheelIcons = new WeaponIcon[MaxWeaponRows];
        private static readonly string[] _wheelCacheName = new string[MaxWeaponRows];
        private static readonly int[] _wheelCacheMag = new int[MaxWeaponRows];
        private static readonly int[] _wheelCacheReserve = new int[MaxWeaponRows];
        private static string _wheelHintText = "";
        private static KeyCode _wheelHintPrimary = KeyCode.None;
        private static KeyCode _wheelHintSecondary = KeyCode.None;
        private static bool _wheelHintValid;

        // Procedural / asset textures.
        private static Texture2D _glowTex;
        private static Texture2D _pipFullTex;
        private static Texture2D _pipRingTex;
        private static Texture2D _crossTex;
        private static bool _texturesReady;
        private static readonly Dictionary<string, WeaponIcon> _weaponIcons =
            new Dictionary<string, WeaponIcon>(StringComparer.Ordinal);

        private static GUIStyle _style;
        private static Font _defaultStyleFont;

        private sealed class WeaponIcon
        {
            internal string Key;
            internal Texture2D Silhouette;
            internal Texture2D Shadow;
            internal int Width;
            internal int Height;
            internal bool Fallback;
        }

        internal static bool Initialized { get { return _texturesReady; } }
        internal static bool InventoryOpen { get { return _inventoryOpen; } }

        private static float[] NewPopArray()
        {
            float[] a = new float[MaxPips];
            for (int i = 0; i < a.Length; i++) a[i] = -999f;
            return a;
        }

        // ------------------------------------------------------------------ public API

        internal static void ToggleInventory()
        {
            _inventoryOpen = !_inventoryOpen;
        }

        internal static void Toast(string message, Color color, float seconds = -1f)
        {
            // release: LootDrops/CorpseCarving are outside this file's scope but emit a
            // few fixed toasts; translate those exact legacy shapes here. Already-localized text
            // passes through unchanged.
            _toast = ModText.LocalizeLegacyToast(message, ModText.OnGuiIsChinese);
            _toastColor = color;
            float duration = seconds > 0f ? seconds : RWConfig.Current.Hud.ToastSeconds;
            float now = Time.unscaledTime;
            _toastStart = now;
            _toastUntil = now + Mathf.Max(0.2f, duration);
        }

        internal static void Suspend()
        {
            _guiVisible = false;
            _hudVisible = false;
            _inventoryOpen = false;
            _toast = null;
            _toastUntil = 0f;
            _toastStart = 0f;
            _toastVisible = false;
            _toastAlpha = 0f;
            _activityInitialized = false;
            _hudAlpha = 1f;
            _lastPips = -1;
            _lastSegments = -1;
            _weaponsVisible = true;
            _healthVisible = true;
            ResetPipPops();
            ResetNightRing();
        }

        internal static void Shutdown()
        {
            DisposeTextures();
            _inventoryOpen = false;
            _toast = null;
            _toastUntil = 0f;
            _toastStart = 0f;
            _toastVisible = false;
            _toastAlpha = 0f;
            _readyLogged = false;
            _guiVisible = false;
            _hudVisible = false;
            _activityInitialized = false;
            _hudAlpha = 1f;
            _lastPips = -1;
            _lastSegments = -1;
            _weaponsVisible = true;
            _healthVisible = true;
            _arsenal = null;
            _weaponDef = null;
            _weaponState = null;
            _healthCfg = null;
            _currentIcon = null;
            _ammoCacheValid = false;
            _medCacheValid = false;
            _invCacheCount = -1;
            _wheelHintValid = false;
            ResetPipPops();
            ResetNightRing();
        }

        internal static void Update(float deltaTime)
        {
            try
            {
                UpdateInternal(deltaTime);
            }
            catch (Exception ex)
            {
                HideHud();
                RWProtoPlugin.LogErrorOnce("hud-update", ex);
            }
        }

        private static void HideHud()
        {
            _guiVisible = false;
            _hudVisible = false;
            _inventoryOpen = false;
            _activityInitialized = false;
            _hudAlpha = 1f;
            _lastPips = -1;
            _lastSegments = -1;
            _weaponsVisible = true;
            _healthVisible = true;
            ResetPipPops();
            ResetNightRing();
        }

        private static void UpdateInternal(float deltaTime)
        {
            HudConfig hud = RWConfig.Current.Hud;
            if (!hud.Enabled)
            {
                if (_guiVisible || _hudVisible) Suspend();
                return;
            }
            Player player;
            RoomCamera camera;
            if (!GameHooks.TryGetLocalPlayerCamera(out player, out camera) || camera == null
                || camera.room == null || player == null)
            {
                HideHud();
                return;
            }
            if (!GameHooks.IsGameplayActive() || IsHudSuppressed(player, camera))
            {
                HideHud();
                return;
            }

            PlayerArsenal arsenal = WeaponSystem.GetOrCreate(player);
            WeaponDef def = WeaponSystem.CurrentDef(arsenal);
            WeaponState state = arsenal != null ? arsenal.CurrentState : null;
            if (arsenal == null)
            {
                HideHud();
                return;
            }

            // release: weapons and health are independent HUD rows. In normal mode the
            // weapon row is hidden but the health buffer / medkit row stays when health.enabled.
            bool weaponsActive = WeaponSystem.WeaponsActive;
            bool showWeapons = WeaponModeRules.ShouldShowWeaponHud(weaponsActive) && def != null && state != null;
            HealthConfig healthCfg = RWConfig.Current.Health;
            bool showHealth = WeaponModeRules.ShouldShowHealthHud(healthCfg.Enabled);

            float screenW = Screen.width;
            float screenH = Screen.height;
            if (screenW <= 1f || screenH <= 1f)
            {
                HideHud();
                return;
            }
            int segments = Mathf.Clamp(healthCfg.HealthSegments, 1, MaxPips);
            float scale = Mathf.Clamp(screenH / 768f, 0.75f, 1.8f);
            float panelW = Mathf.Min(hud.PanelWidth * scale, screenW);
            float panelH = Mathf.Min(hud.PanelHeight * scale, screenH);
            float panelX = Mathf.Clamp(hud.MarginX * scale, 0f, Mathf.Max(0f, screenW - panelW));
            float panelY = Mathf.Clamp(screenH - hud.MarginY * scale - panelH, 0f,
                Mathf.Max(0f, screenH - panelH));

            _hudScale = scale;
            _hudRect = new Rect(panelX, panelY, panelW, panelH);
            float now = Time.unscaledTime;

            // Toasts are independent of the HUD rows, so the F6 mode-switch message is visible
            // even when both the weapon row and the health row are hidden.
            UpdateToast(now);
            _weaponsVisible = showWeapons;
            _healthVisible = showHealth;

            if (!showWeapons && !showHealth)
            {
                _hudVisible = false;
                _inventoryOpen = false;
                _weaponDef = null;
                _weaponState = null;
                _currentIcon = null;
                _guiVisible = true;
                return;
            }

            _arsenal = arsenal;
            _weaponDef = showWeapons ? def : null;
            _weaponState = showWeapons ? state : null;
            _healthCfg = healthCfg;
            _segments = segments;
            _pips = HealthMath.PipsFromHealth(arsenal.Health, healthCfg.MaxHealth, segments);

            EnsureTextures();
            _currentIcon = showWeapons ? GetWeaponIcon(def) : null;

            bool onGuiChinese = ModText.OnGuiIsChinese;
            if (onGuiChinese != _lastOnGuiChinese)
            {
                _lastOnGuiChinese = onGuiChinese;
                _invCacheCount = -1;
                _wheelHintValid = false;
                _nightRingCachedSeconds = int.MinValue;
                for (int i = 0; i < MaxWeaponRows; i++)
                {
                    _invCacheName[i] = null;
                    _wheelCacheName[i] = null;
                    _wheelHintText = "";
                }
            }

            DetectPipChanges(_pips, segments, now);
            // Weapon-owned caches/fade only see weapon state while the weapon row is visible;
            // in normal mode the health-only HUD must not be kept awake by stale ammo state.
            WeaponState hudState = showWeapons ? state : null;
            WeaponDef hudDef = showWeapons ? def : null;
            UpdateActivity(arsenal, hudState, now);
            UpdateFade(hud, hudState, hudDef, now, deltaTime);
            UpdateCachedStrings(arsenal, hudState);
            UpdateNightRing(player, camera, RWConfig.Current.Sunrise, deltaTime);

            bool wheelActive = WeaponSystem.WheelActive && showWeapons;
            WeaponsConfig wcfg = RWConfig.Current.Weapons;
            if (wheelActive) UpdateWheelCache(arsenal, wcfg);
            if (!showWeapons) _inventoryOpen = false;
            if (_inventoryOpen && !wheelActive) UpdateInventoryCache(arsenal, wcfg);

            _guiVisible = true;
            _hudVisible = true;
            LogReady(hud, screenW, screenH, segments);
        }

        private static void UpdateToast(float now)
        {
            _toastVisible = !string.IsNullOrEmpty(_toast) && now < _toastUntil + ToastFadeOutSeconds;
            if (_toastVisible)
            {
                _toastText = _toast;
                float fadeIn = _toastStart > 0f
                    ? Mathf.Clamp01((now - _toastStart) / ToastFadeInSeconds) : 1f;
                float fadeOut = now <= _toastUntil
                    ? 1f : Mathf.Clamp01(1f - (now - _toastUntil) / ToastFadeOutSeconds);
                _toastAlpha = fadeIn * fadeOut;
            }
            else
            {
                _toastAlpha = 0f;
            }
        }

        // ------------------------------------------------------------------ fade / pop / cache

        private static void DetectPipChanges(int pips, int segments, float now)
        {
            if (_lastPips < 0)
            {
                _lastPips = pips;
                _lastSegments = segments;
                return;
            }
            if (_lastSegments != segments)
            {
                _lastPips = pips;
                _lastSegments = segments;
                ResetPipPops();
                return;
            }
            if (pips < _lastPips)
            {
                // Newly emptied pip(s): pop the circle that just turned into a ring.
                for (int i = pips; i < _lastPips && i < MaxPips; i++) _pipPopStart[i] = now;
            }
            else if (pips > _lastPips)
            {
                if (pips >= segments)
                {
                    // Medkit back to full: every pip plops (vanilla FoodMeter-style).
                    for (int i = 0; i < segments && i < MaxPips; i++) _pipPopStart[i] = now;
                }
                else
                {
                    for (int i = _lastPips; i < pips && i < MaxPips; i++) _pipPopStart[i] = now;
                }
            }
            _lastPips = pips;
        }

        private static void ResetPipPops()
        {
            for (int i = 0; i < _pipPopStart.Length; i++) _pipPopStart[i] = -999f;
        }

        private static void UpdateActivity(PlayerArsenal arsenal, WeaponState state, float now)
        {
            int currentIndex = arsenal.CurrentIndex;
            int mag = state != null ? state.Mag : 0;
            int reserve = state != null ? state.Reserve : 0;
            bool reloading = state != null && state.Reloading;
            if (!_activityInitialized)
            {
                _activityInitialized = true;
                _lastActivityTime = now;
                _hudAlpha = 1f;
                _lastWeaponIndex = currentIndex;
                _lastHealth = arsenal.Health;
                _lastMedkits = arsenal.Medkits;
                _lastMag = mag;
                _lastReserve = reserve;
                _lastReloading = reloading;
                return;
            }
            bool changed = currentIndex != _lastWeaponIndex
                || Mathf.Abs(arsenal.Health - _lastHealth) > 0.001f
                || arsenal.Medkits != _lastMedkits
                || mag != _lastMag
                || reserve != _lastReserve
                || reloading != _lastReloading;
            if (changed) _lastActivityTime = now;
            _lastWeaponIndex = currentIndex;
            _lastHealth = arsenal.Health;
            _lastMedkits = arsenal.Medkits;
            _lastMag = mag;
            _lastReserve = reserve;
            _lastReloading = reloading;
        }

        private static void UpdateFade(HudConfig hud, WeaponState state, WeaponDef def, float now, float deltaTime)
        {
            if (!hud.AutoFadeEnabled)
            {
                _hudAlpha = 1f;
                return;
            }
            bool mapHeld = false;
            try
            {
                mapHeld = RWConfig.Current.Controls.Map.AnyHeld();
            }
            catch (Exception ex)
            {
                RWProtoPlugin.LogErrorOnce("hud-map-key", ex);
            }
            bool fullHealth = _pips >= _segments;
            bool reloading = state != null && state.Reloading;
            bool idle = fullHealth && !reloading && !IsLowAmmo(def, state) && !mapHeld
                && now - _lastActivityTime > Mathf.Max(0f, hud.ActiveHoldSeconds);
            float idleAlpha = Mathf.Clamp(hud.IdleAlpha, 0.15f, 1f);
            float target = idle ? idleAlpha : 1f;
            if (deltaTime < 0f) deltaTime = 0f;
            float span = Mathf.Max(0.001f, 1f - idleAlpha);
            if (_hudAlpha < target)
            {
                // Full idle -> 1.0 transition in 0.12s (the intended "float back" window).
                _hudAlpha = Mathf.MoveTowards(_hudAlpha, target,
                    deltaTime * span / FadeInSeconds);
            }
            else if (_hudAlpha > target)
            {
                // Full 1.0 -> idleAlpha transition in 0.6s.
                _hudAlpha = Mathf.MoveTowards(_hudAlpha, target,
                    deltaTime * span / FadeOutSeconds);
            }
            _hudAlpha = Mathf.Clamp01(_hudAlpha);
        }

        private static bool IsLowAmmo(WeaponDef def, WeaponState state)
        {
            if (def == null || state == null) return false;
            if (state.Mag <= 0) return true;
            int threshold = Mathf.Max(1, def.MagazineSize / 4);
            return state.Mag <= threshold;
        }

        private static void UpdateCachedStrings(PlayerArsenal arsenal, WeaponState state)
        {
            if (state != null && (!_ammoCacheValid || state.Mag != _ammoCacheMag || state.Reserve != _ammoCacheReserve))
            {
                _ammoCacheValid = true;
                _ammoCacheMag = state.Mag;
                _ammoCacheReserve = state.Reserve;
                _ammoMagText = state.Mag.ToString(CultureInfo.InvariantCulture);
                _ammoReserveText = " / " + state.Reserve.ToString(CultureInfo.InvariantCulture);
            }
            if (!_medCacheValid || arsenal.Medkits != _medCache)
            {
                _medCacheValid = true;
                _medCache = arsenal.Medkits;
                _medText = arsenal.Medkits.ToString(CultureInfo.InvariantCulture);
            }
        }

        // ------------------------------------------------------------------ release night ring

        private static void ResetNightRing()
        {
            _nightRingAlpha = 0f;
            _nightRingTargetAlpha = 0f;
            _nightRingHasState = false;
            _nightRingMapHeld = false;
            _nightRingCountdownText = "";
            _nightRingCachedSeconds = int.MinValue;
        }

        /// <summary>
        /// True while the player is looking at the vanilla/mod map. player.input[0].mp is the
        /// vanilla reveal-map button; the configured map key is accepted too. camera.hud.map is a
        /// persistent HUD part (HUD.cs:72/228), so by itself it must not make the ring always
        /// visible; pairing it with player.RevealMap keeps the ring hidden by default.
        /// </summary>
        private static bool IsMapHeldForRing(Player player, RoomCamera camera)
        {
            try
            {
                if (player != null && player.input != null && player.input.Length > 0 && player.input[0].mp)
                {
                    return true;
                }
            }
            catch (Exception ex)
            {
                RWProtoPlugin.LogErrorOnce("hud-ring-vanilla-map", ex);
            }
            try
            {
                if (RWConfig.Current.Controls.Map.AnyHeld()) return true;
            }
            catch (Exception ex)
            {
                RWProtoPlugin.LogErrorOnce("hud-ring-map-key", ex);
            }
            try
            {
                if (camera != null && camera.hud != null && camera.hud.map != null
                    && player != null && player.RevealMap)
                {
                    return true;
                }
            }
            catch (Exception ex)
            {
                RWProtoPlugin.LogErrorOnce("hud-ring-map-state", ex);
            }
            return false;
        }

        private static void UpdateNightRing(Player player, RoomCamera camera, SunriseConfig sunrise, float deltaTime)
        {
            bool enabled = sunrise != null && sunrise.NightCountdownRingEnabled;
            SunriseHudState state;
            bool has = HighAltitudeSunrise.TryGetHudProgress(out state);
            bool valid = enabled && has
                && (state.IsSunriseActive || (state.IsNightWaiting && state.Progress01 > 0.01f));
            if (valid)
            {
                _nightRingState = state;
                _nightRingHasState = true;
                _nightRingMapHeld = state.IsNightWaiting && IsMapHeldForRing(player, camera);
                if (state.IsSunriseActive)
                {
                    _nightRingTargetAlpha = 1f;
                }
                else
                {
                    // Night wait: hidden by default; reveal on the map key or within 15s of dawn.
                    _nightRingTargetAlpha = (_nightRingMapHeld || state.RemainingSeconds <= 15f) ? 1f : 0f;
                }
                if (state.IsNightWaiting)
                {
                    int seconds = Mathf.Max(0, Mathf.CeilToInt(state.RemainingSeconds));
                    if (seconds != _nightRingCachedSeconds)
                    {
                        _nightRingCachedSeconds = seconds;
                        _nightRingCountdownText = ModText.ForOnGuiFormat("hud.seconds", seconds);
                    }
                }
            }
            else
            {
                // Keep the last state so the ring can fade out smoothly (e.g. after sunrise
                // completion or after the map key is released); DrawNightRing checks alpha.
                _nightRingMapHeld = false;
                _nightRingTargetAlpha = 0f;
            }
            float dt = deltaTime > 0f ? deltaTime : 0f;
            float speed = _nightRingAlpha < _nightRingTargetAlpha
                ? 1f / NightRingFadeInSeconds : 1f / NightRingFadeOutSeconds;
            _nightRingAlpha = Mathf.Clamp01(Mathf.MoveTowards(_nightRingAlpha, _nightRingTargetAlpha, dt * speed));
        }

        private static void UpdateInventoryCache(PlayerArsenal arsenal, WeaponsConfig wcfg)
        {
            int count = Mathf.Min(MaxWeaponRows, wcfg.Entries.Count);
            if (_invCacheCount != count)
            {
                _invCacheCount = count;
                for (int i = 0; i < MaxWeaponRows; i++)
                {
                    _invCacheName[i] = null;
                    _invCacheMag[i] = int.MinValue;
                    _invCacheReserve[i] = int.MinValue;
                    _invCacheCurrent[i] = false;
                    _invRowText[i] = "";
                    _invIcons[i] = null;
                }
            }
            for (int i = 0; i < count; i++)
            {
                WeaponDef def = wcfg.Entries[i];
                _invIcons[i] = GetWeaponIcon(def);
                WeaponState state = arsenal != null && arsenal.Slots != null && i < arsenal.Slots.Length
                    ? arsenal.Slots[i] : null;
                int mag = state != null ? state.Mag : 0;
                int reserve = state != null ? state.Reserve : 0;
                string name = def != null && !string.IsNullOrEmpty(def.Name) ? def.Name : "";
                string displayName = ModText.WeaponNameForOnGui(def);
                bool current = arsenal != null && i == arsenal.CurrentIndex;
                if (ReferenceEquals(_invCacheName[i], name) && _invCacheMag[i] == mag
                    && _invCacheReserve[i] == reserve && _invCacheCurrent[i] == current) continue;
                _invCacheName[i] = name;
                _invCacheMag[i] = mag;
                _invCacheReserve[i] = reserve;
                _invCacheCurrent[i] = current;
                _invRowText[i] = ModText.ForOnGuiFormat("hud.inv_row", displayName, mag, reserve);
            }
        }

        private static void UpdateWheelCache(PlayerArsenal arsenal, WeaponsConfig wcfg)
        {
            int count = Mathf.Min(MaxWeaponRows, wcfg.Entries.Count);
            for (int i = 0; i < MaxWeaponRows; i++)
            {
                if (i >= count)
                {
                    _wheelName[i] = "";
                    _wheelAmmo[i] = "";
                    _wheelIcons[i] = null;
                    _wheelCacheName[i] = null;
                    _wheelCacheMag[i] = int.MinValue;
                    _wheelCacheReserve[i] = int.MinValue;
                    continue;
                }
                WeaponDef def = wcfg.Entries[i];
                _wheelIcons[i] = GetWeaponIcon(def);
                WeaponState state = arsenal != null && arsenal.Slots != null && i < arsenal.Slots.Length
                    ? arsenal.Slots[i] : null;
                int mag = state != null ? state.Mag : 0;
                int reserve = state != null ? state.Reserve : 0;
                string name = def != null && !string.IsNullOrEmpty(def.Name) ? def.Name : "";
                if (ReferenceEquals(_wheelCacheName[i], name) && _wheelCacheMag[i] == mag
                    && _wheelCacheReserve[i] == reserve) continue;
                _wheelCacheName[i] = name;
                _wheelCacheMag[i] = mag;
                _wheelCacheReserve[i] = reserve;
                _wheelName[i] = ModText.WeaponNameForOnGui(def);
                _wheelAmmo[i] = mag.ToString(CultureInfo.InvariantCulture)
                    + " / " + reserve.ToString(CultureInfo.InvariantCulture);
            }
            KeyPair wheelKeys = RWConfig.Current.Controls.WeaponWheel;
            if (!_wheelHintValid || wheelKeys.Primary != _wheelHintPrimary
                || wheelKeys.Secondary != _wheelHintSecondary)
            {
                _wheelHintPrimary = wheelKeys.Primary;
                _wheelHintSecondary = wheelKeys.Secondary;
                KeyCode wheelKey = wheelKeys.Primary != KeyCode.None ? wheelKeys.Primary : wheelKeys.Secondary;
                string wheelName = wheelKey == KeyCode.None
                    ? ModText.ForOnGui("hud.wheel_none") : wheelKey.ToString().ToUpperInvariant();
                _wheelHintText = ModText.ForOnGuiFormat("hud.wheel_hint", wheelName);
                _wheelHintValid = true;
            }
        }

        // ------------------------------------------------------------------ hidden gates

        /// <summary>
        /// release: hard hide gates for the bottom-left HUD. Main menu / pause / non-gameplay loops
        /// never reach Update; this also covers loading/paused frames, camera cutscenes and room
        /// transitions (room not fully loaded or player/camera room mismatch), the sleep/death
        /// result screen, and the void sea (SB_L01, a VoidSea.VoidSeaScene in updateList, the
        /// VoidSea room effect, or the player's own in-void-sea flags).
        /// </summary>
        private static bool IsHudSuppressed(Player player, RoomCamera camera)
        {
            if (player == null || camera == null || camera.room == null) return true;
            Room room = camera.room;
            if (!room.fullyLoaded) return true;
            // release: room transitions set ProcessManager.upcomingProcess before the next process
            // exists, and processActive goes false during teardown. Echo/white-screen transitions
            // also null the HUD and drive RoomCamera.ghostMode / Ghost.fadeOut. Hide the custom
            // bottom-left HUD through all of these so it cannot linger over the black/white fade.
            try
            {
                RainWorldGame game = camera.game;
                if (game != null)
                {
                    if (!game.processActive) return true;
                    if (game.manager != null && game.manager.upcomingProcess != null) return true;
                }
            }
            catch (Exception ex)
            {
                RWProtoPlugin.LogErrorOnce("hud-transition-gate", ex);
            }
            if (camera.hud == null) return true;
            if (camera.ghostMode > 0.01f) return true;
            if (HasGhostFadeOut(room)) return true;
            if (camera.InCutscene) return true;
            if (player.room == null || !ReferenceEquals(player.room, room)) return true;
            if (player.inVoidSea || player.timeInVoidSeaRoom > 0) return true;
            string name = room.abstractRoom != null ? room.abstractRoom.name : null;
            if (!string.IsNullOrEmpty(name) && string.Equals(name, "SB_L01", StringComparison.OrdinalIgnoreCase))
            {
                return true;
            }
            if (HasVoidSeaScene(room)) return true;
            try
            {
                if (room.roomSettings != null
                    && room.roomSettings.GetEffectAmount(RoomSettings.RoomEffect.Type.VoidSea) > 0f)
                {
                    return true;
                }
            }
            catch (Exception ex)
            {
                RWProtoPlugin.LogErrorOnce("hud-voidsea-effect", ex);
            }
            try
            {
                RainWorld rainWorld = Custom.rainWorld;
                if (rainWorld != null && rainWorld.processManager != null
                    && rainWorld.processManager.currentMainLoop is global::Menu.SleepAndDeathScreen)
                {
                    return true;
                }
            }
            catch (Exception ex)
            {
                RWProtoPlugin.LogErrorOnce("hud-sleep-screen", ex);
            }
            return false;
        }

        private static bool HasVoidSeaScene(Room room)
        {
            if (room == null || room.updateList == null) return false;
            for (int i = 0; i < room.updateList.Count; i++)
            {
                if (room.updateList[i] is VoidSea.VoidSeaScene) return true;
            }
            return false;
        }

        /// <summary>
        /// release: Ghost.Update (Ghost.cs:608-621) starts fadeOut at 0.01 and raises it to 1 over
        /// the echo white-out. Hide while any echo in the room is fading.
        /// </summary>
        private static bool HasGhostFadeOut(Room room)
        {
            if (room == null || room.updateList == null) return false;
            for (int i = 0; i < room.updateList.Count; i++)
            {
                Ghost ghost = room.updateList[i] as Ghost;
                if (ghost != null && ghost.fadeOut > 0f) return true;
            }
            return false;
        }

        // ------------------------------------------------------------------ textures

        private static void EnsureTextures()
        {
            if (_texturesReady) return;
            try
            {
                Texture2D glow = BuildGlowTexture(128);
                Texture2D full = BuildPipTexture(32, false);
                Texture2D ring = BuildPipTexture(32, true);
                Texture2D cross = BuildCrossTexture(24);
                DestroyTexture(_glowTex);
                DestroyTexture(_pipFullTex);
                DestroyTexture(_pipRingTex);
                DestroyTexture(_crossTex);
                _glowTex = glow;
                _pipFullTex = full;
                _pipRingTex = ring;
                _crossTex = cross;
                _texturesReady = _glowTex != null && _pipFullTex != null
                    && _pipRingTex != null && _crossTex != null;
            }
            catch (Exception ex)
            {
                RWProtoPlugin.LogErrorOnce("hud-textures", ex);
                _texturesReady = false;
            }
        }

        private static Texture2D BuildGlowTexture(int size)
        {
            Color32[] px = new Color32[size * size];
            float c = (size - 1) * 0.5f;
            float radius = size * 0.5f;
            for (int y = 0; y < size; y++)
            {
                for (int x = 0; x < size; x++)
                {
                    float nx = (x - c) / radius;
                    float ny = (y - c) / radius;
                    float d = Mathf.Sqrt(nx * nx + ny * ny);
                    float a = Mathf.Clamp01(1f - d);
                    a = a * a * (3f - 2f * a);
                    px[y * size + x] = new Color32(255, 255, 255, (byte)Mathf.RoundToInt(a * 255f));
                }
            }
            return NewTexture(px, size, size, FilterMode.Bilinear);
        }

        private static Texture2D BuildPipTexture(int size, bool ring)
        {
            Color32[] px = new Color32[size * size];
            float c = (size - 1) * 0.5f;
            float outer = size * 0.42f;
            float inner = outer - 2f;
            for (int y = 0; y < size; y++)
            {
                for (int x = 0; x < size; x++)
                {
                    float dx = x - c;
                    float dy = y - c;
                    float d = Mathf.Sqrt(dx * dx + dy * dy);
                    float outerAlpha = Mathf.Clamp01(outer - d + 0.5f);
                    float alpha = ring
                        ? Mathf.Clamp01(outerAlpha - Mathf.Clamp01(inner - d + 0.5f))
                        : outerAlpha;
                    px[y * size + x] = new Color32(255, 255, 255,
                        (byte)Mathf.RoundToInt(Mathf.Clamp01(alpha) * 255f));
                }
            }
            return NewTexture(px, size, size, FilterMode.Bilinear);
        }

        private static Texture2D BuildCrossTexture(int size)
        {
            Color32[] px = new Color32[size * size];
            float half = size * 0.5f;
            float armHalfLength = size * 0.40f;
            float armHalfThickness = size * 0.13f;
            const int sub = 4;
            for (int y = 0; y < size; y++)
            {
                for (int x = 0; x < size; x++)
                {
                    int hits = 0;
                    for (int sy = 0; sy < sub; sy++)
                    {
                        float fy = y + (sy + 0.5f) / sub;
                        for (int sx = 0; sx < sub; sx++)
                        {
                            float fx = x + (sx + 0.5f) / sub;
                            bool vertical = Mathf.Abs(fx - half) <= armHalfThickness
                                && Mathf.Abs(fy - half) <= armHalfLength;
                            bool horizontal = Mathf.Abs(fy - half) <= armHalfThickness
                                && Mathf.Abs(fx - half) <= armHalfLength;
                            if (vertical || horizontal) hits++;
                        }
                    }
                    float alpha = (float)hits / (sub * sub);
                    px[y * size + x] = new Color32(255, 255, 255,
                        (byte)Mathf.RoundToInt(alpha * 255f));
                }
            }
            return NewTexture(px, size, size, FilterMode.Bilinear);
        }

        private static Texture2D NewTexture(Color32[] pixels, int width, int height, FilterMode filter)
        {
            if (pixels == null || width <= 0 || height <= 0) return null;
            Texture2D tex = new Texture2D(width, height, TextureFormat.RGBA32, false);
            tex.hideFlags = HideFlags.HideAndDontSave;
            tex.filterMode = filter;
            tex.wrapMode = TextureWrapMode.Clamp;
            tex.SetPixels32(pixels);
            tex.Apply(false, true);
            return tex;
        }

        private static void DestroyTexture(Texture2D tex)
        {
            if (tex == null) return;
            try
            {
                UnityEngine.Object.Destroy(tex);
            }
            catch
            {
            }
        }

        private static void DisposeTextures()
        {
            DestroyTexture(_glowTex);
            DestroyTexture(_pipFullTex);
            DestroyTexture(_pipRingTex);
            DestroyTexture(_crossTex);
            _glowTex = null;
            _pipFullTex = null;
            _pipRingTex = null;
            _crossTex = null;
            foreach (KeyValuePair<string, WeaponIcon> pair in _weaponIcons)
            {
                WeaponIcon icon = pair.Value;
                if (icon == null) continue;
                DestroyTexture(icon.Silhouette);
                DestroyTexture(icon.Shadow);
            }
            _weaponIcons.Clear();
            _texturesReady = false;
            _ammoMeasureMag = null;
            _ammoMeasureReserve = null;
            _ammoMeasureFontPx = -1f;
            _medMeasureText = null;
            _medMeasureFontPx = -1f;
            for (int i = 0; i < MaxWeaponRows; i++)
            {
                _invIcons[i] = null;
                _wheelIcons[i] = null;
            }
        }

        private static WeaponIcon GetWeaponIcon(WeaponDef def)
        {
            if (def == null) return null;
            string key = !string.IsNullOrEmpty(def.Sprite) ? def.Sprite : def.Id;
            if (string.IsNullOrEmpty(key)) key = "weapon";
            WeaponIcon icon;
            if (_weaponIcons.TryGetValue(key, out icon) && icon != null) return icon;
            icon = CreateWeaponIcon(key);
            _weaponIcons[key] = icon;
            return icon;
        }

        /// <summary>
        /// Loads assets/&lt;sprite&gt;.png with FilterMode.Point, then builds two cached textures:
        /// the pure #F2F0E8 silhouette (original alpha preserved) and a dark 1px-dilated outline
        /// shadow drawn offset by 1px. Any missing/corrupt asset falls back to a procedural
        /// minimal pixel gun for the key (never throws into the game loop).
        /// </summary>
        private static WeaponIcon CreateWeaponIcon(string key)
        {
            WeaponIcon icon = new WeaponIcon();
            icon.Key = key;
            Texture2D raw = null;
            try
            {
                string path = PluginPaths.AssetFile(key + ".png");
                if (File.Exists(path))
                {
                    byte[] bytes = File.ReadAllBytes(path);
                    raw = new Texture2D(2, 2, TextureFormat.RGBA32, false);
                    raw.hideFlags = HideFlags.HideAndDontSave;
                    raw.filterMode = FilterMode.Point;
                    if (raw.LoadImage(bytes))
                    {
                        int width = raw.width;
                        int height = raw.height;
                        Color32[] source = raw.GetPixels32();
                        int cropWidth;
                        int cropHeight;
                        Color32[] cropped = CropToVisibleBounds(source, width, height, out cropWidth, out cropHeight);
                        if (cropped != null && cropWidth > 0 && cropHeight > 0)
                        {
                            Color32[] silhouette = BuildSilhouettePixels(cropped, cropWidth, cropHeight);
                            Color32[] shadow = BuildShadowPixels(silhouette, cropWidth, cropHeight);
                            icon.Silhouette = NewTexture(silhouette, cropWidth, cropHeight, FilterMode.Point);
                            icon.Shadow = NewTexture(shadow, cropWidth, cropHeight, FilterMode.Point);
                            icon.Width = cropWidth;
                            icon.Height = cropHeight;
                        }
                    }
                }
            }
            catch (Exception ex)
            {
                RWProtoPlugin.WarnLog("[hud] weapon icon '" + key + ".png' unavailable: " + ex.Message);
            }
            finally
            {
                DestroyTexture(raw);
            }
            if (icon.Silhouette == null || icon.Width <= 0 || icon.Height <= 0)
            {
                icon.Fallback = true;
                try
                {
                    BuildFallbackIcon(key, icon);
                }
                catch (Exception ex)
                {
                    RWProtoPlugin.WarnLog("[hud] procedural fallback for '" + key + "' failed: " + ex.Message);
                }
                if (RWProtoPlugin.Log != null)
                {
                    RWProtoPlugin.WarnLog("[hud] weapon icon '" + key + ".png' missing; using procedural fallback");
                }
            }
            return icon;
        }

        /// <summary>
        /// release: crops a source PNG to the non-transparent bounding box before the silhouette and
        /// shadow are generated. Transparent canvas padding therefore no longer decides the HUD
        /// icon size; the 9 new weapon PNGs still use binary alpha, so alpha > 0 is the mask.
        /// Returns null when the image has no visible pixel (the caller then uses the procedural
        /// fallback gun).
        /// </summary>
        private static Color32[] CropToVisibleBounds(Color32[] source, int width, int height,
            out int cropWidth, out int cropHeight)
        {
            cropWidth = 0;
            cropHeight = 0;
            if (source == null || width <= 0 || height <= 0 || source.Length < width * height) return null;
            int minX = width;
            int minY = height;
            int maxX = -1;
            int maxY = -1;
            for (int y = 0; y < height; y++)
            {
                int row = y * width;
                for (int x = 0; x < width; x++)
                {
                    if (source[row + x].a == 0) continue;
                    if (x < minX) minX = x;
                    if (x > maxX) maxX = x;
                    if (y < minY) minY = y;
                    if (y > maxY) maxY = y;
                }
            }
            if (maxX < minX || maxY < minY) return null;
            cropWidth = maxX - minX + 1;
            cropHeight = maxY - minY + 1;
            Color32[] result = new Color32[cropWidth * cropHeight];
            for (int y = 0; y < cropHeight; y++)
            {
                Array.Copy(source, (minY + y) * width + minX, result, y * cropWidth, cropWidth);
            }
            return result;
        }

        private static Color32[] BuildSilhouettePixels(Color32[] source, int width, int height)
        {
            Color32[] result = new Color32[width * height];
            for (int i = 0; i < result.Length; i++)
            {
                Color32 s = source[i];
                if (s.a == 0)
                {
                    result[i] = new Color32(0, 0, 0, 0);
                }
                else
                {
                    result[i] = new Color32(0xF2, 0xF0, 0xE8, s.a);
                }
            }
            return result;
        }

        private static Color32[] BuildShadowPixels(Color32[] silhouette, int width, int height)
        {
            Color32[] result = new Color32[width * height];
            for (int y = 0; y < height; y++)
            {
                for (int x = 0; x < width; x++)
                {
                    byte alpha = 0;
                    for (int dy = -1; dy <= 1; dy++)
                    {
                        int ny = y + dy;
                        if (ny < 0 || ny >= height) continue;
                        for (int dx = -1; dx <= 1; dx++)
                        {
                            int nx = x + dx;
                            if (nx < 0 || nx >= width) continue;
                            byte a = silhouette[ny * width + nx].a;
                            if (a > alpha) alpha = a;
                        }
                    }
                    result[y * width + x] = new Color32(5, 5, 6, alpha);
                }
            }
            return result;
        }

        private static void BuildFallbackIcon(string key, WeaponIcon icon)
        {
            const int width = 22;
            const int height = 12;
            string id = (key ?? "").ToLowerInvariant();
            Color32[] source = new Color32[width * height];
            for (int y = 0; y < height; y++)
            {
                for (int x = 0; x < width; x++)
                {
                    bool on;
                    if (id.IndexOf("shotgun", StringComparison.Ordinal) >= 0)
                    {
                        on = FallbackShotgunPixel(x, y);
                    }
                    else if (id.IndexOf("rifle", StringComparison.Ordinal) >= 0)
                    {
                        on = FallbackRiflePixel(x, y);
                    }
                    else
                    {
                        on = FallbackPistolPixel(x, y);
                    }
                    source[y * width + x] = on
                        ? new Color32(0xF2, 0xF0, 0xE8, 255)
                        : new Color32(0, 0, 0, 0);
                }
            }
            Color32[] silhouette = BuildSilhouettePixels(source, width, height);
            Color32[] shadow = BuildShadowPixels(silhouette, width, height);
            icon.Silhouette = NewTexture(silhouette, width, height, FilterMode.Point);
            icon.Shadow = NewTexture(shadow, width, height, FilterMode.Point);
            icon.Width = width;
            icon.Height = height;
        }

        private static bool FallbackPistolPixel(int x, int y)
        {
            if (y >= 8 && y <= 9 && x >= 4 && x <= 19) return true;
            if (y == 7 && x >= 4 && x <= 14) return true;
            if (y >= 4 && y <= 6 && x >= 5 && x <= 8) return true;
            if (y >= 1 && y <= 3 && x >= 6 && x <= 9) return true;
            return false;
        }

        private static bool FallbackShotgunPixel(int x, int y)
        {
            if (y >= 7 && y <= 9 && x >= 2 && x <= 20) return true;
            if (y == 6 && x >= 2 && x <= 12) return true;
            if (y >= 4 && y <= 5 && x >= 2 && x <= 6) return true;
            if (y >= 1 && y <= 3 && x >= 4 && x <= 7) return true;
            return false;
        }

        private static bool FallbackRiflePixel(int x, int y)
        {
            if (y >= 7 && y <= 8 && x >= 6 && x <= 21) return true;
            if (y == 6 && x >= 4 && x <= 16) return true;
            if (y >= 4 && y <= 5 && x >= 3 && x <= 6) return true;
            if (y >= 1 && y <= 3 && x >= 5 && x <= 7) return true;
            return false;
        }

        // ------------------------------------------------------------------ logging

        private static void LogReady(HudConfig hud, float screenW, float screenH, int segments)
        {
            if (_readyLogged) return;
            _readyLogged = true;
            if (RWProtoPlugin.Log == null) return;
            RWProtoPlugin.Log.LogInfo(string.Format(CultureInfo.InvariantCulture,
                "[hud] ready backend=OnGUI-native screen={0:0}x{1:0} scale={2:0.00} panel=({3:0},{4:0}) size={5:0}x{6:0} segments={7} anchor=bottom-left style=rainworld-minimal autoFade={8} idleAlpha={9:0.00} hold={10:0.0}s backdrop={11:0.00}",
                screenW, screenH, _hudScale, _hudRect.x, _hudRect.y, _hudRect.width, _hudRect.height,
                segments, hud.AutoFadeEnabled ? "on" : "off", hud.IdleAlpha, hud.ActiveHoldSeconds, hud.BackdropAlpha));
        }

        // ------------------------------------------------------------------ OnGUI

        /// <summary>
        /// Called from Plugin.OnGUI. One Repaint-only pass draws the bottom-left HUD (including
        /// the toast) and, when open, the top-right inventory or the G/F2 weapon wheel.
        /// </summary>
        internal static void DrawGui()
        {
            try
            {
                if (!_guiVisible) return;
                Event current = Event.current;
                if (current == null || current.type != EventType.Repaint) return;
                if (!Application.isFocused || !GameHooks.IsGameplayActive()) return;
                if (_hudVisible)
                {
                    DrawHud();
                    bool wheelActive = WeaponSystem.WheelActive && _weaponsVisible;
                    if (_inventoryOpen && !wheelActive) DrawInventory();
                    if (wheelActive) DrawWheel();
                }
                // release: toasts stay visible even when both HUD rows are hidden.
                DrawToast();
            }
            catch (Exception ex)
            {
                RWProtoPlugin.LogErrorOnce("hud-ongui", ex);
            }
        }

        /// <summary>release: bottom-left HUD, all elements drawn from _hudRect.</summary>
        private static void DrawHud()
        {
            HudConfig hud = RWConfig.Current.Hud;
            float scale = _hudScale > 0.0001f ? _hudScale : 1f;
            Rect r = _hudRect;
            if (r.width <= 1f || r.height <= 1f) return;
            float alpha = Mathf.Clamp01(_hudAlpha);
            if (alpha <= 0.001f) return;
            float pad = 12f * scale;
            float shadowPx = hud.TextShadowPx * scale;
            float now = Time.unscaledTime;

            float row1Top = r.y + 10f * scale;
            float row1Height = MainWeaponIconRowHeight * scale;
            float iconAreaWidth = MainWeaponIconAreaWidth * scale;
            float pipDiameter = 20f * scale;
            float pipGap = 10f * scale;
            // Weapons hidden: the health row moves up into the weapon row and the backdrop
            // shrinks to the single visible row, leaving no empty panel box.
            float pipCenterY = _weaponsVisible ? r.y + 62f * scale : r.y + 34f * scale;
            float contentHeight = r.height;
            if (!_healthVisible) contentHeight = 64f * scale;
            else if (!_weaponsVisible) contentHeight = 70f * scale;

            // Soft radial dark backing instead of a hard solid panel: white glyphs stay readable
            // on bright backdrops while the rest of the frame shows through.
            if (_glowTex != null && hud.BackdropAlpha > 0f)
            {
                Rect bg = new Rect(r.x - 18f * scale, r.y - 14f * scale,
                    r.width + 36f * scale, contentHeight + 28f * scale);
                DrawTextureRect(bg, _glowTex, new Color(0f, 0f, 0f,
                    Mathf.Clamp01(hud.BackdropAlpha) * alpha));
            }

            // Row 1: white weapon silhouette + compact magazine / reserve readout. No PISTOL line.
            if (_weaponsVisible && _weaponDef != null && _weaponState != null)
            {
                if (_currentIcon != null && _currentIcon.Silhouette != null
                    && _currentIcon.Width > 0 && _currentIcon.Height > 0)
                {
                    float aspectError;
                    Rect iconRect = WeaponIconLayout.FitMainHud(
                        new Rect(r.x + pad, row1Top, iconAreaWidth, row1Height),
                        scale, _currentIcon.Width, _currentIcon.Height, out aspectError);
                    if (iconRect.width > 0f && iconRect.height > 0f)
                    {
                        DrawWeaponIcon(iconRect.x, iconRect.y, iconRect.width, iconRect.height,
                            _currentIcon, alpha);
                    }
                }
                float ammoFontPx = Mathf.Max(10f, hud.FontSize * scale);
                if (!ReferenceEquals(_ammoMeasureMag, _ammoMagText)
                    || !ReferenceEquals(_ammoMeasureReserve, _ammoReserveText)
                    || Mathf.Abs(_ammoMeasureFontPx - ammoFontPx) > 0.01f)
                {
                    _ammoMeasureMag = _ammoMagText;
                    _ammoMeasureReserve = _ammoReserveText;
                    _ammoMeasureFontPx = ammoFontPx;
                    _ammoMagWidth = MeasureText(_ammoMagText, ammoFontPx, true);
                    _ammoReserveWidth = MeasureText(_ammoReserveText, ammoFontPx, false);
                }
                float ammoX = r.x + pad + iconAreaWidth + 8f * scale;
                float row1Center = row1Top + row1Height * 0.5f;
                Color magColor = IsLowAmmo(_weaponDef, _weaponState) ? AmmoLowColor : hud.TextColor;
                DrawScreenLabel(ammoX, row1Center, _ammoMagWidth + 2f, _ammoMagText, ammoFontPx,
                    TextAnchor.MiddleLeft, WithAlpha(magColor, alpha), true, shadowPx);
                DrawScreenLabel(ammoX + _ammoMagWidth, row1Center, _ammoReserveWidth + 2f, _ammoReserveText,
                    ammoFontPx, TextAnchor.MiddleLeft, WithAlpha(hud.TextColor, alpha), false, shadowPx);
            }

            // Row 2: geometric health pips + procedural medkit cross/count.
            if (_healthVisible)
            {
                DrawPips(r.x + pad, pipCenterY, pipDiameter, pipGap, alpha, true, now);
                // release: keep the medkit cross+count close to the last pip (22px logical gap) instead
                // of right-aligning it at the panel edge; clamp only if a wide pip count would overflow.
                float medFontPx = Mathf.Max(9f, hud.HintFontSize * scale);
                float medCrossSize = 13f * scale;
                EnsureMedMeasure(medFontPx);
                float medGap = 5f * scale;
                float medBlockWidth = medCrossSize + medGap + _medMeasureWidth;
                float pipsEndX = r.x + pad + Mathf.Max(1, _segments) * (pipDiameter + pipGap) - pipGap;
                float medLeft = pipsEndX + 22f * scale;
                float maxMedLeft = r.x + r.width - pad - medBlockWidth;
                if (medLeft > maxMedLeft) medLeft = Mathf.Max(r.x + pad, maxMedLeft);
                DrawMedkit(medLeft + medBlockWidth, pipCenterY, medCrossSize, medFontPx, alpha, shadowPx);
            }

            // release: independent 12-dot night-wait / sunrise ring to the right of the HUD cluster.
            float ringRadius = NightRingRadiusUnits * scale;
            float ringDot = NightRingDotUnits * scale;
            float ringCx = r.x + r.width + NightRingGapUnits * scale + ringRadius;
            float ringMaxCx = Screen.width - ringRadius - ringDot - 4f * scale;
            if (ringCx > ringMaxCx) ringCx = Mathf.Max(r.x + r.width * 0.5f, ringMaxCx);
            DrawNightRing(ringCx, pipCenterY, ringRadius, ringDot, scale, hud, shadowPx);

            // Reload hairline: 2px white progress line over a dark track with a small RELOAD tag.
            if (_weaponsVisible && _weaponState != null && _weaponState.Reloading)
            {
                float progress = WeaponSystem.ReloadProgress(_weaponState, now);
                float trackX = r.x + pad;
                float trackWidth = Mathf.Max(1f, r.width - pad * 2f);
                float lineHeight = Mathf.Max(2f, 2f * scale);
                float lineY = r.y + r.height - 14f * scale;
                DrawSolid(new Rect(trackX, lineY, trackWidth, lineHeight),
                    WithAlpha(ReloadTrackColor, alpha));
                if (progress > 0.0001f)
                {
                    DrawSolid(new Rect(trackX, lineY, Mathf.Max(1f, trackWidth * Mathf.Clamp01(progress)),
                        lineHeight), WithAlpha(SilhouetteColor, 0.92f * alpha));
                }
                DrawScreenLabel(trackX, lineY - 10f * scale, trackWidth, ModText.ForOnGui(ReloadTextKey),
                    Mathf.Max(8f, hud.HintFontSize * scale), TextAnchor.MiddleLeft,
                    WithAlpha(hud.TextColor, 0.65f * alpha), false, shadowPx * 0.5f);
            }
        }

        // release: toasts are drawn separately so they stay visible when the weapon row is
        // hidden (normal mode) or both HUD rows are hidden.
        private static void DrawToast()
        {
            if (!_toastVisible || string.IsNullOrEmpty(_toastText) || _toastAlpha <= 0.001f) return;
            HudConfig hud = RWConfig.Current.Hud;
            float scale = _hudScale > 0.0001f ? _hudScale : 1f;
            Rect r = _hudRect;
            float shadowPx = hud.TextShadowPx * scale;
            float fontPx = Mathf.Max(10f, hud.FontSize * scale);
            float lineHeight = Mathf.Max(fontPx * 1.35f, fontPx + 4f);
            float toastWidth = Mathf.Min(420f * scale, Mathf.Max(1f, Screen.width - 16f * scale));
            float centerX = r.x + r.width * 0.5f;
            float toastX = Mathf.Clamp(centerX - toastWidth * 0.5f, 8f * scale,
                Mathf.Max(8f * scale, Screen.width - toastWidth - 8f * scale));
            float toastY = r.y - hud.ToastOffsetY * scale - lineHeight * 0.5f;
            toastY = Mathf.Max(lineHeight * 0.5f, toastY);
            // Soft black glow + crisp status-coloured text; never fades with the idle alpha.
            if (_glowTex != null)
            {
                DrawTextureRect(new Rect(toastX - 28f * scale, toastY - lineHeight * 0.5f - 10f * scale,
                    toastWidth + 56f * scale, lineHeight + 20f * scale), _glowTex,
                    new Color(0f, 0f, 0f, 0.5f * _toastAlpha));
            }
            DrawScreenLabel(toastX, toastY, toastWidth, _toastText, fontPx, TextAnchor.MiddleCenter,
                WithAlpha(_toastColor, _toastColor.a * _toastAlpha), false, shadowPx);
        }

        private static void DrawPips(float startX, float centerY, float diameter, float gap, float alpha,
            bool animate, float now)
        {
            if (_pipFullTex == null || _pipRingTex == null) return;
            int segments = Mathf.Clamp(_segments, 1, MaxPips);
            for (int i = 0; i < segments; i++)
            {
                float cx = startX + i * (diameter + gap) + diameter * 0.5f;
                float pop = animate ? PipPopScale(i, now) : 1f;
                bool filled = i < _pips;
                if (filled)
                {
                    bool lastPip = _pips == 1 && i == 0;
                    Color color = lastPip ? PipLowColor : PipFullColor;
                    float pulse = lastPip ? 0.5f + 0.5f * Mathf.Sin(now * 2.4f) : 1f;
                    float d = diameter * pop * (lastPip ? 1f + 0.05f * pulse : 1f);
                    float a = alpha * (lastPip ? 0.78f + 0.22f * pulse : 1f);
                    DrawTextureRect(new Rect(cx - d * 0.5f + 1f, centerY - d * 0.5f + 1f, d, d),
                        _pipFullTex, new Color(0f, 0f, 0f, 0.32f * alpha));
                    DrawTextureRect(new Rect(cx - d * 0.5f, centerY - d * 0.5f, d, d),
                        _pipFullTex, WithAlpha(color, a));
                }
                else
                {
                    float d = diameter * pop;
                    DrawTextureRect(new Rect(cx - d * 0.5f, centerY - d * 0.5f, d, d),
                        _pipRingTex, WithAlpha(PipRingColor, alpha));
                }
            }
        }

        private static float PipPopScale(int index, float now)
        {
            if (index < 0 || index >= _pipPopStart.Length) return 1f;
            float t = (now - _pipPopStart[index]) / PipPopSeconds;
            if (t <= 0f || t >= 1f) return 1f;
            float bounce = Mathf.Sin(t * Mathf.PI * 2f) * (1f - t);
            return 1f + 0.35f * bounce;
        }

        private static void EnsureMedMeasure(float fontSize)
        {
            if (_crossTex == null || string.IsNullOrEmpty(_medText)) return;
            if (!ReferenceEquals(_medMeasureText, _medText)
                || Mathf.Abs(_medMeasureFontPx - fontSize) > 0.01f)
            {
                _medMeasureText = _medText;
                _medMeasureFontPx = fontSize;
                _medMeasureWidth = MeasureText(_medText, fontSize, false);
            }
        }

        private static void DrawMedkit(float rightEdge, float centerY, float crossSize, float fontSize,
            float alpha, float shadowPx)
        {
            if (_crossTex == null || string.IsNullOrEmpty(_medText)) return;
            EnsureMedMeasure(fontSize);
            float gap = 5f * _hudScale;
            float blockWidth = crossSize + gap + _medMeasureWidth;
            float x = rightEdge - blockWidth;
            bool hasMedkits = _arsenal != null && _arsenal.Medkits > 0;
            Color color = hasMedkits ? SilhouetteColor : MedDimColor;
            DrawTextureRect(new Rect(x, centerY - crossSize * 0.5f, crossSize, crossSize),
                _crossTex, WithAlpha(color, alpha));
            DrawScreenLabel(x + crossSize + gap, centerY, _medMeasureWidth + 2f, _medText, fontSize,
                TextAnchor.MiddleLeft, WithAlpha(color, alpha), false, shadowPx);
        }

        private static void DrawNightRing(float centerX, float centerY, float radius, float dotSize,
            float scale, HudConfig hud, float shadowPx)
        {
            float ringAlpha = Mathf.Clamp01(_nightRingAlpha);
            if (!_nightRingHasState || _pipFullTex == null || _pipRingTex == null || ringAlpha <= 0.001f)
            {
                return;
            }
            SunriseHudState state = _nightRingState;
            float progress = Mathf.Clamp01(state.Progress01);
            bool sunrise = state.IsSunriseActive;
            Color litColor = sunrise ? NightRingSunriseColor : PipFullColor;
            Color hollowColor = sunrise
                ? new Color(litColor.r, litColor.g, litColor.b, 0.34f)
                : PipRingColor;
            // One dot per 1/12 of progress, clockwise from 12 o'clock. Each dot fades smoothly
            // from the hollow ring into the solid dot as the progress passes it.
            for (int i = 0; i < NightRingDots; i++)
            {
                float angle = (float)i / NightRingDots * Mathf.PI * 2f;
                float px = centerX + Mathf.Sin(angle) * radius;
                float py = centerY - Mathf.Cos(angle) * radius;
                float fill = Mathf.Clamp01(progress * NightRingDots - i);
                fill = fill * fill * (3f - 2f * fill);
                if (fill < 0.999f)
                {
                    DrawTextureRect(new Rect(px - dotSize * 0.5f, py - dotSize * 0.5f, dotSize, dotSize),
                        _pipRingTex, WithAlpha(hollowColor,
                            ringAlpha * (1f - 0.35f * fill)));
                }
                if (fill > 0.001f)
                {
                    float d = dotSize * (1f + 0.22f * fill);
                    DrawTextureRect(new Rect(px - d * 0.5f, py - d * 0.5f, d, d),
                        _pipFullTex, WithAlpha(litColor, ringAlpha * fill));
                }
            }
            if (state.IsNightWaiting && _nightRingMapHeld && !string.IsNullOrEmpty(_nightRingCountdownText))
            {
                float fontPx = Mathf.Max(8f, hud.HintFontSize * 0.92f * scale);
                float textWidth = radius * 1.7f;
                DrawScreenLabel(centerX - textWidth * 0.5f, centerY, textWidth, _nightRingCountdownText,
                    fontPx, TextAnchor.MiddleCenter, WithAlpha(SilhouetteColor, 0.88f * ringAlpha),
                    false, Mathf.Min(shadowPx, 1f));
            }
        }

        // ------------------------------------------------------------------ native menu plates (inventory / wheel)

        private static void DrawInventory()
        {
            HudConfig hud = RWConfig.Current.Hud;
            if (_weaponDef == null) return;
            float scale = _hudScale > 0.0001f ? _hudScale : 1f;
            float invWidth = Mathf.Min(300f * scale, Screen.width - 8f * scale);
            float invHeight = Mathf.Min(196f * scale, Screen.height - 8f * scale);
            float x = Mathf.Clamp(Screen.width - hud.MarginX * scale - invWidth, 0f,
                Mathf.Max(0f, Screen.width - invWidth));
            float y = Mathf.Clamp(hud.InventoryMargin * scale, 0f, Mathf.Max(0f, Screen.height - invHeight));
            Rect r = new Rect(x, y, invWidth, invHeight);
            DrawMenuPanel(r, scale);

            float pad = 14f * scale;
            float titlePx = Mathf.Max(11f, hud.TitleFontSize * 0.82f * scale);
            DrawScreenLabel(r.x + pad, r.y + 20f * scale, invWidth - pad * 2f,
                ModText.ForOnGui(InventoryTitleKey), titlePx,
                TextAnchor.MiddleLeft, WithAlpha(hud.TextColor, 0.95f), true, 1f);

            WeaponsConfig wcfg = RWConfig.Current.Weapons;
            int count = Mathf.Min(MaxWeaponRows, wcfg.Entries.Count);
            float rowTop = r.y + 38f * scale;
            float rowHeight = 32f * scale;
            float rowTextX = r.x + pad + 62f * scale;
            float rowTextWidth = r.x + r.width - pad - rowTextX;
            float rowFontPx = Mathf.Max(10f, hud.InventoryFontSize * scale);
            for (int i = 0; i < count; i++)
            {
                float rowY = rowTop + rowHeight * i;
                if (i > 0)
                {
                    DrawSolid(new Rect(r.x + pad, rowY, invWidth - pad * 2f, 1f),
                        WithAlpha(hud.TextColor, 0.12f));
                }
                float cy = rowY + rowHeight * 0.5f;
                WeaponIcon icon = _invIcons[i];
                if (icon != null && icon.Silhouette != null && icon.Width > 0 && icon.Height > 0)
                {
                    float aspectError;
                    Rect iconRect = WeaponIconLayout.FitInventory(
                        new Rect(r.x + pad, rowY, 62f * scale, rowHeight),
                        scale, icon.Width, icon.Height, out aspectError);
                    if (iconRect.width > 0f && iconRect.height > 0f)
                    {
                        DrawWeaponIcon(iconRect.x, iconRect.y, iconRect.width, iconRect.height, icon, 1f);
                    }
                }
                bool current = _arsenal != null && i == _arsenal.CurrentIndex;
                Color rowColor = current ? SilhouetteColor : WithAlpha(hud.TextColor, 0.72f);
                DrawScreenLabel(rowTextX, cy, rowTextWidth, _invRowText[i], rowFontPx,
                    TextAnchor.MiddleLeft, rowColor, false, 1f);
            }

            float footerY = rowTop + rowHeight * count + 8f * scale;
            DrawSolid(new Rect(r.x + pad, footerY, invWidth - pad * 2f, 1f),
                WithAlpha(hud.TextColor, 0.18f));
            float footerCenterY = footerY + 24f * scale;
            DrawPips(r.x + pad, footerCenterY, 16f * scale, 8f * scale, 1f, false, Time.unscaledTime);
            DrawMedkit(r.x + r.width - pad, footerCenterY, 12f * scale,
                Mathf.Max(9f, hud.HintFontSize * scale), 1f, 1f);
        }

        private static void DrawWheel()
        {
            HudConfig hud = RWConfig.Current.Hud;
            WeaponsConfig wcfg = RWConfig.Current.Weapons;
            int count = Mathf.Min(MaxWeaponRows, wcfg.Entries.Count);
            if (count <= 0) return;
            float scale = _hudScale > 0.0001f ? _hudScale : 1f;
            float cx = Screen.width * 0.5f;
            float cy = Screen.height * 0.5f;
            float radiusUnits = wcfg.WheelRadiusPixels;
            float halfWidthUnits = Mathf.Max(radiusUnits * 0.8660254f + 100f, 215f);
            float halfHeightUnits = Mathf.Max(radiusUnits + 46f, 165f);
            float panelWidth = Mathf.Min(halfWidthUnits * 2f * scale, Screen.width - 8f * scale);
            float panelHeight = Mathf.Min(halfHeightUnits * 2f * scale, Screen.height - 8f * scale);
            Rect panel = new Rect(cx - panelWidth * 0.5f, cy - panelHeight * 0.5f, panelWidth, panelHeight);
            DrawMenuPanel(panel, scale);

            float radius = radiusUnits * scale;
            int hover = WeaponSystem.WheelHoverIndex;
            float slotWidth = 152f * scale;
            float slotHeight = 62f * scale;
            for (int i = 0; i < count; i++)
            {
                float degrees = 90f - i * (360f / count);
                float radians = degrees * Mathf.Deg2Rad;
                Vector2 center = new Vector2(cx + Mathf.Cos(radians) * radius, cy - Mathf.Sin(radians) * radius);
                Rect slot = new Rect(center.x - slotWidth * 0.5f, center.y - slotHeight * 0.5f,
                    slotWidth, slotHeight);
                DrawWheelSlot(slot, i, i == hover, scale, hud);
            }
            if (!string.IsNullOrEmpty(_wheelHintText))
            {
                DrawScreenLabel(panel.x + 16f * scale, panel.y + panel.height - 18f * scale,
                    panel.width - 32f * scale, _wheelHintText,
                    Mathf.Max(9f, hud.HintFontSize * scale), TextAnchor.MiddleCenter,
                    WithAlpha(hud.TextColor, 0.75f), false, 1f);
            }
        }

        private static void DrawWheelSlot(Rect slot, int index, bool highlight, float scale, HudConfig hud)
        {
            WeaponsConfig wcfg = RWConfig.Current.Weapons;
            if (index < 0 || index >= wcfg.Entries.Count) return;
            DrawSolid(slot, SlotFillColor);
            if (highlight && _glowTex != null)
            {
                DrawTextureRect(slot, _glowTex, new Color(1f, 1f, 1f, 0.08f));
            }
            DrawBorder(slot, highlight ? SlotHighlightBorderColor : SlotIdleBorderColor, 1f);
            if (highlight)
            {
                DrawCornerTicks(slot, SlotHighlightBorderColor, 6f * scale);
            }

            WeaponIcon icon = _wheelIcons[index];
            if (icon != null && icon.Silhouette != null && icon.Width > 0 && icon.Height > 0)
            {
                float aspectError;
                Rect iconRect = WeaponIconLayout.FitWheel(slot, scale, icon.Width, icon.Height,
                    out aspectError);
                if (iconRect.width > 0f && iconRect.height > 0f)
                {
                    DrawWeaponIcon(iconRect.x, iconRect.y, iconRect.width, iconRect.height, icon, 1f);
                }
            }
            float namePx = Mathf.Max(10f, hud.WheelFontSize * 0.68f * scale);
            float ammoPx = Mathf.Max(9f, hud.HintFontSize * scale);
            Color nameColor = highlight ? SlotsWhite : WithAlpha(hud.TextColor, 0.80f);
            DrawScreenLabel(slot.x + 6f * scale, slot.y + 41f * scale, slot.width - 12f * scale,
                _wheelName[index], namePx, TextAnchor.MiddleCenter, nameColor, highlight, 1f);
            DrawScreenLabel(slot.x + 6f * scale, slot.y + 53f * scale, slot.width - 12f * scale,
                _wheelAmmo[index], ammoPx, TextAnchor.MiddleCenter,
                WithAlpha(hud.TextColor, 0.72f), false, 1f);
        }

        private static void DrawMenuPanel(Rect r, float scale)
        {
            DrawSolid(r, MenuFillColor);
            DrawBorder(r, MenuBorderColor, 1f);
            DrawCornerTicks(r, MenuBorderColor, 8f * scale);
        }

        private static void DrawCornerTicks(Rect r, Color color, float length)
        {
            // Short inward braces at all four corners, in addition to the 1px frame.
            DrawSolid(new Rect(r.x, r.y, length, 1f), color);
            DrawSolid(new Rect(r.x, r.y, 1f, length), color);
            DrawSolid(new Rect(r.x + r.width - length, r.y, length, 1f), color);
            DrawSolid(new Rect(r.x + r.width - 1f, r.y, 1f, length), color);
            DrawSolid(new Rect(r.x, r.y + r.height - 1f, length, 1f), color);
            DrawSolid(new Rect(r.x, r.y + r.height - length, 1f, length), color);
            DrawSolid(new Rect(r.x + r.width - length, r.y + r.height - 1f, length, 1f), color);
            DrawSolid(new Rect(r.x + r.width - 1f, r.y + r.height - length, 1f, length), color);
        }

        private static void DrawBorder(Rect r, Color color, float thickness)
        {
            float t = Mathf.Max(1f, thickness);
            DrawSolid(new Rect(r.x, r.y, r.width, t), color);
            DrawSolid(new Rect(r.x, r.y + r.height - t, r.width, t), color);
            DrawSolid(new Rect(r.x, r.y, t, r.height), color);
            DrawSolid(new Rect(r.x + r.width - t, r.y, t, r.height), color);
        }

        private static void DrawWeaponIcon(float x, float y, float width, float height, WeaponIcon icon, float alpha)
        {
            if (icon == null) return;
            if (icon.Shadow != null)
            {
                DrawTextureRect(new Rect(x + 1f, y + 1f, width, height), icon.Shadow,
                    new Color(0f, 0f, 0f, 0.62f * alpha));
            }
            if (icon.Silhouette != null)
            {
                DrawTextureRect(new Rect(x, y, width, height), icon.Silhouette,
                    WithAlpha(SilhouetteColor, alpha));
            }
        }

        // ------------------------------------------------------------------ drawing primitives

        private static GUIStyle Style()
        {
            if (_style == null)
            {
                // Copy the engine's default label style so the dynamic GUI font is present;
                // fontSize then renders crisp scaled glyphs and ASCII never depends on the
                // game's fixed bitmap font atlas.
                _style = GUI.skin != null ? new GUIStyle(GUI.skin.label) : new GUIStyle();
                if (_style.font == null && GUI.skin != null) _style.font = GUI.skin.font;
                _style.wordWrap = false;
                _style.richText = false;
                _style.clipping = TextClipping.Overflow;
                _style.padding = new RectOffset(0, 0, 0, 0);
                _style.margin = new RectOffset(0, 0, 0, 0);
                _defaultStyleFont = _style.font;
            }
            // release: swap to the verified OS CJK dynamic font only while Chinese OnGUI is
            // active; otherwise keep the original style font. ModText.OnGuiFont is null when
            // no verified CJK font exists, and ForOnGui() then returns English text.
            _style.font = ModText.OnGuiFont != null ? ModText.OnGuiFont : _defaultStyleFont;
            return _style;
        }

        private static float MeasureText(string text, float fontSize, bool bold)
        {
            if (string.IsNullOrEmpty(text)) return 0f;
            GUIStyle style = Style();
            style.fontSize = Mathf.Max(8, Mathf.RoundToInt(fontSize));
            style.fontStyle = bold ? FontStyle.Bold : FontStyle.Normal;
            style.alignment = TextAnchor.MiddleLeft;
            return style.CalcSize(new GUIContent(text)).x;
        }

        private static Color WithAlpha(Color color, float alpha)
        {
            return new Color(color.r, color.g, color.b, Mathf.Clamp01(color.a * alpha));
        }

        private static void DrawSolid(Rect rect, Color color)
        {
            if (rect.width <= 0f || rect.height <= 0f || color.a <= 0f) return;
            Color previous = GUI.color;
            GUI.color = new Color(color.r, color.g, color.b, color.a);
            GUI.DrawTexture(rect, Texture2D.whiteTexture);
            GUI.color = previous;
        }

        private static void DrawTextureRect(Rect rect, Texture texture, Color color)
        {
            if (texture == null || rect.width <= 0f || rect.height <= 0f || color.a <= 0f) return;
            Color previous = GUI.color;
            GUI.color = color;
            GUI.DrawTexture(rect, texture, ScaleMode.StretchToFill, true);
            GUI.color = previous;
        }

        /// <summary>Screen-pixel label (top-left origin). fontSize is already in window pixels.</summary>
        private static void DrawScreenLabel(float x, float yCenter, float width, string text, float fontSize,
            TextAnchor anchor, Color color, bool bold, float shadowPx)
        {
            if (string.IsNullOrEmpty(text) || width <= 0f || color.a <= 0f) return;
            GUIStyle style = Style();
            float lineHeight = Mathf.Max(fontSize * 1.35f, fontSize + 4f);
            Rect rect = new Rect(x, yCenter - lineHeight * 0.5f, width, lineHeight);
            style.fontSize = Mathf.Max(8, Mathf.RoundToInt(fontSize));
            style.alignment = anchor;
            style.fontStyle = bold ? FontStyle.Bold : FontStyle.Normal;
            if (shadowPx > 0f)
            {
                float offset = Mathf.Max(1f, Mathf.Round(shadowPx));
                style.normal.textColor = new Color(0f, 0f, 0f, Mathf.Clamp01(color.a) * 0.8f);
                GUI.Label(new Rect(rect.x + offset, rect.y + offset, rect.width, rect.height), text, style);
            }
            style.normal.textColor = color;
            GUI.Label(rect, text, style);
        }
    }

    /// <summary>
    /// release: visual-only "ignore corpses" filter for the vanilla ThreatPulser (the 5-dot
    /// threat-music circle). ThreatDetermination, the threat tracker, the threat audio and every
    /// AI keep reading the vanilla threat value untouched. Only the pulser's displayed dot alpha
    /// is scaled: while hud.threatPulseIgnoreDeadOnly is on and the player's room has no live,
    /// realized, non-player creature with dangerousToPlayer > 0, the alpha eases to 0 over ~0.6s
    /// and snaps back to the vanilla value the moment a live dangerous creature is present again.
    /// </summary>
    internal static class ThreatPulseFilter
    {
        private const float FadeOutSeconds = ThreatPulseLogic.DefaultFadeSeconds;

        private static readonly System.Runtime.CompilerServices.ConditionalWeakTable<
            MoreSlugcats.ThreatPulser, PulseState> States =
            new System.Runtime.CompilerServices.ConditionalWeakTable<
                MoreSlugcats.ThreatPulser, PulseState>();

        private static bool _installed;

        private sealed class PulseState
        {
            internal float Suppression = 1f; // 1 = full vanilla display, 0 = hidden
        }

        internal static void Install()
        {
            if (_installed) return;
            try
            {
                On.MoreSlugcats.ThreatPulser.Update += UpdateHook;
                On.MoreSlugcats.ThreatPulser.Draw += DrawHook;
                _installed = true;
                RWProtoPlugin.InfoLog(
                    "[threatpulse] visual hook installed: On.MoreSlugcats.ThreatPulser.Update + Draw (dead-only filter, ThreatDetermination untouched)");
            }
            catch (Exception ex)
            {
                RWProtoPlugin.LogErrorOnce("threatpulse-install", ex);
            }
        }

        internal static void Uninstall()
        {
            if (!_installed) return;
            try
            {
                On.MoreSlugcats.ThreatPulser.Update -= UpdateHook;
                On.MoreSlugcats.ThreatPulser.Draw -= DrawHook;
            }
            catch (Exception ex)
            {
                RWProtoPlugin.LogErrorOnce("threatpulse-uninstall", ex);
            }
            _installed = false;
        }

        private static bool ConfigEnabled()
        {
            try
            {
                RWConfig cfg = RWConfig.Current;
                return cfg != null && cfg.Hud != null && cfg.Hud.ThreatPulseIgnoreDeadOnly;
            }
            catch
            {
                return false;
            }
        }

        private static PulseState GetState(MoreSlugcats.ThreatPulser self)
        {
            if (self == null) return null;
            PulseState state;
            if (States.TryGetValue(self, out state)) return state;
            state = new PulseState();
            try
            {
                States.Add(self, state);
                return state;
            }
            catch
            {
                // Another path raced us; always prefer the stored state.
                States.TryGetValue(self, out state);
                return state;
            }
        }

        private static void UpdateHook(On.MoreSlugcats.ThreatPulser.orig_Update orig,
            MoreSlugcats.ThreatPulser self)
        {
            orig(self);
            try
            {
                Advance(self);
            }
            catch (Exception ex)
            {
                RWProtoPlugin.LogErrorOnce("threatpulse-update", ex);
            }
        }

        private static void Advance(MoreSlugcats.ThreatPulser self)
        {
            if (self == null) return;
            PulseState state = GetState(self);
            if (state == null) return;
            if (!ConfigEnabled())
            {
                // Off switch: stop filtering immediately; vanilla display passes through.
                state.Suppression = 1f;
                return;
            }
            Player player = self.hudPlayer;
            bool suppress = !RoomHasLiveDangerousCreature(player);
            state.Suppression = ThreatPulseLogic.StepSuppression(
                state.Suppression, suppress, Time.unscaledDeltaTime, FadeOutSeconds);
        }

        /// <summary>
        /// Runtime scan of the player's room: abstractRoom.creatures holds every creature
        /// (including lingering corpses). Dead, unrealized, player and harmless entries are
        /// ignored; a null room is treated as "unknown" (no suppression) so we never hide a real
        /// threat on a malformed frame. All exceptions are swallowed.
        /// </summary>
        internal static bool RoomHasLiveDangerousCreature(Player player)
        {
            try
            {
                Room room = player != null ? player.room : null;
                AbstractRoom abstractRoom = room != null ? room.abstractRoom : null;
                if (abstractRoom == null) return true;
                List<AbstractCreature> creatures = abstractRoom.creatures;
                if (creatures == null) return false;
                return ThreatPulseLogic.AnyLiveDangerous(creatures.Count, delegate (int i)
                {
                    AbstractCreature abstractCreature = creatures[i];
                    if (abstractCreature == null) return false;
                    Creature realized = abstractCreature.realizedCreature;
                    if (realized == null) return false;
                    if (ReferenceEquals(realized, player)) return false;
                    if (realized.dead) return false;
                    if (realized.Template == null) return false;
                    return realized.Template.dangerousToPlayer > 0f;
                });
            }
            catch
            {
                return true;
            }
        }

        private static void DrawHook(On.MoreSlugcats.ThreatPulser.orig_Draw orig,
            MoreSlugcats.ThreatPulser self, float timeStacker)
        {
            HUD.HUDCircle[] circles = null;
            float[] lastFades = null;
            float[] fades = null;
            bool scaled = false;
            try
            {
                float factor = 1f;
                PulseState state;
                if (self != null && ConfigEnabled() && States.TryGetValue(self, out state) && state != null)
                {
                    factor = Mathf.Clamp01(state.Suppression);
                }
                circles = self != null ? self.circles : null;
                if (factor < 0.9999f && circles != null && circles.Length > 0)
                {
                    // HUDCircle.Draw uses Mathf.Lerp(lastFade, fade, timeStacker) for the sprite
                    // alpha, so scaling both values for this call and restoring them right after
                    // applies the fade without touching the vanilla pulser state.
                    lastFades = new float[circles.Length];
                    fades = new float[circles.Length];
                    for (int i = 0; i < circles.Length; i++)
                    {
                        HUD.HUDCircle circle = circles[i];
                        if (circle == null) continue;
                        lastFades[i] = circle.lastFade;
                        fades[i] = circle.fade;
                        circle.lastFade *= factor;
                        circle.fade *= factor;
                    }
                    scaled = true;
                }
            }
            catch (Exception ex)
            {
                RWProtoPlugin.LogErrorOnce("threatpulse-draw-prepare", ex);
                scaled = false;
                lastFades = null;
                fades = null;
            }
            try
            {
                orig(self, timeStacker);
            }
            finally
            {
                if (scaled)
                {
                    try
                    {
                        for (int i = 0; i < circles.Length; i++)
                        {
                            HUD.HUDCircle circle = circles[i];
                            if (circle == null) continue;
                            circle.lastFade = lastFades[i];
                            circle.fade = fades[i];
                        }
                    }
                    catch (Exception ex)
                    {
                        RWProtoPlugin.LogErrorOnce("threatpulse-draw-restore", ex);
                    }
                }
            }
        }
    }
}
