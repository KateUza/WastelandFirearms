using System.Collections.Generic;
using System.Globalization;
using System.Runtime.CompilerServices;
using RWCustom;
using UnityEngine;

namespace AIGame2.RWProto
{
    /// <summary>
    /// release corpse pass-through. After a short delay a dead creature stops colliding with other
    /// physical objects (players, live creatures, items) so a body can never plug a pipe mouth or
    /// a one-tile-high tunnel. Only BodyChunk.collideWithObjects is cleared:
    ///  - CollideWithTerrain / collideWithTerrain is never touched, so the body cannot fall
    ///    through the floor or out of the map (BodyChunk.Update:253 uses collideWithTerrain).
    ///  - Player.PickupCandidate/CanIPickThisUp never reads collideWithObjects, so E /
    ///    RightControl grabbing, carrying, eating and future butchering keep working.
    /// State lives in a ConditionalWeakTable keyed by the realized Creature: nothing is written
    /// to the save file and entries disappear with the room's creature instances.
    /// </summary>
    internal sealed class CorpseState
    {
        internal float Age;
        internal bool Applied;
    }

    internal static class CorpsePassThrough
    {
        private static readonly ConditionalWeakTable<Creature, CorpseState> States =
            new ConditionalWeakTable<Creature, CorpseState>();

        internal static void NotifyDied(Creature creature)
        {
            if (creature == null || creature is Player) return;
            GetOrCreate(creature);
        }

        private static CorpseState GetOrCreate(Creature creature)
        {
            return States.GetValue(creature, key => new CorpseState());
        }

        /// <summary>
        /// Called from On.Room.Update before vanilla. Registers dead creatures lazily (covers
        /// bodies that were already dead when the room was loaded), advances their in-room death
        /// timer and clears object collision once the open-area or tunnel delay has elapsed.
        /// </summary>
        internal static void Tick(Room room)
        {
            RWConfig config = RWConfig.Current;
            CorpsePassThroughConfig cfg = config != null ? config.CorpsePassThrough : null;
            if (cfg == null || !cfg.Enabled || room == null || room.physicalObjects == null) return;
            float dt = Mathf.Min(0.1f, Time.unscaledDeltaTime);
            for (int layer = 0; layer < room.physicalObjects.Length; layer++)
            {
                List<PhysicalObject> objects = room.physicalObjects[layer];
                if (objects == null) continue;
                for (int i = 0; i < objects.Count; i++)
                {
                    Creature creature = objects[i] as Creature;
                    if (creature == null || creature is Player || !creature.dead
                        || creature.room != room || creature.bodyChunks == null)
                    {
                        continue;
                    }
                    CorpseState state = GetOrCreate(creature);
                    if (state.Applied) continue;
                    state.Age += dt;
                    bool tunnel = IsInNarrowSpace(room, creature);
                    float delay = tunnel ? cfg.TunnelDelaySeconds : cfg.OpenAreaDelaySeconds;
                    if (state.Age < delay) continue;

                    if (ApplyPassThrough(creature))
                    {
                        state.Applied = true;
                        LogPassThrough(room, creature, tunnel, delay);
                    }
                }
            }
        }

        private static bool ApplyPassThrough(Creature creature)
        {
            if (creature == null || creature.bodyChunks == null) return false;
            bool changed = false;
            for (int i = 0; i < creature.bodyChunks.Length; i++)
            {
                BodyChunk chunk = creature.bodyChunks[i];
                if (chunk == null) continue;
                if (chunk.collideWithObjects)
                {
                    chunk.collideWithObjects = false;
                    changed = true;
                }
                // Never touch chunk.collideWithTerrain here (or via the CollideWithTerrain setter).
            }
            return changed;
        }

        private static void LogPassThrough(Room room, Creature creature, bool tunnel, float delay)
        {
            if (RWProtoPlugin.Log == null) return;
            string roomName = room.abstractRoom != null ? room.abstractRoom.name : "room";
            RWProtoPlugin.Log.LogInfo(string.Format(CultureInfo.InvariantCulture,
                "[corpse] event=pass_through kind={0} room={1} delay={2:0.00}s tunnel={3} terrainCollision=kept",
                creature.GetType().Name, roomName, delay, tunnel ? "true" : "false"));
        }

        // ------------------------------------------------------------------ narrow-space detection

        private static bool IsInNarrowSpace(Room room, Creature creature)
        {
            if (room == null || creature == null || creature.bodyChunks == null) return false;
            for (int i = 0; i < creature.bodyChunks.Length; i++)
            {
                BodyChunk chunk = creature.bodyChunks[i];
                if (chunk == null) continue;
                if (IsTunnelTile(room, room.GetTilePosition(chunk.pos))) return true;
            }
            return false;
        }

        /// <summary>
        /// A pipe/shortcut tile, or an Air tile with a ceiling directly above and a floor/slope
        /// directly below (a one-tile-high passage). Open ground has Air above and only a floor
        /// below, so it keeps the longer open-area delay.
        /// </summary>
        private static bool IsTunnelTile(Room room, IntVector2 pos)
        {
            Room.Tile tile = GetTile(room, pos);
            if (tile == null) return false;
            if (tile.Terrain == Room.Tile.TerrainType.ShortcutEntrance) return true;
            if (tile.Terrain != Room.Tile.TerrainType.Air) return false;
            Room.Tile above = GetTile(room, pos + new IntVector2(0, 1));
            Room.Tile below = GetTile(room, pos + new IntVector2(0, -1));
            bool ceiling = above != null && (above.Terrain == Room.Tile.TerrainType.Solid
                || above.Terrain == Room.Tile.TerrainType.Slope);
            bool floor = below != null && (below.Terrain == Room.Tile.TerrainType.Solid
                || below.Terrain == Room.Tile.TerrainType.Floor
                || below.Terrain == Room.Tile.TerrainType.Slope);
            return ceiling && floor;
        }

        private static Room.Tile GetTile(Room room, IntVector2 pos)
        {
            if (room == null) return null;
            if (pos.x < 0 || pos.x >= room.TileWidth || pos.y < 0 || pos.y >= room.TileHeight) return null;
            return room.GetTile(pos);
        }
    }
}
