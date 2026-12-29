using System;
using System.Collections;
using System.Collections.Generic;
using System.Globalization;
using System.Reflection;
using RWCustom;
using UnityEngine;

namespace AIGame2.RWProto
{
    /// <summary>
    /// Rain World gameplay hooks (partial): RWInput.PlayerInput / CheckPauseButton hooks and the
    /// keyboard-mouse control mapping overlay. Runtime hot-reload remains in Plugin.cs.
    /// </summary>
    internal static partial class GameHooks
    {
        // ------------------------------------------------------------------ keyboard / mouse input overlay

        /// <summary>
        /// release: while the F7 panel is open (and while ESC is still held after closing it),
        /// swallow the game's pause check so ESC can close the panel without opening PauseMenu.
        /// </summary>
        private static bool PauseButtonHook(On.RWInput.orig_CheckPauseButton_int_bool orig,
            int playerNumber, bool inMenu)
        {
            try
            {
                if (playerNumber == 0 && DebugSpawner.ShouldSuppressPause()) return false;
            }
            catch (Exception ex)
            {
                RWProtoPlugin.LogErrorOnce("pause-hook", ex);
            }
            return orig(playerNumber, inMenu);
        }

        private static Player.InputPackage PlayerInputHook(On.RWInput.orig_PlayerInput_int orig, int playerNumber)
        {
            // release startup hardening: while in menus/loading, before rainWorld is ready, or in
            // any paused/non-gameplay loop, pass the vanilla input straight through before touching
            // a single custom control binding.
            if (!IsGameplayActive()) return orig(playerNumber);
            Player.InputPackage result = orig(playerNumber);
            try
            {
                ControlsConfig controls = RWConfig.Current.Controls;
                if (!controls.OverrideEnabled || result.gamePad) return result;
                return BuildKeyboardInput(result, controls);
            }
            catch (Exception ex)
            {
                RWProtoPlugin.LogErrorOnce("input-override", ex);
                return result;
            }
        }

        private static Player.InputPackage BuildKeyboardInput(Player.InputPackage result, ControlsConfig controls)
        {
            // release: mutate the package the game returned instead of constructing a new
            // Player.InputPackage. KeyboardInputRules only writes the controlled movement/jump/
            // pickup/throw/map fields and ORs the optional Special binding into the vanilla spec
            // bit, so spec, crouchToggle, gamePad and controllerType are preserved.
            return KeyboardInputRules.Build(result, controls, Input.GetKey);
        }
    }
}
