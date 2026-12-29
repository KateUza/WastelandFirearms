using System;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using UnityEngine;

namespace AIGame2.RWProto
{
    /// <summary>Small helpers for reading the MiniJSON objects produced by Rain World's Json.Deserialize.</summary>
    internal static class JsonRead
    {
        internal static Dictionary<string, object> Section(Dictionary<string, object> root, string key)
        {
            if (root == null) return null;
            object value;
            if (!root.TryGetValue(key, out value) || value == null) return null;
            return value as Dictionary<string, object>;
        }

        internal static List<object> Array(Dictionary<string, object> section, string key)
        {
            if (section == null) return null;
            object value;
            if (!section.TryGetValue(key, out value) || value == null) return null;
            return value as List<object>;
        }

        internal static float Float(Dictionary<string, object> section, string key, float fallback)
        {
            if (section == null) return fallback;
            object value;
            if (!section.TryGetValue(key, out value) || value == null) return fallback;
            try
            {
                if (value is string)
                {
                    float parsed;
                    if (float.TryParse((string)value, NumberStyles.Float, CultureInfo.InvariantCulture, out parsed))
                    {
                        return parsed;
                    }
                    return fallback;
                }
                return Convert.ToSingle(value, CultureInfo.InvariantCulture);
            }
            catch
            {
                return fallback;
            }
        }

        /// <summary>
        /// release: reads a two-number JSON array such as "pivotPx": [7, 4]. Any malformed
        /// value falls back to the caller's per-weapon default so older configs stay valid.
        /// </summary>
        internal static Vector2 Vector2Value(Dictionary<string, object> section, string key, Vector2 fallback)
        {
            List<object> values = Array(section, key);
            if (values == null || values.Count < 2) return fallback;
            return new Vector2(ArrayFloat(values[0], fallback.x), ArrayFloat(values[1], fallback.y));
        }

        /// <summary>
        /// release: reads "contentRectPx": [x0, y0, x1, y1] (top-left origin, right/bottom
        /// exclusive) into a UnityEngine.Rect whose width/height are the visible content size.
        /// </summary>
        internal static Rect RectValue(Dictionary<string, object> section, string key, Rect fallback)
        {
            List<object> values = Array(section, key);
            if (values == null || values.Count < 4) return fallback;
            float x0 = ArrayFloat(values[0], fallback.xMin);
            float y0 = ArrayFloat(values[1], fallback.yMin);
            float x1 = ArrayFloat(values[2], fallback.xMax);
            float y1 = ArrayFloat(values[3], fallback.yMax);
            if (x1 < x0 || y1 < y0) return fallback;
            return new Rect(x0, y0, x1 - x0, y1 - y0);
        }

        private static float ArrayFloat(object value, float fallback)
        {
            if (value == null) return fallback;
            try
            {
                if (value is string)
                {
                    float parsed;
                    return float.TryParse((string)value, NumberStyles.Float, CultureInfo.InvariantCulture, out parsed)
                        ? parsed : fallback;
                }
                return Convert.ToSingle(value, CultureInfo.InvariantCulture);
            }
            catch
            {
                return fallback;
            }
        }

        internal static bool Bool(Dictionary<string, object> section, string key, bool fallback)
        {
            if (section == null) return fallback;
            object value;
            if (!section.TryGetValue(key, out value) || value == null) return fallback;
            if (value is bool) return (bool)value;
            if (value is string)
            {
                bool parsed;
                if (bool.TryParse((string)value, out parsed)) return parsed;
            }
            return fallback;
        }

        internal static string Text(Dictionary<string, object> section, string key, string fallback)
        {
            if (section == null) return fallback;
            object value;
            if (!section.TryGetValue(key, out value) || value == null) return fallback;
            return value as string ?? fallback;
        }

        internal static Color ColorValue(Dictionary<string, object> section, string key, Color fallback)
        {
            string text = Text(section, key, null);
            if (string.IsNullOrEmpty(text)) return fallback;
            Color parsed;
            return TryParseHtmlColor(text, out parsed) ? parsed : fallback;
        }

        /// <summary>
        /// Pure managed HTML color parser (#RGB, #RGBA, #RRGGBB, #RRGGBBAA) so the config can be
        /// validated outside the Unity runtime as well. Unity's ColorUtility is an internal call
        /// and cannot be invoked from a plain .NET Framework self-test process.
        /// </summary>
        internal static bool TryParseHtmlColor(string text, out Color color)
        {
            color = Color.white;
            if (string.IsNullOrEmpty(text)) return false;
            string hex = text.Trim();
            if (hex.Length > 0 && hex[0] == '#') hex = hex.Substring(1);
            if (hex.Length == 3 || hex.Length == 4)
            {
                string expanded = "";
                for (int i = 0; i < hex.Length; i++)
                {
                    expanded += hex[i];
                    expanded += hex[i];
                }
                hex = expanded + (hex.Length == 3 ? "FF" : "");
            }
            else if (hex.Length == 6)
            {
                hex += "FF";
            }
            if (hex.Length != 8) return false;

            byte r;
            byte g;
            byte b;
            byte a;
            if (!byte.TryParse(hex.Substring(0, 2), NumberStyles.HexNumber, CultureInfo.InvariantCulture, out r)) return false;
            if (!byte.TryParse(hex.Substring(2, 2), NumberStyles.HexNumber, CultureInfo.InvariantCulture, out g)) return false;
            if (!byte.TryParse(hex.Substring(4, 2), NumberStyles.HexNumber, CultureInfo.InvariantCulture, out b)) return false;
            if (!byte.TryParse(hex.Substring(6, 2), NumberStyles.HexNumber, CultureInfo.InvariantCulture, out a)) return false;
            color = new Color(r / 255f, g / 255f, b / 255f, a / 255f);
            return true;
        }
    }

    internal static class KeyCodeParser
    {
        /// <summary>
        /// Parses a Unity KeyCode name. Empty text maps to KeyCode.None. A few friendly aliases are
        /// accepted in addition to the exact Unity enum names; the resolved KeyCode is always logged
        /// through ControlsConfig.Describe().
        /// </summary>
        internal static bool TryParse(string text, out KeyCode key, out string resolvedName)
        {
            key = KeyCode.None;
            resolvedName = null;
            if (text == null) return false;
            string trimmed = text.Trim();
            if (trimmed.Length == 0)
            {
                resolvedName = "None";
                return true;
            }

            KeyCode parsed;
            if (Enum.TryParse(trimmed, true, out parsed) && Enum.IsDefined(typeof(KeyCode), parsed))
            {
                key = parsed;
                resolvedName = parsed.ToString();
                return true;
            }

            string alias = Alias(trimmed);
            if (alias != null && Enum.TryParse(alias, true, out parsed) && Enum.IsDefined(typeof(KeyCode), parsed))
            {
                key = parsed;
                resolvedName = parsed.ToString();
                return true;
            }
            return false;
        }

        private static string Alias(string text)
        {
            switch (text.ToLowerInvariant())
            {
                case "shift": return "LeftShift";
                case "ctrl":
                case "control": return "LeftControl";
                case "alt": return "LeftAlt";
                case "enter": return "Return";
                case "esc": return "Escape";
                case "up": return "UpArrow";
                case "down": return "DownArrow";
                case "left": return "LeftArrow";
                case "right": return "RightArrow";
                case "lmb":
                case "mouseleft": return "Mouse0";
                case "rmb":
                case "mouseright": return "Mouse1";
                case "mmb":
                case "mousemiddle": return "Mouse2";
                case "mouseback": return "Mouse3";
                case "mouseforward": return "Mouse4";
                default: return null;
            }
        }
    }

    internal struct KeyPair
    {
        internal KeyCode Primary;
        internal KeyCode Secondary;

        internal KeyPair(KeyCode primary, KeyCode secondary)
        {
            Primary = primary;
            Secondary = secondary;
        }

        internal bool AnyHeld()
        {
            return (Primary != KeyCode.None && Input.GetKey(Primary))
                || (Secondary != KeyCode.None && Input.GetKey(Secondary));
        }

        internal bool AnyPressed()
        {
            // Input.GetKeyDown(KeyCode) is modifier-agnostic: V still reports true while
            // LeftControl is held (the G502 Ctrl+V macro), so reserved-key verification
            // must not add any modifier filtering here.
            return (Primary != KeyCode.None && Input.GetKeyDown(Primary))
                || (Secondary != KeyCode.None && Input.GetKeyDown(Secondary));
        }

        internal string Describe()
        {
            string primary = Primary == KeyCode.None ? "-" : Primary.ToString();
            string secondary = Secondary == KeyCode.None ? "-" : Secondary.ToString();
            return primary + "/" + secondary;
        }
    }

    internal sealed class ControlsConfig
    {
        internal bool OverrideEnabled = true;
        internal KeyPair MoveUp = new KeyPair(KeyCode.W, KeyCode.UpArrow);
        internal KeyPair MoveDown = new KeyPair(KeyCode.S, KeyCode.DownArrow);
        internal KeyPair MoveLeft = new KeyPair(KeyCode.A, KeyCode.LeftArrow);
        internal KeyPair MoveRight = new KeyPair(KeyCode.D, KeyCode.RightArrow);
        internal KeyPair Jump = new KeyPair(KeyCode.Space, KeyCode.None);
        // release: keyboard-first defaults, with the release SAR/G502 keys kept as the secondary
        // binding so both a plain keyboard and a G502 work out of the box. LeftShift stays free
        // for the reserved sprint action.
        internal KeyPair Pickup = new KeyPair(KeyCode.E, KeyCode.RightControl);
        internal KeyPair Throw = new KeyPair(KeyCode.Q, KeyCode.None);
        internal KeyPair Map = new KeyPair(KeyCode.Tab, KeyCode.Mouse2);
        internal KeyPair Fire = new KeyPair(KeyCode.Mouse0, KeyCode.None);
        internal KeyPair Reload = new KeyPair(KeyCode.R, KeyCode.Mouse1);
        internal KeyPair Sprint = new KeyPair(KeyCode.LeftShift, KeyCode.None);
        internal KeyPair Heal = new KeyPair(KeyCode.V, KeyCode.H);
        // release: idle quick melee (zero ammo). Primary F so the vanilla Watcher special
        // key (C) stays free; the G502-friendly F3 stays as the secondary.
        internal KeyPair Melee = new KeyPair(KeyCode.F, KeyCode.F3);
        // release: optional Watcher/DLC special key. None by default; the runtime input
        // builder ORs it with the vanilla special input instead of replacing it.
        internal KeyPair Special = new KeyPair(KeyCode.None, KeyCode.None);
        // release: one-key weapons / normal-mode toggle for the current session.
        internal KeyPair ToggleWeapons = new KeyPair(KeyCode.F6, KeyCode.None);
        // release: primary G for a plain keyboard, F2 kept as the G502-friendly secondary.
        internal KeyPair WeaponWheel = new KeyPair(KeyCode.G, KeyCode.F2);
        internal KeyPair Inventory = new KeyPair(KeyCode.B, KeyCode.RightAlt);
        // release: direct weapon slot keys. Slots beyond the configured weapon count are ignored.
        internal KeyPair Weapon1 = new KeyPair(KeyCode.Alpha1, KeyCode.None);
        internal KeyPair Weapon2 = new KeyPair(KeyCode.Alpha2, KeyCode.None);
        internal KeyPair Weapon3 = new KeyPair(KeyCode.Alpha3, KeyCode.None);
        internal readonly List<string> Warnings = new List<string>();

        internal KeyPair WeaponSlot(int index)
        {
            switch (index)
            {
                case 0: return Weapon1;
                case 1: return Weapon2;
                case 2: return Weapon3;
                default: return new KeyPair(KeyCode.None, KeyCode.None);
            }
        }

        internal void Apply(Dictionary<string, object> s)
        {
            if (s == null) return;
            // 1.0.2: controls.override (the short alias) is accepted as an alias;
            // when both keys exist the explicit override wins. overrideEnabled stays the legacy
            // key and the one Remix writes (keeping both in sync when override is present).
            if (s.ContainsKey("override"))
            {
                OverrideEnabled = JsonRead.Bool(s, "override", OverrideEnabled);
            }
            else
            {
                OverrideEnabled = JsonRead.Bool(s, "overrideEnabled", OverrideEnabled);
            }
            MoveUp = ReadPair(s, "moveUpKey", "moveUpAltKey", MoveUp);
            MoveDown = ReadPair(s, "moveDownKey", "moveDownAltKey", MoveDown);
            MoveLeft = ReadPair(s, "moveLeftKey", "moveLeftAltKey", MoveLeft);
            MoveRight = ReadPair(s, "moveRightKey", "moveRightAltKey", MoveRight);
            Jump = ReadPair(s, "jumpKey", "jumpAltKey", Jump);
            Pickup = ReadPair(s, "pickupKey", "pickupAltKey", Pickup);
            Throw = ReadPair(s, "throwKey", "throwAltKey", Throw);
            Map = ReadPair(s, "mapKey", "mapAltKey", Map);
            Fire = ReadPair(s, "fireKey", "fireAltKey", Fire);
            Reload = ReadPair(s, "reloadKey", "reloadAltKey", Reload);
            Sprint = ReadPair(s, "sprintKey", "sprintAltKey", Sprint);
            Heal = ReadPair(s, "healKey", "healAltKey", Heal);
            Melee = ReadPair(s, "meleeKey", "meleeAltKey", Melee);
            Special = ReadPair(s, "specialKey", "specialAltKey", Special);
            ToggleWeapons = ReadPair(s, "toggleWeaponsKey", "toggleWeaponsAltKey", ToggleWeapons);
            WeaponWheel = ReadPair(s, "weaponWheelKey", "weaponWheelAltKey", WeaponWheel);
            // Backward compatibility: older release configs named the same reserved action
            // weaponNextKey/weaponNextAltKey. Prefer the explicit weaponWheel* fields.
            if (!s.ContainsKey("weaponWheelKey") && !s.ContainsKey("weaponWheelAltKey")
                && (s.ContainsKey("weaponNextKey") || s.ContainsKey("weaponNextAltKey")))
            {
                WeaponWheel = ReadPair(s, "weaponNextKey", "weaponNextAltKey", WeaponWheel);
            }
            Inventory = ReadPair(s, "inventoryKey", "inventoryAltKey", Inventory);
            Weapon1 = ReadPair(s, "weapon1Key", "weapon1AltKey", Weapon1);
            Weapon2 = ReadPair(s, "weapon2Key", "weapon2AltKey", Weapon2);
            Weapon3 = ReadPair(s, "weapon3Key", "weapon3AltKey", Weapon3);
        }

        private KeyPair ReadPair(Dictionary<string, object> s, string primaryName, string altName, KeyPair defaults)
        {
            KeyCode primary = ReadKey(s, primaryName, defaults.Primary);
            KeyCode secondary = ReadKey(s, altName, defaults.Secondary);
            if (primary != KeyCode.None && primary == secondary)
            {
                Warnings.Add("controls." + altName + " duplicates " + primaryName + " (" + primary + "); secondary ignored");
                secondary = KeyCode.None;
            }
            return new KeyPair(primary, secondary);
        }

        private KeyCode ReadKey(Dictionary<string, object> s, string name, KeyCode fallback)
        {
            string text = JsonRead.Text(s, name, null);
            if (text == null) return fallback;
            KeyCode parsed;
            string resolved;
            if (KeyCodeParser.TryParse(text, out parsed, out resolved)) return parsed;
            Warnings.Add("controls." + name + ": invalid KeyCode '" + text + "', falling back to " + fallback);
            return fallback;
        }

        internal void Validate()
        {
            List<string> duplicates = DuplicateKeyWarnings();
            for (int i = 0; i < duplicates.Count; i++)
            {
                if (!Warnings.Contains(duplicates[i])) Warnings.Add(duplicates[i]);
            }
        }

        /// <summary>
        /// release: pure duplicate-binding check shared with the regression suite. Returns one
        /// human-readable warning per repeated non-None KeyCode; bindings are never rewritten
        /// automatically. The shipped defaults must return an empty list.
        /// </summary>
        internal List<string> DuplicateKeyWarnings()
        {
            List<string> names = new List<string>();
            List<KeyPair> pairs = new List<KeyPair>();
            AddBinding(names, pairs, "moveUp", MoveUp);
            AddBinding(names, pairs, "moveDown", MoveDown);
            AddBinding(names, pairs, "moveLeft", MoveLeft);
            AddBinding(names, pairs, "moveRight", MoveRight);
            AddBinding(names, pairs, "jump", Jump);
            AddBinding(names, pairs, "pickup", Pickup);
            AddBinding(names, pairs, "throw", Throw);
            AddBinding(names, pairs, "map", Map);
            AddBinding(names, pairs, "fire", Fire);
            AddBinding(names, pairs, "reload", Reload);
            AddBinding(names, pairs, "sprint", Sprint);
            AddBinding(names, pairs, "heal", Heal);
            AddBinding(names, pairs, "melee", Melee);
            AddBinding(names, pairs, "special", Special);
            AddBinding(names, pairs, "toggleWeapons", ToggleWeapons);
            AddBinding(names, pairs, "weaponWheel", WeaponWheel);
            AddBinding(names, pairs, "inventory", Inventory);
            AddBinding(names, pairs, "weapon1", Weapon1);
            AddBinding(names, pairs, "weapon2", Weapon2);
            AddBinding(names, pairs, "weapon3", Weapon3);

            List<string> warnings = new List<string>();
            Dictionary<KeyCode, string> seen = new Dictionary<KeyCode, string>();
            for (int i = 0; i < pairs.Count; i++)
            {
                string primaryOwner = names[i] + ".primary";
                string secondaryOwner = names[i] + ".secondary";
                CheckDuplicate(seen, warnings, primaryOwner, pairs[i].Primary);
                CheckDuplicate(seen, warnings, secondaryOwner, pairs[i].Secondary);
            }
            return warnings;
        }

        private static void AddBinding(List<string> names, List<KeyPair> pairs, string name, KeyPair pair)
        {
            names.Add(name);
            pairs.Add(pair);
        }

        private static void CheckDuplicate(Dictionary<KeyCode, string> seen, List<string> warnings,
            string owner, KeyCode key)
        {
            if (key == KeyCode.None) return;
            string existing;
            if (seen.TryGetValue(key, out existing))
            {
                warnings.Add("controls." + owner + " duplicates " + existing + " (" + key + ")");
                return;
            }
            seen[key] = owner;
        }

        internal string Describe()
        {
            return string.Format(
                CultureInfo.InvariantCulture,
                "controls[override={0} move={1}/{2}/{3}/{4} jump={5} pickup={6} throw={7} map={8} fire={9} reload={10} sprint={11} heal={12} melee={13} special={14} toggleWeapons={15} weaponWheel={16} inventory={17} weaponSlots={18}/{19}/{20}]",
                OverrideEnabled ? "on" : "off",
                MoveUp.Describe(),
                MoveDown.Describe(),
                MoveLeft.Describe(),
                MoveRight.Describe(),
                Jump.Describe(),
                Pickup.Describe(),
                Throw.Describe(),
                Map.Describe(),
                Fire.Describe(),
                Reload.Describe(),
                Sprint.Describe(),
                Heal.Describe(),
                Melee.Describe(),
                Special.Describe(),
                ToggleWeapons.Describe(),
                WeaponWheel.Describe(),
                Inventory.Describe(),
                Weapon1.Describe(),
                Weapon2.Describe(),
                Weapon3.Describe());
        }
    }

    internal sealed class CrosshairConfig
    {
        internal bool Enabled = true;
        internal Color Color = Color.white;
        internal bool Outline = true;
        internal Color OutlineColor = new Color(0f, 0f, 0f, 0.8f);
        internal float Size = 6f;
        internal float Thickness = 2f;
        internal float Gap = 2f;
        internal bool HideSystemCursor = true;
        internal float KickPixels = 2.5f;
        internal float KickSeconds = 0.14f;

        internal void Apply(Dictionary<string, object> s)
        {
            if (s == null) return;
            Enabled = JsonRead.Bool(s, "enabled", Enabled);
            Color = JsonRead.ColorValue(s, "color", Color);
            Outline = JsonRead.Bool(s, "outline", Outline);
            OutlineColor = JsonRead.ColorValue(s, "outlineColor", OutlineColor);
            Size = JsonRead.Float(s, "size", Size);
            Thickness = JsonRead.Float(s, "thickness", Thickness);
            Gap = JsonRead.Float(s, "gap", Gap);
            HideSystemCursor = JsonRead.Bool(s, "hideSystemCursor", HideSystemCursor);
            KickPixels = JsonRead.Float(s, "kickPixels", KickPixels);
            KickSeconds = JsonRead.Float(s, "kickSeconds", KickSeconds);
        }

        internal void Validate()
        {
            Size = Clamp(Size, 2f, 40f);
            Thickness = Clamp(Thickness, 1f, 6f);
            Gap = Clamp(Gap, 0f, 12f);
            KickPixels = Clamp(KickPixels, 0f, 12f);
            KickSeconds = Clamp(KickSeconds, 0.03f, 1f);
        }

        internal string Describe()
        {
            return string.Format(
                CultureInfo.InvariantCulture,
                "crosshair[on={0} size={1:0.0}px thickness={2:0.0}px gap={3:0.0}px outline={4} hideCursor={5} kick={6:0.0}px/{7:0.00}s]",
                Enabled ? "on" : "off",
                Size,
                Thickness,
                Gap,
                Outline ? "on" : "off",
                HideSystemCursor ? "on" : "off",
                KickPixels,
                KickSeconds);
        }

        private static float Clamp(float value, float min, float max)
        {
            if (float.IsNaN(value) || float.IsInfinity(value)) return min;
            return Mathf.Clamp(value, min, max);
        }
    }

    internal sealed class HitFxConfig
    {
        internal bool Enabled = true;
        internal int WallParticles = 7;
        internal int CreatureParticles = 12;
        internal float LifeMin = 0.15f;
        internal float LifeMax = 0.22f;
        internal float SpeedMin = 45f;
        internal float SpeedMax = 150f;
        internal float Spread = 0.85f;
        internal float UpBias = 0.15f;
        internal float Gravity = 200f;
        internal float Drag = 4f;
        internal float SizeMin = 1.5f;
        internal float SizeMax = 2.5f;
        internal Color WallColor = new Color(1f, 0.95f, 0.82f, 1f);
        internal Color CreatureColor = new Color(1f, 0.29f, 0.24f, 1f);
        internal Color WallFlashColor = new Color(1f, 0.97f, 0.88f, 1f);
        internal float WallFlashSize = 5f;
        internal float WallFlashLife = 0.07f;
        internal Color CreatureFlashColor = Color.white;
        internal float CreatureFlashSize = 12f;
        internal float CreatureFlashLife = 0.09f;
        internal bool Outline = true;
        internal Color OutlineColor = new Color(0f, 0f, 0f, 0.7f);
        internal float OutlinePadding = 1f;
        internal bool SoundEnabled = true;
        internal float WallSoundVolume = 0.4f;
        internal float CreatureSoundVolume = 0.55f;

        internal void Apply(Dictionary<string, object> s)
        {
            if (s == null) return;
            Enabled = JsonRead.Bool(s, "enabled", Enabled);
            WallParticles = Mathf.RoundToInt(JsonRead.Float(s, "wallParticles", WallParticles));
            CreatureParticles = Mathf.RoundToInt(JsonRead.Float(s, "creatureParticles", CreatureParticles));
            LifeMin = JsonRead.Float(s, "lifeMin", LifeMin);
            LifeMax = JsonRead.Float(s, "lifeMax", LifeMax);
            SpeedMin = JsonRead.Float(s, "speedMin", SpeedMin);
            SpeedMax = JsonRead.Float(s, "speedMax", SpeedMax);
            Spread = JsonRead.Float(s, "spread", Spread);
            UpBias = JsonRead.Float(s, "upBias", UpBias);
            Gravity = JsonRead.Float(s, "gravity", Gravity);
            Drag = JsonRead.Float(s, "drag", Drag);
            SizeMin = JsonRead.Float(s, "sizeMin", SizeMin);
            SizeMax = JsonRead.Float(s, "sizeMax", SizeMax);
            WallColor = JsonRead.ColorValue(s, "wallColor", WallColor);
            WallFlashColor = JsonRead.ColorValue(s, "wallFlashColor", WallFlashColor);
            WallFlashSize = JsonRead.Float(s, "wallFlashSize", WallFlashSize);
            WallFlashLife = JsonRead.Float(s, "wallFlashLife", WallFlashLife);
            CreatureColor = JsonRead.ColorValue(s, "creatureColor", CreatureColor);
            CreatureFlashColor = JsonRead.ColorValue(s, "creatureFlashColor", CreatureFlashColor);
            CreatureFlashSize = JsonRead.Float(s, "creatureFlashSize", CreatureFlashSize);
            CreatureFlashLife = JsonRead.Float(s, "creatureFlashLife", CreatureFlashLife);
            Outline = JsonRead.Bool(s, "outline", Outline);
            OutlineColor = JsonRead.ColorValue(s, "outlineColor", OutlineColor);
            OutlinePadding = JsonRead.Float(s, "outlinePadding", OutlinePadding);
            SoundEnabled = JsonRead.Bool(s, "soundEnabled", SoundEnabled);
            WallSoundVolume = JsonRead.Float(s, "wallSoundVolume", WallSoundVolume);
            CreatureSoundVolume = JsonRead.Float(s, "creatureSoundVolume", CreatureSoundVolume);
        }

        internal void Validate()
        {
            WallParticles = Mathf.Clamp(WallParticles, 0, 32);
            CreatureParticles = Mathf.Clamp(CreatureParticles, 0, 32);
            LifeMin = Clamp(LifeMin, 0.04f, 1f);
            LifeMax = Clamp(LifeMax, 0.04f, 1f);
            if (LifeMax < LifeMin) LifeMax = LifeMin;
            SpeedMin = Clamp(SpeedMin, 0f, 1000f);
            SpeedMax = Clamp(SpeedMax, 0f, 1000f);
            if (SpeedMax < SpeedMin) SpeedMax = SpeedMin;
            Spread = Clamp(Spread, 0f, 4f);
            UpBias = Clamp(UpBias, 0f, 2f);
            Gravity = Clamp(Gravity, 0f, 1000f);
            Drag = Clamp(Drag, 0f, 30f);
            SizeMin = Clamp(SizeMin, 0.5f, 8f);
            SizeMax = Clamp(SizeMax, 0.5f, 8f);
            if (SizeMax < SizeMin) SizeMax = SizeMin;
            WallFlashSize = Clamp(WallFlashSize, 0f, 32f);
            WallFlashLife = Clamp(WallFlashLife, 0.02f, 0.5f);
            CreatureFlashSize = Clamp(CreatureFlashSize, 0f, 32f);
            CreatureFlashLife = Clamp(CreatureFlashLife, 0.02f, 0.5f);
            OutlinePadding = Clamp(OutlinePadding, 0f, 4f);
            WallSoundVolume = Clamp(WallSoundVolume, 0f, 1f);
            CreatureSoundVolume = Clamp(CreatureSoundVolume, 0f, 1f);
        }

        internal string Describe()
        {
            return string.Format(
                CultureInfo.InvariantCulture,
                "hitFx[on={0} wall={1}px flash={2:0.0}px/{3:0.00}s creature={4}px flash={5:0.0}px/{6:0.00}s life={7:0.00}-{8:0.00}s speed={9:0}-{10:0}px/s gravity={11:0} drag={12:0.0} outline={13} sound={14}]",
                Enabled ? "on" : "off",
                WallParticles,
                WallFlashSize,
                WallFlashLife,
                CreatureParticles,
                CreatureFlashSize,
                CreatureFlashLife,
                LifeMin,
                LifeMax,
                SpeedMin,
                SpeedMax,
                Gravity,
                Drag,
                Outline ? "on" : "off",
                SoundEnabled ? "on" : "off");
        }

        private static float Clamp(float value, float min, float max)
        {
            if (float.IsNaN(value) || float.IsInfinity(value)) return min;
            return Mathf.Clamp(value, min, max);
        }
    }

    internal sealed class MovementConfig
    {
        internal bool Enabled = true;
        internal float MoveSpeedMultiplier = 1.35f;
        internal float AccelerationMultiplier = 1.6f;
        internal float BrakeMultiplier = 1.6f;
        internal float JumpVelocityMultiplier = 1.25f;
        internal float BaseRunSpeed = 4.2f;
        internal float BaseGroundAcceleration = 2.4f;
        internal float GroundFriction = 0.5f;
        // release sprint: LeftShift (controls.sprintKey) adds a second speed multiplier on top
        // of MoveSpeedMultiplier while running on flat ground.
        internal bool SprintEnabled = true;
        // release: "base" here is the mod's normal run speed (baseRunSpeed x moveSpeedMultiplier).
        // SprintSpeedMultiplier 1.5 makes the sustained sprint exactly 1.5x that base (1.45-1.55 target).
        internal float SprintSpeedMultiplier = 1.5f;
        internal float SprintAccelerationMultiplier = 2.2f;
        internal float SprintJumpHorizBoost = 4.6f;
        internal float SprintJumpVertMultiplier = 0.94f;
        // release: throttled [sprint] telemetry while Shift + horizontal input are held on ground.
        internal float SprintLogIntervalSeconds = 0.8f;
        // release crisp jump: convert the vanilla hold-jump (jumpBoost) vertical gain into one
        // instant fixed-height impulse. 1.0 = the full vanilla hold bonus (6.75 per chunk at boost 8).
        internal bool InstantJumpEnabled = true;
        internal float InstantJumpBoostMultiplier = 1f;
        // release: kill the crouch charge (superLaunchJump wait) instead of replacing Player.Jump.
        internal bool DisableCrouchChargeJump = true;

        internal void Apply(Dictionary<string, object> s)
        {
            if (s == null) return;
            Enabled = JsonRead.Bool(s, "enabled", Enabled);
            MoveSpeedMultiplier = JsonRead.Float(s, "moveSpeedMultiplier", MoveSpeedMultiplier);
            AccelerationMultiplier = JsonRead.Float(s, "accelerationMultiplier", AccelerationMultiplier);
            BrakeMultiplier = JsonRead.Float(s, "brakeMultiplier", BrakeMultiplier);
            JumpVelocityMultiplier = JsonRead.Float(s, "jumpVelocityMultiplier", JumpVelocityMultiplier);
            BaseRunSpeed = JsonRead.Float(s, "baseRunSpeed", BaseRunSpeed);
            BaseGroundAcceleration = JsonRead.Float(s, "baseGroundAcceleration", BaseGroundAcceleration);
            GroundFriction = JsonRead.Float(s, "groundFriction", GroundFriction);
            SprintEnabled = JsonRead.Bool(s, "sprintEnabled", SprintEnabled);
            SprintSpeedMultiplier = JsonRead.Float(s, "sprintSpeedMultiplier", SprintSpeedMultiplier);
            SprintAccelerationMultiplier = JsonRead.Float(s, "sprintAccelerationMultiplier", SprintAccelerationMultiplier);
            SprintJumpHorizBoost = JsonRead.Float(s, "sprintJumpHorizBoost", SprintJumpHorizBoost);
            SprintJumpVertMultiplier = JsonRead.Float(s, "sprintJumpVertMultiplier", SprintJumpVertMultiplier);
            SprintLogIntervalSeconds = JsonRead.Float(s, "sprintLogIntervalSeconds", SprintLogIntervalSeconds);
            InstantJumpEnabled = JsonRead.Bool(s, "instantJumpEnabled", InstantJumpEnabled);
            InstantJumpBoostMultiplier = JsonRead.Float(s, "instantJumpBoostMultiplier", InstantJumpBoostMultiplier);
            DisableCrouchChargeJump = JsonRead.Bool(s, "disableCrouchChargeJump", DisableCrouchChargeJump);
        }

        internal void Validate()
        {
            MoveSpeedMultiplier = Clamp(MoveSpeedMultiplier, 0.25f, 4f);
            AccelerationMultiplier = Clamp(AccelerationMultiplier, 0.1f, 4f);
            BrakeMultiplier = Clamp(BrakeMultiplier, 0.1f, 4f);
            // release: the old 0.5..2.5 ceiling silently turned 10.0 into 2.5, which made
            // "raise the jump multiplier" tests look ineffective after F8 reload. Keep a wide
            // but still finite range; PlayerJump applies the value to the jump delta only.
            JumpVelocityMultiplier = Clamp(JumpVelocityMultiplier, 0.25f, 6f);
            BaseRunSpeed = Clamp(BaseRunSpeed, 1f, 20f);
            BaseGroundAcceleration = Clamp(BaseGroundAcceleration, 0.1f, 20f);
            GroundFriction = Clamp(GroundFriction, 0.05f, 1f);
            SprintSpeedMultiplier = Clamp(SprintSpeedMultiplier, 1f, 4f);
            SprintAccelerationMultiplier = Clamp(SprintAccelerationMultiplier, 0.1f, 5f);
            SprintJumpHorizBoost = Clamp(SprintJumpHorizBoost, 0f, 20f);
            SprintJumpVertMultiplier = Clamp(SprintJumpVertMultiplier, 0.25f, 6f);
            SprintLogIntervalSeconds = Clamp(SprintLogIntervalSeconds, 0.05f, 10f);
            InstantJumpBoostMultiplier = Clamp(InstantJumpBoostMultiplier, 0f, 4f);
        }

        private static float Clamp(float value, float min, float max)
        {
            if (float.IsNaN(value) || float.IsInfinity(value)) return min;
            return Mathf.Clamp(value, min, max);
        }
    }

    /// <summary>
    /// release Five Pebbles zero-G paddling. Vanilla ZeroGSwim already adds a direction-scaled
    /// swim delta; this section only adds a gentle projection-limited push on top of it so a
    /// wall kick (or low-gravity wall jump) above swimMaxSpeed is never pulled back.
    /// </summary>
    internal sealed class ZeroGConfig
    {
        internal bool Enabled = true;
        internal float SwimAccel = 0.28f;
        internal float SwimMaxSpeed = 3.2f;
        internal float MaxRoomGravity = 0.1f;
        internal float LogIntervalSeconds = 1f;

        internal void Apply(Dictionary<string, object> s)
        {
            if (s == null) return;
            Enabled = JsonRead.Bool(s, "enabled", Enabled);
            SwimAccel = JsonRead.Float(s, "swimAccel", SwimAccel);
            SwimMaxSpeed = JsonRead.Float(s, "swimMaxSpeed", SwimMaxSpeed);
            MaxRoomGravity = JsonRead.Float(s, "maxRoomGravity", MaxRoomGravity);
            LogIntervalSeconds = JsonRead.Float(s, "logIntervalSeconds", LogIntervalSeconds);
        }

        internal void Validate()
        {
            SwimAccel = Clamp(SwimAccel, 0f, 2f);
            SwimMaxSpeed = Clamp(SwimMaxSpeed, 0.25f, 15f);
            MaxRoomGravity = Clamp(MaxRoomGravity, 0f, 0.5f);
            LogIntervalSeconds = Clamp(LogIntervalSeconds, 0.1f, 10f);
        }

        internal string Describe()
        {
            return string.Format(CultureInfo.InvariantCulture,
                "zeroG[on={0} accel={1:0.00} maxSpeed={2:0.00} maxGravity={3:0.00} log={4:0.00}s]",
                Enabled ? "on" : "off", SwimAccel, SwimMaxSpeed, MaxRoomGravity, LogIntervalSeconds);
        }

        private static float Clamp(float value, float min, float max)
        {
            if (float.IsNaN(value) || float.IsInfinity(value)) return min;
            return Mathf.Clamp(value, min, max);
        }
    }

    /// <summary>
    /// release F7 debug spawner. Only F7 (or a JSON-remapped key that is not reserved / already
    /// bound) opens the panel; the panel itself is drawn by DebugSpawner.OnGUI.
    /// </summary>
    internal sealed class DebugSpawnerConfig
    {
        internal bool Enabled = true;
        internal KeyCode Toggle = KeyCode.F7;
        internal string ToggleName = "F7";

        internal void Apply(Dictionary<string, object> s, List<string> warnings)
        {
            if (s == null) return;
            Enabled = JsonRead.Bool(s, "enabled", Enabled);
            string text = JsonRead.Text(s, "toggleKey", null);
            if (text == null) return;
            KeyCode parsed;
            string resolved;
            if (KeyCodeParser.TryParse(text, out parsed, out resolved) && parsed != KeyCode.None)
            {
                Toggle = parsed;
                ToggleName = resolved;
                return;
            }
            if (warnings != null)
            {
                warnings.Add("debugSpawner.toggleKey: invalid KeyCode '" + text + "', falling back to F7");
            }
            Toggle = KeyCode.F7;
            ToggleName = "F7";
        }

        /// <summary>
        /// Reserved keys (existing mod controls, G502/Mouse and the F8 hot reload) may never be
        /// used as the debug panel toggle. F7 is the default and is the only F-key binding here.
        /// </summary>
        internal void Validate(ControlsConfig controls, List<string> warnings)
        {
            if (!Enabled) return;
            if (!IsReserved(Toggle) && !ConflictsWithControls(controls, Toggle)) return;
            if (warnings != null)
            {
                warnings.Add("debugSpawner.toggleKey (" + Toggle + ") conflicts with a reserved or existing key; falling back to F7");
            }
            Toggle = KeyCode.F7;
            ToggleName = "F7";
        }

        internal string Describe()
        {
            return string.Format(CultureInfo.InvariantCulture, "debugSpawner[on={0} toggle={1}]",
                Enabled ? "on" : "off", ToggleName);
        }

        private static bool IsReserved(KeyCode key)
        {
            switch (key)
            {
                case KeyCode.F1:
                case KeyCode.F2:
                case KeyCode.F3:
                case KeyCode.F4:
                case KeyCode.F5:
                case KeyCode.F6:
                case KeyCode.F8:
                case KeyCode.C:
                case KeyCode.V:
                case KeyCode.RightControl:
                case KeyCode.Mouse0:
                case KeyCode.Mouse1:
                case KeyCode.Mouse2:
                case KeyCode.Mouse3:
                case KeyCode.Mouse4:
                case KeyCode.Mouse5:
                case KeyCode.Escape:
                    return true;
                default:
                    return false;
            }
        }

        private static bool ConflictsWithControls(ControlsConfig c, KeyCode key)
        {
            if (c == null) return false;
            KeyPair[] pairs =
            {
                c.MoveUp, c.MoveDown, c.MoveLeft, c.MoveRight, c.Jump, c.Pickup, c.Throw,
                c.Map, c.Fire, c.Reload, c.Sprint, c.Heal, c.Melee, c.Special, c.ToggleWeapons,
                c.WeaponWheel, c.Inventory, c.Weapon1, c.Weapon2, c.Weapon3
            };
            for (int i = 0; i < pairs.Length; i++)
            {
                if (pairs[i].Primary == key || pairs[i].Secondary == key) return true;
            }
            return false;
        }
    }

    internal sealed class GrabConfig
    {
        internal bool Enabled = true;
        internal float FlyGrabRadius = 45f;
        internal float FlyGrabNarrowRadius = 24f;
        internal float ItemGrabExtraRadius = 25f;
        internal bool RemoveStorySwarmPenalty = true;

        internal void Apply(Dictionary<string, object> s)
        {
            if (s == null) return;
            Enabled = JsonRead.Bool(s, "enabled", Enabled);
            FlyGrabRadius = JsonRead.Float(s, "flyGrabRadius", FlyGrabRadius);
            FlyGrabNarrowRadius = JsonRead.Float(s, "flyGrabNarrowRadius", FlyGrabNarrowRadius);
            ItemGrabExtraRadius = JsonRead.Float(s, "itemGrabExtraRadius", ItemGrabExtraRadius);
            RemoveStorySwarmPenalty = JsonRead.Bool(s, "removeStorySwarmPenalty", RemoveStorySwarmPenalty);
        }

        internal void Validate()
        {
            FlyGrabRadius = Clamp(FlyGrabRadius, 0f, 500f);
            FlyGrabNarrowRadius = Clamp(FlyGrabNarrowRadius, 0f, 500f);
            ItemGrabExtraRadius = Clamp(ItemGrabExtraRadius, 0f, 500f);
        }

        private static float Clamp(float value, float min, float max)
        {
            if (float.IsNaN(value) || float.IsInfinity(value)) return min;
            return Mathf.Clamp(value, min, max);
        }
    }

    internal sealed class LedgeConfig
    {
        internal bool Enabled = true;
        internal float GrabWindowPixels = 14f;
        internal float AssistWindowPixels = 36f;
        internal float ClimbAssistVelocity = 1.1f;
        internal float ClimbAssistWallPush = 0.3f;
        // release W/UpArrow assist: wider ledge window + gentle traction; vertical-beam
        // (room tile .verticalBeam) grab tolerance and a small extra climb lift.
        internal bool UpKeyEnabled = true;
        internal float UpGrabWindowPixels = 26f;
        internal float UpAssistWindowPixels = 64f;
        internal float UpClimbAssistVelocity = 1.6f;
        internal float UpClimbAssistWallPush = 0.5f;
        internal float PoleGrabWindowPixels = 12f;
        internal float PolePullSpeed = 1.2f;
        internal float PoleClimbAssistVelocity = 0.35f;

        internal void Apply(Dictionary<string, object> s)
        {
            if (s == null) return;
            Enabled = JsonRead.Bool(s, "enabled", Enabled);
            GrabWindowPixels = JsonRead.Float(s, "grabWindowPixels", GrabWindowPixels);
            AssistWindowPixels = JsonRead.Float(s, "assistWindowPixels", AssistWindowPixels);
            ClimbAssistVelocity = JsonRead.Float(s, "climbAssistVelocity", ClimbAssistVelocity);
            ClimbAssistWallPush = JsonRead.Float(s, "climbAssistWallPush", ClimbAssistWallPush);
            UpKeyEnabled = JsonRead.Bool(s, "upKeyEnabled", UpKeyEnabled);
            UpGrabWindowPixels = JsonRead.Float(s, "upGrabWindowPixels", UpGrabWindowPixels);
            UpAssistWindowPixels = JsonRead.Float(s, "upAssistWindowPixels", UpAssistWindowPixels);
            UpClimbAssistVelocity = JsonRead.Float(s, "upClimbAssistVelocity", UpClimbAssistVelocity);
            UpClimbAssistWallPush = JsonRead.Float(s, "upClimbAssistWallPush", UpClimbAssistWallPush);
            PoleGrabWindowPixels = JsonRead.Float(s, "poleGrabWindowPixels", PoleGrabWindowPixels);
            PolePullSpeed = JsonRead.Float(s, "polePullSpeed", PolePullSpeed);
            PoleClimbAssistVelocity = JsonRead.Float(s, "poleClimbAssistVelocity", PoleClimbAssistVelocity);
        }

        internal void Validate()
        {
            GrabWindowPixels = Clamp(GrabWindowPixels, 0f, 80f);
            AssistWindowPixels = Clamp(AssistWindowPixels, 0f, 120f);
            if (AssistWindowPixels < GrabWindowPixels) AssistWindowPixels = GrabWindowPixels;
            ClimbAssistVelocity = Clamp(ClimbAssistVelocity, 0f, 10f);
            ClimbAssistWallPush = Clamp(ClimbAssistWallPush, 0f, 2f);
            UpGrabWindowPixels = Clamp(UpGrabWindowPixels, 0f, 80f);
            UpAssistWindowPixels = Clamp(UpAssistWindowPixels, 0f, 160f);
            if (UpAssistWindowPixels < UpGrabWindowPixels) UpAssistWindowPixels = UpGrabWindowPixels;
            UpClimbAssistVelocity = Clamp(UpClimbAssistVelocity, 0f, 10f);
            UpClimbAssistWallPush = Clamp(UpClimbAssistWallPush, 0f, 2f);
            PoleGrabWindowPixels = Clamp(PoleGrabWindowPixels, 0f, 40f);
            PolePullSpeed = Clamp(PolePullSpeed, 0f, 3f);
            PoleClimbAssistVelocity = Clamp(PoleClimbAssistVelocity, 0f, 3f);
        }

        private static float Clamp(float value, float min, float max)
        {
            if (float.IsNaN(value) || float.IsInfinity(value)) return min;
            return Mathf.Clamp(value, min, max);
        }
    }

    internal sealed class GunConfig
    {
        internal bool Enabled = true;
        internal float CooldownSeconds = 0.22f;
        internal float Range = 750f;
        internal float Damage = 1.5f;
        internal float Knockback = 28f;
        internal float StunBonus = 10f;
        internal float MuzzleOffset = 10f;
        internal float TracerFadeSeconds = 0.6f;
        internal float TracerAlpha = 0.55f;
        internal float TracerThickness = 1.5f;

        internal void Apply(Dictionary<string, object> s)
        {
            if (s == null) return;
            Enabled = JsonRead.Bool(s, "enabled", Enabled);
            CooldownSeconds = JsonRead.Float(s, "cooldownSeconds", CooldownSeconds);
            Range = JsonRead.Float(s, "range", Range);
            Damage = JsonRead.Float(s, "damage", Damage);
            Knockback = JsonRead.Float(s, "knockback", Knockback);
            StunBonus = JsonRead.Float(s, "stunBonus", StunBonus);
            MuzzleOffset = JsonRead.Float(s, "muzzleOffset", MuzzleOffset);
            TracerFadeSeconds = JsonRead.Float(s, "tracerFadeSeconds", TracerFadeSeconds);
            TracerAlpha = JsonRead.Float(s, "tracerAlpha", TracerAlpha);
            TracerThickness = JsonRead.Float(s, "tracerThickness", TracerThickness);
        }

        internal void Validate()
        {
            CooldownSeconds = Clamp(CooldownSeconds, 0.01f, 5f);
            Range = Clamp(Range, 1f, 5000f);
            Damage = Clamp(Damage, 0f, 1000f);
            Knockback = Clamp(Knockback, 0f, 500f);
            StunBonus = Clamp(StunBonus, 0f, 200f);
            MuzzleOffset = Clamp(MuzzleOffset, 0f, 100f);
            TracerFadeSeconds = Clamp(TracerFadeSeconds, 0.05f, 10f);
            TracerAlpha = Clamp(TracerAlpha, 0f, 1f);
            TracerThickness = Clamp(TracerThickness, 0.5f, 8f);
        }

        private static float Clamp(float value, float min, float max)
        {
            if (float.IsNaN(value) || float.IsInfinity(value)) return min;
            return Mathf.Clamp(value, min, max);
        }
    }

    internal sealed class ThrowConfig
    {
        internal bool Aim360Enabled = true;
        // release: when the 360-degree aim is within this many degrees of the horizontal axis,
        // snap the throw to pure (+/-1, 0) so vanilla Spear wall-sticking (which requires
        // ContactPoint == throwDir) still works. 0 disables the snap.
        internal float HorizontalSnapDegrees = 14f;

        internal void Apply(Dictionary<string, object> s)
        {
            if (s == null) return;
            Aim360Enabled = JsonRead.Bool(s, "aim360Enabled", Aim360Enabled);
            HorizontalSnapDegrees = JsonRead.Float(s, "horizontalSnapDegrees", HorizontalSnapDegrees);
        }

        internal void Validate()
        {
            HorizontalSnapDegrees = Clamp(HorizontalSnapDegrees, 0f, 45f);
        }

        private static float Clamp(float value, float min, float max)
        {
            if (float.IsNaN(value) || float.IsInfinity(value)) return min;
            return Mathf.Clamp(value, min, max);
        }
    }

    internal sealed class GunVisualConfig
    {
        internal bool Enabled = true;
        internal float Scale = 1f;
        internal float OrbitRadius = 13f;
        internal float RecoilKickPx = 5f;
        internal float RecoilRecoverySeconds = 0.12f;
        // release: 9-12px two-layer pixel-diamond flash for 0.055-0.07s.
        internal float MuzzleFlashDuration = 0.06f;
        internal float MuzzleFlashSize = 11f;
        internal Color MuzzleFlashColor = new Color(1f, 0.83f, 0.35f, 1f);
        internal float MuzzleFlashCoreSize = 5f;
        internal Color MuzzleFlashCoreColor = Color.white;
        internal float MuzzleFlashRotation = 45f;
        // release: world-pixel semantics. The two legacy size fields above are still parsed and
        // used as fallbacks for pre-1.6.2 configs; these new fields are the runtime source of
        // truth and are divided by rootScale so high-res art cannot shrink the flash.
        internal float MuzzleFlashWorldPx = 11f;
        internal float MuzzleFlashCoreWorldPx = 5f;
        // Distance from gun sprite centre to the muzzle along the aim direction (world px).
        internal float MuzzleOffsetPx = 8f;
        internal bool HideInTunnels = true;
        // release readability: 1px light outline + slight brightness lift so the gun reads in dark rooms.
        internal bool OutlineEnabled = true;
        internal Color OutlineColor = new Color(1f, 0.95f, 0.82f, 0.65f);
        internal float OutlineOffsetPx = 1f;
        // release: world-pixel outline thickness (legacy outlineOffsetPx stays in the JSON for
        // old readers; runtime uses this field and compensates by outlineWorldPx / rootScale).
        internal float OutlineWorldPx = 1f;
        internal float Brightness = 1.12f;

        internal void Apply(Dictionary<string, object> s)
        {
            if (s == null) return;
            Enabled = JsonRead.Bool(s, "enabled", Enabled);
            Scale = JsonRead.Float(s, "scale", Scale);
            OrbitRadius = JsonRead.Float(s, "orbitRadius", OrbitRadius);
            RecoilKickPx = JsonRead.Float(s, "recoilKickPx", RecoilKickPx);
            RecoilRecoverySeconds = JsonRead.Float(s, "recoilRecoverySeconds", RecoilRecoverySeconds);
            MuzzleFlashDuration = JsonRead.Float(s, "muzzleFlashDuration", MuzzleFlashDuration);
            MuzzleFlashSize = JsonRead.Float(s, "muzzleFlashSize", MuzzleFlashSize);
            MuzzleFlashColor = JsonRead.ColorValue(s, "muzzleFlashColor", MuzzleFlashColor);
            MuzzleFlashCoreSize = JsonRead.Float(s, "muzzleFlashCoreSize", MuzzleFlashCoreSize);
            MuzzleFlashCoreColor = JsonRead.ColorValue(s, "muzzleFlashCoreColor", MuzzleFlashCoreColor);
            MuzzleFlashRotation = JsonRead.Float(s, "muzzleFlashRotation", MuzzleFlashRotation);
            MuzzleOffsetPx = JsonRead.Float(s, "muzzleOffsetPx", MuzzleOffsetPx);
            HideInTunnels = JsonRead.Bool(s, "hideInTunnels", HideInTunnels);
            OutlineEnabled = JsonRead.Bool(s, "outlineEnabled", OutlineEnabled);
            OutlineColor = JsonRead.ColorValue(s, "outlineColor", OutlineColor);
            OutlineOffsetPx = JsonRead.Float(s, "outlineOffsetPx", OutlineOffsetPx);
            OutlineWorldPx = JsonRead.Float(s, "outlineWorldPx", OutlineWorldPx);
            Brightness = JsonRead.Float(s, "brightness", Brightness);
            MuzzleFlashWorldPx = s.ContainsKey("muzzleFlashWorldPx")
                ? JsonRead.Float(s, "muzzleFlashWorldPx", MuzzleFlashWorldPx)
                : MuzzleFlashSize;
            MuzzleFlashCoreWorldPx = s.ContainsKey("muzzleFlashCoreWorldPx")
                ? JsonRead.Float(s, "muzzleFlashCoreWorldPx", MuzzleFlashCoreWorldPx)
                : MuzzleFlashCoreSize;
        }

        internal void Validate()
        {
            Scale = Clamp(Scale, 0.25f, 8f);
            OrbitRadius = Clamp(OrbitRadius, 0f, 60f);
            RecoilKickPx = Clamp(RecoilKickPx, 0f, 30f);
            RecoilRecoverySeconds = Clamp(RecoilRecoverySeconds, 0.01f, 1f);
            MuzzleFlashDuration = Clamp(MuzzleFlashDuration, 0.005f, 0.5f);
            MuzzleFlashSize = Clamp(MuzzleFlashSize, 0.5f, 24f);
            MuzzleFlashCoreSize = Clamp(MuzzleFlashCoreSize, 0f, 24f);
            MuzzleFlashRotation = Clamp(MuzzleFlashRotation, 0f, 360f);
            MuzzleOffsetPx = Clamp(MuzzleOffsetPx, 0f, 40f);
            OutlineOffsetPx = Clamp(OutlineOffsetPx, 0f, 4f);
            OutlineWorldPx = Clamp(OutlineWorldPx, 0f, 8f);
            MuzzleFlashWorldPx = Clamp(MuzzleFlashWorldPx, 0.5f, 48f);
            MuzzleFlashCoreWorldPx = Clamp(MuzzleFlashCoreWorldPx, 0f, 48f);
            Brightness = Clamp(Brightness, 0.5f, 2f);
        }

        internal string Describe()
        {
            return string.Format(
                CultureInfo.InvariantCulture,
                "gunVisual[on={0} scale={1:0.00} orbit={2:0.0}px recoil={3:0.0}px/{4:0.00}s flash={5:0.000}s/{6:0.0}px core={7:0.0}px rot={8:0}deg worldFlash={9:0.0}/{10:0.0}px muzzleOffset={11:0.0}px hideInTunnels={12} outline={13}/world{14:0.0}px bright={15:0.00}]",
                Enabled ? "on" : "off",
                Scale,
                OrbitRadius,
                RecoilKickPx,
                RecoilRecoverySeconds,
                MuzzleFlashDuration,
                MuzzleFlashSize,
                MuzzleFlashCoreSize,
                MuzzleFlashRotation,
                MuzzleFlashWorldPx,
                MuzzleFlashCoreWorldPx,
                MuzzleOffsetPx,
                HideInTunnels ? "on" : "off",
                OutlineEnabled ? "on" : "off",
                OutlineWorldPx,
                Brightness);
        }

        private static float Clamp(float value, float min, float max)
        {
            if (float.IsNaN(value) || float.IsInfinity(value)) return min;
            return Mathf.Clamp(value, min, max);
        }
    }

    internal sealed class AntiHazardConfig
    {
        internal bool Enabled = true;
        internal bool PoleMimicEnabled = true;
        internal bool TentaclePlantCounterEnabled = true;
        // release: WormGrass is not a Creature (no grasps/Stun). A gun hit burns/suppresses the
        // patch around the landing point for WormGrassSuppressSeconds; WormGrassHitPaddingPx is
        // the column/root hit tolerance used by the ray test.
        internal bool WormGrassEnabled = true;
        internal float WormGrassHitPaddingPx = 6f;
        internal float WormGrassSuppressRadiusPx = 90f;
        internal float WormGrassSuppressSeconds = 6f;
        // release: smooth retract/restore animation timings (0.35s ~14 ticks, 0.50s ~20 ticks).
        internal float WormGrassRetractSeconds = 0.35f;
        internal float WormGrassRestoreSeconds = 0.50f;
        // release: SporePlant (bee hive) gun clear. The ray tests the hive body circle
        // (BodyChunk.rad=8) inflated by SporePlantHitPadding, then clears the hive without
        // entering HitByWeapon/BeeTrigger/ReleaseBees.
        internal bool SporePlantEnabled = true;
        internal float SporePlantHitPadding = 4f;
        // release: TentaclePlant tentacle-segment ray hits, hit stun/retract window and lethal finish.
        internal bool TentaclePlantGunEnabled = true;
        internal float TentaclePlantHitPadding = 1.5f;
        internal int TentaclePlantHitStunFrames = 45;
        // release: tentaclePlantRetractSeconds is the smooth retract animation (0.35s ~14 ticks);
        // tentaclePlantSuppressSeconds is the total hold at the root (5s). tentaclePlantRetractTo
        // is kept for backward-compatible JSON parsing only.
        internal float TentaclePlantRetractSeconds = 0.35f;
        internal float TentaclePlantSuppressSeconds = 5.0f;
        internal float TentaclePlantRetractTo = 0.30f;
        // release: Leech (blue Leech, red JungleLeech, green SeaLeech) counterplay. Melee clears
        // attached Leeches and all Leeches within 72px, then arms a 1.5s per-player regrab ward.
        internal bool LeechEnabled = true;
        internal float LeechMeleeRadiusPx = 72f;
        internal float LeechClearDamage = 1f;
        internal int LeechClearStunTicks = 60;
        internal float LeechClearKnockback = 9f;
        internal float LeechRegrabWardSeconds = 1.5f;
        internal float LeechRegrabWardRadiusPx = 24f;
        internal float LeechGunHitPadding = 2f;
        internal float LeechGunAttachedPadding = 8f;
        internal float LeechGunPointBlankRadiusPx = 28f;
        internal float LeechGunDamage = 1f;
        // Effective hit damage = gun.damage * this multiplier (0.30 -> 2 shots on PoleMimic).
        internal float PoleMimicDamageMultiplier = 0.30f;
        internal float PoleMimicHitPadding = 1.5f;
        internal int PoleMimicRevealStunFrames = 45;
        internal int PoleMimicAngerFrames = 120;
        internal bool CounterEnabled = true;
        internal float CounterDamage = 0.6f;
        internal int CounterStunFrames = 60;
        internal float CounterKnockback = 6f;
        internal float CounterPush = 8f;
        internal float CounterPushUp = 2.5f;
        internal float CounterCooldownSeconds = 1.2f;
        internal float CounterSoundVolume = 0.6f;
        // release: DropBug ambush holds share the hazard counterplay (fire/C/struggle/ward) and
        // the 3-pip buffer; a lethal shock from a Centipede can also be buffered for one pip.
        internal bool DropBugEnabled = true;
        internal int DropBugStunTicks = 40;
        internal bool CentipedeShockBufferEnabled = true;
        internal int CentipedeShockStunTicks = 35;
        // release: RMB/fire break-out spends one round and applies the current weapon's damage;
        // pickup-key struggles need this many quick presses inside the window (zero ammo cost).
        internal int StrugglePressesRequired = 3;
        internal float StruggleWindowSeconds = 1.6f;
        internal int StruggleStunFrames = 30;
        internal float StruggleSoundVolume = 0.4f;
        // release: DaddyLongLegs / DaddyCorruption gun counterplay. The vanilla DLL template has
        // 200x damage resistance, so gun "core" damage is tracked in a separate suppression pool
        // (daddyCoreHealth) while Violence(0) still provides knockback and the kill tag.
        internal bool DaddyEnabled = true;
        internal float DaddyCoreDamageScale = 1.0f;
        // release: 0.35 -> 0.55 so tentacle hits deplete the 8.0 core pool in ~16 rifle rounds
        // instead of ~25; the core multiplier stays 1.0.
        internal float DaddyTentacleDamageScale = 0.55f;
        internal float DaddyCoreHealth = 8f;
        internal int DaddyCoreStunFrames = 18;
        internal int DaddyTentacleStunFrames = 40;
        internal int DaddyTentacleBodyStunFrames = 8;
        internal int DaddyCorruptionLegStunFrames = 40;
        internal float DaddyHitPadding = 3f;
        internal float DaddyCorruptionLegHitPadding = 2f;
        // release: the wall-hugging rot body (Bulb.pos/stuckPos circle, radius = Bulb.rad) is a
        // shoot target in addition to LittleLeg segments, otherwise bullets pass through the
        // visible mushroom and only hit the wall behind it.
        internal float DaddyCorruptionBulbHitPadding = 4f;
        // release: hit pressure is accumulated per DaddyCorruption instance. Reaching the
        // threshold inside the window forces every leg to retract, clears holds/eatChunks, and
        // suppresses all reaching/grabbing for SuppressSeconds.
        internal bool DaddyCorruptionSuppressEnabled = true;
        internal float DaddyCorruptionSuppressThreshold = 2.7f;
        internal float DaddyCorruptionSuppressWindowSeconds = 2.2f;
        internal float DaddyCorruptionSuppressSeconds = 7f;
        internal float DaddyCorruptionSuppressRetractSpeed = 3f;
        // release: dedicated purple-blue corruption hit flash/sparks + vanilla rot hit sound.
        internal Color DaddyCorruptionHitSparkColor = new Color(0.608f, 0.482f, 1f, 1f);
        internal Color DaddyCorruptionHitFlashColor = new Color(0.812f, 0.761f, 1f, 1f);
        internal float DaddyCorruptionHitFlashSize = 14f;
        internal float DaddyCorruptionHitFlashLife = 0.10f;
        internal int DaddyCorruptionHitParticles = 14;
        internal float DaddyCorruptionHitSoundVolume = 0.55f;
        internal float DaddyCorruptionHitSoundPitch = 1.08f;

        internal void Apply(Dictionary<string, object> s)
        {
            if (s == null) return;
            Enabled = JsonRead.Bool(s, "enabled", Enabled);
            PoleMimicEnabled = JsonRead.Bool(s, "poleMimicEnabled", PoleMimicEnabled);
            TentaclePlantCounterEnabled = JsonRead.Bool(s, "tentaclePlantCounterEnabled", TentaclePlantCounterEnabled);
            WormGrassEnabled = JsonRead.Bool(s, "wormGrassEnabled", WormGrassEnabled);
            WormGrassHitPaddingPx = JsonRead.Float(s, "wormGrassHitPaddingPx", WormGrassHitPaddingPx);
            WormGrassSuppressRadiusPx = JsonRead.Float(s, "wormGrassSuppressRadiusPx", WormGrassSuppressRadiusPx);
            WormGrassSuppressSeconds = JsonRead.Float(s, "wormGrassSuppressSeconds", WormGrassSuppressSeconds);
            WormGrassRetractSeconds = JsonRead.Float(s, "wormGrassRetractSeconds", WormGrassRetractSeconds);
            WormGrassRestoreSeconds = JsonRead.Float(s, "wormGrassRestoreSeconds", WormGrassRestoreSeconds);
            SporePlantEnabled = JsonRead.Bool(s, "sporePlantEnabled", SporePlantEnabled);
            SporePlantHitPadding = JsonRead.Float(s, "sporePlantHitPadding", SporePlantHitPadding);
            TentaclePlantGunEnabled = JsonRead.Bool(s, "tentaclePlantGunEnabled", TentaclePlantGunEnabled);
            TentaclePlantHitPadding = JsonRead.Float(s, "tentaclePlantHitPadding", TentaclePlantHitPadding);
            TentaclePlantHitStunFrames = Mathf.RoundToInt(JsonRead.Float(s, "tentaclePlantHitStunFrames", TentaclePlantHitStunFrames));
            TentaclePlantRetractSeconds = JsonRead.Float(s, "tentaclePlantRetractSeconds", TentaclePlantRetractSeconds);
            TentaclePlantSuppressSeconds = JsonRead.Float(s, "tentaclePlantSuppressSeconds", TentaclePlantSuppressSeconds);
            TentaclePlantRetractTo = JsonRead.Float(s, "tentaclePlantRetractTo", TentaclePlantRetractTo);
            LeechEnabled = JsonRead.Bool(s, "leechEnabled", LeechEnabled);
            LeechMeleeRadiusPx = JsonRead.Float(s, "leechMeleeRadiusPx", LeechMeleeRadiusPx);
            LeechClearDamage = JsonRead.Float(s, "leechClearDamage", LeechClearDamage);
            LeechClearStunTicks = Mathf.RoundToInt(JsonRead.Float(s, "leechClearStunTicks", LeechClearStunTicks));
            LeechClearKnockback = JsonRead.Float(s, "leechClearKnockback", LeechClearKnockback);
            LeechRegrabWardSeconds = JsonRead.Float(s, "leechRegrabWardSeconds", LeechRegrabWardSeconds);
            LeechRegrabWardRadiusPx = JsonRead.Float(s, "leechRegrabWardRadiusPx", LeechRegrabWardRadiusPx);
            LeechGunHitPadding = JsonRead.Float(s, "leechGunHitPadding", LeechGunHitPadding);
            LeechGunAttachedPadding = JsonRead.Float(s, "leechGunAttachedPadding", LeechGunAttachedPadding);
            LeechGunPointBlankRadiusPx = JsonRead.Float(s, "leechGunPointBlankRadiusPx", LeechGunPointBlankRadiusPx);
            LeechGunDamage = JsonRead.Float(s, "leechGunDamage", LeechGunDamage);
            PoleMimicDamageMultiplier = JsonRead.Float(s, "poleMimicDamageMultiplier", PoleMimicDamageMultiplier);
            PoleMimicHitPadding = JsonRead.Float(s, "poleMimicHitPadding", PoleMimicHitPadding);
            PoleMimicRevealStunFrames = Mathf.RoundToInt(JsonRead.Float(s, "poleMimicRevealStunFrames", PoleMimicRevealStunFrames));
            PoleMimicAngerFrames = Mathf.RoundToInt(JsonRead.Float(s, "poleMimicAngerFrames", PoleMimicAngerFrames));
            CounterEnabled = JsonRead.Bool(s, "counterEnabled", CounterEnabled);
            CounterDamage = JsonRead.Float(s, "counterDamage", CounterDamage);
            CounterStunFrames = Mathf.RoundToInt(JsonRead.Float(s, "counterStunFrames", CounterStunFrames));
            CounterKnockback = JsonRead.Float(s, "counterKnockback", CounterKnockback);
            CounterPush = JsonRead.Float(s, "counterPush", CounterPush);
            CounterPushUp = JsonRead.Float(s, "counterPushUp", CounterPushUp);
            CounterCooldownSeconds = JsonRead.Float(s, "counterCooldownSeconds", CounterCooldownSeconds);
            CounterSoundVolume = JsonRead.Float(s, "counterSoundVolume", CounterSoundVolume);
            DropBugEnabled = JsonRead.Bool(s, "dropBugEnabled", DropBugEnabled);
            DropBugStunTicks = Mathf.RoundToInt(JsonRead.Float(s, "dropBugStunTicks", DropBugStunTicks));
            CentipedeShockBufferEnabled = JsonRead.Bool(s, "centipedeShockBufferEnabled", CentipedeShockBufferEnabled);
            CentipedeShockStunTicks = Mathf.RoundToInt(JsonRead.Float(s, "centipedeShockStunTicks", CentipedeShockStunTicks));
            StrugglePressesRequired = Mathf.RoundToInt(JsonRead.Float(s, "strugglePressesRequired", StrugglePressesRequired));
            StruggleWindowSeconds = JsonRead.Float(s, "struggleWindowSeconds", StruggleWindowSeconds);
            StruggleStunFrames = Mathf.RoundToInt(JsonRead.Float(s, "struggleStunFrames", StruggleStunFrames));
            StruggleSoundVolume = JsonRead.Float(s, "struggleSoundVolume", StruggleSoundVolume);
            DaddyEnabled = JsonRead.Bool(s, "daddyEnabled", DaddyEnabled);
            DaddyCoreDamageScale = JsonRead.Float(s, "daddyCoreDamageScale", DaddyCoreDamageScale);
            DaddyTentacleDamageScale = JsonRead.Float(s, "daddyTentacleDamageScale", DaddyTentacleDamageScale);
            DaddyCoreHealth = JsonRead.Float(s, "daddyCoreHealth", DaddyCoreHealth);
            DaddyCoreStunFrames = Mathf.RoundToInt(JsonRead.Float(s, "daddyCoreStunFrames", DaddyCoreStunFrames));
            DaddyTentacleStunFrames = Mathf.RoundToInt(JsonRead.Float(s, "daddyTentacleStunFrames", DaddyTentacleStunFrames));
            DaddyTentacleBodyStunFrames = Mathf.RoundToInt(JsonRead.Float(s, "daddyTentacleBodyStunFrames", DaddyTentacleBodyStunFrames));
            DaddyCorruptionLegStunFrames = Mathf.RoundToInt(JsonRead.Float(s, "daddyCorruptionLegStunFrames", DaddyCorruptionLegStunFrames));
            DaddyHitPadding = JsonRead.Float(s, "daddyHitPadding", DaddyHitPadding);
            DaddyCorruptionLegHitPadding = JsonRead.Float(s, "daddyCorruptionLegHitPadding", DaddyCorruptionLegHitPadding);
            DaddyCorruptionBulbHitPadding = JsonRead.Float(s, "daddyCorruptionBulbHitPadding", DaddyCorruptionBulbHitPadding);
            DaddyCorruptionSuppressEnabled = JsonRead.Bool(s, "daddyCorruptionSuppressEnabled", DaddyCorruptionSuppressEnabled);
            DaddyCorruptionSuppressThreshold = JsonRead.Float(s, "daddyCorruptionSuppressThreshold", DaddyCorruptionSuppressThreshold);
            DaddyCorruptionSuppressWindowSeconds = JsonRead.Float(s, "daddyCorruptionSuppressWindowSeconds", DaddyCorruptionSuppressWindowSeconds);
            DaddyCorruptionSuppressSeconds = JsonRead.Float(s, "daddyCorruptionSuppressSeconds", DaddyCorruptionSuppressSeconds);
            DaddyCorruptionSuppressRetractSpeed = JsonRead.Float(s, "daddyCorruptionSuppressRetractSpeed", DaddyCorruptionSuppressRetractSpeed);
            DaddyCorruptionHitSparkColor = JsonRead.ColorValue(s, "daddyCorruptionHitSparkColor", DaddyCorruptionHitSparkColor);
            DaddyCorruptionHitFlashColor = JsonRead.ColorValue(s, "daddyCorruptionHitFlashColor", DaddyCorruptionHitFlashColor);
            DaddyCorruptionHitFlashSize = JsonRead.Float(s, "daddyCorruptionHitFlashSize", DaddyCorruptionHitFlashSize);
            DaddyCorruptionHitFlashLife = JsonRead.Float(s, "daddyCorruptionHitFlashLife", DaddyCorruptionHitFlashLife);
            DaddyCorruptionHitParticles = Mathf.RoundToInt(JsonRead.Float(s, "daddyCorruptionHitParticles", DaddyCorruptionHitParticles));
            DaddyCorruptionHitSoundVolume = JsonRead.Float(s, "daddyCorruptionHitSoundVolume", DaddyCorruptionHitSoundVolume);
            DaddyCorruptionHitSoundPitch = JsonRead.Float(s, "daddyCorruptionHitSoundPitch", DaddyCorruptionHitSoundPitch);
        }

        internal void Validate()
        {
            WormGrassHitPaddingPx = Clamp(WormGrassHitPaddingPx, 0f, 40f);
            WormGrassSuppressRadiusPx = Clamp(WormGrassSuppressRadiusPx, 0f, 600f);
            WormGrassSuppressSeconds = Clamp(WormGrassSuppressSeconds, 0.1f, 30f);
            WormGrassRetractSeconds = Clamp(WormGrassRetractSeconds, 0.05f, 5f);
            WormGrassRestoreSeconds = Clamp(WormGrassRestoreSeconds, 0.05f, 5f);
            SporePlantHitPadding = Clamp(SporePlantHitPadding, 0f, 24f);
            TentaclePlantHitPadding = Clamp(TentaclePlantHitPadding, 0f, 24f);
            TentaclePlantHitStunFrames = Mathf.Clamp(TentaclePlantHitStunFrames, 0, 400);
            TentaclePlantRetractSeconds = Clamp(TentaclePlantRetractSeconds, 0.01f, 10f);
            TentaclePlantSuppressSeconds = Clamp(TentaclePlantSuppressSeconds, 0.01f, 30f);
            TentaclePlantRetractTo = Clamp(TentaclePlantRetractTo, 0f, 1f);
            LeechMeleeRadiusPx = Clamp(LeechMeleeRadiusPx, 1f, 400f);
            LeechClearDamage = Clamp(LeechClearDamage, 0f, 100f);
            LeechClearStunTicks = Mathf.Clamp(LeechClearStunTicks, 0, 400);
            LeechClearKnockback = Clamp(LeechClearKnockback, 0f, 100f);
            LeechRegrabWardSeconds = Clamp(LeechRegrabWardSeconds, 0f, 10f);
            LeechRegrabWardRadiusPx = Clamp(LeechRegrabWardRadiusPx, 0f, 200f);
            LeechGunHitPadding = Clamp(LeechGunHitPadding, 0f, 24f);
            LeechGunAttachedPadding = Clamp(LeechGunAttachedPadding, 0f, 24f);
            LeechGunPointBlankRadiusPx = Clamp(LeechGunPointBlankRadiusPx, 0f, 120f);
            LeechGunDamage = Clamp(LeechGunDamage, 0f, 100f);
            PoleMimicDamageMultiplier = Clamp(PoleMimicDamageMultiplier, 0f, 4f);
            PoleMimicHitPadding = Clamp(PoleMimicHitPadding, 0f, 10f);
            PoleMimicRevealStunFrames = Mathf.Clamp(PoleMimicRevealStunFrames, 0, 400);
            PoleMimicAngerFrames = Mathf.Clamp(PoleMimicAngerFrames, 0, 600);
            CounterDamage = Clamp(CounterDamage, 0f, 10f);
            CounterStunFrames = Mathf.Clamp(CounterStunFrames, 0, 400);
            CounterKnockback = Clamp(CounterKnockback, 0f, 50f);
            CounterPush = Clamp(CounterPush, 0f, 30f);
            CounterPushUp = Clamp(CounterPushUp, 0f, 20f);
            CounterCooldownSeconds = Clamp(CounterCooldownSeconds, 0f, 10f);
            CounterSoundVolume = Clamp(CounterSoundVolume, 0f, 1f);
            DropBugStunTicks = Mathf.Clamp(DropBugStunTicks, 0, 400);
            CentipedeShockStunTicks = Mathf.Clamp(CentipedeShockStunTicks, 0, 400);
            StrugglePressesRequired = Mathf.Clamp(StrugglePressesRequired, 1, 12);
            StruggleWindowSeconds = Clamp(StruggleWindowSeconds, 0.2f, 10f);
            StruggleStunFrames = Mathf.Clamp(StruggleStunFrames, 0, 400);
            StruggleSoundVolume = Clamp(StruggleSoundVolume, 0f, 1f);
            DaddyCoreDamageScale = Clamp(DaddyCoreDamageScale, 0f, 10f);
            DaddyTentacleDamageScale = Clamp(DaddyTentacleDamageScale, 0f, 10f);
            DaddyCoreHealth = Clamp(DaddyCoreHealth, 0.1f, 200f);
            DaddyCoreStunFrames = Mathf.Clamp(DaddyCoreStunFrames, 0, 400);
            DaddyTentacleStunFrames = Mathf.Clamp(DaddyTentacleStunFrames, 0, 400);
            DaddyTentacleBodyStunFrames = Mathf.Clamp(DaddyTentacleBodyStunFrames, 0, 400);
            DaddyCorruptionLegStunFrames = Mathf.Clamp(DaddyCorruptionLegStunFrames, 0, 400);
            DaddyHitPadding = Clamp(DaddyHitPadding, 0f, 24f);
            DaddyCorruptionLegHitPadding = Clamp(DaddyCorruptionLegHitPadding, 0f, 24f);
            DaddyCorruptionBulbHitPadding = Clamp(DaddyCorruptionBulbHitPadding, 0f, 24f);
            DaddyCorruptionSuppressThreshold = Clamp(DaddyCorruptionSuppressThreshold, 0.1f, 100f);
            DaddyCorruptionSuppressWindowSeconds = Clamp(DaddyCorruptionSuppressWindowSeconds, 0.1f, 10f);
            DaddyCorruptionSuppressSeconds = Clamp(DaddyCorruptionSuppressSeconds, 0.1f, 30f);
            DaddyCorruptionSuppressRetractSpeed = Clamp(DaddyCorruptionSuppressRetractSpeed, 0f, 20f);
            DaddyCorruptionHitFlashSize = Clamp(DaddyCorruptionHitFlashSize, 0f, 64f);
            DaddyCorruptionHitFlashLife = Clamp(DaddyCorruptionHitFlashLife, 0f, 1f);
            DaddyCorruptionHitParticles = Mathf.Clamp(DaddyCorruptionHitParticles, 0, 64);
            DaddyCorruptionHitSoundVolume = Clamp(DaddyCorruptionHitSoundVolume, 0f, 1f);
            DaddyCorruptionHitSoundPitch = Clamp(DaddyCorruptionHitSoundPitch, 0.5f, 2f);
        }

        internal string Describe()
        {
            return string.Format(
                CultureInfo.InvariantCulture,
                "antiHazard[on={0} poleMimic={1} tentaclePlantCounter={2} poleDmgScale={3:0.00} hitPad={4:0.0}px revealStun={5}t anger={6}t counter={7} dmg={8:0.00} stun={9}t push={10:0.0} cd={11:0.00}s struggle={12}x/{13:0.00}s daddy={14} coreDmg={15:0.00} tentDmg={16:0.00} coreHp={17:0.0} stun={18}t/{19}t/{20}t]",
                Enabled ? "on" : "off",
                PoleMimicEnabled ? "on" : "off",
                TentaclePlantCounterEnabled ? "on" : "off",
                PoleMimicDamageMultiplier,
                PoleMimicHitPadding,
                PoleMimicRevealStunFrames,
                PoleMimicAngerFrames,
                CounterEnabled ? "on" : "off",
                CounterDamage,
                CounterStunFrames,
                CounterPush,
                CounterCooldownSeconds,
                StrugglePressesRequired,
                StruggleWindowSeconds,
                DaddyEnabled ? "on" : "off",
                DaddyCoreDamageScale,
                DaddyTentacleDamageScale,
                DaddyCoreHealth,
                DaddyCoreStunFrames,
                DaddyTentacleStunFrames,
                DaddyCorruptionLegStunFrames)
                + string.Format(CultureInfo.InvariantCulture,
                    " corruption[bulbPad={0:0.0}px hitPx={1:0} hitParticles={2} hitLife={3:0.00}s hitVol={4:0.00}] suppress[on={5} th={6:0.00} win={7:0.00}s dur={8:0.0}s retract={9:0.0}]",
                    DaddyCorruptionBulbHitPadding,
                    DaddyCorruptionHitFlashSize,
                    DaddyCorruptionHitParticles,
                    DaddyCorruptionHitFlashLife,
                    DaddyCorruptionHitSoundVolume,
                    DaddyCorruptionSuppressEnabled ? "on" : "off",
                    DaddyCorruptionSuppressThreshold,
                    DaddyCorruptionSuppressWindowSeconds,
                    DaddyCorruptionSuppressSeconds,
                    DaddyCorruptionSuppressRetractSpeed)
                + string.Format(CultureInfo.InvariantCulture,
                    " wormGrass[on={0} pad={1:0.0}px radius={2:0}px seconds={3:0.0} retract={4:0.00}s restore={5:0.00}s] tentaclePlantGun[on={6} pad={7:0.0}px stun={8}t retract={9:0.00}s suppress={10:0.00}s to={11:0.00}] sporePlant[on={12} pad={13:0.0}px]",
                    WormGrassEnabled ? "on" : "off", WormGrassHitPaddingPx, WormGrassSuppressRadiusPx,
                    WormGrassSuppressSeconds, WormGrassRetractSeconds, WormGrassRestoreSeconds,
                    TentaclePlantGunEnabled ? "on" : "off",
                    TentaclePlantHitPadding, TentaclePlantHitStunFrames, TentaclePlantRetractSeconds,
                    TentaclePlantSuppressSeconds,
                    TentaclePlantRetractTo, SporePlantEnabled ? "on" : "off", SporePlantHitPadding)
                + string.Format(CultureInfo.InvariantCulture,
                    " leech[on={0} radius={1:0.0}px dmg={2:0.00} stun={3}t knock={4:0.0} ward={5:0.00}s wardRadius={6:0.0}px gunPad={7:0.0}px attachPad={8:0.0}px pointBlank={9:0.0}px gunDmg={10:0.00}]",
                    LeechEnabled ? "on" : "off", LeechMeleeRadiusPx, LeechClearDamage, LeechClearStunTicks,
                    LeechClearKnockback, LeechRegrabWardSeconds, LeechRegrabWardRadiusPx, LeechGunHitPadding,
                    LeechGunAttachedPadding, LeechGunPointBlankRadiusPx, LeechGunDamage)
                + string.Format(CultureInfo.InvariantCulture,
                    " dropBug[on={0} stun={1}t] centipedeShock[on={2} stun={3}t]",
                    DropBugEnabled ? "on" : "off", DropBugStunTicks,
                    CentipedeShockBufferEnabled ? "on" : "off", CentipedeShockStunTicks);
        }

        private static float Clamp(float value, float min, float max)
        {
            if (float.IsNaN(value) || float.IsInfinity(value)) return min;
            return Mathf.Clamp(value, min, max);
        }
    }

    /// <summary>
    /// release / release high-altitude sunrise cycle. Only rooms that mount AboveCloudsView or
    /// RoofTopView (including subclasses) participate, and the automatic trigger additionally
    /// requires the vanilla full-night state (see the reverse-engineering notes for the reverse-engineered
    /// dayNightCounter thresholds: foreground palette night starts at 1320*1.92 = 2534.4 while the
    /// above-clouds sky plates are fully night at 1320*2 = 2640).
    /// release keeps the foreground locked in cold night until progress 0.30, then lets it graze
    /// duskPalette at low weight and arrive at the room's native day palette around 0.62;
    /// paletteBlendStrength remains the final completion point for the optional fade palette
    /// (0.75 by default). duskSkyPeakAlpha caps the dusk sky plate (0.30 by default) so the full
    /// bright-pink plate can never dim the rising day sky; zenithGlowStrength controls the
    /// warm-white top-of-sky diffuse light at the noon peak (0.55 by default, 0.0-1.5).
    /// dynamicLightAngleEnabled expands/rotates the LevelColor shadow vector during the sunrise
    /// (maxShadowOffsetScale caps the low-sun length, 1.6x by default), locks the shortest noon
    /// shadow over 0.62 -> 0.72 and restores the room's native _lightDirAndPixelSize by 1.0.
    /// </summary>
    internal sealed class SunriseConfig
    {
        internal bool Enabled = true;
        internal float NightSurviveSeconds = 90f;
        internal float SunriseDurationSeconds = 180f;
        internal float PreviewDurationSeconds = 18f;
        internal float PaletteBlendStrength = 0.75f;
        internal bool RewardFullPips = true;
        internal bool DynamicLightAngleEnabled = true;
        internal float MaxShadowOffsetScale = 1.6f;
        internal float DuskSkyPeakAlpha = 0.30f;
        internal float ZenithGlowStrength = 0.55f;
        // release: destructive/lifecycle switches for the automatic sunrise.
        // resetRainCycleOnComplete: after an automatic sunrise, start a real new rain cycle
        //   (timer/dayNightCounter=0, fresh sunDownStartTime, GlobalRain death-rain clean-up,
        //   RainMeter.ResetHalfTime). Preview (F7) is always non-destructive.
        // crossRoomNightTimer: accumulate the full-night wait across every qualifying high-altitude
        //   room of the same (game, character, cycleNumber), pausing in indoor rooms instead of
        //   clearing the accumulated seconds.
        // nightCountdownRingEnabled: draw the 12-dot night wait/sunrise ring beside the bottom-left HUD.
        internal bool ResetRainCycleOnComplete = true;
        internal bool CrossRoomNightTimer = true;
        internal bool NightCountdownRingEnabled = true;

        internal void Apply(Dictionary<string, object> s)
        {
            if (s == null) return;
            Enabled = JsonRead.Bool(s, "enabled", Enabled);
            NightSurviveSeconds = JsonRead.Float(s, "nightSurviveSeconds", NightSurviveSeconds);
            SunriseDurationSeconds = JsonRead.Float(s, "sunriseDurationSeconds", SunriseDurationSeconds);
            PreviewDurationSeconds = JsonRead.Float(s, "previewDurationSeconds", PreviewDurationSeconds);
            PaletteBlendStrength = JsonRead.Float(s, "paletteBlendStrength", PaletteBlendStrength);
            RewardFullPips = JsonRead.Bool(s, "rewardFullPips", RewardFullPips);
            DynamicLightAngleEnabled = JsonRead.Bool(s, "dynamicLightAngleEnabled", DynamicLightAngleEnabled);
            MaxShadowOffsetScale = JsonRead.Float(s, "maxShadowOffsetScale", MaxShadowOffsetScale);
            DuskSkyPeakAlpha = JsonRead.Float(s, "duskSkyPeakAlpha", DuskSkyPeakAlpha);
            ZenithGlowStrength = JsonRead.Float(s, "zenithGlowStrength", ZenithGlowStrength);
            ResetRainCycleOnComplete = JsonRead.Bool(s, "resetRainCycleOnComplete", ResetRainCycleOnComplete);
            CrossRoomNightTimer = JsonRead.Bool(s, "crossRoomNightTimer", CrossRoomNightTimer);
            NightCountdownRingEnabled = JsonRead.Bool(s, "nightCountdownRingEnabled", NightCountdownRingEnabled);
        }

        internal void Validate()
        {
            NightSurviveSeconds = Clamp(NightSurviveSeconds, 1f, 3600f);
            SunriseDurationSeconds = Clamp(SunriseDurationSeconds, 1f, 1200f);
            PreviewDurationSeconds = Clamp(PreviewDurationSeconds, 1f, 600f);
            PaletteBlendStrength = Clamp(PaletteBlendStrength, 0.1f, 1f);
            MaxShadowOffsetScale = Clamp(MaxShadowOffsetScale, 1f, 2.5f);
            DuskSkyPeakAlpha = Clamp(DuskSkyPeakAlpha, 0f, 1f);
            ZenithGlowStrength = Clamp(ZenithGlowStrength, 0f, 1.5f);
        }

        internal string Describe()
        {
            return string.Format(CultureInfo.InvariantCulture,
                "sunrise[on={0} survive={1:0.0}s show={2:0.0}s preview={3:0.0}s palette={4:0.00} reward={5} lightAngle={6} shadow={7:0.00}x duskSky={8:0.00} zenithGlow={9:0.00} resetCycle={10} crossRoom={11} ring={12}]",
                Enabled ? "on" : "off", NightSurviveSeconds, SunriseDurationSeconds,
                PreviewDurationSeconds, PaletteBlendStrength, RewardFullPips ? "on" : "off",
                DynamicLightAngleEnabled ? "on" : "off", MaxShadowOffsetScale,
                DuskSkyPeakAlpha, ZenithGlowStrength, ResetRainCycleOnComplete ? "on" : "off",
                CrossRoomNightTimer ? "on" : "off", NightCountdownRingEnabled ? "on" : "off");
        }

        private static float Clamp(float value, float min, float max)
        {
            if (float.IsNaN(value) || float.IsInfinity(value)) return min;
            return Mathf.Clamp(value, min, max);
        }
    }

    internal sealed class RWConfig
    {
        internal const string DefaultJson = @"{
  ""movement"": {
    ""enabled"": true,
    ""moveSpeedMultiplier"": 1.35,
    ""accelerationMultiplier"": 1.6,
    ""brakeMultiplier"": 1.6,
    ""jumpVelocityMultiplier"": 1.25,
    ""baseRunSpeed"": 4.2,
    ""baseGroundAcceleration"": 2.4,
    ""groundFriction"": 0.5,
    ""sprintEnabled"": true,
    ""sprintSpeedMultiplier"": 1.5,
    ""sprintAccelerationMultiplier"": 2.2,
    ""sprintJumpHorizBoost"": 4.6,
    ""sprintJumpVertMultiplier"": 0.94,
    ""sprintLogIntervalSeconds"": 0.8,
    ""instantJumpEnabled"": true,
    ""instantJumpBoostMultiplier"": 1.0,
    ""disableCrouchChargeJump"": true
  },
  ""zeroG"": {
    ""enabled"": true,
    ""swimAccel"": 0.28,
    ""swimMaxSpeed"": 3.2,
    ""maxRoomGravity"": 0.1,
    ""logIntervalSeconds"": 1.0
  },
  ""grab"": {
    ""enabled"": true,
    ""flyGrabRadius"": 45.0,
    ""flyGrabNarrowRadius"": 24.0,
    ""itemGrabExtraRadius"": 25.0,
    ""removeStorySwarmPenalty"": true
  },
  ""ledge"": {
    ""enabled"": true,
    ""grabWindowPixels"": 14.0,
    ""assistWindowPixels"": 36.0,
    ""climbAssistVelocity"": 1.1,
    ""climbAssistWallPush"": 0.3,
    ""upKeyEnabled"": true,
    ""upGrabWindowPixels"": 26.0,
    ""upAssistWindowPixels"": 64.0,
    ""upClimbAssistVelocity"": 1.6,
    ""upClimbAssistWallPush"": 0.5,
    ""poleGrabWindowPixels"": 12.0,
    ""polePullSpeed"": 1.2,
    ""poleClimbAssistVelocity"": 0.35
  },
  ""gun"": {
    ""enabled"": true,
    ""cooldownSeconds"": 0.22,
    ""range"": 750.0,
    ""damage"": 1.5,
    ""knockback"": 28.0,
    ""stunBonus"": 10.0,
    ""muzzleOffset"": 10.0,
    ""tracerFadeSeconds"": 0.6,
    ""tracerAlpha"": 0.55,
    ""tracerThickness"": 1.5
  },
  ""gunVisual"": {
    ""enabled"": true,
    ""scale"": 1.0,
    ""orbitRadius"": 13.0,
    ""recoilKickPx"": 5.0,
    ""recoilRecoverySeconds"": 0.12,
    ""muzzleFlashDuration"": 0.06,
    ""muzzleFlashSize"": 11.0,
    ""muzzleFlashColor"": ""#FFD35A"",
    ""muzzleFlashCoreSize"": 5.0,
    ""muzzleFlashCoreColor"": ""#FFFFFF"",
    ""muzzleFlashRotation"": 45.0,
    ""muzzleFlashWorldPx"": 11.0,
    ""muzzleFlashCoreWorldPx"": 5.0,
    ""muzzleOffsetPx"": 8.0,
    ""hideInTunnels"": true,
    ""outlineEnabled"": true,
    ""outlineColor"": ""#FFF3D0A6"",
    ""outlineOffsetPx"": 1.0,
    ""outlineWorldPx"": 1.0,
    ""brightness"": 1.12
  },
  ""antiHazard"": {
    ""enabled"": true,
    ""poleMimicEnabled"": true,
    ""tentaclePlantCounterEnabled"": true,
    ""poleMimicDamageMultiplier"": 0.30,
    ""poleMimicHitPadding"": 1.5,
    ""poleMimicRevealStunFrames"": 45,
    ""poleMimicAngerFrames"": 120,
    ""counterEnabled"": true,
    ""counterDamage"": 0.6,
    ""counterStunFrames"": 60,
    ""counterKnockback"": 6.0,
    ""counterPush"": 8.0,
    ""counterPushUp"": 2.5,
    ""counterCooldownSeconds"": 1.2,
    ""counterSoundVolume"": 0.6,
    ""dropBugEnabled"": true,
    ""dropBugStunTicks"": 40,
    ""centipedeShockBufferEnabled"": true,
    ""centipedeShockStunTicks"": 35,
    ""strugglePressesRequired"": 3,
    ""struggleWindowSeconds"": 1.6,
    ""struggleStunFrames"": 30,
    ""struggleSoundVolume"": 0.4,
    ""daddyEnabled"": true,
    ""daddyCoreDamageScale"": 1.0,
    ""daddyTentacleDamageScale"": 0.55,
    ""daddyCoreHealth"": 8.0,
    ""daddyCoreStunFrames"": 18,
    ""daddyTentacleStunFrames"": 40,
    ""daddyTentacleBodyStunFrames"": 8,
    ""daddyCorruptionLegStunFrames"": 40,
    ""daddyHitPadding"": 3.0,
    ""daddyCorruptionLegHitPadding"": 2.0,
    ""daddyCorruptionBulbHitPadding"": 4.0,
    ""daddyCorruptionHitSparkColor"": ""#9B7BFF"",
    ""daddyCorruptionHitFlashColor"": ""#CFC2FF"",
    ""daddyCorruptionHitFlashSize"": 14.0,
    ""daddyCorruptionHitFlashLife"": 0.10,
    ""daddyCorruptionHitParticles"": 14,
    ""daddyCorruptionHitSoundVolume"": 0.55,
    ""daddyCorruptionHitSoundPitch"": 1.08,
    ""daddyCorruptionSuppressEnabled"": true,
    ""daddyCorruptionSuppressThreshold"": 2.7,
    ""daddyCorruptionSuppressWindowSeconds"": 2.2,
    ""daddyCorruptionSuppressSeconds"": 7.0,
    ""daddyCorruptionSuppressRetractSpeed"": 3.0,
    ""wormGrassEnabled"": true,
    ""wormGrassHitPaddingPx"": 6.0,
    ""wormGrassSuppressRadiusPx"": 90.0,
    ""wormGrassSuppressSeconds"": 6.0,
    ""wormGrassRetractSeconds"": 0.35,
    ""wormGrassRestoreSeconds"": 0.50,
    ""tentaclePlantGunEnabled"": true,
    ""tentaclePlantHitPadding"": 1.5,
    ""tentaclePlantHitStunFrames"": 45,
    ""tentaclePlantRetractSeconds"": 0.35,
    ""tentaclePlantSuppressSeconds"": 5.0,
    ""tentaclePlantRetractTo"": 0.30,
    ""sporePlantEnabled"": true,
    ""sporePlantHitPadding"": 4.0,
    ""leechEnabled"": true,
    ""leechMeleeRadiusPx"": 72.0,
    ""leechClearDamage"": 1.0,
    ""leechClearStunTicks"": 60,
    ""leechClearKnockback"": 9.0,
    ""leechRegrabWardSeconds"": 1.5,
    ""leechRegrabWardRadiusPx"": 24.0,
    ""leechGunHitPadding"": 2.0,
    ""leechGunAttachedPadding"": 8.0,
    ""leechGunPointBlankRadiusPx"": 28.0,
    ""leechGunDamage"": 1.0
  },
  ""throw"": {
    ""aim360Enabled"": true,
    ""horizontalSnapDegrees"": 14.0
  },
  ""crosshair"": {
    ""enabled"": true,
    ""color"": ""#FFFFFF"",
    ""outline"": true,
    ""outlineColor"": ""#000000CC"",
    ""size"": 6.0,
    ""thickness"": 2.0,
    ""gap"": 2.0,
    ""hideSystemCursor"": true,
    ""kickPixels"": 2.5,
    ""kickSeconds"": 0.14
  },
  ""hitFx"": {
    ""enabled"": true,
    ""wallParticles"": 7,
    ""creatureParticles"": 12,
    ""lifeMin"": 0.15,
    ""lifeMax"": 0.22,
    ""speedMin"": 45.0,
    ""speedMax"": 150.0,
    ""spread"": 0.85,
    ""upBias"": 0.15,
    ""gravity"": 200.0,
    ""drag"": 4.0,
    ""sizeMin"": 1.5,
    ""sizeMax"": 2.5,
    ""wallColor"": ""#FFF1D0"",
    ""wallFlashColor"": ""#FFF7E0"",
    ""wallFlashSize"": 5.0,
    ""wallFlashLife"": 0.07,
    ""creatureColor"": ""#FF4A3D"",
    ""creatureFlashColor"": ""#FFFFFF"",
    ""creatureFlashSize"": 12.0,
    ""creatureFlashLife"": 0.09,
    ""outline"": true,
    ""outlineColor"": ""#000000B3"",
    ""outlinePadding"": 1.0,
    ""soundEnabled"": true,
    ""wallSoundVolume"": 0.4,
    ""creatureSoundVolume"": 0.55
  },
  ""melee"": {
    ""enabled"": true,
    ""cooldownSeconds"": 0.38,
    ""radiusPx"": 56.0,
    ""arcHalfAngleDegrees"": 55.0,
    ""damage"": 0.55,
    ""knockback"": 11.5,
    ""stunTicks"": 24,
    ""plantStunTicks"": 30,
    ""fxFrames"": 4,
    ""fxDurationSeconds"": 0.14,
    ""fxColor"": ""#FFF2C8FF"",
    ""fxOutlineColor"": ""#000000CC"",
    ""fxOutlineThicknessPx"": 1.0,
    ""fxSpriteSizePx"": 3.0,
    ""swingSoundVolume"": 0.5,
    ""hitSoundVolume"": 0.6,
    ""logIntervalSeconds"": 0.25
  },
  ""weapons"": {
    ""enabled"": true,
    ""defaultWeapon"": ""pistol"",
    ""reserveCapMultiplier"": 2.0,
    ""wheelTapThresholdSeconds"": 0.18,
    ""wheelDeadzonePixels"": 24.0,
    ""wheelRadiusPixels"": 110.0,
    ""muzzleLightEnabled"": true,
    ""muzzleLightRadiusScale"": 1.35,
    ""muzzleLightTicks"": 7,
    ""muzzleLightAlpha"": 0.85,
    ""muzzleLightColor"": ""#FFAA52"",
    ""entries"": [
      {
        ""id"": ""pistol"",
        ""name"": ""PISTOL"",
        ""sprite"": ""pistol"",
        ""magazineSize"": 12,
        ""reserveAmmo"": 48,
        ""fireRate"": 0.22,
        ""damage"": 1.2,
        ""reloadTime"": 1.0,
        ""pellets"": 1,
        ""spreadDegrees"": 0.0,
        ""knockback"": 28.0,
        ""stunBonus"": 10.0,
        ""range"": 750.0,
        ""falloffStartPx"": 320.0,
        ""falloffEndPx"": 680.0,
        ""minDamageMultiplier"": 0.55,
        ""automatic"": false,
        ""muzzleOffsetPx"": 8.0,
        ""muzzleLightRadius"": 140.0,
        ""visualScale"": 1.05,
        ""displayWidthWorldPx"": 14.5,
        ""pivotPx"": [7, 4],
        ""muzzlePx"": [24, 3],
        ""contentRectPx"": [0, 0, 24, 12],
        ""bodySprite"": ""pistol_body"",
        ""partSprite"": ""pistol_slide"",
        ""mechanism"": ""slide"",
        ""mechTravelPx"": 3.0,
        ""mechDelayMs"": 0.0,
        ""mechBackMs"": 30.0,
        ""mechHoldMs"": 0.0,
        ""mechReturnMs"": 55.0,
        ""lockBackOnEmpty"": true,
        ""pumpOnReload"": false,
        ""shootPitch"": 1.0,
        ""shootVolume"": 1.0,
        ""shootPitchJitter"": 0.03,
        ""shellColor"": ""#D9A441"",
        ""shootSound"": ""pistol_shoot.wav"",
        ""reloadSound"": ""pistol_reload.wav"",
        ""reloadStartSound"": """",
        ""reloadInsertSound"": """",
        ""emptySound"": ""clip_empty.wav""
      },
      {
        ""id"": ""shotgun"",
        ""name"": ""SHOTGUN"",
        ""sprite"": ""shotgun"",
        ""magazineSize"": 4,
        ""reserveAmmo"": 16,
        ""fireRate"": 0.55,
        ""damage"": 0.75,
        ""reloadTime"": 1.3,
        ""pellets"": 5,
        ""spreadDegrees"": 10.0,
        ""knockback"": 32.0,
        ""stunBonus"": 8.0,
        ""range"": 520.0,
        ""falloffStartPx"": 180.0,
        ""falloffEndPx"": 420.0,
        ""minDamageMultiplier"": 0.38,
        ""automatic"": false,
        ""muzzleOffsetPx"": 14.0,
        ""muzzleLightRadius"": 210.0,
        ""visualScale"": 1.05,
        ""displayWidthWorldPx"": 24.0,
        ""pivotPx"": [11, 5],
        ""muzzlePx"": [36, 3],
        ""contentRectPx"": [0, 1, 36, 10],
        ""bodySprite"": ""shotgun_body"",
        ""partSprite"": ""shotgun_pump"",
        ""mechanism"": ""pump"",
        ""mechTravelPx"": 4.0,
        ""mechDelayMs"": 110.0,
        ""mechBackMs"": 55.0,
        ""mechHoldMs"": 25.0,
        ""mechReturnMs"": 90.0,
        ""lockBackOnEmpty"": false,
        ""pumpOnReload"": true,
        ""shootPitch"": 1.0,
        ""shootVolume"": 1.0,
        ""shootPitchJitter"": 0.03,
        ""shellColor"": ""#8E2F2F"",
        ""shootSound"": ""shotgun_shoot.wav"",
        ""reloadSound"": ""shotgun_reload_close.wav"",
        ""reloadStartSound"": ""shotgun_reload_open.wav"",
        ""reloadInsertSound"": ""shotgun_reload_insert.wav"",
        ""emptySound"": ""clip_empty.wav""
      },
      {
        ""id"": ""rifle"",
        ""name"": ""RIFLE"",
        ""sprite"": ""rifle"",
        ""magazineSize"": 24,
        ""reserveAmmo"": 72,
        ""fireRate"": 0.11,
        ""damage"": 0.9,
        ""reloadTime"": 1.2,
        ""pellets"": 1,
        ""spreadDegrees"": 0.0,
        ""knockback"": 16.0,
        ""stunBonus"": 6.0,
        ""range"": 780.0,
        ""falloffStartPx"": 560.0,
        ""falloffEndPx"": 780.0,
        ""minDamageMultiplier"": 0.80,
        ""automatic"": true,
        ""muzzleOffsetPx"": 15.0,
        ""muzzleLightRadius"": 165.0,
        ""visualScale"": 1.05,
        ""displayWidthWorldPx"": 26.5,
        ""pivotPx"": [13, 5],
        ""muzzlePx"": [40, 6],
        ""contentRectPx"": [0, 3, 40, 14],
        ""bodySprite"": ""rifle_body"",
        ""partSprite"": ""rifle_bolt"",
        ""mechanism"": ""bolt"",
        ""mechTravelPx"": 3.0,
        ""mechDelayMs"": 0.0,
        ""mechBackMs"": 25.0,
        ""mechHoldMs"": 0.0,
        ""mechReturnMs"": 40.0,
        ""lockBackOnEmpty"": false,
        ""pumpOnReload"": false,
        ""shootPitch"": 1.0,
        ""shootVolume"": 1.0,
        ""shootPitchJitter"": 0.03,
        ""shellColor"": ""#D9A441"",
        ""shootSound"": ""rifle_shoot.wav"",
        ""reloadSound"": ""rifle_reload.wav"",
        ""reloadStartSound"": """",
        ""reloadInsertSound"": """",
        ""emptySound"": ""clip_empty.wav""
      }
    ]
  },
  ""armor"": {
    ""enabled"": true,
    ""lizardHeadDamageMultiplier"": 0.25,
    ""lizardHeadStunMultiplier"": 0.30,
    ""lizardHeadShotgunCloseStunTicks"": 8,
    ""lizardRicochetColor"": ""#FFD27AFF"",
    ""lizardRicochetFlashColor"": ""#FFE9B0FF"",
    ""lizardRicochetParticles"": 10,
    ""vultureMaskDropThreshold"": 1.8,
    ""vultureMaskCloseShotgunDrop"": true,
    ""vultureMaskRicochetColor"": ""#FFD27AFF"",
    ""vultureMaskRicochetFlashColor"": ""#FFE9B0FF"",
    ""vultureMaskRicochetParticles"": 12,
    ""centipedeShellDurability"": 1.2,
    ""centipedeShellDamageMultiplier"": 0.45,
    ""centipedeShellBreakColor"": ""#E0F2FFFF"",
    ""centipedeShellBreakFlashColor"": ""#FFFFFFFF"",
    ""centipedeShellBreakParticles"": 12,
    ""logIntervalSeconds"": 0.12
  },
  ""loot"": {
    ""enabled"": true,
    ""killAmmoChance"": 0.5,
    ""killAmmoPityKills"": 4,
    ""killAmmoMin"": 1,
    ""killAmmoMax"": 2,
    ""ammoShortageExponent"": 2.0,
    ""ammoHeldBias"": 0.15,
    ""ammoHeldBiasMaxSpread"": 0.15,
    ""ammoHeldBiasMinFill"": 0.5,
    ""medkitChance"": 0.06,
    ""medkitPityKills"": 12,
    ""medkitMin"": 1,
    ""medkitMax"": 1,
    ""lowHealthPipsThreshold"": 1,
    ""lowHealthMedkitChance"": 0.4,
    ""lowHealthMedkitPityKills"": 3,
    ""physicalDropsEnabled"": true,
    ""dropPickupRadiusPx"": 38.0,
    ""dropLifetimeSeconds"": 45.0,
    ""dropGravity"": 0.55,
    ""dropBounce"": 0.35,
    ""dropAbyssAutoCollectY"": -120.0
  },
  ""audio"": {
    ""enabled"": true,
    ""masterVolume"": 0.9,
    ""shotVolume"": 0.85,
    ""reloadVolume"": 0.7,
    ""emptyVolume"": 0.55,
    ""healVolume"": 0.7,
    ""fallbackToVanilla"": true
  },
  ""health"": {
    ""enabled"": true,
    ""maxHealth"": 100.0,
    ""healthSegments"": 3,
    ""initialMedkits"": 2,
    ""invulnerableSeconds"": 1.25,
    ""explosiveSpearInvulnSeconds"": 3.0,
    ""interruptPush"": 6.5,
    ""interruptPushUp"": 2.2,
    ""interruptSoundVolume"": 0.6,
    ""violenceWindowSeconds"": 1.0,
    ""grabberStunTicks"": 40,
    ""releaseGraspsOnBuffer"": true,
    ""heldGrabBypassWindow"": true,
    ""pitRescueEnabled"": true,
    ""pitRescueInvulnerableSeconds"": 1.25,
    ""pitRescueEdgeInsetPx"": 14.0,
    ""pitRescueTriggerMarginPx"": 120.0,
    ""pitRescueMinPips"": 2,
    ""pitRescueBeamEnabled"": true,
    ""pitRescueEntryFallbackEnabled"": true,
    ""pitRescueBeamGroundMaxDistancePx"": 300.0,
    ""fallImpactEnabled"": true,
    ""fallImpactStunTicks"": 28,
    ""universalLethalBufferEnabled"": true,
    ""universalLethalBufferStunTicks"": 40,
    ""universalLethalBufferStunRadiusPx"": 80.0,
    ""vultureBufferStunTicks"": 60,
    ""vultureBufferPush"": 11.0,
    ""vultureBufferPushUp"": 3.5,
    ""antiDenDragEnabled"": true,
    ""antiDenDragHoldSeconds"": 0.8,
    ""antiDenDragStunTicks"": 45
  },
  ""corpsePassThrough"": {
    ""enabled"": true,
    ""openAreaDelaySeconds"": 2.0,
    ""tunnelDelaySeconds"": 0.5
  },
  ""scavengerHeadshot"": {
    ""enabled"": true,
    ""goreEnabled"": true,
    ""headHitPadPx"": 4.5,
    ""particleCount"": 16,
    ""soundEnabled"": true
  },
  ""corpseCarving"": {
    ""enabled"": true,
    ""holdStartDelaySeconds"": 0.20,
    ""carveDurationSeconds"": 0.85,
    ""carveRadiusPx"": 54.0,
    ""largeMassThreshold"": 2.5,
    ""smallFoodGain"": 1,
    ""largeFoodGain"": 2,
    ""respectDietRules"": true
  },
  ""hud"": {
    ""enabled"": true,
    ""marginX"": 30.0,
    ""marginY"": 100.0,
    ""panelWidth"": 250.0,
    ""panelHeight"": 110.0,
    ""labelScale"": 0.55,
    ""inventoryMargin"": 18.0,
    ""fontSize"": 15.0,
    ""titleFontSize"": 16.0,
    ""wheelFontSize"": 19.0,
    ""hintFontSize"": 12.0,
    ""inventoryFontSize"": 14.0,
    ""textShadowPx"": 1.0,
    ""toastSeconds"": 1.6,
    ""toastOffsetY"": 58.0,
    ""autoFadeEnabled"": true,
    ""idleAlpha"": 0.45,
    ""activeHoldSeconds"": 4.0,
    ""backdropAlpha"": 0.42,
    ""threatPulseIgnoreDeadOnly"": true,
    ""language"": ""auto"",
    ""backgroundColor"": ""#00000099"",
    ""borderColor"": ""#FFFFFF33"",
    ""textColor"": ""#F2F2E8FF"",
    ""accentColor"": ""#FFD86BFF"",
    ""healthColor"": ""#7BE38AFF"",
    ""healthLowColor"": ""#E85A4FFF"",
    ""warningColor"": ""#FF9B5AFF"",
    ""meterBackColor"": ""#FFFFFF29"",
    ""inventoryBackgroundColor"": ""#000000BF"",
    ""wheelBackdropColor"": ""#0000008C"",
    ""wheelChipColor"": ""#1A1A1ACC"",
    ""wheelHighlightColor"": ""#FFD86BCC"",
    ""wheelHighlightTextColor"": ""#1A1205FF""
  },
  ""sprintFx"": {
    ""enabled"": true,
    ""intervalFrames"": 4,
    ""dotsMin"": 1,
    ""dotsMax"": 2,
    ""lifeSeconds"": 0.35,
    ""alpha"": 0.22,
    ""sizePx"": 1.4,
    ""color"": ""#E8E4D8"",
    ""gravity"": 30.0,
    ""drag"": 2.0,
    ""upSpeed"": 10.0,
    ""backSpeed"": 18.0
  },
  ""shellFx"": {
    ""enabled"": true,
    ""widthPx"": 3.0,
    ""heightPx"": 2.0,
    ""lifeSeconds"": 1.0,
    ""fadeSeconds"": 0.28,
    ""gravity"": 900.0,
    ""ejectSpeed"": 130.0,
    ""ejectUp"": 120.0,
    ""spinDegreesPerSecond"": 720.0,
    ""restitution"": 0.45,
    ""drag"": 0.5,
    ""groundFriction"": 0.65
  },
  ""bottomEdgeIndicator"": {
    ""enabled"": true,
    ""bandHeightPx"": 8.0,
    ""dashLengthPx"": 5.0,
    ""dashGapPx"": 7.0,
    ""dashHeightPx"": 1.0,
    ""abyssColor"": ""#8F1414FF"",
    ""abyssAlpha"": 0.2,
    ""abyssNearAlpha"": 0.42,
    ""abyssNearDistancePx"": 110.0,
    ""abyssDashAlpha"": 0.3,
    ""arrowColor"": ""#C7F0E4FF"",
    ""arrowMinAlpha"": 0.12,
    ""arrowMaxAlpha"": 0.36,
    ""arrowSizePx"": 8.0,
    ""arrowThicknessPx"": 2.0,
    ""arrowPulseHz"": 0.55,
    ""arrowBottomPx"": 2.0,
    ""outlineEnabled"": true,
    ""outlineColor"": ""#0A0505FF"",
    ""outlineAlpha"": 0.7,
    ""outlineThicknessPx"": 1.0,
    ""maxSegments"": 64
  },
  ""ecoAi"": {
    ""enabled"": true,
    ""gunshotNoiseStrength"": 1100.0,
    ""gunshotNoiseInteresting"": 1.0,
    ""fleeOnGunHitEnabled"": true,
    ""fleeHealthThreshold"": 0.55,
    ""fleeTriggerRadiusPx"": 700.0,
    ""fleeThreatWeightMultiplier"": 1.8,
    ""fleePreyWeightMultiplier"": 0.2,
    ""fleeThreatPointSeverity"": 1.5,
    ""fleeRunSpeed"": 0.95,
    ""fleeRepathSeconds"": 0.5,
    ""fleeSampleCount"": 24,
    ""unstuckEnabled"": true,
    ""unstuckIntentSeconds"": 2.5,
    ""unstuckMoveResetPx"": 6.0,
    ""unstuckRepathRadiusTiles"": 10,
    ""unstuckPushHorizontal"": 1.2,
    ""unstuckPushUp"": 1.8,
    ""unstuckCooldownSeconds"": 3.0,
    ""unstuckLogIntervalSeconds"": 3.0
  },
  ""debugSpawner"": {
    ""enabled"": true,
    ""toggleKey"": ""F7""
  },
  ""controls"": {
    ""overrideEnabled"": true,
    ""moveUpKey"": ""W"",
    ""moveUpAltKey"": ""UpArrow"",
    ""moveDownKey"": ""S"",
    ""moveDownAltKey"": ""DownArrow"",
    ""moveLeftKey"": ""A"",
    ""moveLeftAltKey"": ""LeftArrow"",
    ""moveRightKey"": ""D"",
    ""moveRightAltKey"": ""RightArrow"",
    ""jumpKey"": ""Space"",
    ""jumpAltKey"": """",
    ""pickupKey"": ""E"",
    ""pickupAltKey"": ""RightControl"",
    ""throwKey"": ""Q"",
    ""throwAltKey"": """",
    ""mapKey"": ""Tab"",
    ""mapAltKey"": ""Mouse2"",
    ""fireKey"": ""Mouse0"",
    ""fireAltKey"": """",
    ""reloadKey"": ""R"",
    ""reloadAltKey"": ""Mouse1"",
    ""meleeKey"": ""F"",
    ""meleeAltKey"": ""F3"",
    ""specialKey"": """",
    ""specialAltKey"": """",
    ""toggleWeaponsKey"": ""F6"",
    ""toggleWeaponsAltKey"": """",
    ""sprintKey"": ""LeftShift"",
    ""sprintAltKey"": """",
    ""healKey"": ""V"",
    ""healAltKey"": ""H"",
    ""weaponWheelKey"": ""G"",
    ""weaponWheelAltKey"": ""F2"",
    ""inventoryKey"": ""B"",
    ""inventoryAltKey"": ""RightAlt"",
    ""weapon1Key"": ""Alpha1"",
    ""weapon1AltKey"": """",
    ""weapon2Key"": ""Alpha2"",
    ""weapon2AltKey"": """",
    ""weapon3Key"": ""Alpha3"",
    ""weapon3AltKey"": """"
  },
  ""sunrise"": {
    ""enabled"": true,
    ""nightSurviveSeconds"": 90.0,
    ""sunriseDurationSeconds"": 180.0,
    ""previewDurationSeconds"": 18.0,
    ""paletteBlendStrength"": 0.75,
    ""rewardFullPips"": true,
    ""dynamicLightAngleEnabled"": true,
    ""maxShadowOffsetScale"": 1.6,
    ""duskSkyPeakAlpha"": 0.30,
    ""zenithGlowStrength"": 0.55,
    ""resetRainCycleOnComplete"": true,
    ""crossRoomNightTimer"": true,
    ""nightCountdownRingEnabled"": true
  }
}
";

        internal MovementConfig Movement = new MovementConfig();
        internal ZeroGConfig ZeroG = new ZeroGConfig();
        internal DebugSpawnerConfig DebugSpawner = new DebugSpawnerConfig();
        internal GrabConfig Grab = new GrabConfig();
        internal LedgeConfig Ledge = new LedgeConfig();
        internal GunConfig Gun = new GunConfig();
        internal GunVisualConfig GunVisual = new GunVisualConfig();
        internal AntiHazardConfig AntiHazard = new AntiHazardConfig();
        internal ThrowConfig Throw = new ThrowConfig();
        internal CrosshairConfig Crosshair = new CrosshairConfig();
        internal HitFxConfig HitFx = new HitFxConfig();
        internal MeleeConfig Melee = new MeleeConfig();
        internal ArmorConfig Armor = new ArmorConfig();
        internal WeaponsConfig Weapons = new WeaponsConfig();
        internal LootConfig Loot = new LootConfig();
        internal AudioConfig Audio = new AudioConfig();
        internal HealthConfig Health = new HealthConfig();
        internal CorpsePassThroughConfig CorpsePassThrough = new CorpsePassThroughConfig();
        internal ScavengerHeadshotConfig ScavengerHeadshot = new ScavengerHeadshotConfig();
        internal CorpseCarvingConfig CorpseCarving = new CorpseCarvingConfig();
        internal HudConfig Hud = new HudConfig();
        internal SprintFxConfig SprintFx = new SprintFxConfig();
        internal ShellFxConfig ShellFx = new ShellFxConfig();
        internal BottomEdgeIndicatorConfig BottomEdgeIndicator = new BottomEdgeIndicatorConfig();
        internal EcoAiConfig EcoAi = new EcoAiConfig();
        internal SunriseConfig Sunrise = new SunriseConfig();
        internal ControlsConfig Controls = new ControlsConfig();

        internal static RWConfig Current = new RWConfig();

        internal static RWConfig Load(string path, out string error)
        {
            error = null;
            if (string.IsNullOrEmpty(path) || !File.Exists(path))
            {
                error = "file not found: " + path;
                return null;
            }
            try
            {
                string text = File.ReadAllText(path);
                Dictionary<string, object> root = global::Json.Deserialize(text) as Dictionary<string, object>;
                if (root == null)
                {
                    error = "root is not a JSON object";
                    return null;
                }
                RWConfig cfg = new RWConfig();
                cfg.Movement.Apply(JsonRead.Section(root, "movement"));
                cfg.ZeroG.Apply(JsonRead.Section(root, "zeroG"));
                cfg.Grab.Apply(JsonRead.Section(root, "grab"));
                cfg.Ledge.Apply(JsonRead.Section(root, "ledge"));
                cfg.Gun.Apply(JsonRead.Section(root, "gun"));
                cfg.GunVisual.Apply(JsonRead.Section(root, "gunVisual"));
                cfg.AntiHazard.Apply(JsonRead.Section(root, "antiHazard"));
                cfg.Throw.Apply(JsonRead.Section(root, "throw"));
                cfg.Crosshair.Apply(JsonRead.Section(root, "crosshair"));
                cfg.HitFx.Apply(JsonRead.Section(root, "hitFx"));
                cfg.Melee.Apply(JsonRead.Section(root, "melee"));
                cfg.Armor.Apply(JsonRead.Section(root, "armor"));
                cfg.Weapons.Apply(JsonRead.Section(root, "weapons"), cfg.Controls.Warnings);
                Dictionary<string, object> lootSection = JsonRead.Section(root, "loot");
                cfg.Loot.Apply(lootSection);
                if (lootSection == null) cfg.Loot.CopyFromWeapons(cfg.Weapons);
                cfg.Audio.Apply(JsonRead.Section(root, "audio"));
                cfg.Health.Apply(JsonRead.Section(root, "health"));
                cfg.CorpsePassThrough.Apply(JsonRead.Section(root, "corpsePassThrough"));
                cfg.ScavengerHeadshot.Apply(JsonRead.Section(root, "scavengerHeadshot"));
                cfg.CorpseCarving.Apply(JsonRead.Section(root, "corpseCarving"));
                cfg.Hud.Apply(JsonRead.Section(root, "hud"));
                cfg.SprintFx.Apply(JsonRead.Section(root, "sprintFx"));
                cfg.ShellFx.Apply(JsonRead.Section(root, "shellFx"));
                cfg.BottomEdgeIndicator.Apply(JsonRead.Section(root, "bottomEdgeIndicator"));
                cfg.EcoAi.Apply(JsonRead.Section(root, "ecoAi"));
                cfg.Sunrise.Apply(JsonRead.Section(root, "sunrise"));
                cfg.Controls.Apply(JsonRead.Section(root, "controls"));
                cfg.DebugSpawner.Apply(JsonRead.Section(root, "debugSpawner"), cfg.Controls.Warnings);
                cfg.Movement.Validate();
                cfg.ZeroG.Validate();
                cfg.Grab.Validate();
                cfg.Ledge.Validate();
                cfg.Gun.Validate();
                cfg.GunVisual.Validate();
                cfg.Throw.Validate();
                cfg.AntiHazard.Validate();
                cfg.Crosshair.Validate();
                cfg.HitFx.Validate();
                cfg.Melee.Validate();
                cfg.Armor.Validate();
                cfg.Weapons.Validate(cfg.Controls.Warnings);
                cfg.Loot.Validate();
                cfg.Audio.Validate();
                cfg.Health.Validate();
                cfg.CorpsePassThrough.Validate();
                cfg.ScavengerHeadshot.Validate();
                cfg.CorpseCarving.Validate();
                cfg.Hud.Validate();
                cfg.SprintFx.Validate();
                cfg.ShellFx.Validate();
                cfg.BottomEdgeIndicator.Validate();
                cfg.EcoAi.Validate();
                cfg.Sunrise.Validate();
                cfg.Controls.Validate();
                cfg.DebugSpawner.Validate(cfg.Controls, cfg.Controls.Warnings);
                return cfg;
            }
            catch (Exception ex)
            {
                error = ex.GetType().Name + ": " + ex.Message;
                return null;
            }
        }

        internal static void WriteDefault(string path)
        {
            // release: the runtime config now lives in a directory that may not exist yet.
            string directory = Path.GetDirectoryName(path);
            if (!string.IsNullOrEmpty(directory)) Directory.CreateDirectory(directory);
            File.WriteAllText(path, DefaultJson);
        }

        internal string Describe()
        {
            return string.Format(
                CultureInfo.InvariantCulture,
                "movement[speed={0:0.00}x accel={1:0.00}x brake={2:0.00}x jump={3:0.00}x] grab[fly={4:0.0}px narrow={5:0.0}px itemExtra={6:0.0}px swarmPenalty={7}] ledge[grabWindow={8:0.0}px assistWindow={9:0.0}px] gun[cd={10:0.00}s range={11:0}px dmg={12:0.00} knockback={13:0.0} fade={14:0.00}s alpha={15:0.00}] throw360={16} throwSnap={17:0.0}deg",
                Movement.MoveSpeedMultiplier,
                Movement.AccelerationMultiplier,
                Movement.BrakeMultiplier,
                Movement.JumpVelocityMultiplier,
                Grab.FlyGrabRadius,
                Grab.FlyGrabNarrowRadius,
                Grab.ItemGrabExtraRadius,
                Grab.RemoveStorySwarmPenalty ? "off" : "on",
                Ledge.GrabWindowPixels,
                Ledge.AssistWindowPixels,
                Gun.CooldownSeconds,
                Gun.Range,
                Gun.Damage,
                Gun.Knockback,
                Gun.TracerFadeSeconds,
                Gun.TracerAlpha,
                Throw.Aim360Enabled,
                Throw.HorizontalSnapDegrees)
                + " | jump[vel=" + Movement.JumpVelocityMultiplier.ToString("0.00", CultureInfo.InvariantCulture)
                + "x instantBoost=" + Movement.InstantJumpBoostMultiplier.ToString("0.00", CultureInfo.InvariantCulture)
                + "x sprintVert=" + Movement.SprintJumpVertMultiplier.ToString("0.00", CultureInfo.InvariantCulture)
                + "x instantEnabled=" + (Movement.InstantJumpEnabled ? "on" : "off") + "]"
                + " | sprint[on=" + (Movement.SprintEnabled ? "on" : "off")
                + " speed=" + Movement.SprintSpeedMultiplier.ToString("0.00", CultureInfo.InvariantCulture)
                + "x accel=" + Movement.SprintAccelerationMultiplier.ToString("0.00", CultureInfo.InvariantCulture)
                + "x jumpH=" + Movement.SprintJumpHorizBoost.ToString("0.0", CultureInfo.InvariantCulture)
                + " jumpV=" + Movement.SprintJumpVertMultiplier.ToString("0.00", CultureInfo.InvariantCulture)
                + "x log=" + Movement.SprintLogIntervalSeconds.ToString("0.00", CultureInfo.InvariantCulture)
                + "s]"
                + " | ledgeUp[on=" + (Ledge.UpKeyEnabled ? "on" : "off")
                + " grab=" + Ledge.UpGrabWindowPixels.ToString("0.0", CultureInfo.InvariantCulture)
                + "px assist=" + Ledge.UpAssistWindowPixels.ToString("0.0", CultureInfo.InvariantCulture)
                + "px poleGrab=" + Ledge.PoleGrabWindowPixels.ToString("0.0", CultureInfo.InvariantCulture)
                + "px]"
                + " | " + GunVisual.Describe()
                + " | " + AntiHazard.Describe()
                + " | " + Crosshair.Describe()
                + " | " + HitFx.Describe()
                + " | " + Melee.Describe()
                + " | " + Armor.Describe()
                + " | " + Weapons.Describe()
                + " | " + Loot.Describe()
                + " | " + Audio.Describe()
                + " | " + Health.Describe()
                + " | " + CorpsePassThrough.Describe()
                + " | " + ScavengerHeadshot.Describe()
                + " | " + CorpseCarving.Describe()
                + " | " + Hud.Describe()
                + " | " + SprintFx.Describe()
                + " | " + ShellFx.Describe()
                + " | " + BottomEdgeIndicator.Describe()
                + " | " + EcoAi.Describe()
                + " | " + ZeroG.Describe()
                + " | " + Sunrise.Describe()
                + " | " + DebugSpawner.Describe()
                + " | " + Controls.Describe();
        }
    }
}
