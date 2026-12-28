using System;
using System.Collections.Generic;
using RWCustom;
using UnityEngine;

namespace AIGame2.RWProto
{
    /// <summary>release pixel shell casing: 3x2px sprite with eject velocity, spin, gravity,
    /// ground bounce decay, then ~0.8-1.0s lifetime with a short fade-out.</summary>
    internal static class WeaponFx
    {
        private sealed class Shell
        {
            internal FSprite Sprite;
            internal RoomCamera Camera;
            internal Room Room;
            internal Vector2 Pos;
            internal Vector2 Vel;
            internal float Rotation;
            internal float Spin;
            internal float Age;
            internal int Bounces;
        }

        private static readonly List<Shell> Shells = new List<Shell>();
        private static FContainer _root;
        private static RoomCamera _camera;
        private static Room _room;
        private static string _elementName;

        internal static void Suspend()
        {
            Clear();
        }

        internal static void Clear()
        {
            for (int i = Shells.Count - 1; i >= 0; i--)
            {
                try
                {
                    if (Shells[i].Sprite != null) Shells[i].Sprite.RemoveFromContainer();
                }
                catch
                {
                }
            }
            Shells.Clear();
            if (_root != null)
            {
                try
                {
                    _root.RemoveFromContainer();
                    _root.RemoveAllChildren();
                }
                catch
                {
                }
                _root = null;
            }
            _camera = null;
            _room = null;
        }

        internal static void Spawn(RoomCamera camera, Player player, Vector2 direction, WeaponDef weapon)
        {
            ShellFxConfig cfg = RWConfig.Current.ShellFx;
            if (!cfg.Enabled || weapon == null || camera == null || camera.room == null || player == null) return;
            if (Futile.stage == null || Futile.atlasManager == null) return;
            try
            {
                string element = Element(cfg);
                if (element == null) return;

                if (_root == null || !ReferenceEquals(camera, _camera) || !ReferenceEquals(camera.room, _room))
                {
                    Clear();
                    _camera = camera;
                    _room = camera.room;
                }
                FContainer layer = camera.ReturnFContainer("Foreground");
                if (layer == null) return;
                if (_root == null)
                {
                    _root = new FContainer();
                    layer.AddChild(_root);
                }
                else if (_root.container != layer)
                {
                    if (_root.container != null) _root.RemoveFromContainer();
                    layer.AddChild(_root);
                }

                if (Shells.Count >= 96)
                {
                    RemoveAt(0);
                }

                FSprite sprite = new FSprite(element);
                sprite.anchorX = 0.5f;
                sprite.anchorY = 0.5f;
                sprite.width = cfg.WidthPx;
                sprite.height = cfg.HeightPx;
                Color color = weapon.ShellColor;
                sprite.color = new Color(color.r, color.g, color.b, 1f);
                sprite.alpha = 1f;

                Vector2 pos = player.mainBodyChunk.pos - direction * 2f + new Vector2(0f, 3f);
                Vector2 vel = -direction * (cfg.EjectSpeed * UnityEngine.Random.Range(0.75f, 1.15f))
                    + Vector2.up * (cfg.EjectUp * UnityEngine.Random.Range(0.8f, 1.2f))
                    + player.mainBodyChunk.vel * 0.35f;
                Vector2 screen = AimMath.WorldToScreen(camera, pos);
                sprite.SetPosition(screen.x, screen.y);
                sprite.rotation = UnityEngine.Random.Range(0f, 360f);
                _root.AddChild(sprite);

                Shells.Add(new Shell
                {
                    Sprite = sprite,
                    Camera = camera,
                    Room = camera.room,
                    Pos = pos,
                    Vel = vel,
                    Rotation = sprite.rotation,
                    Spin = cfg.SpinDegreesPerSecond * UnityEngine.Random.Range(-1f, 1f),
                    Age = 0f,
                    Bounces = 0
                });
            }
            catch (Exception ex)
            {
                RWProtoPlugin.LogErrorOnce("shell-spawn", ex);
            }
        }

        internal static void Update(float deltaTime)
        {
            if (Shells.Count == 0) return;
            if (_camera != null && !ReferenceEquals(_camera.room, _room))
            {
                Clear();
                return;
            }
            if (deltaTime < 0f) deltaTime = 0f;
            ShellFxConfig cfg = RWConfig.Current.ShellFx;

            for (int i = Shells.Count - 1; i >= 0; i--)
            {
                Shell shell = Shells[i];
                shell.Age += deltaTime;
                if (shell.Age >= cfg.LifeSeconds || shell.Sprite == null || shell.Sprite.container == null)
                {
                    RemoveAt(i);
                    continue;
                }
                try
                {
                    shell.Vel.y -= cfg.Gravity * deltaTime;
                    if (cfg.Drag > 0f) shell.Vel *= Mathf.Exp(-cfg.Drag * deltaTime);
                    shell.Pos += shell.Vel * deltaTime;
                    shell.Rotation += shell.Spin * deltaTime;

                    if (shell.Room != null && shell.Vel.y < 0f && shell.Pos.y >= 0f)
                    {
                        IntVector2 tile = shell.Room.GetTilePosition(new Vector2(shell.Pos.x, shell.Pos.y - 1f));
                        if (shell.Room.GetTile(tile).Solid)
                        {
                            shell.Pos.y = (tile.y + 1) * 20f + 1.5f;
                            shell.Vel.y = -shell.Vel.y * cfg.Restitution;
                            shell.Vel.x *= cfg.GroundFriction;
                            shell.Spin *= 0.5f;
                            shell.Bounces++;
                            if (shell.Bounces > 3 || Mathf.Abs(shell.Vel.y) < 18f)
                            {
                                shell.Vel = Vector2.zero;
                                shell.Spin = 0f;
                            }
                        }
                    }

                    float remain = cfg.LifeSeconds - shell.Age;
                    float alpha = cfg.FadeSeconds > 0f ? Mathf.Clamp01(remain / cfg.FadeSeconds) : 1f;
                    shell.Sprite.alpha = alpha;
                    if (shell.Camera != null)
                    {
                        Vector2 screen = AimMath.WorldToScreen(shell.Camera, shell.Pos);
                        shell.Sprite.SetPosition(screen.x, screen.y);
                        shell.Sprite.rotation = -shell.Rotation;
                    }
                }
                catch (Exception ex)
                {
                    RWProtoPlugin.LogErrorOnce("shell-update", ex);
                    RemoveAt(i);
                }
            }
        }

        private static string Element(ShellFxConfig cfg)
        {
            if (!string.IsNullOrEmpty(_elementName)) return _elementName;
            if (Futile.atlasManager.DoesContainElementWithName("pixel")) _elementName = "pixel";
            else if (Futile.atlasManager.DoesContainElementWithName("Futile_White")) _elementName = "Futile_White";
            return _elementName;
        }

        private static void RemoveAt(int index)
        {
            try
            {
                if (index >= 0 && index < Shells.Count && Shells[index].Sprite != null)
                {
                    Shells[index].Sprite.RemoveFromContainer();
                }
            }
            catch
            {
            }
            if (index >= 0 && index < Shells.Count) Shells.RemoveAt(index);
        }
    }
}
