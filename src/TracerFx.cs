using System;
using System.Collections.Generic;
using RWCustom;
using UnityEngine;

namespace AIGame2.RWProto
{
    /// <summary>
    /// Verified Futile / RoomCamera coordinate conversion. See the reverse-engineering notes.
    /// The mouse->world formula is the one Rain World itself uses in its dev tools
    /// (Player.cs:5607): (Futile.mousePosition + camera.pos) * (doubleZoom ? 0.5 : 1).
    /// </summary>
    internal static class AimMath
    {
        internal static Vector2 MouseScreen()
        {
            if (Futile.screen == null) return Vector2.zero;
            Vector3 mouse = Futile.mousePosition;
            return new Vector2(mouse.x, mouse.y);
        }

        internal static Vector2 MouseWorld(RoomCamera camera)
        {
            if (camera == null) return Vector2.zero;
            Vector2 mouse = MouseScreen();
            return (mouse + camera.pos) * (RoomCamera.doubleZoomMode ? 0.5f : 1f);
        }

        internal static Vector2 WorldToScreen(RoomCamera camera, Vector2 world)
        {
            if (camera == null) return Vector2.zero;
            return world * (RoomCamera.doubleZoomMode ? 2f : 1f) - camera.pos;
        }

        internal static Vector2 DirectionFromPlayer(Player self, RoomCamera camera)
        {
            if (self == null || camera == null) return Vector2.zero;
            Vector2 delta = MouseWorld(camera) - self.mainBodyChunk.pos;
            float sqrMagnitude = delta.sqrMagnitude;
            if (sqrMagnitude < 4f) return Vector2.zero;
            return delta / Mathf.Sqrt(sqrMagnitude);
        }

        /// <summary>
        /// FSprite rotation is clockwise-positive in Rain World: FNode.UpdateMatrix passes
        /// -rotation in radians into FMatrix.SetScaleThenRotate, which maps local +X to
        /// (cos(theta), -sin(theta)). Mathf.Atan2 is counter-clockwise-positive in the y-up
        /// screen space, so the sign must be negated. This is the release vertical-mirror root cause.
        /// </summary>
        internal static float SpriteRotationDegrees(Vector2 fromScreen, Vector2 toScreen)
        {
            return -Mathf.Atan2(toScreen.y - fromScreen.y, toScreen.x - fromScreen.x) * Mathf.Rad2Deg;
        }
    }

    /// <summary>
    /// Restrained white pixel smoke tracers built from Futile's built-in "pixel" element.
    /// Each tracer is a single stretched FSprite whose alpha fades every frame and whose
    /// endpoints are reprojected from world space every frame so the line stays attached
    /// to the room while the camera moves.
    /// </summary>
    internal static class TracerFx
    {
        private sealed class Tracer
        {
            internal FSprite Sprite;
            internal RoomCamera Camera;
            internal Vector2 StartWorld;
            internal Vector2 EndWorld;
            internal float Age;
            internal float Life;
            internal float StartAlpha;
        }

        private static readonly List<Tracer> Active = new List<Tracer>();

        internal static void Spawn(RoomCamera camera, Vector2 startWorld, Vector2 endWorld, float lifeSeconds, float alpha, float thickness)
        {
            if (camera == null || lifeSeconds <= 0f || alpha <= 0f) return;
            if (Futile.stage == null) return;

            Vector2 startScreen;
            Vector2 endScreen;
            if (!TryWorldToScreen(camera, startWorld, out startScreen) || !TryWorldToScreen(camera, endWorld, out endScreen)) return;

            float length = Vector2.Distance(startScreen, endScreen);
            if (length < 0.01f) return;

            try
            {
                FSprite sprite = new FSprite("pixel");
                sprite.anchorX = 0f;
                sprite.anchorY = 0.5f;
                sprite.color = Color.white;
                sprite.alpha = alpha;
                sprite.width = length;
                sprite.height = Mathf.Max(0.5f, thickness);
                sprite.rotation = AimMath.SpriteRotationDegrees(startScreen, endScreen);
                sprite.SetPosition(startScreen.x, startScreen.y);
                Futile.stage.AddChild(sprite);
                sprite.MoveToFront();

                Active.Add(new Tracer
                {
                    Sprite = sprite,
                    Camera = camera,
                    StartWorld = startWorld,
                    EndWorld = endWorld,
                    Age = 0f,
                    Life = lifeSeconds,
                    StartAlpha = alpha
                });
            }
            catch (Exception ex)
            {
                RWProtoPlugin.LogErrorOnce("tracer-spawn", ex);
            }
        }

        internal static void Update(float deltaTime)
        {
            if (Active.Count == 0) return;
            if (deltaTime < 0f) deltaTime = 0f;

            for (int i = Active.Count - 1; i >= 0; i--)
            {
                Tracer tracer = Active[i];
                tracer.Age += deltaTime;
                float fade = 1f - (tracer.Age / tracer.Life);
                if (fade <= 0f || tracer.Sprite == null || tracer.Sprite.container == null)
                {
                    RemoveAt(i);
                    continue;
                }

                tracer.Sprite.alpha = tracer.StartAlpha * fade;
                Vector2 startScreen;
                Vector2 endScreen;
                if (tracer.Camera != null && tracer.Camera.room != null
                    && TryWorldToScreen(tracer.Camera, tracer.StartWorld, out startScreen)
                    && TryWorldToScreen(tracer.Camera, tracer.EndWorld, out endScreen))
                {
                    float length = Vector2.Distance(startScreen, endScreen);
                    if (length >= 0.01f)
                    {
                        tracer.Sprite.SetPosition(startScreen.x, startScreen.y);
                        tracer.Sprite.width = length;
                        tracer.Sprite.rotation = AimMath.SpriteRotationDegrees(startScreen, endScreen);
                    }
                }
            }
        }

        internal static void Clear()
        {
            for (int i = Active.Count - 1; i >= 0; i--)
            {
                RemoveAt(i);
            }
            Active.Clear();
        }

        private static bool TryWorldToScreen(RoomCamera camera, Vector2 world, out Vector2 screen)
        {
            screen = default(Vector2);
            if (camera == null) return false;
            screen = AimMath.WorldToScreen(camera, world);
            return true;
        }

        private static void RemoveAt(int index)
        {
            try
            {
                if (Active[index].Sprite != null)
                {
                    Active[index].Sprite.RemoveFromContainer();
                }
            }
            catch (Exception ex)
            {
                RWProtoPlugin.LogErrorOnce("tracer-remove", ex);
            }
            Active.RemoveAt(index);
        }
    }

    /// <summary>
    /// HUD layer pixel crosshair, hit sparks/splashes and system-cursor management.
    /// All sprites are FSprite nodes parented under the active RoomCamera's
    /// "HUD" FContainer (RoomCamera.ReturnFContainer("HUD")).
    ///
    /// The "pixel" atlas element is loaded by RainWorld.LoadResources(), which can run
    /// after BepInEx plugins start. Initialization is therefore deferred until an in-game
    /// camera and a usable atlas element are both ready ("pixel" preferred, "Futile_White"
    /// fallback). Never create an FSprite before that check.
    /// </summary>
    internal static class HudFx
    {
        private sealed class Particle
        {
            internal FSprite Sprite;
            internal FSprite OutlineSprite;
            internal Vector2 WorldPos;
            internal Vector2 WorldVel;
            internal float Age;
            internal float Life;
            internal float StartSize;
            internal float EndSize;
            internal float Gravity;
            internal float Drag;
            internal float StartAlpha;
            internal float OutlineStartAlpha;
            internal float OutlinePadding;
        }

        private const string PreferredElement = "pixel";
        private const string FallbackElement = "Futile_White";

        private static readonly List<Particle> Particles = new List<Particle>();
        private static FContainer _crosshairRoot;
        private static FContainer _fxRoot;
        private static FSprite[] _arms;
        private static FSprite[] _outlineArms;
        private static RoomCamera _camera;
        private static Room _room;
        private static float _kick;
        private static bool _initialized;
        private static string _elementName;

        internal static void Kick()
        {
            _kick = 1f;
        }

        internal static void RestoreCursor()
        {
            Cursor.visible = true;
        }

        internal static void Shutdown()
        {
            DisposeRoots();
            _camera = null;
            _room = null;
            _kick = 0f;
            Cursor.visible = true;
        }

        /// <summary>release: hide/clear without touching the atlas manager (safe for menu/pause frames).</summary>
        internal static void Suspend()
        {
            ClearParticles();
            DetachAndHideRoots();
            _camera = null;
            _room = null;
            _kick = 0f;
            RestoreCursor();
        }

        internal static void Update(float deltaTime)
        {
            try
            {
                UpdateInternal(deltaTime);
            }
            catch (Exception ex)
            {
                Cursor.visible = true;
                RWProtoPlugin.LogErrorOnce("hudfx-update", ex);
            }
        }

        private static void UpdateInternal(float deltaTime)
        {
            if (Futile.stage == null)
            {
                RestoreCursor();
                return;
            }

            RainWorldGame game = null;
            if (Custom.rainWorld != null && Custom.rainWorld.processManager != null)
            {
                game = Custom.rainWorld.processManager.currentMainLoop as RainWorldGame;
            }

            bool gameplay = game != null && !game.GamePaused && Application.isFocused;
            Player player = null;
            RoomCamera camera = null;
            if (gameplay)
            {
                FindLocalPlayerCamera(game, out player, out camera);
                if (player == null || camera == null || camera.room == null || player.room == null || player.dead)
                {
                    gameplay = false;
                }
            }

            if (!gameplay)
            {
                _kick = 0f;
                ClearParticles();
                DetachAndHideRoots();
                _camera = camera;
                _room = camera != null ? camera.room : null;
                RestoreCursor();
                return;
            }

            if (!ReferenceEquals(camera, _camera) || !ReferenceEquals(camera.room, _room))
            {
                ClearParticles();
                _camera = camera;
                _room = camera.room;
            }

            FContainer hud = null;
            try
            {
                hud = camera.ReturnFContainer("HUD");
            }
            catch (Exception ex)
            {
                RWProtoPlugin.LogErrorOnce("hudfx-container", ex);
            }
            if (hud == null)
            {
                ClearParticles();
                DetachAndHideRoots();
                RestoreCursor();
                return;
            }

            // Never construct an FSprite before the atlas element is loaded. If it is not
            // ready yet, keep the system cursor and retry next frame.
            if (!EnsureRoots(camera))
            {
                DetachAndHideRoots();
                RestoreCursor();
                return;
            }
            AttachToHud(hud);

            CrosshairConfig cfg = RWConfig.Current.Crosshair;
            bool weaponsActive = WeaponSystem.WeaponsActive;
            if (WeaponModeRules.ShouldShowCrosshair(weaponsActive, cfg.Enabled, DebugSpawner.PanelOpen))
            {
                // Same conversion pair as the gun (AimMath), so the crosshair sits exactly on the
                // screen point the bullet is traced through.
                Vector2 screenAim = AimMath.WorldToScreen(camera, AimMath.MouseWorld(camera));
                LayoutCrosshair(screenAim, cfg);
                _crosshairRoot.isVisible = true;
                Cursor.visible = !WeaponModeRules.ShouldHideSystemCursor(weaponsActive, cfg.Enabled,
                    DebugSpawner.PanelOpen, cfg.HideSystemCursor);
            }
            else
            {
                // release: normal mode (weapons off) or the F7 panel hides the pixel crosshair
                // and always restores the OS cursor so keyboard/mouse remains usable.
                _crosshairRoot.isVisible = false;
                RestoreCursor();
            }

            if (_kick > 0f)
            {
                float seconds = Mathf.Max(0.01f, cfg.KickSeconds);
                _kick = Mathf.Max(0f, _kick - deltaTime / seconds);
            }

            UpdateParticles(camera, deltaTime);
            _fxRoot.isVisible = Particles.Count > 0;
        }

        private static bool EnsureRoots(RoomCamera camera)
        {
            if (camera == null || camera.room == null) return false;
            if (Futile.stage == null || Futile.screen == null) return false;

            bool complete = _initialized && _crosshairRoot != null && _fxRoot != null
                && _arms != null && _outlineArms != null && !string.IsNullOrEmpty(_elementName);
            if (complete) return true;

            // Discard any partial/corrupt state, for example after an interrupted attempt.
            _initialized = false;
            DisposeRoots();

            if (Futile.atlasManager == null) return false;
            string element = null;
            if (Futile.atlasManager.DoesContainElementWithName(PreferredElement)) element = PreferredElement;
            else if (Futile.atlasManager.DoesContainElementWithName(FallbackElement)) element = FallbackElement;
            if (element == null) return false;

            try
            {
                FContainer crosshairRoot = new FContainer();
                crosshairRoot.isVisible = false;
                FSprite[] outlineArms = new FSprite[4];
                FSprite[] arms = new FSprite[4];
                for (int i = 0; i < 4; i++)
                {
                    outlineArms[i] = CreatePixel(element, new Color(0f, 0f, 0f, 0.8f));
                    crosshairRoot.AddChild(outlineArms[i]);
                }
                for (int i = 0; i < 4; i++)
                {
                    arms[i] = CreatePixel(element, Color.white);
                    crosshairRoot.AddChild(arms[i]);
                }

                FContainer fxRoot = new FContainer();
                fxRoot.isVisible = false;

                // Commit only after every sprite was created successfully. A failed attempt
                // therefore leaves no half-built roots behind and is retried on the next frame.
                _crosshairRoot = crosshairRoot;
                _arms = arms;
                _outlineArms = outlineArms;
                _fxRoot = fxRoot;
                _elementName = element;
                _initialized = true;
                if (RWProtoPlugin.Log != null)
                {
                    RWProtoPlugin.Log.LogInfo("[hudfx] ready (element=" + element + ")");
                }
                return true;
            }
            catch (Exception ex)
            {
                RWProtoPlugin.LogErrorOnce("hudfx-init", ex);
                _initialized = false;
                _crosshairRoot = null;
                _arms = null;
                _outlineArms = null;
                _fxRoot = null;
                _elementName = null;
                return false;
            }
        }

        private static FSprite CreatePixel(string elementName, Color color)
        {
            FSprite sprite = new FSprite(elementName);
            sprite.anchorX = 0.5f;
            sprite.anchorY = 0.5f;
            sprite.color = new Color(color.r, color.g, color.b, 1f);
            sprite.alpha = color.a;
            return sprite;
        }

        private static void DetachAndHideRoots()
        {
            if (_crosshairRoot != null)
            {
                _crosshairRoot.isVisible = false;
                if (_crosshairRoot.container != null) _crosshairRoot.RemoveFromContainer();
            }
            if (_fxRoot != null)
            {
                _fxRoot.isVisible = false;
                if (_fxRoot.container != null) _fxRoot.RemoveFromContainer();
            }
        }

        private static void DisposeRoots()
        {
            ClearParticles();
            if (_crosshairRoot != null)
            {
                _crosshairRoot.RemoveFromContainer();
                _crosshairRoot.RemoveAllChildren();
                _crosshairRoot = null;
            }
            if (_fxRoot != null)
            {
                _fxRoot.RemoveFromContainer();
                _fxRoot.RemoveAllChildren();
                _fxRoot = null;
            }
            _arms = null;
            _outlineArms = null;
            _elementName = null;
            _initialized = false;
        }

        private static void AttachToHud(FContainer hud)
        {
            if (hud == null) return;
            if (_crosshairRoot.container != hud)
            {
                if (_crosshairRoot.container != null) _crosshairRoot.RemoveFromContainer();
                hud.AddChild(_crosshairRoot);
                _crosshairRoot.MoveToFront();
            }
            if (_fxRoot.container != hud)
            {
                if (_fxRoot.container != null) _fxRoot.RemoveFromContainer();
                hud.AddChild(_fxRoot);
                _fxRoot.MoveToFront();
                _crosshairRoot.MoveToFront();
            }
        }

        private static void LayoutCrosshair(Vector2 center, CrosshairConfig cfg)
        {
            float gap = cfg.Gap + Mathf.Clamp01(_kick) * cfg.KickPixels;
            float length = cfg.Size;
            float thickness = cfg.Thickness;
            float offset = gap * 0.5f + length * 0.5f;

            Vector2[] positions =
            {
                center + new Vector2(-offset, 0f),
                center + new Vector2(offset, 0f),
                center + new Vector2(0f, offset),
                center + new Vector2(0f, -offset)
            };

            for (int i = 0; i < 4; i++)
            {
                bool horizontal = i < 2;
                float width = horizontal ? length : thickness;
                float height = horizontal ? thickness : length;
                SetArm(_arms[i], positions[i], width, height, cfg.Color);
                if (_outlineArms[i] != null)
                {
                    _outlineArms[i].isVisible = cfg.Outline;
                    if (cfg.Outline)
                    {
                        SetArm(_outlineArms[i], positions[i], width + 1f, height + 1f, cfg.OutlineColor);
                    }
                }
            }
        }

        private static void SetArm(FSprite sprite, Vector2 position, float width, float height, Color color)
        {
            if (sprite == null) return;
            sprite.isVisible = true;
            sprite.SetPosition(position.x, position.y);
            sprite.width = Mathf.Max(0.5f, width);
            sprite.height = Mathf.Max(0.5f, height);
            sprite.color = new Color(color.r, color.g, color.b, 1f);
            sprite.alpha = color.a;
        }

        internal static void SpawnHit(RoomCamera camera, Vector2 worldPoint, Vector2 surfaceNormal, bool creature,
            Color? sparkColorOverride = null, Color? flashColorOverride = null, float flashSizeOverride = -1f,
            float flashLifeOverride = -1f, int particleCountOverride = -1)
        {
            HitFxConfig cfg = RWConfig.Current.HitFx;
            if (!cfg.Enabled || camera == null) return;

            if (!EnsureRoots(camera)) return;
            if (_fxRoot == null) return;

            if (!ReferenceEquals(camera, _camera) || !ReferenceEquals(camera.room, _room))
            {
                ClearParticles();
                _camera = camera;
                _room = camera.room;
            }
            try
            {
                FContainer hud = camera.ReturnFContainer("HUD");
                if (hud != null) AttachToHud(hud);
            }
            catch (Exception ex)
            {
                RWProtoPlugin.LogErrorOnce("hudfx-container", ex);
            }

            if (surfaceNormal.sqrMagnitude < 0.0001f) surfaceNormal = Vector2.up;
            surfaceNormal.Normalize();
            Vector2 tangent = new Vector2(-surfaceNormal.y, surfaceNormal.x);

            // Spawn the flash first so it sits below the debris; each sprite also has an
            // optional dark outline so the impact stays visible on bright walls/backgrounds.
            // release: optional overrides let callers (DaddyCorruption) reuse the same particle
            // pipeline with their own purple-blue palette without duplicating the FX code.
            Color sparkColor = sparkColorOverride ?? (creature ? cfg.CreatureColor : cfg.WallColor);
            Color flashColor = flashColorOverride ?? (creature ? cfg.CreatureFlashColor : cfg.WallFlashColor);
            float flashSize = flashSizeOverride >= 0f ? flashSizeOverride : (creature ? cfg.CreatureFlashSize : cfg.WallFlashSize);
            float flashLife = flashLifeOverride >= 0f ? flashLifeOverride : (creature ? cfg.CreatureFlashLife : cfg.WallFlashLife);
            if (flashSize > 0f && flashLife > 0f)
            {
                SpawnParticle(camera, cfg, worldPoint, Vector2.zero, flashLife,
                    flashSize, flashSize * 0.3f, flashColor, 0f, 0f);
            }

            int count = particleCountOverride >= 0 ? particleCountOverride : (creature ? cfg.CreatureParticles : cfg.WallParticles);
            for (int i = 0; i < count; i++)
            {
                float spread = UnityEngine.Random.Range(-1f, 1f) * cfg.Spread;
                Vector2 direction = (surfaceNormal + tangent * spread).normalized;
                float speed = UnityEngine.Random.Range(cfg.SpeedMin, cfg.SpeedMax);
                Vector2 velocity = direction * speed + Vector2.up * (speed * cfg.UpBias);
                float life = UnityEngine.Random.Range(cfg.LifeMin, cfg.LifeMax);
                float size = UnityEngine.Random.Range(cfg.SizeMin, cfg.SizeMax);
                SpawnParticle(camera, cfg, worldPoint, velocity, life, size, size * 0.5f,
                    sparkColor, cfg.Gravity, cfg.Drag);
            }

            _fxRoot.isVisible = Particles.Count > 0;
        }

        /// <summary>
        /// release: dedicated purple-blue impact for DaddyCorruption bulb/leg hits. Colors, flash
        /// size/life and debris count come from rw_tuning.json.antiHazard.daddyCorruptionHit*.
        /// </summary>
        internal static void SpawnCorruptionHit(RoomCamera camera, Vector2 worldPoint, Vector2 surfaceNormal,
            AntiHazardConfig cfg)
        {
            if (cfg == null || !cfg.DaddyEnabled) return;
            SpawnHit(camera, worldPoint, surfaceNormal, true,
                cfg.DaddyCorruptionHitSparkColor,
                cfg.DaddyCorruptionHitFlashColor,
                cfg.DaddyCorruptionHitFlashSize,
                cfg.DaddyCorruptionHitFlashLife,
                cfg.DaddyCorruptionHitParticles);
        }

        /// <summary>release sprint dust: tiny faint pixel dots at the feet, no outline, no impact flash.</summary>
        internal static void SpawnDust(RoomCamera camera, Vector2 worldPos, Vector2 worldVel, float life,
            float size, Color color, float gravity, float drag)
        {
            if (camera == null || camera.room == null || life <= 0f || size <= 0f || color.a <= 0f) return;
            if (!EnsureRoots(camera) || _fxRoot == null) return;
            if (!ReferenceEquals(camera, _camera) || !ReferenceEquals(camera.room, _room))
            {
                ClearParticles();
                _camera = camera;
                _room = camera.room;
            }
            try
            {
                FContainer hud = camera.ReturnFContainer("HUD");
                if (hud != null) AttachToHud(hud);
            }
            catch (Exception ex)
            {
                RWProtoPlugin.LogErrorOnce("hudfx-container", ex);
            }
            HitFxConfig fx = RWConfig.Current.HitFx;
            SpawnParticle(camera, fx, worldPos, worldVel, life, size, size * 0.4f, color, gravity, drag, false);
            _fxRoot.isVisible = Particles.Count > 0;
        }

        private static void SpawnParticle(RoomCamera camera, HitFxConfig cfg, Vector2 worldPos, Vector2 worldVel,
            float life, float startSize, float endSize, Color color, float gravity, float drag, bool allowOutline = true)
        {
            if (life <= 0f || startSize <= 0f) return;
            if (string.IsNullOrEmpty(_elementName) || _fxRoot == null) return;
            Vector2 screen = AimMath.WorldToScreen(camera, worldPos);

            FSprite outlineSprite = null;
            float outlinePadding = 0f;
            float outlineStartAlpha = 0f;
            if (allowOutline && cfg.Outline && cfg.OutlinePadding > 0f)
            {
                outlineSprite = CreatePixel(_elementName, cfg.OutlineColor);
                outlinePadding = cfg.OutlinePadding;
                outlineStartAlpha = cfg.OutlineColor.a;
                float outlineSize = Mathf.Max(0.5f, startSize + outlinePadding);
                outlineSprite.width = outlineSize;
                outlineSprite.height = outlineSize;
                outlineSprite.SetPosition(screen.x, screen.y);
                _fxRoot.AddChild(outlineSprite);
            }

            FSprite sprite = CreatePixel(_elementName, color);
            sprite.width = Mathf.Max(0.5f, startSize);
            sprite.height = Mathf.Max(0.5f, startSize);
            sprite.SetPosition(screen.x, screen.y);
            _fxRoot.AddChild(sprite);
            Particles.Add(new Particle
            {
                Sprite = sprite,
                OutlineSprite = outlineSprite,
                WorldPos = worldPos,
                WorldVel = worldVel,
                Age = 0f,
                Life = life,
                StartSize = startSize,
                EndSize = endSize,
                Gravity = gravity,
                Drag = drag,
                StartAlpha = color.a,
                OutlineStartAlpha = outlineStartAlpha,
                OutlinePadding = outlinePadding
            });
        }

        private static void UpdateParticles(RoomCamera camera, float deltaTime)
        {
            for (int i = Particles.Count - 1; i >= 0; i--)
            {
                Particle particle = Particles[i];
                particle.Age += deltaTime;
                float progress = particle.Age / particle.Life;
                if (progress >= 1f || particle.Sprite == null || particle.Sprite.container == null)
                {
                    RemoveParticleAt(i);
                    continue;
                }

                particle.WorldVel.y -= particle.Gravity * deltaTime;
                if (particle.Drag > 0f)
                {
                    particle.WorldVel *= Mathf.Exp(-particle.Drag * deltaTime);
                }
                particle.WorldPos += particle.WorldVel * deltaTime;

                Vector2 screen = AimMath.WorldToScreen(camera, particle.WorldPos);
                particle.Sprite.SetPosition(screen.x, screen.y);
                float size = Mathf.Lerp(particle.StartSize, particle.EndSize, progress);
                particle.Sprite.width = Mathf.Max(0.5f, size);
                particle.Sprite.height = Mathf.Max(0.5f, size);
                particle.Sprite.alpha = particle.StartAlpha * (1f - progress);

                if (particle.OutlineSprite != null)
                {
                    particle.OutlineSprite.SetPosition(screen.x, screen.y);
                    float outlineSize = Mathf.Max(0.5f, size + particle.OutlinePadding);
                    particle.OutlineSprite.width = outlineSize;
                    particle.OutlineSprite.height = outlineSize;
                    particle.OutlineSprite.alpha = particle.OutlineStartAlpha * (1f - progress);
                }
            }
        }

        private static void ClearParticles()
        {
            for (int i = Particles.Count - 1; i >= 0; i--)
            {
                RemoveParticleAt(i);
            }
            Particles.Clear();
        }

        private static void RemoveParticleAt(int index)
        {
            try
            {
                Particle particle = Particles[index];
                if (particle.Sprite != null)
                {
                    particle.Sprite.RemoveFromContainer();
                }
                if (particle.OutlineSprite != null)
                {
                    particle.OutlineSprite.RemoveFromContainer();
                }
            }
            catch (Exception ex)
            {
                RWProtoPlugin.LogErrorOnce("hudfx-remove", ex);
            }
            Particles.RemoveAt(index);
        }

        private static void FindLocalPlayerCamera(RainWorldGame game, out Player player, out RoomCamera camera)
        {
            player = null;
            camera = null;
            if (game == null || game.cameras == null) return;
            for (int i = 0; i < game.cameras.Length; i++)
            {
                RoomCamera candidate = game.cameras[i];
                if (candidate == null) continue;
                AbstractCreature followed = candidate.followAbstractCreature;
                Player followedPlayer = followed != null ? followed.realizedCreature as Player : null;
                if (followedPlayer == null || followedPlayer.isNPC) continue;
                player = followedPlayer;
                camera = candidate;
                return;
            }
        }
    }
}
