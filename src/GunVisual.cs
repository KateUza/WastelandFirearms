using System;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using RWCustom;
using UnityEngine;

namespace AIGame2.RWProto
{
    /// <summary>
    /// release pure coordinate math shared by the visual root, the muzzle flash and
    /// TryGetMuzzleWorld. Kept free of Unity engine calls so the config/self-test build can
    /// exercise the exact production formulas.
    /// </summary>
    internal static class GunVisualMath
    {
        internal static float ContentWidthPx(WeaponDef weapon)
        {
            if (weapon == null) return 0f;
            Rect rect = weapon.ContentRectPx;
            if (rect.width > 0.001f && rect.height > 0.001f) return rect.width;
            return 0f;
        }

        /// <summary>
        /// One root scale for the body sprite, the moving part, the outline, the muzzle flash
        /// and the muzzle world point: cfg.Scale * visualScale * (displayWidth / contentWidth).
        /// Source-pixel count therefore controls detail, never world size. Legacy custom weapons
        /// without visual metadata keep the old cfg.Scale * visualScale sizing.
        /// </summary>
        internal static float RootScale(float cfgScale, WeaponDef weapon, float fallbackContentWidthPx)
        {
            if (weapon == null) return cfgScale;
            if (!weapon.HasVisualMetadata) return cfgScale * weapon.VisualScale;
            float contentWidth = ContentWidthPx(weapon);
            if (contentWidth <= 0.001f) contentWidth = fallbackContentWidthPx;
            if (contentWidth <= 0.001f || weapon.DisplayWidthWorldPx <= 0.001f)
            {
                return cfgScale * weapon.VisualScale;
            }
            return cfgScale * weapon.VisualScale * (weapon.DisplayWidthWorldPx / contentWidth);
        }

        /// <summary>Muzzle in sprite-local coordinates relative to the grip pivot; +y is up.</summary>
        internal static Vector2 MuzzleLocalPx(WeaponDef weapon)
        {
            if (weapon == null) return Vector2.zero;
            return new Vector2(weapon.MuzzlePx.x - weapon.PivotPx.x, weapon.PivotPx.y - weapon.MuzzlePx.y);
        }

        /// <summary>
        /// FSprite anchor from a top-left-origin source pixel: anchorX = pivotX / width,
        /// anchorY = 1 - pivotY / height. This puts the grip, not the canvas centre, on the root.
        /// </summary>
        internal static Vector2 PivotAnchor(Vector2 pivotPx, float textureWidthPx, float textureHeightPx)
        {
            float ax = textureWidthPx > 0.001f ? Mathf.Clamp01(pivotPx.x / textureWidthPx) : 0.5f;
            float ay = textureHeightPx > 0.001f ? Mathf.Clamp01(1f - pivotPx.y / textureHeightPx) : 0.5f;
            return new Vector2(ax, ay);
        }

        /// <summary>
        /// World muzzle from the same root transform used for drawing: aim origin + direction *
        /// orbitRadius, then the pivot-relative muzzle rotated by the aim direction. Left-facing
        /// aim mirrors the local Y axis exactly like _root.scaleY = -rootScale.
        /// </summary>
        internal static Vector2 MuzzleWorld(Vector2 anchor, Vector2 direction, float orbitRadius,
            WeaponDef weapon, float rootScale, bool flippedY)
        {
            Vector2 aim = anchor + direction * orbitRadius;
            if (weapon == null) return aim;
            if (!weapon.HasVisualMetadata)
            {
                // Legacy custom weapons: the old per-weapon offset is in source pixels scaled
                // by the root scale (release fixes the missing cfg.Scale factor via rootScale).
                return aim + direction * (weapon.MuzzleOffsetPx * rootScale);
            }
            Vector2 local = MuzzleLocalPx(weapon);
            Vector2 perpendicular = new Vector2(-direction.y, direction.x);
            float localY = local.y * rootScale * (flippedY ? -1f : 1f);
            return aim + direction * (local.x * rootScale) + perpendicular * localY;
        }

        /// <summary>World-pixel outline offset converted back into root-local units.</summary>
        internal static float WorldToLocalLength(float worldPx, float rootScale)
        {
            if (rootScale <= 0.0001f) return worldPx;
            return worldPx / rootScale;
        }
    }

    /// <summary>
    /// release mechanical micro-animation state machine (slide / pump / bolt). All timing is
    /// data-driven (source pixels + milliseconds) and deterministic so it can be unit-tested
    /// without a room. Offsets are negative = toward the stock; the root scale converts them to
    /// world pixels. No hand or player bone is ever touched.
    /// </summary>
    internal sealed class WeaponMechAnimator
    {
        internal string Mechanism = "none";
        internal float TravelPx;
        internal float DelaySeconds;
        internal float BackSeconds;
        internal float HoldSeconds;
        internal float ReturnSeconds;
        internal bool LockBackOnEmpty;
        internal bool PumpOnReload;

        internal float OffsetPx { get; private set; }
        internal bool Playing { get; private set; }
        internal float ElapsedSeconds { get; private set; }

        private float _delaySeconds;

        internal void Configure(WeaponDef weapon)
        {
            if (weapon == null)
            {
                Mechanism = "none";
                TravelPx = 0f;
                DelaySeconds = 0f;
                BackSeconds = 0f;
                HoldSeconds = 0f;
                ReturnSeconds = 0f;
                LockBackOnEmpty = false;
                PumpOnReload = false;
            }
            else
            {
                Mechanism = weapon.Mechanism;
                TravelPx = weapon.MechTravelPx;
                DelaySeconds = weapon.MechDelayMs / 1000f;
                BackSeconds = weapon.MechBackMs / 1000f;
                HoldSeconds = weapon.MechHoldMs / 1000f;
                ReturnSeconds = weapon.MechReturnMs / 1000f;
                LockBackOnEmpty = weapon.LockBackOnEmpty;
                PumpOnReload = weapon.PumpOnReload;
            }
            _delaySeconds = DelaySeconds;
        }

        internal void Reset()
        {
            OffsetPx = 0f;
            ElapsedSeconds = 0f;
            Playing = false;
            _delaySeconds = DelaySeconds;
        }

        /// <summary>
        /// Start one cycle. immediate=true skips the configured delay (shotgun reload-end
        /// pump micro cycle); immediate=false is the normal post-shot timeline.
        /// </summary>
        internal void Trigger(bool immediate)
        {
            if (TravelPx <= 0f || string.Equals(Mechanism, "none", StringComparison.OrdinalIgnoreCase))
            {
                Playing = false;
                OffsetPx = 0f;
                return;
            }
            Playing = true;
            ElapsedSeconds = 0f;
            _delaySeconds = immediate ? 0f : DelaySeconds;
            OffsetPx = 0f;
        }

        /// <summary>
        /// Advance the timeline. lockBack=true holds the slide at -travelPx (empty-magazine
        /// slide lock) until the magazine is refilled / reload completes, then it snaps to 0.
        /// </summary>
        internal float Update(float deltaTime, bool lockBack)
        {
            if (deltaTime < 0f) deltaTime = 0f;
            if (Playing)
            {
                ElapsedSeconds += deltaTime;
                float t = ElapsedSeconds - _delaySeconds;
                if (t <= 0f)
                {
                    OffsetPx = 0f;
                }
                else if (t < BackSeconds)
                {
                    OffsetPx = -TravelPx * (t / Mathf.Max(0.0001f, BackSeconds));
                }
                else
                {
                    t -= BackSeconds;
                    if (t < HoldSeconds)
                    {
                        OffsetPx = -TravelPx;
                    }
                    else
                    {
                        t -= HoldSeconds;
                        if (t < ReturnSeconds)
                        {
                            OffsetPx = -TravelPx * (1f - t / Mathf.Max(0.0001f, ReturnSeconds));
                        }
                        else
                        {
                            OffsetPx = 0f;
                            Playing = false;
                        }
                    }
                }
            }
            else
            {
                OffsetPx = 0f;
            }

            if (lockBack && TravelPx > 0f)
            {
                OffsetPx = -TravelPx;
            }
            return OffsetPx;
        }
    }

    /// <summary>
    /// release weapon visual: per-weapon body + moving part atlases (pistol slide / shotgun pump /
    /// rifle bolt), grip pivot anchors, one scale-decoupled root transform, world-pixel outline
    /// and muzzle flash, two-layer flash and a data-driven mechanical micro-animation. Textures
    /// are never touched before a valid room exists; failure falls back to the idle composite,
    /// then to built-in pixel blocks. Never throws out of Update.
    /// </summary>
    internal static class GunVisual
    {
        private const string PixelElement = "pixel";
        private const string WhiteElement = "Futile_White";

        private static FContainer _root;
        private static FSprite _bodySprite;
        private static FSprite _partSprite;
        private static FSprite[] _bodyOutline;
        private static FSprite[] _partOutline;
        private static FSprite _flashOuter;
        private static FSprite _flashCore;
        private static bool _initialized;
        private static bool _usingFallback;
        private static string _currentWeaponId;
        private static string _visualSignature;
        // release: atlas element used by the body sprite. Region warps can unload atlases, so
        // EnsureAssets verifies this element still exists before trusting the cached root.
        private static string _bodyElement;
        private static RoomCamera _camera;
        private static Room _room;
        private static Vector2 _lastDirection = Vector2.right;
        private static float _recoil;
        private static float _flashTimer;
        private static int _lastReloadCompletions = -1;
        private static readonly WeaponMechAnimator _mech = new WeaponMechAnimator();
        private static readonly HashSet<string> FailedAssets = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        private static readonly HashSet<string> MissingAssets = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        private static readonly HashSet<string> LoadFailedAssets = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        private static readonly HashSet<string> FallbackLogged = new HashSet<string>(StringComparer.OrdinalIgnoreCase);

        internal static void Shutdown()
        {
            try
            {
                DisposeRoot();
            }
            catch (Exception ex)
            {
                RWProtoPlugin.LogErrorOnce("gunvisual-shutdown", ex);
            }
            _camera = null;
            _room = null;
            _lastDirection = Vector2.right;
            _recoil = 0f;
            _flashTimer = 0f;
            _currentWeaponId = null;
            _usingFallback = false;
            _mech.Reset();
            _lastReloadCompletions = -1;
            FailedAssets.Clear();
            MissingAssets.Clear();
            LoadFailedAssets.Clear();
            FallbackLogged.Clear();
        }

        /// <summary>Menu/pause safety: hide without touching the atlas manager or disk.</summary>
        internal static void Suspend()
        {
            _recoil = 0f;
            _flashTimer = 0f;
            _camera = null;
            _room = null;
            _lastDirection = Vector2.right;
            _mech.Reset();
            _lastReloadCompletions = -1;
            DetachAndHide();
        }

        internal static void NotifyShot()
        {
            GunVisualConfig cfg = RWConfig.Current.GunVisual;
            if (!cfg.Enabled) return;
            _recoil = 1f;
            _flashTimer = cfg.MuzzleFlashDuration;
            if (_flashOuter != null) _flashOuter.isVisible = true;
            if (_flashCore != null) _flashCore.isVisible = cfg.MuzzleFlashCoreWorldPx > 0f;
            // release: one cycle per shot on the currently configured mechanism. The timeline
            // runs entirely inside the gun root, never on the slugcat's hand bones.
            _mech.Trigger(false);
        }

        /// <summary>
        /// Muzzle world point used by the fire ray, tracer, muzzle light, shell/ejection audio and
        /// the visual flash. release derives it from the same root scale + pivotPx + muzzlePx as
        /// the renderer, so changing gunVisual.scale or a weapon's displayWidthWorldPx keeps the
        /// visual muzzle and the ray origin 1:1. Returns false when disabled so the caller can
        /// use the legacy gun.muzzleOffset.
        /// </summary>
        internal static bool TryGetMuzzleWorld(Player self, RoomCamera camera, Vector2 direction,
            WeaponDef weapon, float fallbackOffset, out Vector2 muzzleWorld)
        {
            muzzleWorld = self != null ? self.mainBodyChunk.pos + direction * fallbackOffset : Vector2.zero;
            if (self == null || camera == null) return false;
            GunVisualConfig cfg = RWConfig.Current.GunVisual;
            if (!cfg.Enabled) return false;
            if (direction.sqrMagnitude > 0.0001f) direction.Normalize();
            float rootScale = GunVisualMath.RootScale(cfg.Scale, weapon, 0f);
            muzzleWorld = GunVisualMath.MuzzleWorld(GetAnchor(self), direction, cfg.OrbitRadius,
                weapon, rootScale, direction.x < 0f);
            return true;
        }

        private static Vector2 GetAnchor(Player self)
        {
            // mainBodyChunk == bodyChunks[0], the torso/shoulder centre (§12.3). No hand bone.
            return self.mainBodyChunk.pos;
        }

        internal static void Update(float deltaTime)
        {
            try
            {
                UpdateInternal(deltaTime);
            }
            catch (Exception ex)
            {
                DetachAndHide();
                RWProtoPlugin.LogErrorOnce("gunvisual-update", ex);
            }
        }

        private static void UpdateInternal(float deltaTime)
        {
            if (Futile.stage == null || Custom.rainWorld == null || Custom.rainWorld.processManager == null)
            {
                DetachAndHide();
                return;
            }
            RainWorldGame game = Custom.rainWorld.processManager.currentMainLoop as RainWorldGame;
            bool gameplay = game != null && !game.GamePaused && Application.isFocused;
            Player player = null;
            RoomCamera camera = null;
            if (gameplay)
            {
                if (!GameHooks.TryGetLocalPlayerCamera(out player, out camera)
                    || player == null || camera == null || camera.room == null
                    || player.room == null || player.room != camera.room
                    || player.dead || !player.Consious)
                {
                    gameplay = false;
                }
            }
            if (!gameplay)
            {
                _recoil = 0f;
                _flashTimer = 0f;
                DetachAndHide();
                _camera = null;
                _room = null;
                _lastDirection = Vector2.right;
                return;
            }

            if (!ReferenceEquals(camera, _camera) || !ReferenceEquals(camera.room, _room))
            {
                _recoil = 0f;
                _flashTimer = 0f;
                _mech.Reset();
                _lastReloadCompletions = -1;
                if (_root != null && _root.container != null) _root.RemoveFromContainer();
                _camera = camera;
                _room = camera.room;
            }

            GunVisualConfig cfg = RWConfig.Current.GunVisual;
            // release: normal mode (session weapons off) hides the gun sprite immediately.
            if (!WeaponModeRules.ShowGunSprite(WeaponSystem.WeaponsActive, cfg.Enabled))
            {
                DetachAndHide();
                return;
            }
            // release: zero-G narrowSpace tiles (OE_TREETOP canopy branches) are reported as
            // Player.BodyModeIndex.CorridorClimb by Player.cs:8809-8813. Only hide in real
            // pipes/shortcuts, otherwise the gun vanishes across the whole treetop room.
            if (GunVisualRules.ShouldHideInTunnel(cfg.HideInTunnels,
                player.enteringShortCut.HasValue,
                player.bodyMode == Player.BodyModeIndex.ClimbIntoShortCut,
                player.bodyMode == Player.BodyModeIndex.CorridorClimb,
                player.EffectiveRoomGravity))
            {
                DetachAndHide();
                return;
            }

            WeaponDef weapon = WeaponSystem.CurrentDef(player);
            if (weapon == null)
            {
                DetachAndHide();
                return;
            }
            if (!EnsureAssets(cfg, weapon))
            {
                DetachAndHide();
                return;
            }

            FContainer layer = null;
            try
            {
                // release: AboveCloudsView / RoofTopView / PinkSky elements render in the
                // RoomCamera "Water" layer (index 9), which is ABOVE "Foreground" (5). In such
                // rooms the gun must be attached to "GrabShaders" (10) or the cloud/sky plates
                // cover it completely (OE_TREETOP). Otherwise keep the normal Foreground layer.
                layer = camera.ReturnFContainer(
                    GunVisualRules.ResolveLayer(HasSkyBackgroundScene(camera.room)));
            }
            catch (Exception ex)
            {
                RWProtoPlugin.LogErrorOnce("gunvisual-container", ex);
            }
            if (layer == null)
            {
                DetachAndHide();
                return;
            }
            if (_root.container != layer)
            {
                if (_root.container != null) _root.RemoveFromContainer();
                layer.AddChild(_root);
            }
            _root.MoveToFront();
            _root.isVisible = true;

            Vector2 direction = AimMath.DirectionFromPlayer(player, camera);
            if (direction != Vector2.zero) _lastDirection = direction;
            direction = _lastDirection;
            bool flippedY = direction.x < 0f;

            float dt = Mathf.Max(0f, deltaTime);
            _recoil = Mathf.Max(0f, _recoil - dt / Mathf.Max(0.01f, cfg.RecoilRecoverySeconds));
            _flashTimer = Mathf.Max(0f, _flashTimer - dt);

            Vector2 aimWorld = GetAnchor(player) + direction * cfg.OrbitRadius;
            Vector2 gunScreen = AimMath.WorldToScreen(camera, aimWorld);
            gunScreen -= direction * (cfg.RecoilKickPx * Mathf.Clamp01(_recoil));

            _root.SetPosition(gunScreen.x, gunScreen.y);
            _root.rotation = AimMath.SpriteRotationDegrees(Vector2.zero, direction);
            float contentWidth = GunVisualMath.ContentWidthPx(weapon);
            if (contentWidth <= 0.001f && _bodySprite != null) contentWidth = _bodySprite.width;
            float rootScale = GunVisualMath.RootScale(cfg.Scale, weapon, contentWidth);
            if (rootScale <= 0.0001f) rootScale = 0.0001f;
            _root.scaleX = rootScale;
            _root.scaleY = flippedY ? -rootScale : rootScale;

            float brightness = Mathf.Clamp(cfg.Brightness, 0.5f, 2f);
            if (_bodySprite != null) _bodySprite.color = new Color(brightness, brightness, brightness, 1f);
            if (_partSprite != null) _partSprite.color = new Color(brightness, brightness, brightness, 1f);

            float partOffset = UpdateMechanism(player, weapon, dt);
            if (_partSprite != null) _partSprite.SetPosition(partOffset, 0f);
            UpdateOutlines(_bodyOutline, 0f, cfg, rootScale);
            UpdateOutlines(_partOutline, partOffset, cfg, rootScale);

            bool legacyFlashOffset = _usingFallback || !weapon.HasVisualMetadata || _bodySprite == null;
            Vector2 flashLocal = legacyFlashOffset
                ? new Vector2(weapon.MuzzleOffsetPx, 0f)
                : GunVisualMath.MuzzleLocalPx(weapon);
            float flashWorld = Mathf.Max(0.5f, cfg.MuzzleFlashWorldPx);
            float flashCoreWorld = Mathf.Max(0f, cfg.MuzzleFlashCoreWorldPx);
            if (_flashOuter != null)
            {
                _flashOuter.SetPosition(flashLocal.x, flashLocal.y);
                _flashOuter.width = flashWorld / rootScale;
                _flashOuter.height = flashWorld / rootScale;
                _flashOuter.rotation = cfg.MuzzleFlashRotation;
                _flashOuter.color = new Color(cfg.MuzzleFlashColor.r, cfg.MuzzleFlashColor.g,
                    cfg.MuzzleFlashColor.b, 1f);
                _flashOuter.alpha = cfg.MuzzleFlashColor.a;
                _flashOuter.isVisible = _flashTimer > 0f;
            }
            if (_flashCore != null)
            {
                _flashCore.SetPosition(flashLocal.x, flashLocal.y);
                _flashCore.width = Mathf.Max(0.5f, flashCoreWorld) / rootScale;
                _flashCore.height = Mathf.Max(0.5f, flashCoreWorld) / rootScale;
                _flashCore.rotation = cfg.MuzzleFlashRotation;
                _flashCore.color = new Color(cfg.MuzzleFlashCoreColor.r, cfg.MuzzleFlashCoreColor.g,
                    cfg.MuzzleFlashCoreColor.b, 1f);
                _flashCore.alpha = cfg.MuzzleFlashCoreColor.a;
                _flashCore.isVisible = _flashTimer > 0f && cfg.MuzzleFlashCoreWorldPx > 0f;
            }
        }

        /// <summary>
        /// release: true when this room mounts a BackgroundScene that draws its elements into
        /// the "Water" container above Foreground: AboveCloudsView, RoofTopView and the PinkSky
        /// alias (all of which construct AboveCloudsView / RoofTopView elements in the room).
        /// </summary>
        private static bool HasSkyBackgroundScene(Room room)
        {
            if (room == null || room.roomSettings == null || room.roomSettings.effects == null) return false;
            for (int i = 0; i < room.roomSettings.effects.Count; i++)
            {
                RoomSettings.RoomEffect effect = room.roomSettings.effects[i];
                if (effect == null) continue;
                RoomSettings.RoomEffect.Type type = effect.type;
                if (type == RoomSettings.RoomEffect.Type.AboveCloudsView
                    || type == RoomSettings.RoomEffect.Type.RoofTopView
                    || type == RoomSettings.RoomEffect.Type.PinkSky)
                {
                    return true;
                }
            }
            return false;
        }

        private static float UpdateMechanism(Player player, WeaponDef weapon, float dt)
        {
            WeaponDef stateDef;
            WeaponState state;
            bool hasState = WeaponSystem.TryGetVisualState(player, out stateDef, out state)
                && stateDef != null && string.Equals(stateDef.Id, weapon.Id, StringComparison.OrdinalIgnoreCase);
            if (!hasState || state == null)
            {
                _lastReloadCompletions = -1;
                return _mech.Update(dt, false);
            }

            if (_lastReloadCompletions < 0)
            {
                _lastReloadCompletions = state.ReloadCompletions;
            }
            else if (state.ReloadCompletions != _lastReloadCompletions)
            {
                _lastReloadCompletions = state.ReloadCompletions;
                if (_mech.PumpOnReload)
                {
                    // release: a reload close gives the pump shotgun one crisp forward/back rack.
                    _mech.Trigger(true);
                }
            }
            bool lockBack = _mech.LockBackOnEmpty && state.Mag <= 0;
            return _mech.Update(dt, lockBack);
        }

        private static void UpdateOutlines(FSprite[] sprites, float baseX, GunVisualConfig cfg, float rootScale)
        {
            if (sprites == null) return;
            bool visible = cfg.OutlineEnabled && cfg.OutlineWorldPx > 0f;
            float offset = GunVisualMath.WorldToLocalLength(cfg.OutlineWorldPx, rootScale);
            Color color = new Color(cfg.OutlineColor.r, cfg.OutlineColor.g, cfg.OutlineColor.b, 1f);
            for (int i = 0; i < sprites.Length; i++)
            {
                FSprite sprite = sprites[i];
                if (sprite == null) continue;
                float dx = i == 0 ? offset : i == 1 ? -offset : 0f;
                float dy = i == 2 ? offset : i == 3 ? -offset : 0f;
                sprite.SetPosition(baseX + dx, dy);
                sprite.color = color;
                sprite.alpha = cfg.OutlineColor.a;
                sprite.isVisible = visible;
            }
        }

        /// <summary>
        /// Lazy preload of the current weapon atlas on the first valid room. Returns false while
        /// the Futile atlas manager is not ready yet; detail is a short boot-log string.
        /// </summary>
        internal static bool PreloadCurrentWeapon(Player player, out string detail)
        {
            detail = "texture=pending";
            if (Futile.atlasManager == null || player == null) return false;
            GunVisualConfig cfg = RWConfig.Current.GunVisual;
            WeaponDef weapon = WeaponSystem.CurrentDef(player);
            if (weapon == null) return false;
            if (!EnsureAssets(cfg, weapon))
            {
                detail = "texture=" + weapon.Sprite + ":pending";
                return false;
            }
            detail = "texture=" + weapon.Sprite + (_usingFallback ? "(pixel-fallback)" : "(atlas)");
            return true;
        }

        private static string VisualSignature(WeaponDef weapon)
        {
            return string.Format(CultureInfo.InvariantCulture,
                "{0}|{1}|{2}|{3}|{4:0.###},{5:0.###}|{6}|{7:0.###},{8:0.###},{9:0.###},{10:0.###},{11:0.###}|{12}|{13}",
                weapon.Id, weapon.Sprite, weapon.BodySprite, weapon.PartSprite,
                weapon.PivotPx.x, weapon.PivotPx.y,
                weapon.Mechanism, weapon.MechTravelPx, weapon.MechDelayMs, weapon.MechBackMs,
                weapon.MechHoldMs, weapon.MechReturnMs,
                weapon.LockBackOnEmpty ? "1" : "0", weapon.PumpOnReload ? "1" : "0");
        }

        private static bool EnsureAssets(GunVisualConfig cfg, WeaponDef weapon)
        {
            string signature = VisualSignature(weapon);
            if (_initialized && _root != null && string.Equals(_visualSignature, signature, StringComparison.Ordinal))
            {
                // release: a region warp / room transition may unload the lazy atlas. The old
                // cache check trusted _initialized forever, leaving invisible sprites after the
                // texture was gone. Verify the body element still exists, else rebuild.
                bool elementPresent = string.IsNullOrEmpty(_bodyElement)
                    || (Futile.atlasManager != null
                        && Futile.atlasManager.DoesContainElementWithName(_bodyElement));
                if (GunVisualRules.AtlasStillReady(true, true, true, elementPresent))
                {
                    return true;
                }
                DisposeRoot();
            }
            if (Futile.atlasManager == null) return false;

            string pixelElement = null;
            if (Futile.atlasManager.DoesContainElementWithName(PixelElement)) pixelElement = PixelElement;
            else if (Futile.atlasManager.DoesContainElementWithName(WhiteElement)) pixelElement = WhiteElement;

            DisposeRoot();

            string atlasName = AtlasName(weapon);
            string bodyElement = null;
            string partElement = null;
            float bodyWidth = 0f;
            float bodyHeight = 0f;
            bool bodyUsed = false;
            bool partUsed = false;
            bool usedAtlas = false;

            // Preferred: separate fixed body + moving mechanism, both on the same source canvas.
            if (!string.IsNullOrEmpty(weapon.BodySprite) && !string.IsNullOrEmpty(weapon.PartSprite))
            {
                string bodyAtlas = VisualAtlasName(weapon.BodySprite);
                string partAtlas = VisualAtlasName(weapon.PartSprite);
                float bw;
                float bh;
                float pw;
                float ph;
                bool bodyReady = EnsureSpriteAtlas(weapon.BodySprite, bodyAtlas, out bw, out bh);
                bool partReady = bodyReady && EnsureSpriteAtlas(weapon.PartSprite, partAtlas, out pw, out ph);
                if (bodyReady && partReady)
                {
                    bodyElement = bodyAtlas;
                    bodyWidth = bw;
                    bodyHeight = bh;
                    partElement = partAtlas;
                    bodyUsed = true;
                    partUsed = true;
                    usedAtlas = true;
                }
            }

            // Fallback 1: the static idle composite (also the HUD silhouette source).
            if (!usedAtlas)
            {
                float cw;
                float ch;
                if (EnsureSpriteAtlas(weapon.Sprite, atlasName, out cw, out ch))
                {
                    bodyElement = atlasName;
                    bodyWidth = cw;
                    bodyHeight = ch;
                    bodyUsed = true;
                    usedAtlas = true;
                }
            }

            if (!bodyUsed && pixelElement == null)
            {
                _currentWeaponId = null;
                return false;
            }

            try
            {
                BuildRoot(cfg, weapon, bodyElement, partElement, bodyWidth, bodyHeight, pixelElement);
                _currentWeaponId = weapon.Id;
                _visualSignature = signature;
                _bodyElement = bodyUsed ? bodyElement : pixelElement;
                _usingFallback = !usedAtlas;
                _initialized = true;
                _lastReloadCompletions = -1;
                _mech.Configure(weapon);
                _mech.Reset();
                if (usedAtlas)
                {
                    if (RWProtoPlugin.Log != null)
                    {
                        RWProtoPlugin.Log.LogInfo("[gunvisual] " + weapon.Id + " atlas ready (body=" + weapon.BodySprite
                            + (partUsed ? ", part=" + weapon.PartSprite : "") + ", composite=" + weapon.Sprite
                            + ", flashElement=" + (pixelElement ?? atlasName) + ")");
                    }
                }
                else if (!FallbackLogged.Contains(weapon.Id))
                {
                    FallbackLogged.Add(weapon.Id);
                    if (RWProtoPlugin.Log != null)
                    {
                        RWProtoPlugin.Log.LogWarning("[gunvisual] " + weapon.Sprite
                            + ".png unavailable; using built-in pixel-block fallback");
                    }
                }
                return true;
            }
            catch (Exception ex)
            {
                RWProtoPlugin.LogErrorOnce("gunvisual-build", ex);
                DisposeRoot();
                if (pixelElement == null) return false;
                try
                {
                    BuildFallbackRoot(cfg, weapon, pixelElement);
                    _currentWeaponId = weapon.Id;
                    _visualSignature = signature;
                    _bodyElement = pixelElement;
                    _usingFallback = true;
                    _initialized = true;
                    _lastReloadCompletions = -1;
                    _mech.Configure(weapon);
                    _mech.Reset();
                    if (!FallbackLogged.Contains(weapon.Id))
                    {
                        FallbackLogged.Add(weapon.Id);
                        if (RWProtoPlugin.Log != null)
                        {
                            RWProtoPlugin.Log.LogWarning("[gunvisual] " + weapon.Id
                                + " atlas sprite failed; using built-in pixel-block fallback");
                        }
                    }
                    return true;
                }
                catch (Exception inner)
                {
                    RWProtoPlugin.LogErrorOnce("gunvisual-fallback", inner);
                    DisposeRoot();
                    return false;
                }
            }
        }

        private static string AtlasName(WeaponDef weapon)
        {
            // Single-image atlas element name == atlas name (§12.3). Keep the old pistol atlas
            // name stable for release compatibility.
            if (string.Equals(weapon.Id, "pistol", StringComparison.OrdinalIgnoreCase)) return "AIGame2Pistol";
            if (string.Equals(weapon.Id, "shotgun", StringComparison.OrdinalIgnoreCase)) return "AIGame2Shotgun";
            if (string.Equals(weapon.Id, "rifle", StringComparison.OrdinalIgnoreCase)) return "AIGame2Rifle";
            return "AIGame2Weapon_" + weapon.Id;
        }

        private static string VisualAtlasName(string spriteKey)
        {
            // Body/part atlases use their asset filename so the same file is only loaded once.
            return "AIGame2Visual_" + spriteKey;
        }

        private static FSprite CreateSprite(string element, Vector2 anchor, GunVisualConfig cfg)
        {
            FSprite sprite = new FSprite(element);
            sprite.anchorX = anchor.x;
            sprite.anchorY = anchor.y;
            float brightness = Mathf.Clamp(cfg.Brightness, 0.5f, 2f);
            sprite.color = new Color(brightness, brightness, brightness, 1f);
            return sprite;
        }

        private static FSprite[] CreateOutlines(FContainer root, string element, Vector2 anchor, GunVisualConfig cfg)
        {
            FSprite[] sprites = new FSprite[4];
            for (int i = 0; i < sprites.Length; i++)
            {
                FSprite outline = new FSprite(element);
                outline.anchorX = anchor.x;
                outline.anchorY = anchor.y;
                outline.color = new Color(cfg.OutlineColor.r, cfg.OutlineColor.g, cfg.OutlineColor.b, 1f);
                outline.alpha = cfg.OutlineColor.a;
                outline.isVisible = false;
                outline.SetPosition(0f, 0f);
                root.AddChild(outline);
                sprites[i] = outline;
            }
            return sprites;
        }

        private static void BuildRoot(GunVisualConfig cfg, WeaponDef weapon, string bodyElement,
            string partElement, float bodyWidth, float bodyHeight, string pixelElement)
        {
            FContainer root = new FContainer();
            if (bodyElement != null)
            {
                Vector2 anchor = weapon.HasVisualMetadata
                    ? GunVisualMath.PivotAnchor(weapon.PivotPx, bodyWidth, bodyHeight)
                    : new Vector2(0.5f, 0.5f);
                _bodyOutline = CreateOutlines(root, bodyElement, anchor, cfg);
                _bodySprite = CreateSprite(bodyElement, anchor, cfg);
                root.AddChild(_bodySprite);
                if (partElement != null)
                {
                    _partOutline = CreateOutlines(root, partElement, anchor, cfg);
                    _partSprite = CreateSprite(partElement, anchor, cfg);
                    root.AddChild(_partSprite);
                }
            }
            else
            {
                _bodyOutline = null;
                _partOutline = null;
                _bodySprite = null;
                _partSprite = null;
                BuildFallbackBody(root, cfg, weapon, pixelElement);
            }

            string flashElement = pixelElement ?? bodyElement;
            _flashOuter = new FSprite(flashElement);
            _flashOuter.anchorX = 0.5f;
            _flashOuter.anchorY = 0.5f;
            _flashOuter.SetPosition(0f, 0f);
            _flashOuter.rotation = cfg.MuzzleFlashRotation;
            _flashOuter.isVisible = false;
            root.AddChild(_flashOuter);

            _flashCore = new FSprite(flashElement);
            _flashCore.anchorX = 0.5f;
            _flashCore.anchorY = 0.5f;
            _flashCore.SetPosition(0f, 0f);
            _flashCore.rotation = cfg.MuzzleFlashRotation;
            _flashCore.isVisible = false;
            root.AddChild(_flashCore);

            root.isVisible = false;
            _root = root;
        }

        private static void BuildFallbackRoot(GunVisualConfig cfg, WeaponDef weapon, string pixelElement)
        {
            FContainer root = new FContainer();
            _bodyOutline = null;
            _partOutline = null;
            _bodySprite = null;
            _partSprite = null;
            BuildFallbackBody(root, cfg, weapon, pixelElement);

            _flashOuter = new FSprite(pixelElement);
            _flashOuter.anchorX = 0.5f;
            _flashOuter.anchorY = 0.5f;
            _flashOuter.SetPosition(weapon.MuzzleOffsetPx, 0f);
            _flashOuter.rotation = cfg.MuzzleFlashRotation;
            _flashOuter.isVisible = false;
            root.AddChild(_flashOuter);

            _flashCore = new FSprite(pixelElement);
            _flashCore.anchorX = 0.5f;
            _flashCore.anchorY = 0.5f;
            _flashCore.SetPosition(weapon.MuzzleOffsetPx, 0f);
            _flashCore.rotation = cfg.MuzzleFlashRotation;
            _flashCore.isVisible = false;
            root.AddChild(_flashCore);

            root.isVisible = false;
            _root = root;
        }

        private static void BuildFallbackBody(FContainer root, GunVisualConfig cfg, WeaponDef weapon, string element)
        {
            bool longGun = string.Equals(weapon.Id, "shotgun", StringComparison.OrdinalIgnoreCase)
                || string.Equals(weapon.Id, "rifle", StringComparison.OrdinalIgnoreCase);
            float bodyWidth = longGun ? 17f : 9f;
            if (cfg.OutlineEnabled && cfg.OutlineWorldPx > 0f)
            {
                FSprite glow = CreatePixel(element, bodyWidth + cfg.OutlineWorldPx * 2f,
                    4.5f + cfg.OutlineWorldPx * 2f, cfg.OutlineColor);
                glow.SetPosition(-1f, 0f);
                root.AddChild(glow);
            }
            FSprite body = CreatePixel(element, bodyWidth, 3.5f, new Color(0.26f, 0.27f, 0.30f, 1f));
            body.SetPosition(0f, 0f);
            root.AddChild(body);
            FSprite barrel = CreatePixel(element, longGun ? 10f : 6f, longGun ? 1.8f : 1.5f,
                new Color(0.15f, 0.15f, 0.17f, 1f));
            barrel.SetPosition(longGun ? 6f : 4f, 1.4f);
            root.AddChild(barrel);
            FSprite grip = CreatePixel(element, 3f, 4.5f, new Color(0.36f, 0.27f, 0.19f, 1f));
            grip.SetPosition(-2.5f, -3f);
            grip.rotation = 12f;
            root.AddChild(grip);
            if (longGun)
            {
                FSprite stock = CreatePixel(element, 5f, 3f, new Color(0.43f, 0.28f, 0.17f, 1f));
                stock.SetPosition(-9f, -0.5f);
                root.AddChild(stock);
            }
        }

        private static bool EnsureSpriteAtlas(string spriteKey, string atlasName, out float width, out float height)
        {
            width = 0f;
            height = 0f;
            if (Futile.atlasManager == null || string.IsNullOrEmpty(spriteKey)) return false;
            if (Futile.atlasManager.DoesContainElementWithName(atlasName))
            {
                try
                {
                    FSprite probe = new FSprite(atlasName);
                    width = probe.width;
                    height = probe.height;
                    if (width > 0f && height > 0f) return true;
                }
                catch
                {
                    // fall through to the file loader
                }
            }
            return TryLoadSpriteAtlas(spriteKey, atlasName, out width, out height);
        }

        private static bool TryLoadSpriteAtlas(string spriteKey, string atlasName, out float width, out float height)
        {
            width = 0f;
            height = 0f;
            if (FailedAssets.Contains(spriteKey)) return false;

            string path;
            try
            {
                path = PluginPaths.AssetFile(spriteKey + ".png");
            }
            catch (Exception ex)
            {
                FailedAssets.Add(spriteKey);
                RWProtoPlugin.LogErrorOnce("gunvisual-path", ex);
                return false;
            }

            if (!File.Exists(path))
            {
                FailedAssets.Add(spriteKey);
                if (MissingAssets.Add(spriteKey) && RWProtoPlugin.Log != null)
                {
                    RWProtoPlugin.Log.LogWarning("[gunvisual] missing weapon asset: " + path
                        + "; using built-in pixel-block fallback");
                }
                return false;
            }

            try
            {
                byte[] bytes = File.ReadAllBytes(path);
                Texture2D texture = new Texture2D(2, 2, TextureFormat.ARGB32, false);
                texture.filterMode = FilterMode.Point;
                texture.wrapMode = TextureWrapMode.Clamp;
                texture.anisoLevel = 0;
                if (!texture.LoadImage(bytes))
                {
                    UnityEngine.Object.Destroy(texture);
                    throw new Exception("Texture2D.LoadImage returned false");
                }
                texture.filterMode = FilterMode.Point;
                texture.wrapMode = TextureWrapMode.Clamp;
                texture.anisoLevel = 0;
                width = texture.width;
                height = texture.height;

                Futile.atlasManager.LoadAtlasFromTexture(atlasName, texture, false);
                if (!Futile.atlasManager.DoesContainElementWithName(atlasName))
                {
                    throw new Exception("atlas registered but element '" + atlasName + "' is missing");
                }
                if (RWProtoPlugin.Log != null)
                {
                    RWProtoPlugin.Log.LogInfo("[gunvisual] lazy-loaded assets/" + spriteKey + ".png ("
                        + texture.width + "x" + texture.height + ", FilterMode.Point) -> atlas " + atlasName);
                }
                return true;
            }
            catch (Exception ex)
            {
                FailedAssets.Add(spriteKey);
                if (LoadFailedAssets.Add(spriteKey) && RWProtoPlugin.Log != null)
                {
                    RWProtoPlugin.Log.LogWarning("[gunvisual] " + spriteKey + ".png load failed: " + ex.Message
                        + "; using built-in pixel-block fallback");
                }
                return false;
            }
        }

        private static FSprite CreatePixel(string element, float width, float height, Color color)
        {
            FSprite sprite = new FSprite(element);
            sprite.anchorX = 0.5f;
            sprite.anchorY = 0.5f;
            sprite.width = Mathf.Max(0.5f, width);
            sprite.height = Mathf.Max(0.5f, height);
            sprite.color = new Color(color.r, color.g, color.b, 1f);
            sprite.alpha = color.a;
            return sprite;
        }

        private static void DetachAndHide()
        {
            if (_root != null)
            {
                _root.isVisible = false;
                if (_root.container != null) _root.RemoveFromContainer();
            }
            if (_flashOuter != null) _flashOuter.isVisible = false;
            if (_flashCore != null) _flashCore.isVisible = false;
            // release: clean reset on menu/pause/tunnel/disable, leaving no stale slide/pump/bolt
            // offset or running timer behind for the next gameplay frame.
            _mech.Reset();
            _lastReloadCompletions = -1;
            if (_partSprite != null) _partSprite.SetPosition(0f, 0f);
            for (int i = 0; _partOutline != null && i < _partOutline.Length; i++)
            {
                if (_partOutline[i] != null) _partOutline[i].SetPosition(0f, 0f);
            }
        }

        private static void DisposeRoot()
        {
            if (_root != null)
            {
                try
                {
                    if (_root.container != null) _root.RemoveFromContainer();
                    _root.RemoveAllChildren();
                }
                catch (Exception ex)
                {
                    RWProtoPlugin.LogErrorOnce("gunvisual-dispose", ex);
                }
                _root = null;
            }
            _bodySprite = null;
            _partSprite = null;
            _bodyOutline = null;
            _partOutline = null;
            _flashOuter = null;
            _flashCore = null;
            _initialized = false;
            _visualSignature = null;
            _bodyElement = null;
            _mech.Reset();
            _lastReloadCompletions = -1;
        }
    }
}
