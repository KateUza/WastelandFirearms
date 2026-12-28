using System;
using System.Collections.Generic;
using RWCustom;
using UnityEngine;

namespace AIGame2.RWProto
{
    /// <summary>
    /// release bottom-screen-edge indicator. For every visible room column the bottom edge is
    /// classified at the current (possibly smoothly scrolling) RoomCamera.pos:
    ///   - ground covering the bottom edge (solid/floor/slope)  -> no marker
    ///   - open edge with water, a lower camera view, solid ground below or a downward room
    ///     exit (Room.borderExits bottom border tiles)          -> breathing down arrow
    ///   - open edge with none of the above                     -> dark red mist + dashed line
    /// Everything is drawn as pooled "pixel" FSprite nodes on camera.ReturnFContainer("HUD") in
    /// Futile screen coordinates, 6-10px from the bottom. World->screen uses AimMath.WorldToScreen
    /// (world * zoom - camera.pos), so SBCameraScroll's continuous camera.pos is picked up each frame.
    /// </summary>
    internal static class BottomEdgeIndicator
    {
        private const string PreferredElement = "pixel";
        private const string FallbackElement = "Futile_White";

        private enum EdgeState
        {
            Clean,
            Abyss,
            Passable
        }

        private struct Segment
        {
            internal EdgeState State;
            internal int StartTile;
            internal int EndTile;
        }

        private static FContainer _root;
        private static string _elementName;
        private static RoomCamera _camera;
        private static Room _room;
        private static readonly List<FSprite> Bars = new List<FSprite>();
        private static readonly List<FSprite> Arrows = new List<FSprite>();
        private static int _barsUsed;
        private static int _arrowsUsed;
        private static readonly List<Segment> Segments = new List<Segment>();

        internal static void Suspend()
        {
            if (_root != null)
            {
                _root.isVisible = false;
                if (_root.container != null) _root.RemoveFromContainer();
            }
            _camera = null;
            _room = null;
            _barsUsed = 0;
            _arrowsUsed = 0;
            for (int i = 0; i < Bars.Count; i++) if (Bars[i] != null) Bars[i].isVisible = false;
            for (int i = 0; i < Arrows.Count; i++) if (Arrows[i] != null) Arrows[i].isVisible = false;
        }

        internal static void Shutdown()
        {
            Suspend();
            if (_root != null)
            {
                try
                {
                    _root.RemoveFromContainer();
                    _root.RemoveAllChildren();
                }
                catch (Exception ex)
                {
                    RWProtoPlugin.LogErrorOnce("bottomedge-shutdown", ex);
                }
                _root = null;
            }
            Bars.Clear();
            Arrows.Clear();
            _elementName = null;
            Segments.Clear();
        }

        internal static void Update()
        {
            try
            {
                UpdateInternal();
            }
            catch (Exception ex)
            {
                Suspend();
                RWProtoPlugin.LogErrorOnce("bottomedge-update", ex);
            }
        }

        private static void UpdateInternal()
        {
            BottomEdgeIndicatorConfig cfg = RWConfig.Current.BottomEdgeIndicator;
            if (!cfg.Enabled || Futile.stage == null || Futile.screen == null || Futile.atlasManager == null)
            {
                Suspend();
                return;
            }

            Player player;
            RoomCamera camera;
            if (!GameHooks.TryGetLocalPlayerCamera(out player, out camera)
                || player == null || camera == null || camera.room == null || player.room == null
                || !ReferenceEquals(player.room, camera.room) || player.dead)
            {
                Suspend();
                return;
            }
            // Pause/menu are already filtered by Plugin.Update. The map overlay is still a normal
            // RainWorldGame loop, so hide explicitly for the map HUD part and for the map key.
            if (camera.hud != null && camera.hud.map != null)
            {
                Suspend();
                return;
            }
            if (player.input != null && player.input.Length > 0 && player.input[0].mp)
            {
                Suspend();
                return;
            }

            if (!EnsureRoot(camera))
            {
                Suspend();
                return;
            }
            FContainer hud = null;
            try
            {
                hud = camera.ReturnFContainer("HUD");
            }
            catch (Exception ex)
            {
                RWProtoPlugin.LogErrorOnce("bottomedge-container", ex);
            }
            if (hud == null)
            {
                Suspend();
                return;
            }
            if (!ReferenceEquals(camera, _camera) || !ReferenceEquals(camera.room, _room))
            {
                _camera = camera;
                _room = camera.room;
                _barsUsed = 0;
                _arrowsUsed = 0;
                for (int i = 0; i < Bars.Count; i++) if (Bars[i] != null) Bars[i].isVisible = false;
                for (int i = 0; i < Arrows.Count; i++) if (Arrows[i] != null) Arrows[i].isVisible = false;
            }
            if (_root.container != hud)
            {
                if (_root.container != null) _root.RemoveFromContainer();
                hud.AddChild(_root);
            }
            _root.MoveToFront();
            _root.isVisible = true;

            BeginFrame();
            BuildSegments(camera.room, camera);
            DrawSegments(camera, player, cfg);
            _root.isVisible = (_barsUsed + _arrowsUsed) > 0;
        }

        private static bool EnsureRoot(RoomCamera camera)
        {
            if (camera == null || camera.room == null) return false;
            if (_root != null && !string.IsNullOrEmpty(_elementName)) return true;
            if (Futile.atlasManager == null) return false;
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
                RWProtoPlugin.LogErrorOnce("bottomedge-init", ex);
                _root = null;
                _elementName = null;
                return false;
            }
        }

        private static void BeginFrame()
        {
            _barsUsed = 0;
            _arrowsUsed = 0;
            for (int i = 0; i < Bars.Count; i++) if (Bars[i] != null) Bars[i].isVisible = false;
            for (int i = 0; i < Arrows.Count; i++) if (Arrows[i] != null) Arrows[i].isVisible = false;
        }

        private static FSprite NextBar()
        {
            FSprite sprite;
            if (_barsUsed < Bars.Count)
            {
                sprite = Bars[_barsUsed];
            }
            else
            {
                sprite = new FSprite(_elementName);
                sprite.anchorX = 0f;
                sprite.anchorY = 0f;
                Bars.Add(sprite);
                _root.AddChild(sprite);
            }
            _barsUsed++;
            sprite.isVisible = true;
            sprite.rotation = 0f;
            return sprite;
        }

        private static FSprite NextArrow()
        {
            FSprite sprite;
            if (_arrowsUsed < Arrows.Count)
            {
                sprite = Arrows[_arrowsUsed];
            }
            else
            {
                sprite = new FSprite(_elementName);
                sprite.anchorX = 0.5f;
                sprite.anchorY = 0.5f;
                Arrows.Add(sprite);
                _root.AddChild(sprite);
            }
            _arrowsUsed++;
            sprite.isVisible = true;
            return sprite;
        }

        private static void BuildSegments(Room room, RoomCamera camera)
        {
            Segments.Clear();
            if (room == null || room.Tiles == null || camera == null) return;
            float zoom = RoomCamera.doubleZoomMode ? 2f : 1f;
            float screenWidth = Futile.screen.pixelWidth;
            float screenHeight = Futile.screen.pixelHeight;
            float tileScreenWidth = 20f * zoom;
            float worldBottom = camera.pos.y / zoom;
            int bottomRow = Mathf.FloorToInt(worldBottom / 20f);
            int visibleTopRow = Mathf.FloorToInt(((camera.pos.y + screenHeight) / zoom) / 20f);
            int minTile = Mathf.FloorToInt((camera.pos.x) / tileScreenWidth) - 1;
            int maxTile = Mathf.CeilToInt((camera.pos.x + screenWidth) / tileScreenWidth) + 1;
            bottomRow = Mathf.Min(bottomRow, room.TileHeight);
            visibleTopRow = Mathf.Max(0, Mathf.Min(visibleTopRow, room.TileHeight - 1));

            EdgeState current = EdgeState.Clean;
            int segmentStart = 0;
            bool hasSegment = false;
            for (int tileX = minTile; tileX <= maxTile; tileX++)
            {
                EdgeState state = ClassifyColumn(room, tileX, bottomRow, visibleTopRow);
                if (!hasSegment)
                {
                    current = state;
                    segmentStart = tileX;
                    hasSegment = true;
                    continue;
                }
                if (state == current) continue;
                if (current != EdgeState.Clean)
                {
                    Segments.Add(new Segment { State = current, StartTile = segmentStart, EndTile = tileX - 1 });
                }
                current = state;
                segmentStart = tileX;
            }
            if (hasSegment && current != EdgeState.Clean)
            {
                Segments.Add(new Segment { State = current, StartTile = segmentStart, EndTile = maxTile });
            }
        }

        private static EdgeState ClassifyColumn(Room room, int tileX, int bottomRow, int visibleTopRow)
        {
            if (tileX < 0 || tileX >= room.TileWidth) return EdgeState.Clean;
            if (bottomRow >= room.TileHeight) return EdgeState.Clean;

            if (bottomRow < 0)
            {
                // The screen bottom is below the room (common for rooms shorter than the view).
                // Any walkable tile in the visible part of the column covers the edge, so the
                // void below a real floor is not falsely marked as a deadly gap.
                for (int y = 0; y <= visibleTopRow; y++)
                {
                    if (IsWalkable(room.Tiles[tileX, y])) return EdgeState.Clean;
                }
                return ClassifyOpen(room, tileX, visibleTopRow);
            }

            if (IsWalkable(room.Tiles[tileX, bottomRow])) return EdgeState.Clean;

            // Below the bottom edge: a solid floor before the room bottom means a safe landing.
            for (int y = 0; y < bottomRow; y++)
            {
                if (IsWalkable(room.Tiles[tileX, y])) return EdgeState.Passable;
            }
            return ClassifyOpen(room, tileX, bottomRow);
        }

        /// <summary>
        /// release: a column with no walkable tile from the screen bottom down to the room bottom
        /// is only passable if the column itself has a pipe mouth or water. The old cameraPositions
        /// fallback ("some lower camera slot exists in this room") wrongly marked every open column
        /// of a tall multi-screen room as passable; in UW exterior rooms the left half is open sky
        /// with no floor at all and falling there is fatal (y < -500, §16.1). RoomBorderExit has
        /// no generic bottom exit (SideExit only covers x=0/width-1, SeaExit needs water), so the
        /// old borderExits test also false-positived the corner columns; both checks are removed.
        /// </summary>
        private static EdgeState ClassifyOpen(Room room, int tileX, int downToRow)
        {
            for (int y = 0; y <= downToRow; y++)
            {
                // A pipe mouth below the open edge is a room transition, not a deadly drop.
                if (room.Tiles[tileX, y].Terrain == Room.Tile.TerrainType.ShortcutEntrance)
                {
                    return EdgeState.Passable;
                }
                if (room.Tiles[tileX, y].AnyWater) return EdgeState.Passable;
            }
            return EdgeState.Abyss;
        }

        private static bool IsWalkable(Room.Tile tile)
        {
            if (tile == null) return false;
            return tile.Terrain == Room.Tile.TerrainType.Solid
                || tile.Terrain == Room.Tile.TerrainType.Floor
                || tile.Terrain == Room.Tile.TerrainType.Slope;
        }

        private static void DrawSegments(RoomCamera camera, Player player, BottomEdgeIndicatorConfig cfg)
        {
            if (Segments.Count == 0) return;
            float zoom = RoomCamera.doubleZoomMode ? 2f : 1f;
            float screenWidth = Futile.screen.pixelWidth;
            float playerScreenX = AimMath.WorldToScreen(camera, player.mainBodyChunk.pos).x;
            float pulse = 0.5f + 0.5f * Mathf.Sin(Time.unscaledTime * Mathf.PI * 2f * cfg.ArrowPulseHz);
            int count = Mathf.Min(Segments.Count, cfg.MaxSegments);
            for (int i = 0; i < count; i++)
            {
                Segment segment = Segments[i];
                float left = segment.StartTile * 20f * zoom - camera.pos.x;
                float right = (segment.EndTile + 1) * 20f * zoom - camera.pos.x;
                if (right < 0f || left > screenWidth) continue;
                left = Mathf.Clamp(left, 0f, screenWidth);
                right = Mathf.Clamp(right, 0f, screenWidth);
                float width = right - left;
                if (width < 0.5f) continue;
                if (segment.State == EdgeState.Abyss)
                {
                    DrawAbyss(left, width, playerScreenX, cfg);
                }
                else if (segment.State == EdgeState.Passable)
                {
                    DrawArrow((left + right) * 0.5f, pulse, cfg);
                }
            }
        }

        private static void DrawAbyss(float left, float width, float playerScreenX, BottomEdgeIndicatorConfig cfg)
        {
            float nearLeft = left - cfg.AbyssNearDistancePx;
            float nearRight = left + width + cfg.AbyssNearDistancePx;
            bool near = playerScreenX >= nearLeft && playerScreenX <= nearRight;
            float bandAlpha = near ? cfg.AbyssNearAlpha : cfg.AbyssAlpha;
            float dashAlpha = near ? Mathf.Min(1f, cfg.AbyssDashAlpha * 1.5f) : cfg.AbyssDashAlpha;
            float dashHeight = Mathf.Max(0.5f, cfg.DashHeightPx);
            float y = Mathf.Max(0f, cfg.BandHeightPx - dashHeight - 1f);
            bool outline = cfg.OutlineEnabled && cfg.OutlineAlpha > 0.001f && cfg.OutlineThicknessPx > 0.001f;

            if (outline)
            {
                // release: dark backing behind the translucent red mist and the dash row. This is
                // what keeps the red band visible over the UW cloud sea / white fog backgrounds.
                float t = Mathf.Max(0.5f, cfg.OutlineThicknessPx);
                FSprite bandBacking = NextBar();
                bandBacking.SetPosition(Mathf.Max(0f, left - t), 0f);
                bandBacking.width = width + t * 2f;
                bandBacking.height = Mathf.Max(1f, cfg.BandHeightPx) + t;
                bandBacking.color = new Color(cfg.OutlineColor.r, cfg.OutlineColor.g, cfg.OutlineColor.b, 1f);
                bandBacking.alpha = cfg.OutlineAlpha;

                FSprite dashBacking = NextBar();
                dashBacking.SetPosition(Mathf.Max(0f, left - t), Mathf.Max(0f, y - t));
                dashBacking.width = width + t * 2f;
                dashBacking.height = dashHeight + t * 2f;
                dashBacking.color = new Color(cfg.OutlineColor.r, cfg.OutlineColor.g, cfg.OutlineColor.b, 1f);
                dashBacking.alpha = cfg.OutlineAlpha;
            }

            FSprite band = NextBar();
            band.SetPosition(left, 0f);
            band.width = width;
            band.height = Mathf.Max(1f, cfg.BandHeightPx);
            band.color = new Color(cfg.AbyssColor.r, cfg.AbyssColor.g, cfg.AbyssColor.b, 1f);
            band.alpha = bandAlpha;

            float step = Mathf.Max(1f, cfg.DashLengthPx + cfg.DashGapPx);
            for (float x = left; x + cfg.DashLengthPx <= left + width; x += step)
            {
                FSprite dash = NextBar();
                dash.SetPosition(x, y);
                dash.width = Mathf.Max(1f, cfg.DashLengthPx);
                dash.height = dashHeight;
                dash.color = new Color(cfg.AbyssColor.r, cfg.AbyssColor.g, cfg.AbyssColor.b, 1f);
                dash.alpha = dashAlpha;
            }
        }

        private static void DrawArrow(float centerX, float pulse, BottomEdgeIndicatorConfig cfg)
        {
            float alpha = Mathf.Lerp(cfg.ArrowMinAlpha, cfg.ArrowMaxAlpha, pulse);
            float arm = cfg.ArrowSizePx;
            float halfSpan = arm * 0.70710678f;
            float bottomY = cfg.ArrowBottomPx;
            float centerY = bottomY + halfSpan * 0.5f;
            float thickness = Mathf.Max(0.5f, cfg.ArrowThicknessPx);
            bool outline = cfg.OutlineEnabled && cfg.OutlineAlpha > 0.001f && cfg.OutlineThicknessPx > 0.001f;
            if (outline)
            {
                // release: 1px dark outline copies under both arrow arms; keeps the pale cyan arrow
                // readable against clouds/fog without changing its pulse alpha.
                float t = Mathf.Max(0.5f, cfg.OutlineThicknessPx);
                FSprite leftOutline = NextArrow();
                leftOutline.SetPosition(centerX - halfSpan * 0.5f, centerY);
                leftOutline.width = arm + t * 2f;
                leftOutline.height = thickness + t * 2f;
                leftOutline.rotation = 45f;
                leftOutline.color = new Color(cfg.OutlineColor.r, cfg.OutlineColor.g, cfg.OutlineColor.b, 1f);
                leftOutline.alpha = cfg.OutlineAlpha;

                FSprite rightOutline = NextArrow();
                rightOutline.SetPosition(centerX + halfSpan * 0.5f, centerY);
                rightOutline.width = arm + t * 2f;
                rightOutline.height = thickness + t * 2f;
                rightOutline.rotation = 135f;
                rightOutline.color = new Color(cfg.OutlineColor.r, cfg.OutlineColor.g, cfg.OutlineColor.b, 1f);
                rightOutline.alpha = cfg.OutlineAlpha;
            }

            FSprite left = NextArrow();
            left.SetPosition(centerX - halfSpan * 0.5f, centerY);
            left.width = arm;
            left.height = thickness;
            left.rotation = 45f;
            left.color = new Color(cfg.ArrowColor.r, cfg.ArrowColor.g, cfg.ArrowColor.b, 1f);
            left.alpha = alpha;

            FSprite right = NextArrow();
            right.SetPosition(centerX + halfSpan * 0.5f, centerY);
            right.width = arm;
            right.height = thickness;
            right.rotation = 135f;
            right.color = new Color(cfg.ArrowColor.r, cfg.ArrowColor.g, cfg.ArrowColor.b, 1f);
            right.alpha = alpha;
        }
    }
}
