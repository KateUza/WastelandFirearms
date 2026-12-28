using System;
using UnityEngine;

namespace AIGame2.RWProto
{
    /// <summary>
    /// release melee crescent. Draws a 3-4 frame pixel arc in RoomCamera's "Foreground" container
    /// (same screen-space convention as GunVisual): tapered "pixel" segments with a 1px dark
    /// outline, swept across the melee cone and faded out over the configured duration.
    /// Everything is created lazily on the first swing so menu/loading frames never touch the
    /// Futile atlas.
    /// </summary>
    internal static class MeleeFx
    {
        private const int SegmentCount = 9;
        private const string PreferredElement = "pixel";
        private const string FallbackElement = "Futile_White";

        private static FContainer _root;
        private static FSprite[] _blades;
        private static FSprite[] _outlines;
        private static string _elementName;
        private static RoomCamera _camera;
        private static Room _room;
        private static bool _active;
        private static float _elapsed;
        private static float _duration = 0.14f;
        private static float _radius = 56f;
        private static float _arcHalfDegrees = 55f;
        private static Vector2 _origin;
        private static Vector2 _direction = Vector2.right;
        private static int _frames = 4;
        private static float _spriteSize = 3f;
        private static float _outlineSize = 1f;
        private static Color _color = Color.white;
        private static Color _outlineColor = Color.black;

        internal static void Play(Player self, RoomCamera camera, Vector2 origin, Vector2 direction, float radius,
            MeleeConfig cfg)
        {
            if (self == null || camera == null || camera.room == null || cfg == null) return;
            if (!EnsureSprites()) return;
            _camera = camera;
            _room = camera.room;
            _origin = origin;
            _direction = direction.sqrMagnitude > 0.0001f ? direction.normalized : Vector2.right;
            _radius = Mathf.Max(8f, radius);
            _arcHalfDegrees = Mathf.Clamp(cfg.ArcHalfAngleDegrees, 5f, 179f);
            _frames = Mathf.Clamp(cfg.FxFrames, 3, 8);
            _duration = Mathf.Max(0.03f, cfg.FxDurationSeconds);
            _spriteSize = Mathf.Max(1f, cfg.FxSpriteSizePx);
            _outlineSize = Mathf.Max(0f, cfg.FxOutlineThicknessPx);
            _color = cfg.FxColor;
            _outlineColor = cfg.FxOutlineColor;
            _elapsed = 0f;
            _active = true;
            if (!Attach(camera)) { Hide(); return; }
            ApplyFrame(0f);
        }

        internal static void Update(float deltaTime)
        {
            try
            {
                if (!_active)
                {
                    HideIfAttached();
                    return;
                }
                if (Futile.stage == null || _root == null || _camera == null || _camera.room == null
                    || !ReferenceEquals(_camera.room, _room))
                {
                    Hide();
                    return;
                }
                _elapsed += Mathf.Max(0f, deltaTime);
                if (_elapsed >= _duration)
                {
                    Hide();
                    return;
                }
                if (!Attach(_camera))
                {
                    Hide();
                    return;
                }
                ApplyFrame(Mathf.Clamp01(_elapsed / _duration));
            }
            catch (Exception ex)
            {
                Hide();
                RWProtoPlugin.LogErrorOnce("meleefx-update", ex);
            }
        }

        internal static void Suspend()
        {
            Hide();
            _camera = null;
            _room = null;
        }

        internal static void Shutdown()
        {
            Hide();
            if (_root != null)
            {
                _root.RemoveFromContainer();
                _root.RemoveAllChildren();
                _root = null;
            }
            _blades = null;
            _outlines = null;
            _elementName = null;
            _camera = null;
            _room = null;
        }

        private static bool EnsureSprites()
        {
            if (_root != null && _blades != null && _outlines != null) return true;
            if (Futile.stage == null || Futile.atlasManager == null) return false;
            string element = null;
            if (Futile.atlasManager.DoesContainElementWithName(PreferredElement)) element = PreferredElement;
            else if (Futile.atlasManager.DoesContainElementWithName(FallbackElement)) element = FallbackElement;
            if (element == null) return false;
            try
            {
                FContainer root = new FContainer();
                root.isVisible = false;
                FSprite[] outlines = new FSprite[SegmentCount];
                FSprite[] blades = new FSprite[SegmentCount];
                for (int i = 0; i < SegmentCount; i++)
                {
                    outlines[i] = new FSprite(element);
                    outlines[i].anchorX = 0.5f;
                    outlines[i].anchorY = 0.5f;
                    root.AddChild(outlines[i]);
                    blades[i] = new FSprite(element);
                    blades[i].anchorX = 0.5f;
                    blades[i].anchorY = 0.5f;
                    root.AddChild(blades[i]);
                }
                _root = root;
                _outlines = outlines;
                _blades = blades;
                _elementName = element;
                return true;
            }
            catch (Exception ex)
            {
                RWProtoPlugin.LogErrorOnce("meleefx-init", ex);
                _root = null;
                _blades = null;
                _outlines = null;
                _elementName = null;
                return false;
            }
        }

        private static bool Attach(RoomCamera camera)
        {
            if (camera == null || _root == null) return false;
            FContainer layer = null;
            try
            {
                layer = camera.ReturnFContainer("Foreground");
            }
            catch (Exception ex)
            {
                RWProtoPlugin.LogErrorOnce("meleefx-container", ex);
            }
            if (layer == null) return false;
            if (!ReferenceEquals(_root.container, layer))
            {
                if (_root.container != null) _root.RemoveFromContainer();
                layer.AddChild(_root);
            }
            _root.SetPosition(0f, 0f);
            _root.MoveToFront();
            _root.isVisible = true;
            return true;
        }

        private static void ApplyFrame(float progress)
        {
            if (_root == null || _blades == null || _outlines == null || _camera == null) return;
            int frame = Mathf.Clamp((int)(progress * _frames), 0, _frames - 1);
            float frameT = _frames > 1 ? (float)frame / (float)(_frames - 1) : 1f;
            float alpha = _color.a * Mathf.Lerp(1f, 0.15f, progress);
            // Sweep the crescent from one side of the cone to the other over the frames.
            float center = Mathf.Lerp(-_arcHalfDegrees * 0.45f, _arcHalfDegrees * 0.45f, frameT);
            float span = Mathf.Max(30f, _arcHalfDegrees * 1.25f);
            float directionDegrees = Mathf.Atan2(_direction.y, _direction.x) * Mathf.Rad2Deg;
            for (int i = 0; i < SegmentCount; i++)
            {
                float t = SegmentCount > 1 ? (float)i / (float)(SegmentCount - 1) : 0.5f;
                float taper = Mathf.Sin(t * Mathf.PI);
                float angle = center + Mathf.Lerp(-span * 0.5f, span * 0.5f, t);
                float radians = (directionDegrees + angle) * Mathf.Deg2Rad;
                Vector2 radial = new Vector2(Mathf.Cos(radians), Mathf.Sin(radians));
                // A slightly bowed crescent: the middle of the arc pushes outward.
                float r = _radius * (0.88f + 0.12f * taper);
                Vector2 world = _origin + radial * r;
                Vector2 screen = AimMath.WorldToScreen(_camera, world);
                Vector2 tangent = new Vector2(-radial.y, radial.x);
                float rotation = AimMath.SpriteRotationDegrees(Vector2.zero, tangent);
                float size = _spriteSize * (0.55f + 0.45f * taper);
                float segmentAlpha = alpha * (0.35f + 0.65f * taper);
                FSprite blade = _blades[i];
                blade.isVisible = segmentAlpha > 0.001f;
                blade.SetPosition(screen.x, screen.y);
                blade.rotation = rotation;
                blade.width = Mathf.Max(0.5f, size);
                blade.height = Mathf.Max(0.5f, size);
                blade.color = new Color(_color.r, _color.g, _color.b, 1f);
                blade.alpha = segmentAlpha;
                FSprite outline = _outlines[i];
                outline.isVisible = blade.isVisible && _outlineSize > 0f;
                outline.SetPosition(screen.x, screen.y);
                outline.rotation = rotation;
                outline.width = Mathf.Max(0.5f, size + _outlineSize * 2f);
                outline.height = Mathf.Max(0.5f, size + _outlineSize * 2f);
                outline.color = new Color(_outlineColor.r, _outlineColor.g, _outlineColor.b, 1f);
                outline.alpha = _outlineColor.a * segmentAlpha;
            }
            _root.isVisible = true;
        }

        private static void Hide()
        {
            _active = false;
            if (_root != null) _root.isVisible = false;
            HideIfAttached();
        }

        private static void HideIfAttached()
        {
            if (_root == null) return;
            _root.isVisible = false;
            if (_root.container != null) _root.RemoveFromContainer();
        }
    }
}
