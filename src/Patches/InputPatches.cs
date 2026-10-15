using System.Collections.Generic;
using System.Reflection;
using System.Reflection.Emit;
using HarmonyLib;
using UnityEngine;
using UnityEngine.InputSystem;

namespace UltrakillSplitscreen
{
    /// <summary>
    /// "Last used device" decides gamepad-vs-keyboard behaviour (button prompts, the camera's gamepad freeze).
    /// The game keeps one for the whole game; in split-screen each player keeps their own, and a press only
    /// updates the owner of the device that was pressed.
    /// </summary>
    [HarmonyPatch]
    internal static class LastButtonDevicePatch
    {
        private static MethodBase TargetMethod()
        {
            return AccessTools.Method(AccessTools.Inner(typeof(InputManager), "ButtonPressListener"), "OnNext");
        }

        private static bool Prefix(InputControl value)
        {
            if (!PlayerContext.Active || value == null)
            {
                return true;
            }
            InputDevice device = value.device;
            if (device.GetType().Name == "LegacyInput")
            {
                return false;
            }
            int slot = SplitInput.OwnerOf(device);
            if (slot == PlayerContext.P1 && (device is Gamepad || device is Joystick))
            {
                // A gamepad that isn't player 2's: nobody's (player 1 is keyboard and mouse only).
                return false;
            }
            SplitInput.SetLastButtonDevice(slot, device);
            InputManager manager = SplitInput.ManagerFor(slot);
            // The game cancels a (keyboard) rebind when a gamepad button is pressed; player 2 rebinds with theirs.
            if (manager != null && manager.IsRebinding && device is Gamepad && slot != PlayerContext.P2)
            {
                manager.CancelRebinding();
            }
            return false;
        }
    }

    /// <summary>Weapon switching by mouse wheel reads the mouse directly; player 2 must never get the wheel.</summary>
    [HarmonyPatch(typeof(GunControl), "Update")]
    internal static class GunControlScrollPatch
    {
        private static IEnumerable<CodeInstruction> Transpiler(IEnumerable<CodeInstruction> instructions)
        {
            MethodInfo mouseCurrent = AccessTools.PropertyGetter(typeof(Mouse), nameof(Mouse.current));
            MethodInfo scroll = AccessTools.PropertyGetter(typeof(Mouse), nameof(Mouse.scroll));
            List<CodeInstruction> code = new List<CodeInstruction>(instructions);
            int replaced = 0;
            for (int i = 0; i + 2 < code.Count; i++)
            {
                // Mouse.current.scroll.ReadValue()  ->  SplitInput.MouseScroll()
                if (code[i].Calls(mouseCurrent) && code[i + 1].Calls(scroll) && code[i + 2].operand is MethodInfo read && read.Name == "ReadValue")
                {
                    code[i].opcode = OpCodes.Call;
                    code[i].operand = AccessTools.Method(typeof(SplitInput), nameof(SplitInput.MouseScroll));
                    code[i + 1].opcode = OpCodes.Nop;
                    code[i + 1].operand = null;
                    code[i + 2].opcode = OpCodes.Nop;
                    code[i + 2].operand = null;
                    replaced++;
                }
            }
            if (replaced == 0)
            {
                Plugin.Log.LogWarning("GunControl.Update: mouse wheel read not found; player 2's weapons may switch with the mouse wheel");
            }
            return code;
        }
    }

    /// <summary>
    /// Rumble: the game rumbles "the current gamepad" for anything the player does. In split-screen only player 2
    /// has a gamepad, so player 1's rumble requests go nowhere and the motors drive player 2's pad.
    /// </summary>
    [HarmonyPatch]
    internal static class RumbleRequestPatch
    {
        private static IEnumerable<MethodBase> TargetMethods()
        {
            yield return AccessTools.Method(typeof(RumbleManager), nameof(RumbleManager.SetVibration));
            yield return AccessTools.Method(typeof(RumbleManager), nameof(RumbleManager.SetVibrationTracked));
        }

        private static bool Prefix(RumbleKey key, ref PendingVibration __result)
        {
            if (!PlayerContext.Active || PlayerContext.Current != PlayerContext.P1)
            {
                return true;
            }
            // Callers set the strength on the returned request, so hand back one that isn't stored.
            __result = new PendingVibration { key = key, isTracking = false };
            return false;
        }
    }

    [HarmonyPatch]
    internal static class RumblePadPatch
    {
        private static IEnumerable<MethodBase> TargetMethods()
        {
            yield return AccessTools.Method(typeof(RumbleManager), "Update");
            yield return AccessTools.Method(typeof(RumbleManager), "OnDisable");
        }

        private static IEnumerable<CodeInstruction> Transpiler(IEnumerable<CodeInstruction> instructions)
        {
            MethodInfo gamepadCurrent = AccessTools.PropertyGetter(typeof(Gamepad), nameof(Gamepad.current));
            foreach (CodeInstruction instruction in instructions)
            {
                if (instruction.Calls(gamepadCurrent))
                {
                    instruction.operand = AccessTools.Method(typeof(SplitInput), nameof(SplitInput.RumblePad));
                }
                yield return instruction;
            }
        }
    }

    /// <summary>
    /// Either player's pause button pauses, closes menus and skips cutscenes (PLAN.md 3.12). These read
    /// "the" input manager's Pause; in split-screen they accept player 2's too. Who controls the menu is stage 5.
    /// </summary>
    [HarmonyPatch]
    internal static class PauseButtonPatch
    {
        private static IEnumerable<MethodBase> TargetMethods()
        {
            yield return AccessTools.Method(typeof(OptionsManager), "Update");
            yield return AccessTools.Method(typeof(MenuEsc), "Update");
            yield return AccessTools.Method(typeof(CutsceneSkip), "LateUpdate");
            yield return AccessTools.Method(typeof(BasicConfirmationDialog), "Update");
        }

        private static IEnumerable<CodeInstruction> Transpiler(IEnumerable<CodeInstruction> instructions, MethodBase original)
        {
            FieldInfo pause = AccessTools.Field(typeof(PlayerInput), nameof(PlayerInput.Pause));
            MethodInfo performed = AccessTools.PropertyGetter(typeof(InputActionState), nameof(InputActionState.WasPerformedThisFrame));
            List<CodeInstruction> code = new List<CodeInstruction>(instructions);
            int replaced = 0;
            for (int i = 0; i + 1 < code.Count; i++)
            {
                if (code[i].LoadsField(pause) && code[i + 1].Calls(performed))
                {
                    code[i + 1].opcode = OpCodes.Call;
                    code[i + 1].operand = AccessTools.Method(typeof(SplitInput), nameof(SplitInput.PausePressed));
                    replaced++;
                }
            }
            if (replaced == 0)
            {
                Plugin.Log.LogWarning($"{original.DeclaringType.Name}.{original.Name}: pause button read not found");
            }
            return code;
        }
    }

    /// <summary>
    /// The level-start trigger activates "the" player (movement, camera, gun, fist, HUD). Whichever player
    /// touches it, player 2 is activated alongside player 1.
    /// </summary>
    [HarmonyPatch(typeof(PlayerActivator), nameof(PlayerActivator.Activate))]
    internal static class PlayerActivatorPatch
    {
        private static readonly AccessTools.FieldRef<PlayerActivator, bool> OnlyActivatePlayer =
            AccessTools.FieldRefAccess<PlayerActivator, bool>("onlyActivatePlayer");

        private static void Postfix(PlayerActivator __instance)
        {
            // After a fake level end, player 1 carries on here: player 2 comes back next to them first.
            SplitLevelEnd.Resume();
            SplitSession.Current?.ActivatePlayer2(!OnlyActivatePlayer(__instance));
        }
    }
}
