using System;
using System.Collections.Generic;
using UnityEngine;

namespace AIGame2.RWProto
{
    /// <summary>
    /// release: one short-lived native LightSource per player. The light itself is the room's
    /// UpdatableAndDeletable: Room.AddObject registers it in updateList, drawableObjects and
    /// lightSources, and Room.Update cleans all three when slatedForDeletetion becomes true
    /// (Room.cs AddObject/CleanOutObjectNotInThisRoom; LightSource.cs:184 constructor
    /// LightSource(Vector2, bool environmentalLight, Color, UpdatableAndDeletable)).
    ///
    /// Lifecycle: alpha falls quadratically and radius linearly over MuzzleLightTicks room ticks
    /// (the room updates at 40 Hz, so the release default 7 ticks is ~0.175 s), then the flash calls
    /// Destroy(). A rapid-fire shot reuses the still-valid flash instead of adding a new one to
    /// updateList; a flash whose owner changed room or died is destroyed immediately.
    /// </summary>
    internal sealed class MuzzleLightFlash : LightSource
    {
        private readonly Player _owner;
        private float _initialRadius = 140f;
        private float _initialAlpha = 0.85f;
        private int _ticks = 4;
        private int _age;

        internal Player Owner { get { return _owner; } }
        internal int Age { get { return _age; } }

        internal MuzzleLightFlash(Player owner, Vector2 pos, Color color, float radius, float alpha, int ticks)
            : base(pos, false, color, null)
        {
            _owner = owner;
            Reset(radius, alpha, ticks);
            HardSetPos(pos);
        }

        private void Reset(float radius, float alpha, int ticks)
        {
            _initialRadius = Mathf.Max(1f, radius);
            _initialAlpha = Mathf.Clamp01(alpha);
            _ticks = Mathf.Max(1, ticks);
            _age = 0;
            // LightSource defaults: environmentalLight=false means the light participates in
            // gameplay lighting and is not a palette-tinted ambient source. The muzzle flash is
            // plain amber, never night-faded, never submersible, never colour-sampled.
            environmentalLight = false;
            submersible = false;
            nightLight = false;
            fadeWithSun = false;
            colorFromEnvironment = false;
            affectedByPaletteDarkness = 1f;
            HardSetRad(_initialRadius);
            HardSetAlpha(_initialAlpha);
        }

        /// <summary>Retrigger the existing light instead of spawning another room object.</summary>
        internal void Reflash(Vector2 pos, float radius, float alpha, int ticks)
        {
            Reset(radius, alpha, ticks);
            HardSetPos(pos);
        }

        public override void Update(bool eu)
        {
            base.Update(eu);
            if (slatedForDeletetion)
            {
                MuzzleLightFx.NotifyFinished(this);
                return;
            }
            if (_owner == null || room == null || _owner.room != room || _owner.slatedForDeletetion)
            {
                // Room change / death / unload: leave no light behind in the old room.
                HardSetAlpha(0f);
                HardSetRad(0f);
                Destroy();
                MuzzleLightFx.NotifyFinished(this);
                return;
            }

            _age++;
            float t = _ticks > 0 ? Mathf.Clamp01((float)_age / _ticks) : 1f;
            if (t >= 1f)
            {
                HardSetAlpha(0f);
                HardSetRad(0f);
                Destroy();
                MuzzleLightFx.NotifyFinished(this);
                return;
            }
            float remaining = 1f - t;
            setAlpha = _initialAlpha * remaining * remaining;
            setRad = _initialRadius * remaining;
        }
    }

    internal static class MuzzleLightFx
    {
        private static readonly Dictionary<Player, MuzzleLightFlash> Active =
            new Dictionary<Player, MuzzleLightFlash>();

        internal static int ActiveCount { get { return Active.Count; } }

        /// <summary>Called by WeaponSystem.TryFire with the world-space muzzle point.</summary>
        internal static void Spawn(Player player, Vector2 muzzle, WeaponDef def, WeaponsConfig wcfg)
        {
            try
            {
                if (player == null || def == null || wcfg == null || !wcfg.MuzzleLightEnabled) return;
                Room room = player.room;
                if (room == null || room.game == null) return;
                float radius = Mathf.Max(1f, def.MuzzleLightRadius * wcfg.MuzzleLightRadiusScale);
                int ticks = Mathf.Max(1, wcfg.MuzzleLightTicks);
                float alpha = Mathf.Clamp01(wcfg.MuzzleLightAlpha);

                MuzzleLightFlash flash;
                if (Active.TryGetValue(player, out flash) && flash != null)
                {
                    bool usable = !flash.slatedForDeletetion && flash.room == room
                        && (flash.Owner == null || flash.Owner.room == room);
                    if (usable)
                    {
                        flash.Reflash(muzzle, radius, alpha, ticks);
                        return;
                    }
                    if (flash.room != null && !flash.slatedForDeletetion) flash.Destroy();
                    Active.Remove(player);
                }

                flash = new MuzzleLightFlash(player, muzzle, wcfg.MuzzleLightColor, radius, alpha, ticks);
                room.AddObject(flash);
                Active[player] = flash;
            }
            catch (Exception ex)
            {
                RWProtoPlugin.LogErrorOnce("muzzle-light", ex);
            }
        }

        internal static void NotifyFinished(MuzzleLightFlash flash)
        {
            if (flash == null || flash.Owner == null) return;
            MuzzleLightFlash current;
            if (Active.TryGetValue(flash.Owner, out current) && ReferenceEquals(current, flash))
            {
                Active.Remove(flash.Owner);
            }
        }

        /// <summary>Pause / focus-loss / plugin unload: drop every live flash immediately.</summary>
        internal static void Suspend()
        {
            foreach (KeyValuePair<Player, MuzzleLightFlash> pair in Active)
            {
                MuzzleLightFlash flash = pair.Value;
                if (flash == null) continue;
                try
                {
                    if (!flash.slatedForDeletetion) flash.Destroy();
                }
                catch (Exception ex)
                {
                    RWProtoPlugin.LogErrorOnce("muzzle-light-suspend", ex);
                }
            }
            Active.Clear();
        }

        internal static void Shutdown()
        {
            Suspend();
        }
    }
}
