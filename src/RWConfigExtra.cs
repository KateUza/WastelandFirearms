using System;
using System.Collections.Generic;
using System.Globalization;
using UnityEngine;

namespace AIGame2.RWProto
{
    /// <summary>release single weapon definition. Every gameplay value is data-driven by rw_tuning.json.weapons.entries.</summary>
    internal sealed class WeaponDef
    {
        internal string Id = "";
        internal string Name = "WEAPON";
        internal string Sprite = "";
        internal int MagazineSize = 12;
        internal int ReserveAmmo = 48;
        internal float FireRate = 0.22f;
        internal float Damage = 1.2f;
        internal float ReloadTime = 1f;
        internal int Pellets = 1;
        internal float SpreadDegrees = 0f;
        internal float Knockback = 28f;
        internal float StunBonus = 10f;
        internal float Range = 750f;
        // release: distance falloff. Up to falloffStartPx the round deals full damage, from
        // falloffEndPx onward it deals minDamageMultiplier of weapon.damage (linear in between).
        internal float FalloffStartPx = 320f;
        internal float FalloffEndPx = 680f;
        internal float MinDamageMultiplier = 1f;
        internal bool Automatic = false;
        internal float MuzzleOffsetPx = 8f;
        // release: initial radius (world px) of the short-lived muzzle LightSource. Defaults are
        // per weapon id so older JSON files without the field keep sensible values:
        // pistol 140, shotgun 210, rifle 165.
        internal float MuzzleLightRadius = 140f;
        internal float VisualScale = 1.05f;
        // release: render metadata is decoupled from source pixel count. displayWidthWorldPx is the
        // visible content width in world pixels (before cfg.Scale / visualScale); the root scale
        // becomes cfg.Scale * visualScale * (displayWidthWorldPx / contentWidthPx). pivotPx and
        // muzzlePx are top-left-origin source-image coordinates; contentRectPx is
        // [x0, y0, x1, y1] with the right/bottom edges exclusive. Known weapons receive the
        // per-id defaults below so pre-1.6.2 configs keep working without text backfill.
        internal float DisplayWidthWorldPx;
        internal Vector2 PivotPx;
        internal Vector2 MuzzlePx;
        internal Rect ContentRectPx;
        internal string BodySprite = "";
        internal string PartSprite = "";
        // slide / pump / bolt / none. Timing is source pixels + milliseconds (data-driven).
        internal string Mechanism = "none";
        internal float MechTravelPx;
        internal float MechDelayMs;
        internal float MechBackMs;
        internal float MechHoldMs;
        internal float MechReturnMs;
        internal bool LockBackOnEmpty;
        internal bool PumpOnReload;

        internal bool HasVisualMetadata
        {
            get
            {
                return DisplayWidthWorldPx > 0.0001f && ContentRectPx.width > 0.0001f
                    && ContentRectPx.height > 0.0001f;
            }
        }
        // release: per-weapon shot audio. ShootPitch replaces the old shotPitch field (which is
        // still read as a legacy alias); ShootVolume is a multiplier on audio.shotVolume and
        // ShootPitchJitter adds a small per-shot random pitch offset for automatic fire.
        internal float ShootPitch = 0.94f;
        internal float ShootVolume = 1f;
        internal float ShootPitchJitter = 0f;
        internal Color ShellColor = new Color(0.85f, 0.64f, 0.25f, 1f);
        internal string ShootSound = "pistol_shoot.wav";
        internal string ReloadSound = "pistol_reload.wav";
        internal string ReloadStartSound = "";
        internal string ReloadInsertSound = "";
        internal string EmptySound = "clip_empty.wav";

        internal void Apply(Dictionary<string, object> s, int index)
        {
            if (s == null) return;
            Id = JsonRead.Text(s, "id", Id);
            if (string.IsNullOrEmpty(Id)) Id = "weapon" + index;
            Name = JsonRead.Text(s, "name", Name);
            Sprite = JsonRead.Text(s, "sprite", Sprite);
            if (string.IsNullOrEmpty(Sprite)) Sprite = Id;
            MagazineSize = Mathf.RoundToInt(JsonRead.Float(s, "magazineSize", MagazineSize));
            ReserveAmmo = Mathf.RoundToInt(JsonRead.Float(s, "reserveAmmo", ReserveAmmo));
            FireRate = JsonRead.Float(s, "fireRate", FireRate);
            Damage = JsonRead.Float(s, "damage", Damage);
            ReloadTime = JsonRead.Float(s, "reloadTime", ReloadTime);
            Pellets = Mathf.RoundToInt(JsonRead.Float(s, "pellets", Pellets));
            SpreadDegrees = JsonRead.Float(s, "spreadDegrees", SpreadDegrees);
            Knockback = JsonRead.Float(s, "knockback", Knockback);
            StunBonus = JsonRead.Float(s, "stunBonus", StunBonus);
            Range = JsonRead.Float(s, "range", Range);
            FalloffStartPx = JsonRead.Float(s, "falloffStartPx", FalloffStartPx);
            FalloffEndPx = JsonRead.Float(s, "falloffEndPx", FalloffEndPx);
            MinDamageMultiplier = JsonRead.Float(s, "minDamageMultiplier", MinDamageMultiplier);
            Automatic = JsonRead.Bool(s, "automatic", Automatic);
            MuzzleOffsetPx = JsonRead.Float(s, "muzzleOffsetPx", MuzzleOffsetPx);
            MuzzleLightRadius = JsonRead.Float(s, "muzzleLightRadius", DefaultMuzzleLightRadius(Id));
            VisualScale = JsonRead.Float(s, "visualScale", VisualScale);
            DisplayWidthWorldPx = JsonRead.Float(s, "displayWidthWorldPx", DefaultDisplayWidth(Id));
            PivotPx = JsonRead.Vector2Value(s, "pivotPx", DefaultPivot(Id));
            MuzzlePx = JsonRead.Vector2Value(s, "muzzlePx", DefaultMuzzle(Id));
            ContentRectPx = JsonRead.RectValue(s, "contentRectPx", DefaultContentRect(Id));
            BodySprite = JsonRead.Text(s, "bodySprite", DefaultBodySprite(Id));
            PartSprite = JsonRead.Text(s, "partSprite", DefaultPartSprite(Id));
            Mechanism = JsonRead.Text(s, "mechanism", DefaultMechanism(Id));
            MechTravelPx = JsonRead.Float(s, "mechTravelPx", DefaultMechTravel(Id));
            MechDelayMs = JsonRead.Float(s, "mechDelayMs", DefaultMechDelay(Id));
            MechBackMs = JsonRead.Float(s, "mechBackMs", DefaultMechBack(Id));
            MechHoldMs = JsonRead.Float(s, "mechHoldMs", DefaultMechHold(Id));
            MechReturnMs = JsonRead.Float(s, "mechReturnMs", DefaultMechReturn(Id));
            LockBackOnEmpty = JsonRead.Bool(s, "lockBackOnEmpty", DefaultLockBackOnEmpty(Id));
            PumpOnReload = JsonRead.Bool(s, "pumpOnReload", DefaultPumpOnReload(Id));
            if (s.ContainsKey("shootPitch")) ShootPitch = JsonRead.Float(s, "shootPitch", ShootPitch);
            else ShootPitch = JsonRead.Float(s, "shotPitch", ShootPitch);
            ShootVolume = JsonRead.Float(s, "shootVolume", ShootVolume);
            ShootPitchJitter = JsonRead.Float(s, "shootPitchJitter", ShootPitchJitter);
            ShellColor = JsonRead.ColorValue(s, "shellColor", ShellColor);
            ShootSound = JsonRead.Text(s, "shootSound", ShootSound);
            ReloadSound = JsonRead.Text(s, "reloadSound", ReloadSound);
            ReloadStartSound = JsonRead.Text(s, "reloadStartSound", ReloadStartSound);
            ReloadInsertSound = JsonRead.Text(s, "reloadInsertSound", ReloadInsertSound);
            EmptySound = JsonRead.Text(s, "emptySound", EmptySound);
        }

        internal void Validate()
        {
            MagazineSize = Mathf.Clamp(MagazineSize, 1, 999);
            ReserveAmmo = Mathf.Clamp(ReserveAmmo, 0, 9999);
            FireRate = Clamp(FireRate, 0.02f, 10f);
            Damage = Clamp(Damage, 0f, 1000f);
            ReloadTime = Clamp(ReloadTime, 0.1f, 10f);
            Pellets = Mathf.Clamp(Pellets, 1, 32);
            SpreadDegrees = Clamp(SpreadDegrees, 0f, 60f);
            Knockback = Clamp(Knockback, 0f, 500f);
            StunBonus = Clamp(StunBonus, 0f, 200f);
            Range = Clamp(Range, 10f, 5000f);
            // release: clamp falloff inside the weapon range; end < start falls back to a hard cutoff.
            FalloffStartPx = Clamp(FalloffStartPx, 0f, Range);
            FalloffEndPx = Clamp(FalloffEndPx, FalloffStartPx, Range);
            MinDamageMultiplier = Clamp(MinDamageMultiplier, 0f, 1f);
            MuzzleOffsetPx = Clamp(MuzzleOffsetPx, 0f, 60f);
            if (MuzzleLightRadius <= 0f) MuzzleLightRadius = DefaultMuzzleLightRadius(Id);
            MuzzleLightRadius = Clamp(MuzzleLightRadius, 10f, 600f);
            VisualScale = Clamp(VisualScale, 0.25f, 4f);
            // release: 0 keeps the legacy custom-weapon path; known weapons always get the full
            // metadata set from DefaultJson, so a zero there is clamped back to a safe width.
            DisplayWidthWorldPx = Clamp(DisplayWidthWorldPx, IsKnownWeaponId(Id) ? 1f : 0f, 200f);
            PivotPx = new Vector2(Clamp(PivotPx.x, 0f, 4096f), Clamp(PivotPx.y, 0f, 4096f));
            MuzzlePx = new Vector2(Clamp(MuzzlePx.x, 0f, 4096f), Clamp(MuzzlePx.y, 0f, 4096f));
            if (ContentRectPx.width < 0f || ContentRectPx.height < 0f)
            {
                ContentRectPx = new Rect(0f, 0f, 0f, 0f);
            }
            Mechanism = string.IsNullOrEmpty(Mechanism) ? "none" : Mechanism.Trim().ToLowerInvariant();
            if (Mechanism != "slide" && Mechanism != "pump" && Mechanism != "bolt" && Mechanism != "none")
            {
                Mechanism = "none";
            }
            MechTravelPx = Clamp(MechTravelPx, 0f, 32f);
            MechDelayMs = Clamp(MechDelayMs, 0f, 2000f);
            MechBackMs = Clamp(MechBackMs, 0f, 2000f);
            MechHoldMs = Clamp(MechHoldMs, 0f, 2000f);
            MechReturnMs = Clamp(MechReturnMs, 0f, 2000f);
            ShootPitch = Clamp(ShootPitch, 0.4f, 2f);
            ShootVolume = Clamp(ShootVolume, 0f, 2f);
            ShootPitchJitter = Clamp(ShootPitchJitter, 0f, 0.25f);
            if (string.IsNullOrEmpty(Name)) Name = Id.ToUpperInvariant();
        }

        internal string Describe()
        {
            return string.Format(CultureInfo.InvariantCulture,
                "{0}[mag={1} reserve={2} rate={3:0.00}s dmg={4:0.00} reload={5:0.00}s pellets={6} spread={7:0.0}deg falloff={8:0}-{9:0}px/{10:0.00}x auto={11} muzzleLight={12:0}px]",
                Id, MagazineSize, ReserveAmmo, FireRate, Damage, ReloadTime, Pellets, SpreadDegrees,
                FalloffStartPx, FalloffEndPx, MinDamageMultiplier, Automatic ? "on" : "off",
                MuzzleLightRadius);
        }

        private static float DefaultMuzzleLightRadius(string id)
        {
            if (string.Equals(id, "shotgun", StringComparison.OrdinalIgnoreCase)) return 210f;
            if (string.Equals(id, "rifle", StringComparison.OrdinalIgnoreCase)) return 165f;
            return 140f;
        }

        // ------------------------------------------------------------------ release visual metadata defaults

        internal static bool IsKnownWeaponId(string id)
        {
            return string.Equals(id, "pistol", StringComparison.OrdinalIgnoreCase)
                || string.Equals(id, "shotgun", StringComparison.OrdinalIgnoreCase)
                || string.Equals(id, "rifle", StringComparison.OrdinalIgnoreCase);
        }

        private static float DefaultDisplayWidth(string id)
        {
            if (string.Equals(id, "pistol", StringComparison.OrdinalIgnoreCase)) return 14.5f;
            if (string.Equals(id, "shotgun", StringComparison.OrdinalIgnoreCase)) return 24f;
            if (string.Equals(id, "rifle", StringComparison.OrdinalIgnoreCase)) return 26.5f;
            return 0f;
        }

        private static Vector2 DefaultPivot(string id)
        {
            if (string.Equals(id, "pistol", StringComparison.OrdinalIgnoreCase)) return new Vector2(7f, 4f);
            if (string.Equals(id, "shotgun", StringComparison.OrdinalIgnoreCase)) return new Vector2(11f, 5f);
            if (string.Equals(id, "rifle", StringComparison.OrdinalIgnoreCase)) return new Vector2(13f, 5f);
            return Vector2.zero;
        }

        private static Vector2 DefaultMuzzle(string id)
        {
            if (string.Equals(id, "pistol", StringComparison.OrdinalIgnoreCase)) return new Vector2(24f, 3f);
            if (string.Equals(id, "shotgun", StringComparison.OrdinalIgnoreCase)) return new Vector2(36f, 3f);
            if (string.Equals(id, "rifle", StringComparison.OrdinalIgnoreCase)) return new Vector2(40f, 6f);
            return Vector2.zero;
        }

        private static Rect DefaultContentRect(string id)
        {
            if (string.Equals(id, "pistol", StringComparison.OrdinalIgnoreCase)) return new Rect(0f, 0f, 24f, 12f);
            if (string.Equals(id, "shotgun", StringComparison.OrdinalIgnoreCase)) return new Rect(0f, 1f, 36f, 9f);
            if (string.Equals(id, "rifle", StringComparison.OrdinalIgnoreCase)) return new Rect(0f, 3f, 40f, 11f);
            return new Rect(0f, 0f, 0f, 0f);
        }

        private static string DefaultBodySprite(string id)
        {
            if (string.Equals(id, "pistol", StringComparison.OrdinalIgnoreCase)) return "pistol_body";
            if (string.Equals(id, "shotgun", StringComparison.OrdinalIgnoreCase)) return "shotgun_body";
            if (string.Equals(id, "rifle", StringComparison.OrdinalIgnoreCase)) return "rifle_body";
            return "";
        }

        private static string DefaultPartSprite(string id)
        {
            if (string.Equals(id, "pistol", StringComparison.OrdinalIgnoreCase)) return "pistol_slide";
            if (string.Equals(id, "shotgun", StringComparison.OrdinalIgnoreCase)) return "shotgun_pump";
            if (string.Equals(id, "rifle", StringComparison.OrdinalIgnoreCase)) return "rifle_bolt";
            return "";
        }

        private static string DefaultMechanism(string id)
        {
            if (string.Equals(id, "pistol", StringComparison.OrdinalIgnoreCase)) return "slide";
            if (string.Equals(id, "shotgun", StringComparison.OrdinalIgnoreCase)) return "pump";
            if (string.Equals(id, "rifle", StringComparison.OrdinalIgnoreCase)) return "bolt";
            return "none";
        }

        private static float DefaultMechTravel(string id)
        {
            if (string.Equals(id, "pistol", StringComparison.OrdinalIgnoreCase)) return 3f;
            if (string.Equals(id, "shotgun", StringComparison.OrdinalIgnoreCase)) return 4f;
            if (string.Equals(id, "rifle", StringComparison.OrdinalIgnoreCase)) return 3f;
            return 0f;
        }

        private static float DefaultMechDelay(string id)
        {
            return string.Equals(id, "shotgun", StringComparison.OrdinalIgnoreCase) ? 110f : 0f;
        }

        private static float DefaultMechBack(string id)
        {
            if (string.Equals(id, "pistol", StringComparison.OrdinalIgnoreCase)) return 30f;
            if (string.Equals(id, "shotgun", StringComparison.OrdinalIgnoreCase)) return 55f;
            if (string.Equals(id, "rifle", StringComparison.OrdinalIgnoreCase)) return 25f;
            return 0f;
        }

        private static float DefaultMechHold(string id)
        {
            return string.Equals(id, "shotgun", StringComparison.OrdinalIgnoreCase) ? 25f : 0f;
        }

        private static float DefaultMechReturn(string id)
        {
            if (string.Equals(id, "pistol", StringComparison.OrdinalIgnoreCase)) return 55f;
            if (string.Equals(id, "shotgun", StringComparison.OrdinalIgnoreCase)) return 90f;
            if (string.Equals(id, "rifle", StringComparison.OrdinalIgnoreCase)) return 40f;
            return 0f;
        }

        private static bool DefaultLockBackOnEmpty(string id)
        {
            return string.Equals(id, "pistol", StringComparison.OrdinalIgnoreCase);
        }

        private static bool DefaultPumpOnReload(string id)
        {
            return string.Equals(id, "shotgun", StringComparison.OrdinalIgnoreCase);
        }

        private static float Clamp(float value, float min, float max)
        {
            if (float.IsNaN(value) || float.IsInfinity(value)) return min;
            return Mathf.Clamp(value, min, max);
        }
    }

    internal sealed class WeaponsConfig
    {
        internal bool Enabled = true;
        internal string DefaultWeaponId = "pistol";
        internal float KillAmmoChance = 0.5f;
        internal int KillAmmoPityKills = 4;
        internal int KillAmmoMin = 1;
        internal int KillAmmoMax = 2;
        internal float ReserveCapMultiplier = 2f;
        internal float WheelTapThresholdSeconds = 0.18f;
        internal float WheelDeadzonePixels = 24f;
        internal float WheelRadiusPixels = 110f;
        // release: short-lived vanilla LightSource at the muzzle on every player shot. The radius
        // is per weapon (WeaponDef.MuzzleLightRadius) times MuzzleLightRadiusScale; the flash
        // lives MuzzleLightTicks room ticks (40 Hz) and fades alpha quadratically to 0.
        internal bool MuzzleLightEnabled = true;
        // release: dark-room muzzle flash was too short/weak at 4t / 1.00x. New defaults are
        // 7 ticks (~0.175s at 40 Hz) and 1.35x per-weapon radius; per-weapon base radii keep
        // the pistol < rifle < shotgun gradient (140 / 165 / 210 px).
        internal float MuzzleLightRadiusScale = 1.35f;
        internal int MuzzleLightTicks = 7;
        internal float MuzzleLightAlpha = 0.85f;
        internal Color MuzzleLightColor = new Color(1f, 0.667f, 0.322f, 1f);
        internal List<WeaponDef> Entries = BuildDefaults();
        internal int DefaultIndex = 0;

        internal void Apply(Dictionary<string, object> s, List<string> warnings)
        {
            if (s == null) return;
            Enabled = JsonRead.Bool(s, "enabled", Enabled);
            DefaultWeaponId = JsonRead.Text(s, "defaultWeapon", DefaultWeaponId);
            KillAmmoChance = JsonRead.Float(s, "killAmmoChance", KillAmmoChance);
            KillAmmoPityKills = Mathf.RoundToInt(JsonRead.Float(s, "killAmmoPityKills", KillAmmoPityKills));
            KillAmmoMin = Mathf.RoundToInt(JsonRead.Float(s, "killAmmoMin", KillAmmoMin));
            KillAmmoMax = Mathf.RoundToInt(JsonRead.Float(s, "killAmmoMax", KillAmmoMax));
            ReserveCapMultiplier = JsonRead.Float(s, "reserveCapMultiplier", ReserveCapMultiplier);
            WheelTapThresholdSeconds = JsonRead.Float(s, "wheelTapThresholdSeconds", WheelTapThresholdSeconds);
            WheelDeadzonePixels = JsonRead.Float(s, "wheelDeadzonePixels", WheelDeadzonePixels);
            WheelRadiusPixels = JsonRead.Float(s, "wheelRadiusPixels", WheelRadiusPixels);
            MuzzleLightEnabled = JsonRead.Bool(s, "muzzleLightEnabled", MuzzleLightEnabled);
            MuzzleLightRadiusScale = JsonRead.Float(s, "muzzleLightRadiusScale", MuzzleLightRadiusScale);
            MuzzleLightTicks = Mathf.RoundToInt(JsonRead.Float(s, "muzzleLightTicks", MuzzleLightTicks));
            MuzzleLightAlpha = JsonRead.Float(s, "muzzleLightAlpha", MuzzleLightAlpha);
            MuzzleLightColor = JsonRead.ColorValue(s, "muzzleLightColor", MuzzleLightColor);

            List<object> rawEntries = JsonRead.Array(s, "entries");
            if (rawEntries != null && rawEntries.Count > 0)
            {
                List<WeaponDef> parsed = new List<WeaponDef>();
                for (int i = 0; i < rawEntries.Count; i++)
                {
                    Dictionary<string, object> item = rawEntries[i] as Dictionary<string, object>;
                    if (item == null) continue;
                    WeaponDef def = new WeaponDef();
                    def.Apply(item, parsed.Count);
                    parsed.Add(def);
                }
                if (parsed.Count > 0)
                {
                    Entries = parsed;
                }
                else if (warnings != null)
                {
                    warnings.Add("weapons.entries contained no usable entries; keeping built-in pistol/shotgun/rifle defaults");
                }
            }
        }

        internal void Validate(List<string> warnings)
        {
            KillAmmoChance = Clamp(KillAmmoChance, 0f, 1f);
            KillAmmoPityKills = Mathf.Clamp(KillAmmoPityKills, 0, 999);
            KillAmmoMin = Mathf.Clamp(KillAmmoMin, 0, 999);
            KillAmmoMax = Mathf.Clamp(KillAmmoMax, KillAmmoMin, 999);
            ReserveCapMultiplier = Clamp(ReserveCapMultiplier, 1f, 10f);
            WheelTapThresholdSeconds = Clamp(WheelTapThresholdSeconds, 0.05f, 0.5f);
            WheelDeadzonePixels = Clamp(WheelDeadzonePixels, 0f, 200f);
            WheelRadiusPixels = Clamp(WheelRadiusPixels, 50f, 240f);
            MuzzleLightRadiusScale = Clamp(MuzzleLightRadiusScale, 0.25f, 4f);
            MuzzleLightTicks = Mathf.Clamp(MuzzleLightTicks, 1, 30);
            MuzzleLightAlpha = Clamp(MuzzleLightAlpha, 0f, 1f);
            if (Entries == null || Entries.Count == 0) Entries = BuildDefaults();

            HashSet<string> seen = new HashSet<string>();
            for (int i = 0; i < Entries.Count; i++)
            {
                WeaponDef def = Entries[i];
                if (def == null)
                {
                    def = new WeaponDef();
                    Entries[i] = def;
                }
                if (string.IsNullOrEmpty(def.Id)) def.Id = "weapon" + i;
                if (!seen.Add(def.Id))
                {
                    def.Id = def.Id + "_" + i;
                    seen.Add(def.Id);
                    if (warnings != null) warnings.Add("weapons.entries duplicate id; renamed to " + def.Id);
                }
                def.Validate();
            }
            DefaultIndex = 0;
            for (int i = 0; i < Entries.Count; i++)
            {
                if (string.Equals(Entries[i].Id, DefaultWeaponId, StringComparison.OrdinalIgnoreCase))
                {
                    DefaultIndex = i;
                    break;
                }
            }
        }

        internal int IndexOf(string id)
        {
            if (string.IsNullOrEmpty(id) || Entries == null) return -1;
            for (int i = 0; i < Entries.Count; i++)
            {
                if (string.Equals(Entries[i].Id, id, StringComparison.OrdinalIgnoreCase)) return i;
            }
            return -1;
        }

        internal List<string> WeaponIds()
        {
            List<string> ids = new List<string>();
            for (int i = 0; i < Entries.Count; i++) ids.Add(Entries[i].Id);
            return ids;
        }

        internal string Describe()
        {
            string list = "";
            for (int i = 0; i < Entries.Count; i++)
            {
                if (i > 0) list += ", ";
                list += Entries[i].Describe();
            }
            return string.Format(CultureInfo.InvariantCulture,
                "weapons[on={0} default={1} killAmmo={2:0.00} pity={3} cap={4:0.0}x muzzleLight={5}/{6:0.00}x/{7}t/{8:0.00} entries={9}]",
                Enabled ? "on" : "off", DefaultWeaponId, KillAmmoChance, KillAmmoPityKills, ReserveCapMultiplier,
                MuzzleLightEnabled ? "on" : "off", MuzzleLightRadiusScale, MuzzleLightTicks, MuzzleLightAlpha, list);
        }

        internal static List<WeaponDef> BuildDefaults()
        {
            List<WeaponDef> list = new List<WeaponDef>();

            WeaponDef pistol = new WeaponDef();
            pistol.Id = "pistol";
            pistol.Name = "PISTOL";
            pistol.Sprite = "pistol";
            pistol.MagazineSize = 12;
            pistol.ReserveAmmo = 48;
            pistol.FireRate = 0.22f;
            pistol.Damage = 1.2f;
            pistol.ReloadTime = 1.0f;
            pistol.Pellets = 1;
            pistol.SpreadDegrees = 0f;
            pistol.Knockback = 28f;
            pistol.StunBonus = 10f;
            pistol.Range = 750f;
            pistol.FalloffStartPx = 320f;
            pistol.FalloffEndPx = 680f;
            pistol.MinDamageMultiplier = 0.55f;
            pistol.Automatic = false;
            pistol.MuzzleOffsetPx = 8f;
            pistol.MuzzleLightRadius = 140f;
            pistol.VisualScale = 1.05f;
            pistol.DisplayWidthWorldPx = 14.5f;
            pistol.PivotPx = new Vector2(7f, 4f);
            pistol.MuzzlePx = new Vector2(24f, 3f);
            pistol.ContentRectPx = new Rect(0f, 0f, 24f, 12f);
            pistol.BodySprite = "pistol_body";
            pistol.PartSprite = "pistol_slide";
            pistol.Mechanism = "slide";
            pistol.MechTravelPx = 3f;
            pistol.MechDelayMs = 0f;
            pistol.MechBackMs = 30f;
            pistol.MechHoldMs = 0f;
            pistol.MechReturnMs = 55f;
            pistol.LockBackOnEmpty = true;
            pistol.PumpOnReload = false;
            pistol.ShootPitch = 0.94f;
            pistol.ShootVolume = 1f;
            pistol.ShootPitchJitter = 0f;
            pistol.ShellColor = new Color(0.85f, 0.64f, 0.25f, 1f);
            pistol.ShootSound = "pistol_shoot.wav";
            pistol.ReloadSound = "pistol_reload.wav";
            pistol.EmptySound = "clip_empty.wav";
            list.Add(pistol);

            WeaponDef shotgun = new WeaponDef();
            shotgun.Id = "shotgun";
            shotgun.Name = "SHOTGUN";
            shotgun.Sprite = "shotgun";
            shotgun.MagazineSize = 4;
            shotgun.ReserveAmmo = 16;
            shotgun.FireRate = 0.55f;
            shotgun.Damage = 0.75f;
            shotgun.ReloadTime = 1.3f;
            shotgun.Pellets = 5;
            shotgun.SpreadDegrees = 10f;
            shotgun.Knockback = 32f;
            shotgun.StunBonus = 8f;
            shotgun.Range = 520f;
            shotgun.FalloffStartPx = 180f;
            shotgun.FalloffEndPx = 420f;
            shotgun.MinDamageMultiplier = 0.38f;
            shotgun.Automatic = false;
            shotgun.MuzzleOffsetPx = 14f;
            shotgun.MuzzleLightRadius = 210f;
            shotgun.VisualScale = 1.05f;
            shotgun.DisplayWidthWorldPx = 24f;
            shotgun.PivotPx = new Vector2(11f, 5f);
            shotgun.MuzzlePx = new Vector2(36f, 3f);
            shotgun.ContentRectPx = new Rect(0f, 1f, 36f, 9f);
            shotgun.BodySprite = "shotgun_body";
            shotgun.PartSprite = "shotgun_pump";
            shotgun.Mechanism = "pump";
            shotgun.MechTravelPx = 4f;
            shotgun.MechDelayMs = 110f;
            shotgun.MechBackMs = 55f;
            shotgun.MechHoldMs = 25f;
            shotgun.MechReturnMs = 90f;
            shotgun.LockBackOnEmpty = false;
            shotgun.PumpOnReload = true;
            shotgun.ShootPitch = 0.92f;
            shotgun.ShootVolume = 1f;
            shotgun.ShootPitchJitter = 0f;
            shotgun.ShellColor = new Color(0.56f, 0.18f, 0.18f, 1f);
            shotgun.ShootSound = "shotgun_shoot.wav";
            shotgun.ReloadSound = "shotgun_reload_close.wav";
            shotgun.ReloadStartSound = "shotgun_reload_open.wav";
            shotgun.ReloadInsertSound = "shotgun_reload_insert.wav";
            shotgun.EmptySound = "clip_empty.wav";
            list.Add(shotgun);

            WeaponDef rifle = new WeaponDef();
            rifle.Id = "rifle";
            rifle.Name = "RIFLE";
            rifle.Sprite = "rifle";
            rifle.MagazineSize = 24;
            rifle.ReserveAmmo = 72;
            rifle.FireRate = 0.11f;
            rifle.Damage = 0.9f;
            rifle.ReloadTime = 1.2f;
            rifle.Pellets = 1;
            rifle.SpreadDegrees = 0f;
            rifle.Knockback = 16f;
            rifle.StunBonus = 6f;
            rifle.Range = 780f;
            rifle.FalloffStartPx = 560f;
            rifle.FalloffEndPx = 780f;
            rifle.MinDamageMultiplier = 0.80f;
            rifle.Automatic = true;
            rifle.MuzzleOffsetPx = 15f;
            rifle.MuzzleLightRadius = 165f;
            rifle.VisualScale = 1.05f;
            rifle.DisplayWidthWorldPx = 26.5f;
            rifle.PivotPx = new Vector2(13f, 5f);
            rifle.MuzzlePx = new Vector2(40f, 6f);
            rifle.ContentRectPx = new Rect(0f, 3f, 40f, 11f);
            rifle.BodySprite = "rifle_body";
            rifle.PartSprite = "rifle_bolt";
            rifle.Mechanism = "bolt";
            rifle.MechTravelPx = 3f;
            rifle.MechDelayMs = 0f;
            rifle.MechBackMs = 25f;
            rifle.MechHoldMs = 0f;
            rifle.MechReturnMs = 40f;
            rifle.LockBackOnEmpty = false;
            rifle.PumpOnReload = false;
            rifle.ShootPitch = 1.22f;
            rifle.ShootVolume = 1f;
            rifle.ShootPitchJitter = 0.03f;
            rifle.ShellColor = new Color(0.85f, 0.64f, 0.25f, 1f);
            rifle.ShootSound = "pistol_shoot.wav";
            rifle.ReloadSound = "pistol_reload.wav";
            rifle.EmptySound = "clip_empty.wav";
            list.Add(rifle);

            return list;
        }

        private static float Clamp(float value, float min, float max)
        {
            if (float.IsNaN(value) || float.IsInfinity(value)) return min;
            return Mathf.Clamp(value, min, max);
        }
    }

    internal sealed class AudioConfig
    {
        internal bool Enabled = true;
        internal float MasterVolume = 0.9f;
        internal float ShotVolume = 0.85f;
        internal float ReloadVolume = 0.7f;
        internal float EmptyVolume = 0.55f;
        internal float HealVolume = 0.7f;
        internal bool FallbackToVanilla = true;

        internal void Apply(Dictionary<string, object> s)
        {
            if (s == null) return;
            Enabled = JsonRead.Bool(s, "enabled", Enabled);
            MasterVolume = JsonRead.Float(s, "masterVolume", MasterVolume);
            ShotVolume = JsonRead.Float(s, "shotVolume", ShotVolume);
            ReloadVolume = JsonRead.Float(s, "reloadVolume", ReloadVolume);
            EmptyVolume = JsonRead.Float(s, "emptyVolume", EmptyVolume);
            HealVolume = JsonRead.Float(s, "healVolume", HealVolume);
            FallbackToVanilla = JsonRead.Bool(s, "fallbackToVanilla", FallbackToVanilla);
        }

        internal void Validate()
        {
            MasterVolume = Clamp01(MasterVolume);
            ShotVolume = Clamp01(ShotVolume);
            ReloadVolume = Clamp01(ReloadVolume);
            EmptyVolume = Clamp01(EmptyVolume);
            HealVolume = Clamp01(HealVolume);
        }

        internal string Describe()
        {
            return string.Format(CultureInfo.InvariantCulture,
                "audio[on={0} master={1:0.00} shot={2:0.00} reload={3:0.00} empty={4:0.00} heal={5:0.00} vanillaFallback={6}]",
                Enabled ? "on" : "off", MasterVolume, ShotVolume, ReloadVolume, EmptyVolume, HealVolume,
                FallbackToVanilla ? "on" : "off");
        }

        private static float Clamp01(float value)
        {
            if (float.IsNaN(value) || float.IsInfinity(value)) return 0f;
            return Mathf.Clamp(value, 0f, 1f);
        }
    }

    internal sealed class HealthConfig
    {
        internal bool Enabled = true;
        internal float MaxHealth = 100f;
        internal int HealthSegments = 3;
        internal int InitialMedkits = 2;
        internal float InvulnerableSeconds = 1.25f;
        // release: ExplosiveSpear fuse (decompiled ExplosiveSpear.Update: explodeAt = Random.Range(60, 100),
        // +1 igniteCounter per tick while stuck and +2 while free) means the delayed main blast can land
        // up to 99 ticks (~2.48s) after the stab spike. Keep the whole fuse inside one window so a single
        // explosive spear can never burn a second pip; non-spear hits still use InvulnerableSeconds.
        internal float ExplosiveSpearInvulnSeconds = 3.0f;
        internal float InterruptPush = 6.5f;
        internal float InterruptPushUp = 2.2f;
        internal float InterruptSoundVolume = 0.6f;
        internal float ViolenceWindowSeconds = 1f;
        // release: a buffered lethal bite must break the grabber's hold, otherwise the lizard
        // keeps its grasp and drags the player into its den (a death with no fresh Violence).
        internal int GrabberStunTicks = 40;
        internal bool ReleaseGraspsOnBuffer = true;
        internal bool HeldGrabBypassWindow = true;
        // release: abyss rescue before Creature.Update's out-of-room death line. The player must
        // have more than PitRescueMinPips segments left; then one pip is spent, both chunks are
        // moved back to the last safe ground point and the invulnerability window is refreshed.
        internal bool PitRescueEnabled = true;
        internal float PitRescueInvulnerableSeconds = 1.25f;
        internal float PitRescueEdgeInsetPx = 14f;
        internal float PitRescueTriggerMarginPx = 120f;
        internal int PitRescueMinPips = 2;
        // release: tiered in-room safe point. Tier 1 = solid ground (inset above), tier 2 = stable
        // ClimbingOnBeam pose anchored to the pole/beam tile centre, tier 3 = room-entry
        // shortcut coordinate recorded on the first valid room frame. A beam target replaces a
        // ground target only when no ground exists yet or the ground is farther than
        // PitRescueBeamGroundMaxDistancePx (long hanging rooms).
        internal bool PitRescueBeamEnabled = true;
        internal bool PitRescueEntryFallbackEnabled = true;
        internal float PitRescueBeamGroundMaxDistancePx = 300f;
        // release: vanilla Player.TerrainImpact kills at speed > 60 (80 for Gourmand). When the
        // player still has at least two pips, spend one pip, stun 28 ticks and refresh the
        // existing InvulnerableSeconds (1.25s) window instead of entering vanilla Die().
        internal bool FallImpactEnabled = true;
        internal int FallImpactStunTicks = 28;
        // release: default all-death interception in On.Player.Die. Any lethal call that is not
        // on the explicit blacklist (last pip, rain, story rooms, abyss without a return point)
        // spends one pip instead of dying.
        internal bool UniversalLethalBufferEnabled = true;
        internal int UniversalLethalBufferStunTicks = 40;
        internal float UniversalLethalBufferStunRadiusPx = 80f;
        // release: Vulture / Miros Vulture escape. Miros Vulture bites refresh the player's stun
        // every few ticks, and the vanilla Vulture.Stun override drops the grasp silently. A
        // buffered vulture escape always uses at least this many stun ticks (1.5s at 40 Hz,
        // covering the 1.25s invulnerability window) and this stronger outward separation.
        internal int VultureBufferStunTicks = 60;
        internal float VultureBufferPush = 11f;
        internal float VultureBufferPushUp = 3.5f;
        // release: release a hostile live grasp before the creature can carry the player into a
        // shortcut/den (or after the same creature has held the player for this long).
        internal bool AntiDenDragEnabled = true;
        internal float AntiDenDragHoldSeconds = 0.8f;
        internal int AntiDenDragStunTicks = 45;

        internal float LethalHitCost
        {
            get
            {
                int segments = Mathf.Max(1, HealthSegments);
                return MaxHealth / segments;
            }
        }

        internal void Apply(Dictionary<string, object> s)
        {
            if (s == null) return;
            Enabled = JsonRead.Bool(s, "enabled", Enabled);
            MaxHealth = JsonRead.Float(s, "maxHealth", MaxHealth);
            HealthSegments = Mathf.RoundToInt(JsonRead.Float(s, "healthSegments", HealthSegments));
            InitialMedkits = Mathf.RoundToInt(JsonRead.Float(s, "initialMedkits", InitialMedkits));
            InvulnerableSeconds = JsonRead.Float(s, "invulnerableSeconds", InvulnerableSeconds);
            ExplosiveSpearInvulnSeconds = JsonRead.Float(s, "explosiveSpearInvulnSeconds", ExplosiveSpearInvulnSeconds);
            InterruptPush = JsonRead.Float(s, "interruptPush", InterruptPush);
            InterruptPushUp = JsonRead.Float(s, "interruptPushUp", InterruptPushUp);
            InterruptSoundVolume = JsonRead.Float(s, "interruptSoundVolume", InterruptSoundVolume);
            ViolenceWindowSeconds = JsonRead.Float(s, "violenceWindowSeconds", ViolenceWindowSeconds);
            GrabberStunTicks = Mathf.RoundToInt(JsonRead.Float(s, "grabberStunTicks", GrabberStunTicks));
            ReleaseGraspsOnBuffer = JsonRead.Bool(s, "releaseGraspsOnBuffer", ReleaseGraspsOnBuffer);
            HeldGrabBypassWindow = JsonRead.Bool(s, "heldGrabBypassWindow", HeldGrabBypassWindow);
            PitRescueEnabled = JsonRead.Bool(s, "pitRescueEnabled", PitRescueEnabled);
            PitRescueInvulnerableSeconds = JsonRead.Float(s, "pitRescueInvulnerableSeconds", PitRescueInvulnerableSeconds);
            PitRescueEdgeInsetPx = JsonRead.Float(s, "pitRescueEdgeInsetPx", PitRescueEdgeInsetPx);
            PitRescueTriggerMarginPx = JsonRead.Float(s, "pitRescueTriggerMarginPx", PitRescueTriggerMarginPx);
            PitRescueMinPips = Mathf.RoundToInt(JsonRead.Float(s, "pitRescueMinPips", PitRescueMinPips));
            PitRescueBeamEnabled = JsonRead.Bool(s, "pitRescueBeamEnabled", PitRescueBeamEnabled);
            PitRescueEntryFallbackEnabled = JsonRead.Bool(s, "pitRescueEntryFallbackEnabled", PitRescueEntryFallbackEnabled);
            PitRescueBeamGroundMaxDistancePx = JsonRead.Float(s, "pitRescueBeamGroundMaxDistancePx", PitRescueBeamGroundMaxDistancePx);
            FallImpactEnabled = JsonRead.Bool(s, "fallImpactEnabled", FallImpactEnabled);
            FallImpactStunTicks = Mathf.RoundToInt(JsonRead.Float(s, "fallImpactStunTicks", FallImpactStunTicks));
            UniversalLethalBufferEnabled = JsonRead.Bool(s, "universalLethalBufferEnabled", UniversalLethalBufferEnabled);
            UniversalLethalBufferStunTicks = Mathf.RoundToInt(JsonRead.Float(s, "universalLethalBufferStunTicks", UniversalLethalBufferStunTicks));
            UniversalLethalBufferStunRadiusPx = JsonRead.Float(s, "universalLethalBufferStunRadiusPx", UniversalLethalBufferStunRadiusPx);
            VultureBufferStunTicks = Mathf.RoundToInt(JsonRead.Float(s, "vultureBufferStunTicks", VultureBufferStunTicks));
            VultureBufferPush = JsonRead.Float(s, "vultureBufferPush", VultureBufferPush);
            VultureBufferPushUp = JsonRead.Float(s, "vultureBufferPushUp", VultureBufferPushUp);
            AntiDenDragEnabled = JsonRead.Bool(s, "antiDenDragEnabled", AntiDenDragEnabled);
            AntiDenDragHoldSeconds = JsonRead.Float(s, "antiDenDragHoldSeconds", AntiDenDragHoldSeconds);
            AntiDenDragStunTicks = Mathf.RoundToInt(JsonRead.Float(s, "antiDenDragStunTicks", AntiDenDragStunTicks));
        }

        internal void Validate()
        {
            MaxHealth = Clamp(MaxHealth, 10f, 1000f);
            HealthSegments = Mathf.Clamp(HealthSegments, 1, 12);
            InitialMedkits = Mathf.Clamp(InitialMedkits, 0, 99);
            InvulnerableSeconds = Clamp(InvulnerableSeconds, 0f, 10f);
            ExplosiveSpearInvulnSeconds = Clamp(ExplosiveSpearInvulnSeconds, 0f, 10f);
            InterruptPush = Clamp(InterruptPush, 0f, 40f);
            InterruptPushUp = Clamp(InterruptPushUp, 0f, 20f);
            InterruptSoundVolume = Clamp(InterruptSoundVolume, 0f, 1f);
            ViolenceWindowSeconds = Clamp(ViolenceWindowSeconds, 0f, 5f);
            GrabberStunTicks = Mathf.Clamp(GrabberStunTicks, 0, 200);
            PitRescueInvulnerableSeconds = Clamp(PitRescueInvulnerableSeconds, 0f, 10f);
            PitRescueEdgeInsetPx = Clamp(PitRescueEdgeInsetPx, 0f, 200f);
            PitRescueTriggerMarginPx = Clamp(PitRescueTriggerMarginPx, 5f, 400f);
            PitRescueMinPips = Mathf.Clamp(PitRescueMinPips, 1, 12);
            PitRescueBeamGroundMaxDistancePx = Clamp(PitRescueBeamGroundMaxDistancePx, 0f, 2000f);
            FallImpactStunTicks = Mathf.Clamp(FallImpactStunTicks, 0, 200);
            UniversalLethalBufferStunTicks = Mathf.Clamp(UniversalLethalBufferStunTicks, 0, 400);
            UniversalLethalBufferStunRadiusPx = Clamp(UniversalLethalBufferStunRadiusPx, 0f, 600f);
            VultureBufferStunTicks = Mathf.Clamp(VultureBufferStunTicks, 0, 200);
            VultureBufferPush = Clamp(VultureBufferPush, 0f, 40f);
            VultureBufferPushUp = Clamp(VultureBufferPushUp, 0f, 20f);
            AntiDenDragHoldSeconds = Clamp(AntiDenDragHoldSeconds, 0.05f, 10f);
            AntiDenDragStunTicks = Mathf.Clamp(AntiDenDragStunTicks, 0, 400);
        }

        internal string Describe()
        {
            return string.Format(CultureInfo.InvariantCulture,
                "health[on={0} max={1:0.0} segments={2} cost={3:0.0} medkits={4} invuln={5:0.00}s explosiveSpearInvuln={28:0.00}s push={6:0.0}+{7:0.0} window={8:0.00}s grabStun={9}t releaseGrasps={10} heldBypass={11} pitRescue={12} minPips={13} margin={14:0}px inset={15:0}px invuln={16:0.00}s beam={17} entry={18} beamGroundMax={19:0}px fallImpact={20} fallStun={21}t universal={22} universalStun={23}t universalRadius={24:0}px antiDen={25} antiDenHold={26:0.00}s antiDenStun={27}t vultureStun={29}t vulturePush={30:0.0}+{31:0.0}]",
                Enabled ? "on" : "off", MaxHealth, HealthSegments, LethalHitCost, InitialMedkits,
                InvulnerableSeconds, InterruptPush, InterruptPushUp, ViolenceWindowSeconds,
                GrabberStunTicks, ReleaseGraspsOnBuffer ? "on" : "off", HeldGrabBypassWindow ? "on" : "off",
                PitRescueEnabled ? "on" : "off", PitRescueMinPips, PitRescueTriggerMarginPx,
                PitRescueEdgeInsetPx, PitRescueInvulnerableSeconds,
                PitRescueBeamEnabled ? "on" : "off", PitRescueEntryFallbackEnabled ? "on" : "off",
                PitRescueBeamGroundMaxDistancePx, FallImpactEnabled ? "on" : "off", FallImpactStunTicks,
                UniversalLethalBufferEnabled ? "on" : "off", UniversalLethalBufferStunTicks,
                UniversalLethalBufferStunRadiusPx, AntiDenDragEnabled ? "on" : "off",
                AntiDenDragHoldSeconds, AntiDenDragStunTicks, ExplosiveSpearInvulnSeconds,
                VultureBufferStunTicks, VultureBufferPush, VultureBufferPushUp);
        }

        private static float Clamp(float value, float min, float max)
        {
            if (float.IsNaN(value) || float.IsInfinity(value)) return min;
            return Mathf.Clamp(value, min, max);
        }
    }

    /// <summary>
    /// release: idle-key quick melee. A zero-ammo short-range cone that also cuts plant tentacles
    /// and breaks the player out of the listed hazard holds. All values are data-driven.
    /// </summary>
    internal sealed class MeleeConfig
    {
        internal bool Enabled = true;
        internal float CooldownSeconds = 0.38f;
        internal float RadiusPx = 56f;
        internal float ArcHalfAngleDegrees = 55f;
        internal float Damage = 0.55f;
        internal float Knockback = 11.5f;
        internal int StunTicks = 24;
        internal int PlantStunTicks = 30;
        internal int FxFrames = 4;
        internal float FxDurationSeconds = 0.14f;
        internal Color FxColor = new Color(1f, 0.95f, 0.78f, 0.95f);
        internal Color FxOutlineColor = new Color(0f, 0f, 0f, 0.8f);
        internal float FxOutlineThicknessPx = 1f;
        internal float FxSpriteSizePx = 3f;
        internal float SwingSoundVolume = 0.5f;
        internal float HitSoundVolume = 0.6f;
        internal float LogIntervalSeconds = 0.25f;

        internal void Apply(Dictionary<string, object> s)
        {
            if (s == null) return;
            Enabled = JsonRead.Bool(s, "enabled", Enabled);
            CooldownSeconds = JsonRead.Float(s, "cooldownSeconds", CooldownSeconds);
            RadiusPx = JsonRead.Float(s, "radiusPx", RadiusPx);
            ArcHalfAngleDegrees = JsonRead.Float(s, "arcHalfAngleDegrees", ArcHalfAngleDegrees);
            Damage = JsonRead.Float(s, "damage", Damage);
            Knockback = JsonRead.Float(s, "knockback", Knockback);
            StunTicks = Mathf.RoundToInt(JsonRead.Float(s, "stunTicks", StunTicks));
            PlantStunTicks = Mathf.RoundToInt(JsonRead.Float(s, "plantStunTicks", PlantStunTicks));
            FxFrames = Mathf.RoundToInt(JsonRead.Float(s, "fxFrames", FxFrames));
            FxDurationSeconds = JsonRead.Float(s, "fxDurationSeconds", FxDurationSeconds);
            FxColor = JsonRead.ColorValue(s, "fxColor", FxColor);
            FxOutlineColor = JsonRead.ColorValue(s, "fxOutlineColor", FxOutlineColor);
            FxOutlineThicknessPx = JsonRead.Float(s, "fxOutlineThicknessPx", FxOutlineThicknessPx);
            FxSpriteSizePx = JsonRead.Float(s, "fxSpriteSizePx", FxSpriteSizePx);
            SwingSoundVolume = JsonRead.Float(s, "swingSoundVolume", SwingSoundVolume);
            HitSoundVolume = JsonRead.Float(s, "hitSoundVolume", HitSoundVolume);
            LogIntervalSeconds = JsonRead.Float(s, "logIntervalSeconds", LogIntervalSeconds);
        }

        internal void Validate()
        {
            CooldownSeconds = Clamp(CooldownSeconds, 0.05f, 3f);
            RadiusPx = Clamp(RadiusPx, 8f, 240f);
            ArcHalfAngleDegrees = Clamp(ArcHalfAngleDegrees, 5f, 179f);
            Damage = Clamp(Damage, 0f, 100f);
            Knockback = Clamp(Knockback, 0f, 200f);
            StunTicks = Mathf.Clamp(StunTicks, 0, 400);
            PlantStunTicks = Mathf.Clamp(PlantStunTicks, 0, 400);
            FxFrames = Mathf.Clamp(FxFrames, 3, 8);
            FxDurationSeconds = Clamp(FxDurationSeconds, 0.03f, 1f);
            FxOutlineThicknessPx = Clamp(FxOutlineThicknessPx, 0f, 4f);
            FxSpriteSizePx = Clamp(FxSpriteSizePx, 1f, 12f);
            SwingSoundVolume = Clamp(SwingSoundVolume, 0f, 1f);
            HitSoundVolume = Clamp(HitSoundVolume, 0f, 1f);
            LogIntervalSeconds = Clamp(LogIntervalSeconds, 0f, 5f);
        }

        internal string Describe()
        {
            return string.Format(CultureInfo.InvariantCulture,
                "melee[on={0} cd={1:0.00}s radius={2:0.0}px arc=+/-{3:0.0}deg dmg={4:0.00} knockback={5:0.0} stun={6}t plantStun={7}t fx={8}f/{9:0.00}s]",
                Enabled ? "on" : "off", CooldownSeconds, RadiusPx, ArcHalfAngleDegrees, Damage,
                Knockback, StunTicks, PlantStunTicks, FxFrames, FxDurationSeconds);
        }

        private static float Clamp(float value, float min, float max)
        {
            if (float.IsNaN(value) || float.IsInfinity(value)) return min;
            return Mathf.Clamp(value, min, max);
        }
    }

    /// <summary>
    /// release: vanilla armor/body-part reactions for bullets. Values mirror the decompiled
    /// conditions in §22.1 (Lizard.HitHeadShield, Vulture.DropMask, CentipedeState.shells).
    /// </summary>
    internal sealed class ArmorConfig
    {
        internal bool Enabled = true;
        internal float LizardHeadDamageMultiplier = 0.25f;
        internal float LizardHeadStunMultiplier = 0.30f;
        internal int LizardHeadShotgunCloseStunTicks = 8;
        internal Color LizardRicochetColor = new Color(1f, 0.82f, 0.45f, 1f);
        internal Color LizardRicochetFlashColor = new Color(1f, 0.92f, 0.66f, 1f);
        internal int LizardRicochetParticles = 10;
        internal float VultureMaskDropThreshold = 1.8f;
        internal bool VultureMaskCloseShotgunDrop = true;
        internal Color VultureMaskRicochetColor = new Color(1f, 0.82f, 0.45f, 1f);
        internal Color VultureMaskRicochetFlashColor = new Color(1f, 0.92f, 0.66f, 1f);
        internal int VultureMaskRicochetParticles = 12;
        internal float CentipedeShellDurability = 1.2f;
        internal float CentipedeShellDamageMultiplier = 0.45f;
        internal Color CentipedeShellBreakColor = new Color(0.88f, 0.95f, 1f, 1f);
        internal Color CentipedeShellBreakFlashColor = new Color(1f, 1f, 1f, 1f);
        internal int CentipedeShellBreakParticles = 12;
        internal float LogIntervalSeconds = 0.12f;

        internal void Apply(Dictionary<string, object> s)
        {
            if (s == null) return;
            Enabled = JsonRead.Bool(s, "enabled", Enabled);
            LizardHeadDamageMultiplier = JsonRead.Float(s, "lizardHeadDamageMultiplier", LizardHeadDamageMultiplier);
            LizardHeadStunMultiplier = JsonRead.Float(s, "lizardHeadStunMultiplier", LizardHeadStunMultiplier);
            LizardHeadShotgunCloseStunTicks = Mathf.RoundToInt(JsonRead.Float(s, "lizardHeadShotgunCloseStunTicks", LizardHeadShotgunCloseStunTicks));
            LizardRicochetColor = JsonRead.ColorValue(s, "lizardRicochetColor", LizardRicochetColor);
            LizardRicochetFlashColor = JsonRead.ColorValue(s, "lizardRicochetFlashColor", LizardRicochetFlashColor);
            LizardRicochetParticles = Mathf.RoundToInt(JsonRead.Float(s, "lizardRicochetParticles", LizardRicochetParticles));
            VultureMaskDropThreshold = JsonRead.Float(s, "vultureMaskDropThreshold", VultureMaskDropThreshold);
            VultureMaskCloseShotgunDrop = JsonRead.Bool(s, "vultureMaskCloseShotgunDrop", VultureMaskCloseShotgunDrop);
            VultureMaskRicochetColor = JsonRead.ColorValue(s, "vultureMaskRicochetColor", VultureMaskRicochetColor);
            VultureMaskRicochetFlashColor = JsonRead.ColorValue(s, "vultureMaskRicochetFlashColor", VultureMaskRicochetFlashColor);
            VultureMaskRicochetParticles = Mathf.RoundToInt(JsonRead.Float(s, "vultureMaskRicochetParticles", VultureMaskRicochetParticles));
            CentipedeShellDurability = JsonRead.Float(s, "centipedeShellDurability", CentipedeShellDurability);
            CentipedeShellDamageMultiplier = JsonRead.Float(s, "centipedeShellDamageMultiplier", CentipedeShellDamageMultiplier);
            CentipedeShellBreakColor = JsonRead.ColorValue(s, "centipedeShellBreakColor", CentipedeShellBreakColor);
            CentipedeShellBreakFlashColor = JsonRead.ColorValue(s, "centipedeShellBreakFlashColor", CentipedeShellBreakFlashColor);
            CentipedeShellBreakParticles = Mathf.RoundToInt(JsonRead.Float(s, "centipedeShellBreakParticles", CentipedeShellBreakParticles));
            LogIntervalSeconds = JsonRead.Float(s, "logIntervalSeconds", LogIntervalSeconds);
        }

        internal void Validate()
        {
            LizardHeadDamageMultiplier = Clamp(LizardHeadDamageMultiplier, 0f, 1f);
            LizardHeadStunMultiplier = Clamp(LizardHeadStunMultiplier, 0f, 1f);
            LizardHeadShotgunCloseStunTicks = Mathf.Clamp(LizardHeadShotgunCloseStunTicks, 0, 200);
            LizardRicochetParticles = Mathf.Clamp(LizardRicochetParticles, 0, 64);
            VultureMaskDropThreshold = Clamp(VultureMaskDropThreshold, 0.05f, 100f);
            VultureMaskRicochetParticles = Mathf.Clamp(VultureMaskRicochetParticles, 0, 64);
            CentipedeShellDurability = Clamp(CentipedeShellDurability, 0.01f, 100f);
            CentipedeShellDamageMultiplier = Clamp(CentipedeShellDamageMultiplier, 0f, 1f);
            CentipedeShellBreakParticles = Mathf.Clamp(CentipedeShellBreakParticles, 0, 64);
            LogIntervalSeconds = Clamp(LogIntervalSeconds, 0f, 5f);
        }

        internal string Describe()
        {
            return string.Format(CultureInfo.InvariantCulture,
                "armor[on={0} lizardHead={1:0.00}x/stun{2:0.00}x closeShotgunStun={3}t vultureMaskDrop={4:0.0}dmg closeShotgun={5} centipedeShell={6:0.0}dmg/{7:0.00}x]",
                Enabled ? "on" : "off", LizardHeadDamageMultiplier, LizardHeadStunMultiplier,
                LizardHeadShotgunCloseStunTicks, VultureMaskDropThreshold,
                VultureMaskCloseShotgunDrop ? "on" : "off", CentipedeShellDurability,
                CentipedeShellDamageMultiplier);
        }

        private static float Clamp(float value, float min, float max)
        {
            if (float.IsNaN(value) || float.IsInfinity(value)) return min;
            return Mathf.Clamp(value, min, max);
        }
    }

    internal sealed class HudConfig
    {
        internal bool Enabled = true;
        // release: bottom-left safe anchor sits above the vanilla food/karma pips (y ~ 25..80).
        internal float MarginX = 30f;
        internal float MarginY = 100f;
        internal float PanelWidth = 250f;
        internal float PanelHeight = 110f;
        // Kept for backward compatibility with release configs; only used as a fallback when
        // fontSize is not present in the file (FLabel is no longer used for text).
        internal float LabelScale = 0.55f;
        internal float InventoryMargin = 18f;
        internal float FontSize = 15f;
        internal float TitleFontSize = 16f;
        internal float WheelFontSize = 19f;
        internal float HintFontSize = 12f;
        internal float InventoryFontSize = 14f;
        internal float TextShadowPx = 1f;
        internal float ToastSeconds = 1.6f;
        // release: vertical clearance from the panel top edge to the toast center. 58px keeps
        // WEAPON/RELOADED prompts clear of the border and the first (weapon title) row.
        internal float ToastOffsetY = 58f;
        // release: out-of-combat soft fade for the bottom-left HUD. When the player is at full
        // health, not reloading and not low on ammo, and no fire/reload/switch/health/pickup
        // event happened for ActiveHoldSeconds, the HUD eases to IdleAlpha over 0.6s; any of
        // those events (or holding the map key, last pip, empty magazine) eases it back to 1.0
        // in 0.12s. BackdropAlpha is the radial soft-glow opacity that keeps white glyphs
        // readable over bright backgrounds. Wheel, inventory and toast never fade.
        internal bool AutoFadeEnabled = true;
        internal float IdleAlpha = 0.45f;
        internal float ActiveHoldSeconds = 4.0f;
        internal float BackdropAlpha = 0.42f;
        // release: visual-only "ignore corpses" filter for the vanilla ThreatPulser (the 5-dot
        // threat-music circle). When true and the player's room has no live dangerous creature,
        // only the pulser's displayed alpha fades out (~0.6s) and snaps back once a live threat is
        // present. ThreatDetermination, the threat audio and every AI tracker stay untouched.
        internal bool ThreatPulseIgnoreDeadOnly = true;
        // release: UI language. "auto" follows the game language, "en" forces English, "zh"
        // forces Simplified Chinese. Anything else normalizes back to "auto".
        internal string Language = ModText.ModeAuto;
        internal Color BackgroundColor = new Color(0f, 0f, 0f, 0.6f);
        internal Color BorderColor = new Color(1f, 1f, 1f, 0.2f);
        internal Color TextColor = new Color(0.95f, 0.95f, 0.91f, 1f);
        internal Color AccentColor = new Color(1f, 0.85f, 0.42f, 1f);
        internal Color HealthColor = new Color(0.48f, 0.89f, 0.54f, 1f);
        internal Color HealthLowColor = new Color(0.91f, 0.35f, 0.31f, 1f);
        internal Color WarningColor = new Color(1f, 0.61f, 0.35f, 1f);
        internal Color MeterBackColor = new Color(1f, 1f, 1f, 0.16f);
        internal Color InventoryBackgroundColor = new Color(0f, 0f, 0f, 0.75f);
        internal Color WheelBackdropColor = new Color(0f, 0f, 0f, 0.55f);
        internal Color WheelChipColor = new Color(0.10f, 0.10f, 0.10f, 0.8f);
        internal Color WheelHighlightColor = new Color(1f, 0.85f, 0.42f, 0.85f);
        internal Color WheelHighlightTextColor = new Color(0.10f, 0.07f, 0.02f, 1f);

        internal void Apply(Dictionary<string, object> s)
        {
            if (s == null) return;
            Enabled = JsonRead.Bool(s, "enabled", Enabled);
            MarginX = JsonRead.Float(s, "marginX", MarginX);
            MarginY = JsonRead.Float(s, "marginY", MarginY);
            PanelWidth = JsonRead.Float(s, "panelWidth", PanelWidth);
            PanelHeight = JsonRead.Float(s, "panelHeight", PanelHeight);
            LabelScale = JsonRead.Float(s, "labelScale", LabelScale);
            InventoryMargin = JsonRead.Float(s, "inventoryMargin", InventoryMargin);
            FontSize = JsonRead.Float(s, "fontSize", FontSize);
            TitleFontSize = JsonRead.Float(s, "titleFontSize", TitleFontSize);
            WheelFontSize = JsonRead.Float(s, "wheelFontSize", WheelFontSize);
            HintFontSize = JsonRead.Float(s, "hintFontSize", HintFontSize);
            InventoryFontSize = JsonRead.Float(s, "inventoryFontSize", InventoryFontSize);
            TextShadowPx = JsonRead.Float(s, "textShadowPx", TextShadowPx);
            ToastSeconds = JsonRead.Float(s, "toastSeconds", ToastSeconds);
            ToastOffsetY = JsonRead.Float(s, "toastOffsetY", ToastOffsetY);
            AutoFadeEnabled = JsonRead.Bool(s, "autoFadeEnabled", AutoFadeEnabled);
            IdleAlpha = JsonRead.Float(s, "idleAlpha", IdleAlpha);
            ActiveHoldSeconds = JsonRead.Float(s, "activeHoldSeconds", ActiveHoldSeconds);
            BackdropAlpha = JsonRead.Float(s, "backdropAlpha", BackdropAlpha);
            ThreatPulseIgnoreDeadOnly = JsonRead.Bool(s, "threatPulseIgnoreDeadOnly", ThreatPulseIgnoreDeadOnly);
            Language = ModText.NormalizeLanguage(JsonRead.Text(s, "language", Language));
            BackgroundColor = JsonRead.ColorValue(s, "backgroundColor", BackgroundColor);
            BorderColor = JsonRead.ColorValue(s, "borderColor", BorderColor);
            TextColor = JsonRead.ColorValue(s, "textColor", TextColor);
            AccentColor = JsonRead.ColorValue(s, "accentColor", AccentColor);
            HealthColor = JsonRead.ColorValue(s, "healthColor", HealthColor);
            HealthLowColor = JsonRead.ColorValue(s, "healthLowColor", HealthLowColor);
            WarningColor = JsonRead.ColorValue(s, "warningColor", WarningColor);
            MeterBackColor = JsonRead.ColorValue(s, "meterBackColor", MeterBackColor);
            InventoryBackgroundColor = JsonRead.ColorValue(s, "inventoryBackgroundColor", InventoryBackgroundColor);
            WheelBackdropColor = JsonRead.ColorValue(s, "wheelBackdropColor", WheelBackdropColor);
            WheelChipColor = JsonRead.ColorValue(s, "wheelChipColor", WheelChipColor);
            WheelHighlightColor = JsonRead.ColorValue(s, "wheelHighlightColor", WheelHighlightColor);
            WheelHighlightTextColor = JsonRead.ColorValue(s, "wheelHighlightTextColor", WheelHighlightTextColor);
        }

        internal void Validate()
        {
            MarginX = Clamp(MarginX, 0f, 300f);
            MarginY = Clamp(MarginY, 0f, 300f);
            PanelWidth = Clamp(PanelWidth, 160f, 600f);
            PanelHeight = Clamp(PanelHeight, 60f, 400f);
            LabelScale = Clamp(LabelScale, 0.25f, 1.5f);
            InventoryMargin = Clamp(InventoryMargin, 0f, 300f);
            FontSize = Clamp(FontSize, 10f, 32f);
            TitleFontSize = Clamp(TitleFontSize, 10f, 36f);
            WheelFontSize = Clamp(WheelFontSize, 14f, 40f);
            HintFontSize = Clamp(HintFontSize, 9f, 28f);
            InventoryFontSize = Clamp(InventoryFontSize, 10f, 28f);
            TextShadowPx = Clamp(TextShadowPx, 0f, 4f);
            ToastSeconds = Clamp(ToastSeconds, 0.2f, 10f);
            ToastOffsetY = Clamp(ToastOffsetY, 0f, 200f);
            IdleAlpha = Clamp(IdleAlpha, 0.15f, 1.0f);
            ActiveHoldSeconds = Clamp(ActiveHoldSeconds, 0.1f, 60f);
            BackdropAlpha = Clamp(BackdropAlpha, 0f, 1f);
            Language = ModText.NormalizeLanguage(Language);
        }

        internal string Describe()
        {
            return string.Format(CultureInfo.InvariantCulture,
                "hud[on={0} panel={1:0}x{2:0} margin={3:0},{4:0} text=OnGUI sizes={5:0}/{6:0}/{7:0}/{8:0}/{9:0} shadow={10:0.0}px invMargin={11:0} toast={12:0.0}s toastY={13:0} autoFade={14} idleAlpha={15:0.00} hold={16:0.0}s backdrop={17:0.00} threatPulseDeadOnly={18} language={19}]",
                Enabled ? "on" : "off", PanelWidth, PanelHeight, MarginX, MarginY,
                FontSize, TitleFontSize, WheelFontSize, HintFontSize, InventoryFontSize,
                TextShadowPx, InventoryMargin, ToastSeconds, ToastOffsetY,
                AutoFadeEnabled ? "on" : "off", IdleAlpha, ActiveHoldSeconds, BackdropAlpha,
                ThreatPulseIgnoreDeadOnly ? "on" : "off", Language);
        }

        private static float Clamp(float value, float min, float max)
        {
            if (float.IsNaN(value) || float.IsInfinity(value)) return min;
            return Mathf.Clamp(value, min, max);
        }
    }

    internal sealed class SprintFxConfig
    {
        internal bool Enabled = true;
        internal int IntervalFrames = 4;
        internal int DotsMin = 1;
        internal int DotsMax = 2;
        internal float LifeSeconds = 0.35f;
        internal float Alpha = 0.22f;
        internal float SizePx = 1.4f;
        internal Color Color = new Color(0.91f, 0.89f, 0.85f, 1f);
        internal float Gravity = 30f;
        internal float Drag = 2f;
        internal float UpSpeed = 10f;
        internal float BackSpeed = 18f;

        internal void Apply(Dictionary<string, object> s)
        {
            if (s == null) return;
            Enabled = JsonRead.Bool(s, "enabled", Enabled);
            IntervalFrames = Mathf.RoundToInt(JsonRead.Float(s, "intervalFrames", IntervalFrames));
            DotsMin = Mathf.RoundToInt(JsonRead.Float(s, "dotsMin", DotsMin));
            DotsMax = Mathf.RoundToInt(JsonRead.Float(s, "dotsMax", DotsMax));
            LifeSeconds = JsonRead.Float(s, "lifeSeconds", LifeSeconds);
            Alpha = JsonRead.Float(s, "alpha", Alpha);
            SizePx = JsonRead.Float(s, "sizePx", SizePx);
            Color = JsonRead.ColorValue(s, "color", Color);
            Gravity = JsonRead.Float(s, "gravity", Gravity);
            Drag = JsonRead.Float(s, "drag", Drag);
            UpSpeed = JsonRead.Float(s, "upSpeed", UpSpeed);
            BackSpeed = JsonRead.Float(s, "backSpeed", BackSpeed);
        }

        internal void Validate()
        {
            IntervalFrames = Mathf.Clamp(IntervalFrames, 1, 60);
            DotsMin = Mathf.Clamp(DotsMin, 0, 8);
            DotsMax = Mathf.Clamp(DotsMax, DotsMin, 8);
            LifeSeconds = Clamp(LifeSeconds, 0.05f, 2f);
            Alpha = Clamp(Alpha, 0f, 1f);
            SizePx = Clamp(SizePx, 0.5f, 8f);
            Gravity = Clamp(Gravity, 0f, 500f);
            Drag = Clamp(Drag, 0f, 30f);
            UpSpeed = Clamp(UpSpeed, 0f, 200f);
            BackSpeed = Clamp(BackSpeed, 0f, 200f);
        }

        internal string Describe()
        {
            return string.Format(CultureInfo.InvariantCulture,
                "sprintFx[on={0} every={1}t dots={2}-{3} life={4:0.00}s alpha={5:0.00} size={6:0.0}px]",
                Enabled ? "on" : "off", IntervalFrames, DotsMin, DotsMax, LifeSeconds, Alpha, SizePx);
        }

        private static float Clamp(float value, float min, float max)
        {
            if (float.IsNaN(value) || float.IsInfinity(value)) return min;
            return Mathf.Clamp(value, min, max);
        }
    }

    internal sealed class ShellFxConfig
    {
        internal bool Enabled = true;
        internal float WidthPx = 3f;
        internal float HeightPx = 2f;
        internal float LifeSeconds = 1.0f;
        internal float FadeSeconds = 0.28f;
        internal float Gravity = 900f;
        internal float EjectSpeed = 130f;
        internal float EjectUp = 120f;
        internal float SpinDegreesPerSecond = 720f;
        internal float Restitution = 0.45f;
        internal float Drag = 0.5f;
        internal float GroundFriction = 0.65f;

        internal void Apply(Dictionary<string, object> s)
        {
            if (s == null) return;
            Enabled = JsonRead.Bool(s, "enabled", Enabled);
            WidthPx = JsonRead.Float(s, "widthPx", WidthPx);
            HeightPx = JsonRead.Float(s, "heightPx", HeightPx);
            LifeSeconds = JsonRead.Float(s, "lifeSeconds", LifeSeconds);
            FadeSeconds = JsonRead.Float(s, "fadeSeconds", FadeSeconds);
            Gravity = JsonRead.Float(s, "gravity", Gravity);
            EjectSpeed = JsonRead.Float(s, "ejectSpeed", EjectSpeed);
            EjectUp = JsonRead.Float(s, "ejectUp", EjectUp);
            SpinDegreesPerSecond = JsonRead.Float(s, "spinDegreesPerSecond", SpinDegreesPerSecond);
            Restitution = JsonRead.Float(s, "restitution", Restitution);
            Drag = JsonRead.Float(s, "drag", Drag);
            GroundFriction = JsonRead.Float(s, "groundFriction", GroundFriction);
        }

        internal void Validate()
        {
            WidthPx = Clamp(WidthPx, 1f, 12f);
            HeightPx = Clamp(HeightPx, 1f, 12f);
            LifeSeconds = Clamp(LifeSeconds, 0.1f, 10f);
            FadeSeconds = Clamp(FadeSeconds, 0.02f, LifeSeconds);
            Gravity = Clamp(Gravity, 0f, 3000f);
            EjectSpeed = Clamp(EjectSpeed, 0f, 1000f);
            EjectUp = Clamp(EjectUp, 0f, 1000f);
            SpinDegreesPerSecond = Clamp(SpinDegreesPerSecond, 0f, 3000f);
            Restitution = Clamp(Restitution, 0f, 1f);
            Drag = Clamp(Drag, 0f, 20f);
            GroundFriction = Clamp(GroundFriction, 0f, 1f);
        }

        internal string Describe()
        {
            return string.Format(CultureInfo.InvariantCulture,
                "shellFx[on={0} size={1:0}x{2:0}px life={3:0.00}s fade={4:0.00}s grav={5:0} eject={6:0}/{7:0} restitution={8:0.00}]",
                Enabled ? "on" : "off", WidthPx, HeightPx, LifeSeconds, FadeSeconds, Gravity, EjectSpeed, EjectUp, Restitution);
        }

        private static float Clamp(float value, float min, float max)
        {
            if (float.IsNaN(value) || float.IsInfinity(value)) return min;
            return Mathf.Clamp(value, min, max);
        }
    }

    /// <summary>
    /// release bottom-screen-edge indicator. Three states are computed per visible room column:
    /// solid ground (clean), open but passable below (arrow), open with no safety net (abyss band).
    /// </summary>
    internal sealed class BottomEdgeIndicatorConfig
    {
        internal bool Enabled = true;
        internal float BandHeightPx = 8f;
        internal float DashLengthPx = 5f;
        internal float DashGapPx = 7f;
        internal float DashHeightPx = 1f;
        internal Color AbyssColor = new Color(0.56f, 0.08f, 0.08f, 1f);
        internal float AbyssAlpha = 0.20f;
        internal float AbyssNearAlpha = 0.42f;
        internal float AbyssNearDistancePx = 110f;
        internal float AbyssDashAlpha = 0.30f;
        internal Color ArrowColor = new Color(0.78f, 0.94f, 0.88f, 1f);
        internal float ArrowMinAlpha = 0.12f;
        internal float ArrowMaxAlpha = 0.36f;
        internal float ArrowSizePx = 8f;
        internal float ArrowThicknessPx = 2f;
        internal float ArrowPulseHz = 0.55f;
        internal float ArrowBottomPx = 2f;
        // release: 1px dark backing/outline so the red abyss band, dash line and cyan arrow stay
        // readable over bright cloud/sea backgrounds.
        internal bool OutlineEnabled = true;
        internal Color OutlineColor = new Color(0.04f, 0.02f, 0.02f, 1f);
        internal float OutlineAlpha = 0.7f;
        internal float OutlineThicknessPx = 1f;
        internal int MaxSegments = 64;

        internal void Apply(Dictionary<string, object> s)
        {
            if (s == null) return;
            Enabled = JsonRead.Bool(s, "enabled", Enabled);
            BandHeightPx = JsonRead.Float(s, "bandHeightPx", BandHeightPx);
            DashLengthPx = JsonRead.Float(s, "dashLengthPx", DashLengthPx);
            DashGapPx = JsonRead.Float(s, "dashGapPx", DashGapPx);
            DashHeightPx = JsonRead.Float(s, "dashHeightPx", DashHeightPx);
            AbyssColor = JsonRead.ColorValue(s, "abyssColor", AbyssColor);
            AbyssAlpha = JsonRead.Float(s, "abyssAlpha", AbyssAlpha);
            AbyssNearAlpha = JsonRead.Float(s, "abyssNearAlpha", AbyssNearAlpha);
            AbyssNearDistancePx = JsonRead.Float(s, "abyssNearDistancePx", AbyssNearDistancePx);
            AbyssDashAlpha = JsonRead.Float(s, "abyssDashAlpha", AbyssDashAlpha);
            ArrowColor = JsonRead.ColorValue(s, "arrowColor", ArrowColor);
            ArrowMinAlpha = JsonRead.Float(s, "arrowMinAlpha", ArrowMinAlpha);
            ArrowMaxAlpha = JsonRead.Float(s, "arrowMaxAlpha", ArrowMaxAlpha);
            ArrowSizePx = JsonRead.Float(s, "arrowSizePx", ArrowSizePx);
            ArrowThicknessPx = JsonRead.Float(s, "arrowThicknessPx", ArrowThicknessPx);
            ArrowPulseHz = JsonRead.Float(s, "arrowPulseHz", ArrowPulseHz);
            ArrowBottomPx = JsonRead.Float(s, "arrowBottomPx", ArrowBottomPx);
            OutlineEnabled = JsonRead.Bool(s, "outlineEnabled", OutlineEnabled);
            OutlineColor = JsonRead.ColorValue(s, "outlineColor", OutlineColor);
            OutlineAlpha = JsonRead.Float(s, "outlineAlpha", OutlineAlpha);
            OutlineThicknessPx = JsonRead.Float(s, "outlineThicknessPx", OutlineThicknessPx);
            MaxSegments = Mathf.RoundToInt(JsonRead.Float(s, "maxSegments", MaxSegments));
        }

        internal void Validate()
        {
            BandHeightPx = Clamp(BandHeightPx, 2f, 12f);
            DashLengthPx = Clamp(DashLengthPx, 1f, 40f);
            DashGapPx = Clamp(DashGapPx, 1f, 40f);
            DashHeightPx = Clamp(DashHeightPx, 0.5f, 4f);
            AbyssAlpha = Clamp01(AbyssAlpha);
            AbyssNearAlpha = Clamp01(AbyssNearAlpha);
            if (AbyssNearAlpha < AbyssAlpha) AbyssNearAlpha = AbyssAlpha;
            AbyssNearDistancePx = Clamp(AbyssNearDistancePx, 0f, 600f);
            AbyssDashAlpha = Clamp01(AbyssDashAlpha);
            ArrowMinAlpha = Clamp01(ArrowMinAlpha);
            ArrowMaxAlpha = Clamp01(ArrowMaxAlpha);
            if (ArrowMaxAlpha < ArrowMinAlpha) ArrowMaxAlpha = ArrowMinAlpha;
            ArrowSizePx = Clamp(ArrowSizePx, 2f, 24f);
            ArrowThicknessPx = Clamp(ArrowThicknessPx, 0.5f, 6f);
            ArrowPulseHz = Clamp(ArrowPulseHz, 0.05f, 4f);
            ArrowBottomPx = Clamp(ArrowBottomPx, 0f, 6f);
            OutlineAlpha = Clamp01(OutlineAlpha);
            OutlineThicknessPx = Clamp(OutlineThicknessPx, 0.5f, 4f);
            MaxSegments = Mathf.Clamp(MaxSegments, 8, 256);
        }

        internal string Describe()
        {
            return string.Format(CultureInfo.InvariantCulture,
                "bottomEdgeIndicator[on={0} band={1:0.0}px dash={2:0.0}/{3:0.0}px abyssA={4:0.00}/{5:0.00} arrowA={6:0.00}-{7:0.00} size={8:0.0}px pulse={9:0.00}Hz outline={10}/{11:0.0}px a={12:0.00} maxSeg={13}]",
                Enabled ? "on" : "off", BandHeightPx, DashLengthPx, DashGapPx, AbyssAlpha, AbyssNearAlpha,
                ArrowMinAlpha, ArrowMaxAlpha, ArrowSizePx, ArrowPulseHz, OutlineEnabled ? "on" : "off",
                OutlineThicknessPx, OutlineAlpha, MaxSegments);
        }

        private static float Clamp(float value, float min, float max)
        {
            if (float.IsNaN(value) || float.IsInfinity(value)) return min;
            return Mathf.Clamp(value, min, max);
        }

        private static float Clamp01(float value)
        {
            if (float.IsNaN(value) || float.IsInfinity(value)) return 0f;
            return Mathf.Clamp(value, 0f, 1f);
        }
    }

    /// <summary>
    /// release ecology tuning: real InGameNoise at the muzzle, wounded-lizard fear/flee and
    /// ground-creature unstuck monitoring. All values are hot-reloadable via F8.
    /// </summary>
    internal sealed class EcoAiConfig
    {
        internal bool Enabled = true;
        internal float GunshotNoiseStrength = 1100f;
        internal float GunshotNoiseInteresting = 1f;
        internal bool FleeOnGunHitEnabled = true;
        internal float FleeHealthThreshold = 0.55f;
        internal float FleeTriggerRadiusPx = 700f;
        internal float FleeThreatWeightMultiplier = 1.8f;
        internal float FleePreyWeightMultiplier = 0.2f;
        // Synthetic threat point injected into the lizard's ThreatTracker at the player position so
        // the vanilla Flee utility (not just the weight multiplier) rises.
        internal float FleeThreatPointSeverity = 1.5f;
        internal float FleeRunSpeed = 0.95f;
        internal float FleeRepathSeconds = 0.5f;
        internal int FleeSampleCount = 24;
        internal bool UnstuckEnabled = true;
        internal float UnstuckIntentSeconds = 2.5f;
        internal float UnstuckMoveResetPx = 6f;
        internal int UnstuckRepathRadiusTiles = 10;
        internal float UnstuckPushHorizontal = 1.2f;
        internal float UnstuckPushUp = 1.8f;
        internal float UnstuckCooldownSeconds = 3f;
        internal float UnstuckLogIntervalSeconds = 3f;

        internal void Apply(Dictionary<string, object> s)
        {
            if (s == null) return;
            Enabled = JsonRead.Bool(s, "enabled", Enabled);
            GunshotNoiseStrength = JsonRead.Float(s, "gunshotNoiseStrength", GunshotNoiseStrength);
            GunshotNoiseInteresting = JsonRead.Float(s, "gunshotNoiseInteresting", GunshotNoiseInteresting);
            FleeOnGunHitEnabled = JsonRead.Bool(s, "fleeOnGunHitEnabled", FleeOnGunHitEnabled);
            FleeHealthThreshold = JsonRead.Float(s, "fleeHealthThreshold", FleeHealthThreshold);
            FleeTriggerRadiusPx = JsonRead.Float(s, "fleeTriggerRadiusPx", FleeTriggerRadiusPx);
            FleeThreatWeightMultiplier = JsonRead.Float(s, "fleeThreatWeightMultiplier", FleeThreatWeightMultiplier);
            FleePreyWeightMultiplier = JsonRead.Float(s, "fleePreyWeightMultiplier", FleePreyWeightMultiplier);
            FleeThreatPointSeverity = JsonRead.Float(s, "fleeThreatPointSeverity", FleeThreatPointSeverity);
            FleeRunSpeed = JsonRead.Float(s, "fleeRunSpeed", FleeRunSpeed);
            FleeRepathSeconds = JsonRead.Float(s, "fleeRepathSeconds", FleeRepathSeconds);
            FleeSampleCount = Mathf.RoundToInt(JsonRead.Float(s, "fleeSampleCount", FleeSampleCount));
            UnstuckEnabled = JsonRead.Bool(s, "unstuckEnabled", UnstuckEnabled);
            UnstuckIntentSeconds = JsonRead.Float(s, "unstuckIntentSeconds", UnstuckIntentSeconds);
            UnstuckMoveResetPx = JsonRead.Float(s, "unstuckMoveResetPx", UnstuckMoveResetPx);
            UnstuckRepathRadiusTiles = Mathf.RoundToInt(JsonRead.Float(s, "unstuckRepathRadiusTiles", UnstuckRepathRadiusTiles));
            UnstuckPushHorizontal = JsonRead.Float(s, "unstuckPushHorizontal", UnstuckPushHorizontal);
            UnstuckPushUp = JsonRead.Float(s, "unstuckPushUp", UnstuckPushUp);
            UnstuckCooldownSeconds = JsonRead.Float(s, "unstuckCooldownSeconds", UnstuckCooldownSeconds);
            UnstuckLogIntervalSeconds = JsonRead.Float(s, "unstuckLogIntervalSeconds", UnstuckLogIntervalSeconds);
        }

        internal void Validate()
        {
            GunshotNoiseStrength = Clamp(GunshotNoiseStrength, 0f, 5000f);
            GunshotNoiseInteresting = Clamp(GunshotNoiseInteresting, 0f, 5f);
            FleeHealthThreshold = Clamp(FleeHealthThreshold, 0.05f, 1f);
            FleeTriggerRadiusPx = Clamp(FleeTriggerRadiusPx, 0f, 3000f);
            FleeThreatWeightMultiplier = Clamp(FleeThreatWeightMultiplier, 1f, 8f);
            FleePreyWeightMultiplier = Clamp(FleePreyWeightMultiplier, 0f, 1f);
            FleeThreatPointSeverity = Clamp(FleeThreatPointSeverity, 0.1f, 20f);
            FleeRunSpeed = Clamp(FleeRunSpeed, 0f, 2f);
            FleeRepathSeconds = Clamp(FleeRepathSeconds, 0.05f, 5f);
            FleeSampleCount = Mathf.Clamp(FleeSampleCount, 1, 64);
            UnstuckIntentSeconds = Clamp(UnstuckIntentSeconds, 0.5f, 20f);
            UnstuckMoveResetPx = Clamp(UnstuckMoveResetPx, 1f, 100f);
            UnstuckRepathRadiusTiles = Mathf.Clamp(UnstuckRepathRadiusTiles, 1, 40);
            UnstuckPushHorizontal = Clamp(UnstuckPushHorizontal, 0f, 12f);
            UnstuckPushUp = Clamp(UnstuckPushUp, 0f, 12f);
            UnstuckCooldownSeconds = Clamp(UnstuckCooldownSeconds, 0.1f, 60f);
            UnstuckLogIntervalSeconds = Clamp(UnstuckLogIntervalSeconds, 0.1f, 60f);
        }

        internal string Describe()
        {
            return string.Format(CultureInfo.InvariantCulture,
                "ecoAi[on={0} noise={1:0}/{2:0.00} flee={3} hp<{4:0.00} radius={5:0}px threatX={6:0.00} preyX={7:0.00} threatSev={8:0.00} run={9:0.00} unstuck={10} intent={11:0.00}s move={12:0.0}px push={13:0.0}+{14:0.0}]",
                Enabled ? "on" : "off", GunshotNoiseStrength, GunshotNoiseInteresting,
                FleeOnGunHitEnabled ? "on" : "off", FleeHealthThreshold, FleeTriggerRadiusPx,
                FleeThreatWeightMultiplier, FleePreyWeightMultiplier, FleeThreatPointSeverity, FleeRunSpeed,
                UnstuckEnabled ? "on" : "off", UnstuckIntentSeconds, UnstuckMoveResetPx,
                UnstuckPushHorizontal, UnstuckPushUp);
        }

        private static float Clamp(float value, float min, float max)
        {
            if (float.IsNaN(value) || float.IsInfinity(value)) return min;
            return Mathf.Clamp(value, min, max);
        }
    }

    /// <summary>
    /// release loot tuning. Kill ammo used to live under weapons.killAmmo*; those fields are still
    /// parsed as a legacy fallback when the loot section is missing, but the loot section wins.
    /// Low-health medkit drops use a separate chance/pity pair and are shown as +N MEDKIT toasts.
    /// </summary>
    internal sealed class LootConfig
    {
        internal bool Enabled = true;
        internal float KillAmmoChance = 0.5f;
        internal int KillAmmoPityKills = 4;
        internal int KillAmmoMin = 1;
        internal int KillAmmoMax = 2;
        // release: kill-ammo target weights. weight = shortage^exponent for every weapon below its
        // reserve cap; held weapon gets +heldBias when all fills are within heldBiasMaxSpread and
        // the emptiest weapon is still at least heldBiasMinFill.
        internal float AmmoShortageExponent = 2f;
        internal float AmmoHeldBias = 0.15f;
        internal float AmmoHeldBiasMaxSpread = 0.15f;
        internal float AmmoHeldBiasMinFill = 0.5f;
        internal float MedkitChance = 0.06f;
        internal int MedkitPityKills = 12;
        internal int MedkitMin = 1;
        internal int MedkitMax = 1;
        internal int LowHealthPipsThreshold = 1;
        internal float LowHealthMedkitChance = 0.4f;
        internal int LowHealthMedkitPityKills = 3;
        // release: room-local physical drop loop. When disabled, kills fall back to the original
        // direct-to-inventory award + toast path. Drop physics constants are in gameplay ticks
        // (Rain World runs Room.Update at 40 Hz), so dropGravity is px/tick^2.
        internal bool PhysicalDropsEnabled = true;
        internal float DropPickupRadiusPx = 38.0f;
        internal float DropLifetimeSeconds = 45.0f;
        internal float DropGravity = 0.55f;
        internal float DropBounce = 0.35f;
        internal float DropAbyssAutoCollectY = -120.0f;

        internal void CopyFromWeapons(WeaponsConfig weapons)
        {
            if (weapons == null) return;
            KillAmmoChance = weapons.KillAmmoChance;
            KillAmmoPityKills = weapons.KillAmmoPityKills;
            KillAmmoMin = weapons.KillAmmoMin;
            KillAmmoMax = weapons.KillAmmoMax;
        }

        internal void Apply(Dictionary<string, object> s)
        {
            if (s == null) return;
            Enabled = JsonRead.Bool(s, "enabled", Enabled);
            KillAmmoChance = JsonRead.Float(s, "killAmmoChance", KillAmmoChance);
            KillAmmoPityKills = Mathf.RoundToInt(JsonRead.Float(s, "killAmmoPityKills", KillAmmoPityKills));
            KillAmmoMin = Mathf.RoundToInt(JsonRead.Float(s, "killAmmoMin", KillAmmoMin));
            KillAmmoMax = Mathf.RoundToInt(JsonRead.Float(s, "killAmmoMax", KillAmmoMax));
            AmmoShortageExponent = JsonRead.Float(s, "ammoShortageExponent", AmmoShortageExponent);
            AmmoHeldBias = JsonRead.Float(s, "ammoHeldBias", AmmoHeldBias);
            AmmoHeldBiasMaxSpread = JsonRead.Float(s, "ammoHeldBiasMaxSpread", AmmoHeldBiasMaxSpread);
            AmmoHeldBiasMinFill = JsonRead.Float(s, "ammoHeldBiasMinFill", AmmoHeldBiasMinFill);
            MedkitChance = JsonRead.Float(s, "medkitChance", MedkitChance);
            MedkitPityKills = Mathf.RoundToInt(JsonRead.Float(s, "medkitPityKills", MedkitPityKills));
            MedkitMin = Mathf.RoundToInt(JsonRead.Float(s, "medkitMin", MedkitMin));
            MedkitMax = Mathf.RoundToInt(JsonRead.Float(s, "medkitMax", MedkitMax));
            LowHealthPipsThreshold = Mathf.RoundToInt(JsonRead.Float(s, "lowHealthPipsThreshold", LowHealthPipsThreshold));
            LowHealthMedkitChance = JsonRead.Float(s, "lowHealthMedkitChance", LowHealthMedkitChance);
            LowHealthMedkitPityKills = Mathf.RoundToInt(JsonRead.Float(s, "lowHealthMedkitPityKills", LowHealthMedkitPityKills));
            PhysicalDropsEnabled = JsonRead.Bool(s, "physicalDropsEnabled", PhysicalDropsEnabled);
            DropPickupRadiusPx = JsonRead.Float(s, "dropPickupRadiusPx", DropPickupRadiusPx);
            DropLifetimeSeconds = JsonRead.Float(s, "dropLifetimeSeconds", DropLifetimeSeconds);
            DropGravity = JsonRead.Float(s, "dropGravity", DropGravity);
            DropBounce = JsonRead.Float(s, "dropBounce", DropBounce);
            DropAbyssAutoCollectY = JsonRead.Float(s, "dropAbyssAutoCollectY", DropAbyssAutoCollectY);
        }

        internal void Validate()
        {
            KillAmmoChance = Clamp(KillAmmoChance, 0f, 1f);
            KillAmmoPityKills = Mathf.Clamp(KillAmmoPityKills, 0, 999);
            KillAmmoMin = Mathf.Clamp(KillAmmoMin, 0, 999);
            KillAmmoMax = Mathf.Clamp(KillAmmoMax, KillAmmoMin, 999);
            AmmoShortageExponent = Clamp(AmmoShortageExponent, 0.5f, 4f);
            AmmoHeldBias = Clamp(AmmoHeldBias, 0f, 2f);
            AmmoHeldBiasMaxSpread = Clamp(AmmoHeldBiasMaxSpread, 0f, 1f);
            AmmoHeldBiasMinFill = Clamp(AmmoHeldBiasMinFill, 0f, 1f);
            MedkitChance = Clamp(MedkitChance, 0f, 1f);
            MedkitPityKills = Mathf.Clamp(MedkitPityKills, 0, 999);
            MedkitMin = Mathf.Clamp(MedkitMin, 0, 99);
            MedkitMax = Mathf.Clamp(MedkitMax, MedkitMin, 99);
            LowHealthPipsThreshold = Mathf.Clamp(LowHealthPipsThreshold, 0, 12);
            LowHealthMedkitChance = Clamp(LowHealthMedkitChance, 0f, 1f);
            LowHealthMedkitPityKills = Mathf.Clamp(LowHealthMedkitPityKills, 0, 999);
            DropPickupRadiusPx = Clamp(DropPickupRadiusPx, 8f, 120f);
            DropLifetimeSeconds = Clamp(DropLifetimeSeconds, 3f, 600f);
            DropGravity = Clamp(DropGravity, 0.05f, 5f);
            DropBounce = Clamp(DropBounce, 0f, 0.95f);
            DropAbyssAutoCollectY = Clamp(DropAbyssAutoCollectY, -10000f, 10000f);
        }

        internal string Describe()
        {
            return string.Format(CultureInfo.InvariantCulture,
                "loot[on={0} ammo={1:0.00}/pity{2}/{3}-{4} scarcity=x{5:0.00}/bias{6:0.00}/spread{7:0.00}/minFill{8:0.00} medkit={9:0.00}/pity{10}/{11}-{12} lowHpPips<={13} lowHpMedkit={14:0.00}/pity{15} drops={16} pickup={17:0}px life={18:0}s gravity={19:0.00} bounce={20:0.00} abyssY={21:0}]",
                Enabled ? "on" : "off", KillAmmoChance, KillAmmoPityKills, KillAmmoMin, KillAmmoMax,
                AmmoShortageExponent, AmmoHeldBias, AmmoHeldBiasMaxSpread, AmmoHeldBiasMinFill,
                MedkitChance, MedkitPityKills, MedkitMin, MedkitMax, LowHealthPipsThreshold,
                LowHealthMedkitChance, LowHealthMedkitPityKills,
                PhysicalDropsEnabled ? "on" : "off", DropPickupRadiusPx, DropLifetimeSeconds,
                DropGravity, DropBounce, DropAbyssAutoCollectY);
        }

        private static float Clamp(float value, float min, float max)
        {
            if (float.IsNaN(value) || float.IsInfinity(value)) return min;
            return Mathf.Clamp(value, min, max);
        }
    }

    /// <summary>
    /// release: pure logic shared by HighAltitudeSunrise.cs and the offline config/logic self-test.
    /// No game objects, no scene access, no UnityEngine.Random: every function is deterministic
    /// for the given inputs, so the self-test proves the same arithmetic the runtime performs.
    /// </summary>
    internal static class SunriseMath
    {
        // Deterministic 4x4 Bayer ordered-dither matrix (threshold indices 0..15, row-major).
        private static readonly int[] Bayer4 =
        {
             0,  8,  2, 10,
            12,  4, 14,  6,
             3, 11,  1,  9,
            15,  7, 13,  5
        };

        internal static int BayerIndex(int x, int y)
        {
            return Bayer4[((y & 3) << 2) | (x & 3)];
        }

        // Threshold in (0,1): (index + 0.5) / 16.
        internal static float BayerThreshold(int x, int y)
        {
            return (BayerIndex(x, y) + 0.5f) / 16f;
        }

        // Ordered-dither offset in colour units: (threshold - 0.5) * 3/255, i.e. about
        // +/-1.5/255 across the 16 Bayer cells. Applied to R, G, B and A for every pixel.
        internal static float BayerOffset(int x, int y)
        {
            return (BayerThreshold(x, y) - 0.5f) * (3f / 255f);
        }

        // Round sun disc in texture space. dx/dy are offsets in -0.5..0.5 from the texture
        // centre; equal |dx| and |dy| must yield the same alpha (radial symmetry), and alpha is
        // exactly 0 at the inscribed-circle edge r >= 0.5 so corners never show a square cut-off.
        internal static float SunDiscAlpha(float dx, float dy)
        {
            float r = (float)Math.Sqrt(dx * dx + dy * dy);
            double core = Math.Exp(-(r / 0.075) * (r / 0.075) * 2.2);
            double halo = Math.Pow(1.0 - Math.Min(1.0, r / 0.5), 2.4) * 0.34;
            double a = core + halo;
            if (a < 0.0) return 0f;
            if (a > 1.0) return 1f;
            return (float)a;
        }

        // 0 at the white-hot core, 1 in the warm outer halo (vanilla 1 - Smooth01(0.025,0.10,r)).
        internal static float SunCoreWhiteness(float dx, float dy)
        {
            float r = (float)Math.Sqrt(dx * dx + dy * dy);
            float t = (r - 0.025f) / (0.10f - 0.025f);
            if (t <= 0f) t = 0f;
            else if (t >= 1f) t = 1f;
            t = t * t * (3f - 2f * t);
            return 1f - t;
        }

        // Vanilla RainCycle constructor (RainCycle.cs:326-330):
        //   sunDownStartTime = Lerp(baseCycleLength, setup.cycleTimeMax * 60, Random.Range(0.02, 0.045))
        // The random fraction is supplied by the runtime; this function only reproduces the
        // deterministic arithmetic and clamps the fraction to the vanilla window. The result is
        // strictly positive and can never be the old int.MaxValue lock.
        internal static int ComputeNewSunDownStartTime(int baseCycleLength, int cycleTimeMax, float fraction)
        {
            if (baseCycleLength < 1) baseCycleLength = 1;
            if (cycleTimeMax < 1) cycleTimeMax = 1;
            if (fraction < 0.02f) fraction = 0.02f;
            else if (fraction > 0.045f) fraction = 0.045f;
            // Use single-precision Lerp exactly like Mathf.Lerp in RainCycle's constructor, then
            // truncate with (int): 24000 + (48000-24000)*0.03f -> 24720.
            float hi = cycleTimeMax * 60f;
            float value = baseCycleLength + (hi - baseCycleLength) * fraction;
            if (value < 1f) value = 1f;
            if (value >= int.MaxValue) return int.MaxValue - 1;
            return (int)value;
        }
    }

    /// <summary>
    /// release: cross-room full-night wait accumulator. Kept entirely pure so the self-test can
    /// exercise pause/resume and death/new-cycle resets without a running game.
    /// </summary>
    internal struct NightWaitState
    {
        internal float Seconds;
        internal int LastRoom;
        internal bool Paused;
    }

    internal static class NightWaitLogic
    {
        // Same per-frame cap as the runtime: Time.unscaledDeltaTime is clamped to 0.1s.
        internal const float MaxStepSeconds = 0.1f;

        internal static void Reset(ref NightWaitState state)
        {
            state.Seconds = 0f;
            state.LastRoom = -1;
            state.Paused = false;
        }

        /// <summary>
        /// Advance (or pause) the wait. sameCycleKey is (game, character, cycleNumber) equality;
        /// qualifyingHighRoom is "current room mounts AboveCloudsView/RoofTopView and
        /// effect_dayNight > 0"; fullNight is the vanilla complete-night state. When crossRoom is
        /// true, leaving a qualifying room pauses the accumulation and preserves Seconds; when it
        /// is false (legacy 1.5.8 behaviour) leaving or changing rooms clears it. Death or a new
        /// cycle always clears it. Returns the accumulated seconds.
        /// </summary>
        internal static float Step(ref NightWaitState state, bool sameCycleKey, bool alive,
            bool crossRoom, bool qualifyingHighRoom, bool fullNight, int roomId, float deltaTime)
        {
            if (!sameCycleKey || !alive)
            {
                Reset(ref state);
                return 0f;
            }
            bool active = qualifyingHighRoom && fullNight;
            if (!active)
            {
                state.Paused = true;
                if (!crossRoom)
                {
                    state.Seconds = 0f;
                    state.LastRoom = -1;
                }
                return state.Seconds;
            }
            if (!crossRoom && state.LastRoom != -1 && state.LastRoom != roomId)
            {
                state.Seconds = 0f;
            }
            state.LastRoom = roomId;
            state.Paused = false;
            float dt = deltaTime;
            if (dt < 0f) dt = 0f;
            if (dt > MaxStepSeconds) dt = MaxStepSeconds;
            state.Seconds += dt;
            return state.Seconds;
        }
    }

    /// <summary>
    /// release: pure logic behind the visual-only ThreatPulser dead-creature filter. The runtime
    /// scan in HudPanel.ThreatPulseFilter reads abstractRoom.creatures and feeds each entry to
    /// AnyLiveDangerous; keeping the predicate here lets the offline self-test prove the
    /// all-dead / empty / live-dangerous cases without a running game.
    /// </summary>
    internal static class ThreatPulseLogic
    {
        // Runtime fade-out duration for the pulser alpha (design note: smooth 0.5..0.8s).
        internal const float DefaultFadeSeconds = 0.6f;

        /// <summary>
        /// True when at least one of the count entries is a live, realized, non-player creature
        /// dangerous to the player. The callback receives the 0-based entry index.
        /// </summary>
        internal static bool AnyLiveDangerous(int count, Func<int, bool> isLiveDangerous)
        {
            if (count <= 0 || isLiveDangerous == null) return false;
            for (int i = 0; i < count; i++)
            {
                if (isLiveDangerous(i)) return true;
            }
            return false;
        }

        /// <summary>
        /// Advances the pulser display factor (1 = full vanilla display, 0 = hidden). While
        /// suppressed it fades out linearly over fadeSeconds; the instant a live dangerous
        /// creature is present again it snaps back to 1 so the vanilla display is restored
        /// without waiting for another fade.
        /// </summary>
        internal static float StepSuppression(float current, bool suppress, float deltaTime,
            float fadeSeconds)
        {
            if (!suppress) return 1f;
            if (float.IsNaN(current) || current < 0f) current = 0f;
            if (current > 1f) current = 1f;
            if (float.IsNaN(deltaTime) || deltaTime <= 0f) return current;
            if (fadeSeconds <= 0.0001f) return 0f;
            float next = current - deltaTime / fadeSeconds;
            return next < 0f ? 0f : next;
        }
    }
}
