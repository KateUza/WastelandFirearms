using System;
using UnityEngine;

namespace AIGame2.RWProto
{
    /// <summary>
    /// release pure keyboard-input overlay. BuildKeyboardInput mutates the package the game
    /// already produced instead of constructing a fresh Player.InputPackage, so vanilla and DLC
    /// fields that this mod does not own (spec, crouchToggle, gamePad, controllerType, ...) are
    /// always carried through. Only movement, jump, pickup, throw, map and the optional special
    /// key are overwritten; spec is OR-ed with the optional special binding rather than reset.
    ///
    /// Key state is injected through a delegate so the standalone regression suite can prove the
    /// behavior without the Unity Input class (which needs a running game).
    /// </summary>
    internal static class KeyboardInputRules
    {
        internal static Player.InputPackage Build(Player.InputPackage orig, ControlsConfig controls,
            Func<KeyCode, bool> held)
        {
            Player.InputPackage result = orig;
            if (controls == null) return result;
            Func<KeyCode, bool> isHeld = held ?? delegate(KeyCode key) { return false; };

            int x = 0;
            int y = 0;
            if (AnyHeld(controls.MoveLeft, isHeld)) x -= 1;
            if (AnyHeld(controls.MoveRight, isHeld)) x += 1;
            if (AnyHeld(controls.MoveDown, isHeld)) y -= 1;
            if (AnyHeld(controls.MoveUp, isHeld)) y += 1;

            result.x = x;
            result.y = y;
            Vector2 analogueDir = new Vector2(x, y);
            if (analogueDir.sqrMagnitude > 1f) analogueDir.Normalize();
            result.analogueDir = analogueDir;
            result.downDiagonal = y < 0 && x != 0 ? x : 0;

            result.jmp = AnyHeld(controls.Jump, isHeld);
            // RightControl (G502 thumb-forward) or E grabs/eats. This hook only runs in an
            // active, unpaused room; pause/menu input never reaches it.
            result.pckp = AnyHeld(controls.Pickup, isHeld);
            result.thrw = AnyHeld(controls.Throw, isHeld);
            result.mp = AnyHeld(controls.Map, isHeld);
            // release: the Watcher special key (input.spec) is the union of the vanilla value
            // and the optional mod binding. Never clear the vanilla bit.
            result.spec = orig.spec || AnyHeld(controls.Special, isHeld);
            // gamePad, controllerType and crouchToggle stay exactly as orig produced them.
            return result;
        }

        internal static bool AnyHeld(KeyPair pair, Func<KeyCode, bool> held)
        {
            if (held == null) return false;
            return (pair.Primary != KeyCode.None && held(pair.Primary))
                || (pair.Secondary != KeyCode.None && held(pair.Secondary));
        }
    }
}
