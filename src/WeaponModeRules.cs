using System;

namespace AIGame2.RWProto
{
    /// <summary>
    /// release pure weapons / normal-mode session rules. weapons.enabled in rw_tuning.json is
    /// the initial session state; the F6 binding (controls.toggleWeapons) flips it for the
    /// current session without rewriting the config file. When the session is in normal mode,
    /// firing, reloading, melee, the wheel, weapon switching and 360-degree throw redirection are
    /// all suppressed, the gun sprite and crosshair are hidden, the system cursor is restored and
    /// the bottom-left HUD keeps only the health buffer when health.enabled is on.
    /// </summary>
    internal static class WeaponModeRules
    {
        internal const bool DefaultSessionEnabled = true;

        internal static bool InitialSessionEnabled(bool configWeaponsEnabled)
        {
            return configWeaponsEnabled;
        }

        internal static bool Toggle(bool current)
        {
            return !current;
        }

        internal static bool AllowsWeaponInput(bool weaponsActive)
        {
            return weaponsActive;
        }

        internal static bool AllowsMelee(bool weaponsActive)
        {
            return weaponsActive;
        }

        internal static bool AllowsThrowRedirection(bool weaponsActive)
        {
            return weaponsActive;
        }

        internal static bool ShowGunSprite(bool weaponsActive, bool gunVisualEnabled)
        {
            return weaponsActive && gunVisualEnabled;
        }

        internal static bool ShouldShowCrosshair(bool weaponsActive, bool crosshairEnabled, bool panelOpen)
        {
            return !panelOpen && weaponsActive && crosshairEnabled;
        }

        internal static bool ShouldHideSystemCursor(bool weaponsActive, bool crosshairEnabled, bool panelOpen,
            bool hideSystemCursor)
        {
            return ShouldShowCrosshair(weaponsActive, crosshairEnabled, panelOpen) && hideSystemCursor;
        }

        internal static bool ShouldShowWeaponHud(bool weaponsActive)
        {
            return weaponsActive;
        }

        internal static bool ShouldShowHealthHud(bool healthEnabled)
        {
            return healthEnabled;
        }

        internal static bool ShouldDrawAnyHud(bool weaponsActive, bool healthEnabled)
        {
            return ShouldShowWeaponHud(weaponsActive) || ShouldShowHealthHud(healthEnabled);
        }

        /// <summary>
        /// Health-only layout: the health pips move up into the weapon row's position and the HUD
        /// backdrop shrinks to cover just the pips/medkit, so no empty panel box is left behind.
        /// </summary>
        internal static bool CompactHealthOnly(bool weaponsActive, bool healthEnabled)
        {
            return !weaponsActive && healthEnabled;
        }

        internal static string ModeToastKey(bool weaponsActive)
        {
            return weaponsActive ? "toast.weapons_on" : "toast.weapons_off";
        }
    }
}
