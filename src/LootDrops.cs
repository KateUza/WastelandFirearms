using System;
using System.Collections.Generic;
using System.Globalization;
using RWCustom;
using UnityEngine;

namespace AIGame2.RWProto
{
    internal enum LootDropKind
    {
        Ammo,
        Medkit
    }

    internal enum LootDropResult
    {
        None,
        Physical,
        Direct
    }

    /// <summary>
    /// release room-local loot drops. The entity is deliberately a plain UpdatableAndDeletable +
    /// IDrawable; it is never a PhysicalObject/AbstractPhysicalObject and never enters
    /// abstractRoom.entities, so it cannot be serialized into a shelter save. Room.AddObject
    /// registers it with the update list and the camera's SpriteLeaser; RoomCamera.ChangeRoom and
    /// DrawSprites' slatedForDeletetion/room checks clean the sprites when the room is left.
    ///
    /// Physics runs once per 40 Hz gameplay tick. dropGravity is px/tick^2, dropBounce is a
    /// restitution factor, and the drop auto-collects below the configured absolute y line.
    /// </summary>
    internal static class LootDrops
    {
        private const float LogMinIntervalSeconds = 0.5f;
        private static readonly Dictionary<string, float> LastLogTime = new Dictionary<string, float>();
        private static readonly Dictionary<string, int> SuppressedLogs = new Dictionary<string, int>();

        internal static LootDropResult SpawnOrAward(Creature source, Player player, LootDropKind kind,
            WeaponDef weapon, int requestedAmount, LootConfig loot, RWConfig config,
            out string directToast, out Color directToastColor)
        {
            directToast = null;
            directToastColor = config != null && config.Hud != null
                ? (kind == LootDropKind.Medkit ? config.Hud.HealthColor : config.Hud.AccentColor)
                : Color.white;
            if (player == null || config == null || loot == null || requestedAmount <= 0)
            {
                return LootDropResult.None;
            }

            string weaponName = kind == LootDropKind.Medkit ? "MEDKIT" : (weapon != null ? weapon.Name : "WEAPON");
            string reason = null;
            Vector2 spawnPos = default(Vector2);
            Room room = source != null ? source.room : null;
            if (room == null)
            {
                reason = "no_room";
            }
            else if (player.room != room)
            {
                reason = "room_mismatch";
            }
            else if (source.mainBodyChunk == null || source.mainBodyChunk.pos.y < loot.DropAbyssAutoCollectY)
            {
                reason = "source_below_abyss";
            }
            else if (!TryFindSpawn(room, source, loot.DropAbyssAutoCollectY, out spawnPos))
            {
                reason = "no_floor";
            }
            else
            {
                try
                {
                    LootDrop drop = new LootDrop(player, kind, weapon, requestedAmount, spawnPos);
                    room.AddObject(drop);
                    Log("spawn", string.Format(CultureInfo.InvariantCulture,
                        "kind={0} weapon={1} amount={2} pos=({3:0.0},{4:0.0}) room={5}",
                        KindName(kind), weaponName, requestedAmount, spawnPos.x, spawnPos.y, RoomName(room)));
                    return LootDropResult.Physical;
                }
                catch (Exception ex)
                {
                    RWProtoPlugin.LogErrorOnce("loot-spawn", ex);
                    reason = "spawn_error";
                }
            }

            int gained;
            string toast;
            Color color;
            if (!AwardDirect(player, kind, weapon, requestedAmount, config, out gained, out toast, out color))
            {
                return LootDropResult.None;
            }
            directToast = toast;
            directToastColor = color;
            Log("abyss_auto_collect", string.Format(CultureInfo.InvariantCulture,
                "kind={0} weapon={1} amount={2} reason={3} room={4}",
                KindName(kind), weaponName, gained, reason ?? "unknown", RoomName(player.room)));
            return LootDropResult.Direct;
        }

        internal static bool AwardDirect(Player player, LootDropKind kind, WeaponDef weapon, int amount,
            RWConfig config, out int gained, out string toast, out Color color)
        {
            gained = 0;
            toast = null;
            color = config != null && config.Hud != null ? config.Hud.AccentColor : Color.white;
            if (player == null || config == null || amount <= 0) return false;
            PlayerArsenal arsenal = WeaponSystem.GetOrCreate(player);
            if (arsenal == null) return false;

            if (kind == LootDropKind.Medkit)
            {
                arsenal.Medkits += amount;
                gained = amount;
                toast = "+" + amount + " MEDKIT";
                color = config.Hud != null ? config.Hud.HealthColor : Color.white;
                return true;
            }

            if (weapon == null) return false;
            WeaponsConfig wcfg = config.Weapons;
            if (wcfg == null || wcfg.Entries == null || wcfg.Entries.Count == 0) return false;
            int index = wcfg.IndexOf(weapon.Id);
            if (index < 0) index = Mathf.Clamp(arsenal.CurrentIndex, 0, wcfg.Entries.Count - 1);
            WeaponDef def = index >= 0 && index < wcfg.Entries.Count ? wcfg.Entries[index] : weapon;
            WeaponState state = arsenal.Slots != null && index >= 0 && index < arsenal.Slots.Length
                ? arsenal.Slots[index] : arsenal.CurrentState;
            if (def == null || state == null) return false;
            int cap = Mathf.CeilToInt(def.ReserveAmmo * wcfg.ReserveCapMultiplier);
            int before = state.Reserve;
            state.Reserve = Mathf.Min(cap, state.Reserve + amount);
            gained = state.Reserve - before;
            if (gained <= 0) return false;
            toast = "+" + gained + " " + def.Name;
            color = config.Hud != null ? config.Hud.AccentColor : Color.white;
            return true;
        }

        private static bool TryFindSpawn(Room room, Creature source, float abyssY, out Vector2 spawnPos)
        {
            spawnPos = default(Vector2);
            if (room == null || source == null || source.mainBodyChunk == null) return false;
            IntVector2 origin = room.GetTilePosition(source.mainBodyChunk.pos);
            IntVector2[] offsets =
            {
                new IntVector2(0, 0), new IntVector2(0, 1), new IntVector2(0, 2),
                new IntVector2(1, 0), new IntVector2(-1, 0),
                new IntVector2(2, 0), new IntVector2(-2, 0),
                new IntVector2(1, 1), new IntVector2(-1, 1),
                new IntVector2(0, -1)
            };
            for (int i = 0; i < offsets.Length; i++)
            {
                IntVector2 tilePos = origin + offsets[i];
                if (!room.IsPositionInsideBoundries(tilePos)) continue;
                Room.Tile tile = room.GetTile(tilePos);
                if (tile.Solid || tile.Terrain != Room.Tile.TerrainType.Air) continue;
                Vector2 candidate = room.MiddleOfTile(tilePos);
                if (candidate.y < abyssY) continue;
                bool floor = false;
                for (int dy = 1; dy <= 18; dy++)
                {
                    int y = tilePos.y - dy;
                    if (y < 0) break;
                    if (room.GetTile(tilePos.x, y).Solid)
                    {
                        floor = true;
                        break;
                    }
                }
                if (!floor) continue;
                spawnPos = candidate;
                return true;
            }
            return false;
        }

        private static string KindName(LootDropKind kind)
        {
            return kind == LootDropKind.Medkit ? "medkit" : "ammo";
        }

        private static string RoomName(Room room)
        {
            if (room == null || room.abstractRoom == null) return "?";
            return room.abstractRoom.name;
        }

        /// <summary>release: expose the throttled [loot] logger to the kill-award selector.</summary>
        internal static void LogEvent(string evt, string detail)
        {
            Log(evt, detail);
        }

        private static void Log(string evt, string detail)
        {
            if (RWProtoPlugin.Log == null) return;
            float now = Time.unscaledTime;
            float last;
            if (LastLogTime.TryGetValue(evt, out last) && now - last < LogMinIntervalSeconds)
            {
                int count;
                SuppressedLogs.TryGetValue(evt, out count);
                SuppressedLogs[evt] = count + 1;
                return;
            }
            int suppressed = 0;
            SuppressedLogs.TryGetValue(evt, out suppressed);
            SuppressedLogs[evt] = 0;
            LastLogTime[evt] = now;
            string suffix = suppressed > 0 ? " suppressed=" + suppressed : "";
            RWProtoPlugin.Log.LogInfo(string.Format(CultureInfo.InvariantCulture,
                "[loot] event={0} {1}{2}", evt, detail ?? "", suffix));
        }

        /// <summary>
        /// Lightweight in-room pickup. No AbstractPhysicalObject, no entity ID, no save state.
        /// </summary>
        internal sealed class LootDrop : UpdatableAndDeletable, IDrawable
        {
            private const float HalfSize = 5.5f;
            private const float MagnetSpeedPerTick = 9f;
            private const float PickupSnapDistance = 7f;
            private const float TickSeconds = 1f / 40f;

            private static readonly Color Outline = new Color(0.05f, 0.05f, 0.065f, 0.96f);
            private static readonly Color PistolColor = new Color(0.88f, 0.64f, 0.24f, 1f);
            private static readonly Color ShotgunColor = new Color(0.55f, 0.18f, 0.18f, 1f);
            private static readonly Color RifleColor = new Color(0.38f, 0.53f, 0.69f, 1f);
            private static readonly Color MedkitWhite = new Color(0.95f, 0.95f, 0.91f, 1f);
            private static readonly Color MedkitRed = new Color(0.78f, 0.20f, 0.20f, 1f);

            private readonly Player _player;
            private readonly LootDropKind _kind;
            private readonly WeaponDef _weapon;
            private readonly int _amount;
            private readonly float _phase;
            private Vector2 _pos;
            private Vector2 _vel;
            private float _age;
            private bool _grounded;
            private bool _floating;
            private float _holeSeconds;
            // release: near-field dwell radius expansion and the short expanded-capture pull.
            private LootPickupRadiusState _pickupRadius;
            private bool _pulling;
            private float _pullElapsed;
            private Vector2 _pullStartPos;

            internal LootDrop(Player player, LootDropKind kind, WeaponDef weapon, int amount, Vector2 pos)
            {
                _player = player;
                _kind = kind;
                _weapon = weapon;
                _amount = amount;
                _pos = pos;
                _phase = UnityEngine.Random.Range(0f, Mathf.PI * 2f);
                _vel = new Vector2(UnityEngine.Random.Range(-1.35f, 1.35f), UnityEngine.Random.Range(1.6f, 2.6f));
            }

            private Color KindColor
            {
                get
                {
                    if (_kind == LootDropKind.Medkit) return MedkitWhite;
                    string id = _weapon != null ? (_weapon.Id ?? "").ToLowerInvariant() : "";
                    if (id == "shotgun") return ShotgunColor;
                    if (id == "rifle") return RifleColor;
                    return PistolColor;
                }
            }

            public override void Update(bool eu)
            {
                base.Update(eu);
                Room currentRoom = room;
                if (currentRoom == null || _player == null || _player.room != currentRoom)
                {
                    Destroy();
                    return;
                }
                LootConfig loot = RWConfig.Current != null ? RWConfig.Current.Loot : null;
                if (loot == null)
                {
                    Destroy();
                    return;
                }
                _age += TickSeconds;
                if (_age >= loot.DropLifetimeSeconds)
                {
                    Destroy();
                    return;
                }

                if (_pulling)
                {
                    UpdatePull(loot);
                    return;
                }

                if (!_player.dead)
                {
                    float baseRadius = loot.DropPickupRadiusPx;
                    if (_pickupRadius == null) _pickupRadius = new LootPickupRadiusState(baseRadius);
                    Vector2 target = _player.mainBodyChunk.pos;
                    float distance = Vector2.Distance(_pos, target);
                    float horizontalDistance = Mathf.Abs(target.x - _pos.x);
                    _pickupRadius.Tick(_age, distance, horizontalDistance, TickSeconds);
                    float effectiveRadius = _pickupRadius.EffectiveRadius;
                    if (distance <= baseRadius && CanAccept(loot))
                    {
                        _grounded = false;
                        if (distance <= PickupSnapDistance && TryPickup(loot)) return;
                        Vector2 direction = target - _pos;
                        if (direction.sqrMagnitude > 0.0001f)
                        {
                            _pos += direction.normalized * Mathf.Min(MagnetSpeedPerTick, distance);
                        }
                        if (GetTileSolid(_pos)) _pos -= direction.normalized * 2f;
                        return;
                    }
                    // release (d): captured by the expanded radius only. Start the short pull
                    // instead of the old tile-blocked magnet, so a drop inside a narrow groove
                    // can fly straight through terrain into the player.
                    if (LootPickupRules.ShouldPull(baseRadius, effectiveRadius, distance) && CanAccept(loot))
                    {
                        BeginPull(target);
                        return;
                    }
                }

                StepPhysics(loot);
                // release: a drop that stays in a CreatureHole mouth is pulled out to the
                // nearest standable air tile above it, or auto-awarded if there is no exit.
                if (UpdateCreatureHole(loot)) return;
                if (_pos.y < loot.DropAbyssAutoCollectY)
                {
                    if (TryPickup(loot, "below_y")) return;
                }
            }

            /// <summary>
            /// release: CreatureHole / ShortcutData.Type.CreatureHole guard. Only this mod's
            /// lightweight LootDrop entity uses it; vanilla pearls and other physical objects
            /// keep their original physics. A drop held at the hole mouth for one second is
            /// popped to the nearest standable air tile above the hole, or auto-awarded with
            /// the normal pickup toast when no exit exists.
            /// </summary>
            private bool UpdateCreatureHole(LootConfig loot)
            {
                IntVector2 hole;
                if (!TryFindCreatureHole(out hole))
                {
                    _holeSeconds = 0f;
                    return false;
                }
                _holeSeconds += TickSeconds;
                if (!LootHoleRules.ReachedTimeout(_holeSeconds)) return false;
                _holeSeconds = 0f;
                IntVector2 exit;
                if (TryFindHoleExit(hole, out exit))
                {
                    _pos = room.MiddleOfTile(exit);
                    _vel = Vector2.zero;
                    _grounded = false;
                    _floating = false;
                    Log("creature_hole_escape", string.Format(CultureInfo.InvariantCulture,
                        "kind={0} from=({1},{2}) to=({3},{4}) room={5}",
                        KindName(_kind), hole.x, hole.y, exit.x, exit.y, RoomName(room)));
                    return false;
                }
                // No standable air tile above the hole: award directly. If the player cannot
                // accept the loot (ammo cap) the drop stays and retries after another second.
                return TryPickup(loot, "creature_hole");
            }

            private bool TryFindCreatureHole(out IntVector2 hole)
            {
                hole = default(IntVector2);
                if (room == null) return false;
                IntVector2 center = room.GetTilePosition(_pos);
                for (int dy = -2; dy <= 1; dy++)
                {
                    for (int dx = -1; dx <= 1; dx++)
                    {
                        if (!LootHoleRules.IsHoleRecessOffset(dx, dy)) continue;
                        IntVector2 tilePos = center + new IntVector2(dx, dy);
                        if (!room.IsPositionInsideBoundries(tilePos)) continue;
                        Room.Tile tile = room.GetTile(tilePos);
                        bool shortcutEntrance = tile.Terrain == Room.Tile.TerrainType.ShortcutEntrance;
                        ShortcutData data = room.shortcutData(tilePos);
                        string typeName = data.shortCutType != null ? data.shortCutType.value : null;
                        if (!LootHoleRules.IsCreatureHole(true, shortcutEntrance, typeName)) continue;
                        hole = tilePos;
                        return true;
                    }
                }
                return false;
            }

            private bool TryFindHoleExit(IntVector2 hole, out IntVector2 exit)
            {
                exit = hole;
                if (room == null) return false;
                for (int dy = 1; dy <= LootHoleRules.MaxRiseTiles; dy++)
                {
                    IntVector2 candidate = new IntVector2(hole.x, hole.y + dy);
                    if (!room.IsPositionInsideBoundries(candidate)) break;
                    Room.Tile tile = room.GetTile(candidate);
                    bool air = tile.Terrain == Room.Tile.TerrainType.Air;
                    bool shortcutEntrance = tile.Terrain == Room.Tile.TerrainType.ShortcutEntrance;
                    bool support = false;
                    for (int sy = candidate.y - 1; sy >= candidate.y - 2 && sy >= 0; sy--)
                    {
                        Room.Tile below = room.GetTile(candidate.x, sy);
                        // The hole rim counts as floor for the tile directly above the mouth.
                        if (below.Solid
                            || (sy == hole.y && below.Terrain == Room.Tile.TerrainType.ShortcutEntrance))
                        {
                            support = true;
                            break;
                        }
                    }
                    if (!LootHoleRules.IsStandableExit(true, tile.Solid, shortcutEntrance, air, support))
                    {
                        continue;
                    }
                    exit = candidate;
                    return true;
                }
                return false;
            }

            private bool CanAccept(LootConfig loot)
            {
                if (_player == null) return false;
                if (_kind == LootDropKind.Medkit) return true;
                if (_weapon == null) return false;
                PlayerArsenal arsenal = WeaponSystem.GetOrCreate(_player);
                if (arsenal == null) return false;
                WeaponsConfig wcfg = RWConfig.Current.Weapons;
                if (wcfg == null || wcfg.Entries == null || wcfg.Entries.Count == 0) return false;
                int index = wcfg.IndexOf(_weapon.Id);
                if (index < 0) index = Mathf.Clamp(arsenal.CurrentIndex, 0, wcfg.Entries.Count - 1);
                WeaponState state = arsenal.Slots != null && index >= 0 && index < arsenal.Slots.Length
                    ? arsenal.Slots[index] : arsenal.CurrentState;
                if (state == null || index < 0 || index >= wcfg.Entries.Count) return false;
                int cap = Mathf.CeilToInt(wcfg.Entries[index].ReserveAmmo * wcfg.ReserveCapMultiplier);
                return state.Reserve < cap;
            }

            private bool TryPickup(LootConfig loot, string autoReason = null)
            {
                RWConfig config = RWConfig.Current;
                int gained;
                string toast;
                Color color;
                if (!AwardDirect(_player, _kind, _weapon, _amount, config, out gained, out toast, out color))
                {
                    return false;
                }
                HudPanel.Toast(toast, color, 1.1f);
                PlayPickupSound(config);
                string evt = autoReason == null ? "pickup"
                    : (autoReason == "below_y" ? "abyss_auto_collect" : "creature_hole_auto_collect");
                Log(evt, string.Format(CultureInfo.InvariantCulture,
                    "kind={0} weapon={1} amount={2} pos=({3:0.0},{4:0.0}) room={5}{6}",
                    KindName(_kind), _kind == LootDropKind.Medkit ? "MEDKIT" : (_weapon != null ? _weapon.Name : "WEAPON"),
                    gained, _pos.x, _pos.y, RoomName(room),
                    autoReason == null ? "" : " reason=" + autoReason));
                Destroy();
                return true;
            }

            private void PlayPickupSound(RWConfig config)
            {
                if (config == null || config.Audio == null || !config.Audio.Enabled || room == null) return;
                try
                {
                    float volume = Mathf.Clamp01(config.Audio.MasterVolume * 0.42f);
                    if (volume > 0f)
                    {
                        room.PlaySound(SoundID.Token_Collect, _pos, volume, UnityEngine.Random.Range(1.08f, 1.22f));
                    }
                }
                catch (Exception ex)
                {
                    RWProtoPlugin.LogErrorOnce("loot-pickup-sound", ex);
                }
            }

            /// <summary>
            /// release: the expanded-radius capture. The drop ignores terrain for 0.15s and
            /// interpolates straight to the player's current body centre, then uses the normal
            /// TryPickup award/toast/sound path.
            /// </summary>
            private void BeginPull(Vector2 target)
            {
                _pulling = true;
                _pullElapsed = 0f;
                _pullStartPos = _pos;
                _vel = Vector2.zero;
                _grounded = false;
                _floating = false;
                Log("pickup_pull", string.Format(CultureInfo.InvariantCulture,
                    "kind={0} weapon={1} from=({2:0.0},{3:0.0}) target=({4:0.0},{5:0.0}) radius={6:0.0}px room={7}",
                    KindName(_kind), _kind == LootDropKind.Medkit ? "MEDKIT" : (_weapon != null ? _weapon.Name : "WEAPON"),
                    _pos.x, _pos.y, target.x, target.y,
                    _pickupRadius != null ? _pickupRadius.EffectiveRadius : 0f, RoomName(room)));
            }

            private void UpdatePull(LootConfig loot)
            {
                _pullElapsed += TickSeconds;
                float progress = LootPickupRules.PullProgress(_pullElapsed);
                Vector2 target = _player != null && _player.mainBodyChunk != null
                    ? _player.mainBodyChunk.pos : _pos;
                _pos = Vector2.Lerp(_pullStartPos, target, progress);
                if (progress < 1f) return;
                _pulling = false;
                // Exactly the normal completion path: cap check, award, toast, sound and log.
                if (!TryPickup(loot))
                {
                    // Could not accept at the last instant (e.g. ammo cap changed); resume normal
                    // pickup/physics next tick instead of staying frozen at the player.
                    _vel = Vector2.zero;
                    _grounded = false;
                }
            }

            private void StepPhysics(LootConfig loot)
            {
                if (room == null) return;
                Vector2 previous = _pos;

                if (!room.waterInverted && room.PointSubmerged(_pos))
                {
                    if (!_floating)
                    {
                        _floating = true;
                        _grounded = false;
                    }
                    float level = room.FloatWaterLevel(_pos);
                    _pos.y = level + HalfSize;
                    _vel.y = 0f;
                    _vel.x *= 0.86f;
                    if (Mathf.Abs(_vel.x) < 0.05f) _vel.x = 0f;
                    return;
                }
                _floating = false;

                bool support = GetTileSolid(new Vector2(_pos.x, _pos.y - HalfSize - 0.5f));
                if (_grounded && support)
                {
                    _vel.y = 0f;
                    _vel.x *= 0.62f;
                    if (Mathf.Abs(_vel.x) < 0.05f) _vel.x = 0f;
                }
                else
                {
                    _grounded = false;
                    _vel.y -= loot.DropGravity;
                    _vel.x *= 0.985f;
                }

                Vector2 travel = _vel;
                int steps = Mathf.Clamp(Mathf.CeilToInt(Mathf.Max(Mathf.Abs(travel.x), Mathf.Abs(travel.y)) / 5f), 1, 8);
                Vector2 step = travel / steps;
                for (int i = 0; i < steps; i++)
                {
                    Vector2 beforeStep = _pos;
                    _pos += step;
                    if (GetTileSolid(_pos))
                    {
                        _pos = beforeStep;
                        if (Mathf.Abs(step.x) > Mathf.Abs(step.y))
                        {
                            _vel.x = -_vel.x * 0.18f;
                        }
                        else
                        {
                            _vel.y = -_vel.y * loot.DropBounce;
                        }
                        break;
                    }
                    if (!room.waterInverted && room.PointSubmerged(_pos))
                    {
                        float level = room.FloatWaterLevel(_pos);
                        _pos.y = level + HalfSize;
                        _vel.y = 0f;
                        _vel.x *= 0.86f;
                        _floating = true;
                        _grounded = false;
                        break;
                    }
                    IntVector2 belowPos = room.GetTilePosition(new Vector2(_pos.x, _pos.y - HalfSize - 0.2f));
                    if (_vel.y <= 0f && room.IsPositionInsideBoundries(belowPos) && room.GetTile(belowPos).Solid)
                    {
                        float top = room.MiddleOfTile(belowPos).y + 10f;
                        _pos.y = top + HalfSize;
                        if (-_vel.y > 0.85f)
                        {
                            _vel.y = -_vel.y * loot.DropBounce;
                            _grounded = false;
                        }
                        else
                        {
                            _vel.y = 0f;
                            _grounded = true;
                        }
                        _vel.x *= 0.72f;
                        if (Mathf.Abs(_vel.x) < 0.05f) _vel.x = 0f;
                    }
                }
                if (_pos == previous && _grounded) _vel.x *= 0.8f;
            }

            private bool GetTileSolid(Vector2 point)
            {
                if (room == null) return false;
                IntVector2 tilePos = room.GetTilePosition(point);
                if (!room.IsPositionInsideBoundries(tilePos)) return false;
                return room.GetTile(tilePos).Solid;
            }

            public void InitiateSprites(RoomCamera.SpriteLeaser sLeaser, RoomCamera rCam)
            {
                sLeaser.sprites = new FSprite[5];
                Color kindColor = KindColor;
                // release: vanilla light/glow convention (LightSource.cs:270-283, CollectToken.cs:581-583,
                // DataPearl.cs:300-302): "Futile_White" + FlatLight, then AddToContainer puts the
                // light sprite in the "ForegroundLights" / "Foreground" light layer. The old code
                // left FlatLight in the "Items" layer, which rendered the untransformed light quad
                // as an opaque black disc in real rooms.
                FSprite glow = new FSprite("Futile_White");
                try
                {
                    FShader flatLight = null;
                    RainWorld rainWorld = Custom.rainWorld;
                    if (rainWorld != null && rainWorld.Shaders != null
                        && rainWorld.Shaders.TryGetValue("FlatLight", out flatLight)
                        && flatLight != null)
                    {
                        glow.shader = flatLight;
                    }
                    else
                    {
                        glow = new FSprite("pixel");
                    }
                }
                catch
                {
                    glow = new FSprite("pixel");
                }
                sLeaser.sprites[0] = glow;
                for (int i = 1; i < sLeaser.sprites.Length; i++)
                {
                    sLeaser.sprites[i] = new FSprite("pixel");
                }
                for (int i = 0; i < sLeaser.sprites.Length; i++)
                {
                    sLeaser.sprites[i].anchorX = 0.5f;
                    sLeaser.sprites[i].anchorY = 0.5f;
                }
                sLeaser.sprites[0].width = 22f;
                sLeaser.sprites[0].height = 22f;
                sLeaser.sprites[0].color = new Color(kindColor.r, kindColor.g, kindColor.b, 1f);
                sLeaser.sprites[1].scaleX = 13f;
                sLeaser.sprites[1].scaleY = 13f;
                sLeaser.sprites[1].color = Outline;
                sLeaser.sprites[2].scaleX = 11f;
                sLeaser.sprites[2].scaleY = 11f;
                sLeaser.sprites[2].color = kindColor;
                if (_kind == LootDropKind.Medkit)
                {
                    sLeaser.sprites[3].scaleX = 7f;
                    sLeaser.sprites[3].scaleY = 2f;
                    sLeaser.sprites[3].color = MedkitRed;
                    sLeaser.sprites[4].scaleX = 2f;
                    sLeaser.sprites[4].scaleY = 7f;
                    sLeaser.sprites[4].color = MedkitRed;
                }
                else
                {
                    Color band = Color.Lerp(kindColor, Color.black, 0.45f);
                    band.a = 0.6f;
                    sLeaser.sprites[3].scaleX = 8f;
                    sLeaser.sprites[3].scaleY = 1.2f;
                    sLeaser.sprites[3].color = band;
                    sLeaser.sprites[4].isVisible = false;
                }
                AddToContainer(sLeaser, rCam, null);
            }

            public void DrawSprites(RoomCamera.SpriteLeaser sLeaser, RoomCamera rCam, float timeStacker, Vector2 camPos)
            {
                if (sLeaser == null || sLeaser.sprites == null) return;
                if (slatedForDeletetion || room != rCam.room)
                {
                    sLeaser.CleanSpritesAndRemove();
                    return;
                }
                float pulse = 0.5f + 0.5f * Mathf.Sin(Time.time * 2.6f + _phase);
                Vector2 drawPos = _pos - camPos;
                // Half-pixel centres with odd 11/13 px boxes keep the 1 px outline crisp.
                drawPos.x = Mathf.Floor(drawPos.x) + 0.5f;
                drawPos.y = Mathf.Floor(drawPos.y) + 0.5f;
                for (int i = 0; i < sLeaser.sprites.Length; i++)
                {
                    sLeaser.sprites[i].x = drawPos.x;
                    sLeaser.sprites[i].y = drawPos.y;
                }
                FSprite glow = sLeaser.sprites[0];
                glow.alpha = 0.08f + 0.14f * pulse;
                float glowWidth = 22f + 6f * pulse;
                glow.width = glowWidth;
                glow.height = glowWidth;
            }

            public void ApplyPalette(RoomCamera.SpriteLeaser sLeaser, RoomCamera rCam, RoomPalette palette)
            {
            }

            public void AddToContainer(RoomCamera.SpriteLeaser sLeaser, RoomCamera rCam, FContainer newContatiner)
            {
                if (sLeaser == null || sLeaser.sprites == null) return;
                FContainer bodyContainer = newContatiner ?? rCam.ReturnFContainer("Items");
                FContainer lightContainer = rCam.ReturnFContainer("ForegroundLights");
                for (int i = 0; i < sLeaser.sprites.Length; i++)
                {
                    sLeaser.sprites[i].RemoveFromContainer();
                }
                // The FlatLight glow must live in a light layer (vanilla uses ForegroundLights
                // for FlatLight); the opaque box/cross/band sprites stay in Items.
                lightContainer.AddChild(sLeaser.sprites[0]);
                for (int i = 1; i < sLeaser.sprites.Length; i++)
                {
                    bodyContainer.AddChild(sLeaser.sprites[i]);
                }
            }
        }
    }
}
