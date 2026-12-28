using System;
using System.Collections.Generic;
using System.Globalization;
using System.Runtime.CompilerServices;
using RWCustom;
using UnityEngine;

namespace AIGame2.RWProto
{
    /// <summary>
    /// release scavenger headshot tuning. headHitPadPx is the extra head-hit radius added to
    /// bodyChunks[2].rad by the gun ray (0..12). goreEnabled only gates the visual gore: the
    /// headshot judgement, crack sound and gold/white sparks still run when it is off.
    /// </summary>
    internal sealed class ScavengerHeadshotConfig
    {
        internal bool Enabled = true;
        internal bool GoreEnabled = true;
        internal float HeadHitPadPx = 4.5f;
        internal int ParticleCount = 16;
        internal bool SoundEnabled = true;

        internal void Apply(Dictionary<string, object> s)
        {
            if (s == null) return;
            Enabled = JsonRead.Bool(s, "enabled", Enabled);
            GoreEnabled = JsonRead.Bool(s, "goreEnabled", GoreEnabled);
            HeadHitPadPx = JsonRead.Float(s, "headHitPadPx", HeadHitPadPx);
            ParticleCount = (int)JsonRead.Float(s, "particleCount", ParticleCount);
            SoundEnabled = JsonRead.Bool(s, "soundEnabled", SoundEnabled);
        }

        internal void Validate()
        {
            HeadHitPadPx = Mathf.Clamp(HeadHitPadPx, 0f, ScavengerHeadshotRules.MaxHeadHitPadPx);
            ParticleCount = Mathf.Clamp(ParticleCount, 0, 64);
        }

        internal string Describe()
        {
            return string.Format(CultureInfo.InvariantCulture,
                "scavengerHeadshot[on={0} gore={1} headPad={2:0.0}px particles={3} sound={4}]",
                Enabled ? "on" : "off", GoreEnabled ? "on" : "off", HeadHitPadPx, ParticleCount,
                SoundEnabled ? "on" : "off");
        }
    }

    /// <summary>
    /// Pure headshot predicates (no game objects) shared with the offline self-test.
    /// The gun's head priority is only ever a hitChunk override: Scavenger.Violence already
    /// applies the vanilla x10 (x2 for King) x1.3 head multiplier and the forced Die, so no
    /// extra damage multiplier may be applied here.
    /// </summary>
    internal static class ScavengerHeadshotRules
    {
        internal const float MaxHeadHitPadPx = 12f;

        internal static float HeadRadius(float baseRadius, float padPx)
        {
            return Mathf.Max(0f, baseRadius) + Mathf.Clamp(padPx, 0f, MaxHeadHitPadPx);
        }

        /// <summary>
        /// A gore burst is valid only after a living scavenger actually died from a head-chunk
        /// hit. King scavengers keep their vanilla armorPieces shell: while any shell remains
        /// the vanilla Violence zeroes the damage, so no headshot/gore may fire.
        /// </summary>
        internal static bool CanTriggerHeadshotGore(bool wasAliveBeforeHit, bool deadAfterHit,
            bool hitHeadChunk, bool king, int armorPieces)
        {
            if (!wasAliveBeforeHit || !deadAfterHit || !hitHeadChunk) return false;
            if (king && armorPieces > 0) return false;
            return true;
        }

        internal static bool ShouldHideHead(bool enabled, bool goreEnabled, bool headshotMarked)
        {
            return enabled && goreEnabled && headshotMarked;
        }

        internal static bool ShouldHidePupils(float pupilSize)
        {
            return pupilSize > 0f;
        }
    }

    internal sealed class HeadshotState
    {
        internal bool Triggered;
        internal float TriggerTime;
    }

    /// <summary>
    /// release scavenger headshot presentation. State is a ConditionalWeakTable keyed by the
    /// scavenger (never written to a save). After a gun Headshot kill the head/eyes/ears/mask
    /// sprites are hidden frame by frame in a DrawSprites postfix; nothing is removed or nulled
    /// so the vanilla DrawSprites/ApplyPalette index reads stay valid.
    /// </summary>
    internal static class ScavengerHeadshot
    {
        private sealed class HeadParticle
        {
            internal FSprite Sprite;
            internal FSprite OutlineSprite;
            internal Vector2 WorldPos;
            internal Vector2 WorldVel;
            internal float Age;
            internal float Life;
            internal float StartSize;
            internal float EndSize;
            internal float StartAlpha;
            internal float OutlineStartAlpha;
            internal float OutlinePadding;
            internal float Gravity;
            internal float Drag;
            internal bool Bounce;
        }

        private const string PreferredElement = "pixel";
        private const string FallbackElement = "Futile_White";

        private static readonly ConditionalWeakTable<Scavenger, HeadshotState> States =
            new ConditionalWeakTable<Scavenger, HeadshotState>();
        private static readonly List<HeadParticle> Particles = new List<HeadParticle>();

        private static readonly Color FleshDark = new Color(0x9E / 255f, 0x18 / 255f, 0x18 / 255f, 1f);
        private static readonly Color FleshBright = new Color(0xC4 / 255f, 0x24 / 255f, 0x24 / 255f, 1f);
        private static readonly Color BoneColor = new Color(0xDD / 255f, 0xD6 / 255f, 0xC8 / 255f, 1f);
        private static readonly Color OutlineColor = new Color(0.07f, 0.02f, 0.02f, 0.92f);
        private static readonly Color SparkGold = new Color(1f, 0.85f, 0.44f, 1f);
        private static readonly Color SparkWhite = Color.white;

        private static FContainer _root;
        private static string _elementName;
        private static RoomCamera _camera;
        private static Room _room;
        private static bool _hooked;

        internal static void Install()
        {
            if (_hooked) return;
            On.ScavengerGraphics.DrawSprites += ScavengerGraphicsDrawSprites;
            _hooked = true;
        }

        internal static void Uninstall()
        {
            if (_hooked)
            {
                On.ScavengerGraphics.DrawSprites -= ScavengerGraphicsDrawSprites;
                _hooked = false;
            }
            Suspend();
        }

        internal static void Suspend()
        {
            ClearParticles();
            if (_root != null)
            {
                _root.isVisible = false;
                if (_root.container != null) _root.RemoveFromContainer();
            }
            _camera = null;
            _room = null;
        }

        internal static void Shutdown()
        {
            Uninstall();
            if (_root != null)
            {
                _root.RemoveFromContainer();
                _root.RemoveAllChildren();
                _root = null;
            }
            _elementName = null;
            _root = null;
            _camera = null;
            _room = null;
            Particles.Clear();
        }

        internal static bool HasHeadshot(Scavenger scavenger)
        {
            if (scavenger == null) return false;
            HeadshotState state;
            return States.TryGetValue(scavenger, out state) && state != null && state.Triggered;
        }

        // ------------------------------------------------------------------ gun ray integration

        /// <summary>
        /// Extra head-priority line test for a living scavenger. Called by GameHooks.FireRay after
        /// the normal body-chunk loop; the caller decides whether this candidate overrides the
        /// current nearest hit. No damage multiplier is applied here.
        /// </summary>
        internal static bool TryPreferHeadChunk(Scavenger scavenger, Vector2 start, Vector2 direction,
            float maxDistance, out BodyChunk headChunk, out float distance)
        {
            headChunk = null;
            distance = 0f;
            ScavengerHeadshotConfig cfg = RWConfig.Current != null ? RWConfig.Current.ScavengerHeadshot : null;
            if (cfg == null || !cfg.Enabled || scavenger == null || scavenger.dead) return false;
            BodyChunk[] chunks = scavenger.bodyChunks;
            if (chunks == null || chunks.Length <= 2) return false;
            BodyChunk head = chunks[2];
            if (head == null) return false;
            float radius = ScavengerHeadshotRules.HeadRadius(head.rad, cfg.HeadHitPadPx);
            float t = RayCircleDistance(start, direction, head.pos, radius, maxDistance);
            if (t < 0f) return false;
            headChunk = head;
            distance = t;
            return true;
        }

        /// <summary>
        /// Called by GameHooks.ApplyBulletDamage immediately after the vanilla Violence call.
        /// wasAliveBeforeHit is sampled before Violence. King scavengers only trigger once all
        /// armorPieces are gone; elite mask drops remain the vanilla Violence code path.
        /// </summary>
        internal static void NotifyGunHit(Player self, Scavenger scavenger, BodyChunk hitChunk,
            bool wasAliveBeforeHit, Vector2 direction, WeaponDef weapon, Vector2 hitPoint)
        {
            ScavengerHeadshotConfig cfg = RWConfig.Current != null ? RWConfig.Current.ScavengerHeadshot : null;
            if (cfg == null || !cfg.Enabled || scavenger == null || scavenger.room == null) return;
            if (hitChunk == null || hitChunk.index != 2) return;
            if (!ScavengerHeadshotRules.CanTriggerHeadshotGore(wasAliveBeforeHit, scavenger.dead, true,
                    scavenger.King, scavenger.armorPieces))
            {
                return;
            }
            HeadshotState state = States.GetValue(scavenger, key => new HeadshotState());
            if (state.Triggered) return;
            state.Triggered = true;
            state.TriggerTime = Time.time;

            Room room = scavenger.room;
            BodyChunk[] chunks = scavenger.bodyChunks;
            Vector2 headPos = chunks != null && chunks.Length > 2 && chunks[2] != null
                ? chunks[2].pos : hitPoint;
            RoomCamera camera = FindCamera(room, self);

            // Crack + sparks always accompany a real headshot kill; gore only adds the head
            // disappearance and the flesh/bone burst.
            if (cfg.SoundEnabled) PlayHeadshotSound(room, headPos);
            SpawnSparks(camera, headPos, direction);
            if (cfg.GoreEnabled) SpawnGore(camera, headPos, direction, cfg.ParticleCount);
            LogHeadshot(room, scavenger, weapon, cfg);
        }

        // ------------------------------------------------------------------ head sprite hiding

        private static void ScavengerGraphicsDrawSprites(On.ScavengerGraphics.orig_DrawSprites orig,
            ScavengerGraphics self, RoomCamera.SpriteLeaser sLeaser, RoomCamera rCam, float timeStacker,
            Vector2 camPos)
        {
            orig(self, sLeaser, rCam, timeStacker, camPos);
            try
            {
                if (self == null || self.scavenger == null) return;
                HeadshotState state;
                if (!States.TryGetValue(self.scavenger, out state) || state == null || !state.Triggered) return;
                ScavengerHeadshotConfig cfg = RWConfig.Current != null ? RWConfig.Current.ScavengerHeadshot : null;
                if (cfg == null) return;
                if (!ScavengerHeadshotRules.ShouldHideHead(cfg.Enabled, cfg.GoreEnabled, state.Triggered)) return;
                HideHeadSprites(self, sLeaser);
            }
            catch (Exception ex)
            {
                RWProtoPlugin.LogErrorOnce("headshot-draw", ex);
            }
        }

        private static void HideHeadSprites(ScavengerGraphics g, RoomCamera.SpriteLeaser sLeaser)
        {
            if (g == null || sLeaser == null) return;
            FSprite[] sprites = sLeaser.sprites;
            if (sprites == null) return;
            HideSprite(sprites, g.HeadSprite);
            HideSprite(sprites, g.TeethSprite);
            HideSprite(sprites, g.NeckSprite);
            // EyeSprite(eye, part) = FirstEyeSprite + eye + part * 2. The pupil parts only
            // exist when iVars.pupilSize > 0; guard so a no-pupil scavenger never reads past
            // its eye sprites.
            HideSprite(sprites, g.EyeSprite(0, 0));
            HideSprite(sprites, g.EyeSprite(1, 0));
            if (ScavengerHeadshotRules.ShouldHidePupils(g.iVars.pupilSize))
            {
                HideSprite(sprites, g.EyeSprite(0, 1));
                HideSprite(sprites, g.EyeSprite(1, 1));
            }
            if (g.eartlers != null)
            {
                int count = g.eartlers.TotalSprites;
                for (int i = 0; i < count; i++) HideSprite(sprites, g.FirstEartlerSprite + i);
            }
            // The mask is only cosmetic on a scavenger. Do not touch a mask that already dropped
            // to the world (readyToReleaseMask) and never construct or drop a physical mask here.
            if (g.maskGfx != null && g.scavenger != null && !g.scavenger.readyToReleaseMask)
            {
                int count = g.maskGfx.TotalSprites;
                for (int i = 0; i < count; i++) HideSprite(sprites, g.MaskSprite + i);
            }
            if (g.scavenger != null && g.scavenger.King)
            {
                HideSprite(sprites, g.MarkSprite);
                HideSprite(sprites, g.MarkSprite + 1);
            }
        }

        private static void HideSprite(FSprite[] sprites, int index)
        {
            if (sprites == null || index < 0 || index >= sprites.Length) return;
            FSprite sprite = sprites[index];
            if (sprite != null) sprite.isVisible = false;
        }

        // ------------------------------------------------------------------ particles

        private static void PlayHeadshotSound(Room room, Vector2 position)
        {
            if (room == null) return;
            try
            {
                // High-pitched crack: spear stab + rock impact. No vanilla sound is skipped.
                room.PlaySound(SoundID.Spear_Stick_In_Creature, position, 0.65f, 1.45f);
                room.PlaySound(SoundID.Rock_Hit_Creature, position, 0.45f, 1.60f);
            }
            catch (Exception ex)
            {
                RWProtoPlugin.LogErrorOnce("headshot-sound", ex);
            }
        }

        private static void SpawnSparks(RoomCamera camera, Vector2 position, Vector2 direction)
        {
            if (camera == null || camera.room == null) return;
            Vector2 baseDirection = direction.sqrMagnitude > 0.0001f ? direction.normalized : Vector2.up;
            for (int i = 0; i < 8; i++)
            {
                Vector2 velocity = Rotate(baseDirection, UnityEngine.Random.Range(-70f, 70f))
                    * UnityEngine.Random.Range(60f, 165f);
                SpawnParticle(camera, position, velocity, UnityEngine.Random.Range(0.12f, 0.22f),
                    UnityEngine.Random.Range(1.2f, 2.0f), i % 2 == 0 ? SparkGold : SparkWhite,
                    140f, 2.5f, false);
            }
            _root.isVisible = Particles.Count > 0;
        }

        private static void SpawnGore(RoomCamera camera, Vector2 position, Vector2 direction, int count)
        {
            if (camera == null || camera.room == null || count <= 0) return;
            Vector2 flight = direction.sqrMagnitude > 0.0001f ? direction.normalized : Vector2.up;
            for (int i = 0; i < count; i++)
            {
                // Primary spray follows the bullet path, within a +-38 degree cone, with an
                // extra pull toward the rear so the debris fans back past the head as well.
                Vector2 cone = Rotate(flight, UnityEngine.Random.Range(-38f, 38f));
                Vector2 velocity = cone * UnityEngine.Random.Range(85f, 205f)
                    + (-flight) * UnityEngine.Random.Range(12f, 48f)
                    + Vector2.up * UnityEngine.Random.Range(4f, 26f);
                bool bone = i % 4 == 0;
                Color color = bone ? BoneColor
                    : (UnityEngine.Random.value < 0.5f ? FleshDark : FleshBright);
                SpawnParticle(camera, position, velocity, UnityEngine.Random.Range(0.55f, 0.90f),
                    UnityEngine.Random.Range(bone ? 1.4f : 1.8f, bone ? 2.2f : 2.9f), color,
                    460f, 1.15f, true);
            }
            _root.isVisible = Particles.Count > 0;
        }

        private static void SpawnParticle(RoomCamera camera, Vector2 worldPos, Vector2 worldVel,
            float life, float size, Color color, float gravity, float drag, bool bounce)
        {
            if (camera == null || camera.room == null || life <= 0f || size <= 0f) return;
            if (!EnsureRoot()) return;
            if (!ReferenceEquals(_camera, camera) || !ReferenceEquals(_room, camera.room))
            {
                ClearParticles();
                _camera = camera;
                _room = camera.room;
            }
            try
            {
                FContainer hud = camera.ReturnFContainer("HUD");
                if (hud == null) return;
                if (_root.container != hud)
                {
                    if (_root.container != null) _root.RemoveFromContainer();
                    hud.AddChild(_root);
                }
                _root.MoveToFront();
            }
            catch (Exception ex)
            {
                RWProtoPlugin.LogErrorOnce("headshot-container", ex);
                return;
            }

            Vector2 screen = WorldToScreen(camera, worldPos);
            FSprite outline = CreatePixel(_elementName, OutlineColor);
            outline.width = size + 2f;
            outline.height = size + 2f;
            outline.SetPosition(screen.x, screen.y);
            _root.AddChild(outline);
            FSprite sprite = CreatePixel(_elementName, color);
            sprite.width = size;
            sprite.height = size;
            sprite.SetPosition(screen.x, screen.y);
            _root.AddChild(sprite);
            Particles.Add(new HeadParticle
            {
                Sprite = sprite,
                OutlineSprite = outline,
                WorldPos = worldPos,
                WorldVel = worldVel,
                Age = 0f,
                Life = life,
                StartSize = size,
                EndSize = size * 0.55f,
                StartAlpha = color.a,
                OutlineStartAlpha = OutlineColor.a,
                OutlinePadding = 2f,
                Gravity = gravity,
                Drag = drag,
                Bounce = bounce
            });
        }

        /// <summary>Advances the gore/spark particles. Called from Plugin.Update every active frame.</summary>
        internal static void Update(float deltaTime)
        {
            try
            {
                if (Particles.Count == 0) return;
                if (Futile.stage == null || _root == null || _camera == null || _camera.room == null
                    || !ReferenceEquals(_camera.room, _room))
                {
                    // Room change / camera teardown: drop the whole burst immediately.
                    ClearParticles();
                    return;
                }
                float dt = Mathf.Clamp(deltaTime, 0f, 0.1f);
                for (int i = Particles.Count - 1; i >= 0; i--)
                {
                    HeadParticle particle = Particles[i];
                    particle.Age += dt;
                    float progress = particle.Age / particle.Life;
                    if (progress >= 1f || particle.Sprite == null || particle.Sprite.container == null)
                    {
                        RemoveParticleAt(i);
                        continue;
                    }
                    particle.WorldVel.y -= particle.Gravity * dt;
                    if (particle.Drag > 0f) particle.WorldVel *= Mathf.Exp(-particle.Drag * dt);
                    Vector2 previous = particle.WorldPos;
                    Vector2 next = previous + particle.WorldVel * dt;
                    if (particle.Bounce) BounceOnTerrain(previous, ref next, ref particle.WorldVel);
                    particle.WorldPos = next;

                    Vector2 screen = WorldToScreen(_camera, next);
                    float size = Mathf.Lerp(particle.StartSize, particle.EndSize, progress);
                    particle.Sprite.SetPosition(screen.x, screen.y);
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
                if (_root != null) _root.isVisible = Particles.Count > 0;
            }
            catch (Exception ex)
            {
                ClearParticles();
                RWProtoPlugin.LogErrorOnce("headshot-update", ex);
            }
        }

        private static void BounceOnTerrain(Vector2 previous, ref Vector2 next, ref Vector2 velocity)
        {
            Room room = _room;
            if (room == null) return;
            IntVector2 tilePos = room.GetTilePosition(next);
            if (tilePos.x < 0 || tilePos.x >= room.TileWidth || tilePos.y < 0 || tilePos.y >= room.TileHeight)
            {
                return;
            }
            Room.Tile tile = room.GetTile(tilePos);
            if (tile == null) return;
            bool solid = tile.Terrain == Room.Tile.TerrainType.Solid
                || tile.Terrain == Room.Tile.TerrainType.Floor
                || tile.Terrain == Room.Tile.TerrainType.Slope;
            if (!solid) return;
            next = previous;
            if (velocity.y < 0f)
            {
                velocity.y = -velocity.y * 0.42f;
                velocity.x *= 0.68f;
            }
            else
            {
                velocity.y = -velocity.y * 0.25f;
                velocity.x *= 0.80f;
            }
        }

        private static void ClearParticles()
        {
            for (int i = Particles.Count - 1; i >= 0; i--) RemoveParticleAt(i);
            Particles.Clear();
            if (_root != null) _root.isVisible = false;
        }

        private static void RemoveParticleAt(int index)
        {
            try
            {
                HeadParticle particle = Particles[index];
                if (particle.Sprite != null) particle.Sprite.RemoveFromContainer();
                if (particle.OutlineSprite != null) particle.OutlineSprite.RemoveFromContainer();
            }
            catch (Exception ex)
            {
                RWProtoPlugin.LogErrorOnce("headshot-remove", ex);
            }
            Particles.RemoveAt(index);
        }

        private static bool EnsureRoot()
        {
            if (_root != null && !string.IsNullOrEmpty(_elementName)) return true;
            if (Futile.stage == null || Futile.atlasManager == null) return false;
            string element = null;
            if (Futile.atlasManager.DoesContainElementWithName(PreferredElement)) element = PreferredElement;
            else if (Futile.atlasManager.DoesContainElementWithName(FallbackElement)) element = FallbackElement;
            if (element == null) return false;
            try
            {
                FContainer root = new FContainer();
                root.isVisible = false;
                _root = root;
                _elementName = element;
                return true;
            }
            catch (Exception ex)
            {
                _root = null;
                _elementName = null;
                RWProtoPlugin.LogErrorOnce("headshot-init", ex);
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

        // ------------------------------------------------------------------ math / helpers

        private static float RayCircleDistance(Vector2 start, Vector2 direction, Vector2 center,
            float radius, float maxDistance)
        {
            Vector2 relative = center - start;
            float projection = Vector2.Dot(relative, direction);
            if (projection + radius < 0f) return -1f;
            if (projection - radius > maxDistance) return -1f;
            float perpendicularSqr = relative.sqrMagnitude - projection * projection;
            float radiusSqr = radius * radius;
            if (perpendicularSqr > radiusSqr) return -1f;
            float halfChord = Mathf.Sqrt(Mathf.Max(0f, radiusSqr - perpendicularSqr));
            float t = projection - halfChord;
            if (t < 0f) t = 0f;
            if (t > maxDistance) return -1f;
            return t;
        }

        private static Vector2 Rotate(Vector2 vector, float degrees)
        {
            float radians = degrees * Mathf.Deg2Rad;
            float cos = Mathf.Cos(radians);
            float sin = Mathf.Sin(radians);
            return new Vector2(vector.x * cos - vector.y * sin, vector.x * sin + vector.y * cos);
        }

        private static Vector2 WorldToScreen(RoomCamera camera, Vector2 world)
        {
            if (camera == null) return Vector2.zero;
            return world * (RoomCamera.doubleZoomMode ? 2f : 1f) - camera.pos;
        }

        private static RoomCamera FindCamera(Room room, Player self)
        {
            if (room == null || room.game == null || room.game.cameras == null) return null;
            RoomCamera fallback = null;
            for (int i = 0; i < room.game.cameras.Length; i++)
            {
                RoomCamera candidate = room.game.cameras[i];
                if (candidate == null || candidate.room != room) continue;
                if (self != null && candidate.followAbstractCreature == self.abstractCreature) return candidate;
                if (fallback == null) fallback = candidate;
            }
            return fallback;
        }

        private static void LogHeadshot(Room room, Scavenger scavenger, WeaponDef weapon, ScavengerHeadshotConfig cfg)
        {
            if (room == null || scavenger == null) return;
            string roomName = room.abstractRoom != null ? room.abstractRoom.name : "room";
            string weaponId = weapon != null && !string.IsNullOrEmpty(weapon.Id) ? weapon.Id : "gun";
            RWProtoPlugin.InfoLog(string.Format(CultureInfo.InvariantCulture,
                "[headshot] room={0} elite={1} king={2} weapon={3} gore={4} pad={5:0.0}",
                roomName, scavenger.Elite ? "true" : "false", scavenger.King ? "true" : "false",
                weaponId, cfg.GoreEnabled ? "true" : "false", cfg.HeadHitPadPx));
        }
    }
}
