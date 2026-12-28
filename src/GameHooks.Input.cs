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
            int x = 0;
            int y = 0;
            if (controls.MoveLeft.AnyHeld()) x -= 1;
            if (controls.MoveRight.AnyHeld()) x += 1;
            if (controls.MoveDown.AnyHeld()) y -= 1;
            if (controls.MoveUp.AnyHeld()) y += 1;

            result.x = x;
            result.y = y;
            Vector2 analogueDir = new Vector2(x, y);
            if (analogueDir.sqrMagnitude > 1f) analogueDir.Normalize();
            result.analogueDir = analogueDir;
            result.downDiagonal = y < 0 && x != 0 ? x : 0;

            result.jmp = controls.Jump.AnyHeld();
            // RightControl (G502 thumb-forward) or E grabs/eats. This hook only runs in an
            // active, unpaused room; pause/menu input never reaches it.
            result.pckp = controls.Pickup.AnyHeld();
            result.thrw = controls.Throw.AnyHeld();
            result.mp = controls.Map.AnyHeld();
            result.spec = false;
            result.gamePad = false;
            // controllerType and crouchToggle stay as the game reported them.
            return result;
        }
    }
}
