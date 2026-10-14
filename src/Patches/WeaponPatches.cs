using System;
using System.Collections.Generic;
using System.Linq;
using System.Reflection;
using HarmonyLib;
using UnityEngine;

namespace UltrakillSplitscreen
{
    /// <summary>Player 2's remembered weapon, variation and arm go to player 2's own store (PLAN.md 3.5).</summary>
    [HarmonyPatch]
    internal static class WeaponMemoryPatch
    {
        private static IEnumerable<MethodBase> TargetMethods()
        {
            yield return AccessTools.Method(typeof(GunControl), "Start");
            yield return AccessTools.Method(typeof(GunControl), "OnDestroy");
            yield return AccessTools.Method(typeof(GunControl), nameof(GunControl.SwitchWeapon));
            yield return AccessTools.Method(typeof(FistControl), "Start");
            yield return AccessTools.Method(typeof(FistControl), nameof(FistControl.ArmChange));
        }

        private static IEnumerable<CodeInstruction> Transpiler(IEnumerable<CodeInstruction> instructions, MethodBase original)
        {
            MethodInfo getInt = AccessTools.Method(typeof(PlayerPrefs), nameof(PlayerPrefs.GetInt), new[] { typeof(string), typeof(int) });
            MethodInfo setInt = AccessTools.Method(typeof(PlayerPrefs), nameof(PlayerPrefs.SetInt), new[] { typeof(string), typeof(int) });
            int replaced = 0;
            foreach (CodeInstruction instruction in instructions)
            {
                if (instruction.Calls(getInt))
                {
                    instruction.operand = AccessTools.Method(typeof(SplitPrefs), nameof(SplitPrefs.GetInt));
                    replaced++;
                }
                else if (instruction.Calls(setInt))
                {
                    instruction.operand = AccessTools.Method(typeof(SplitPrefs), nameof(SplitPrefs.SetInt));
                    replaced++;
                }
                yield return instruction;
            }
            if (replaced == 0)
            {
                Plugin.Log.LogWarning($"{original.DeclaringType.Name}.{original.Name}: no remembered-weapon reads/writes found");
            }
        }
    }

    /// <summary>
    /// A few weapons find "the" camera with Camera.main, which is player 1's (player 2's camera is untagged so
    /// Unity's own lookups stay stable). They get the current player's camera instead.
    /// </summary>
    [HarmonyPatch]
    internal static class CameraMainPatch
    {
        private static readonly MethodInfo CameraMain = AccessTools.PropertyGetter(typeof(Camera), nameof(Camera.main));

        private static IEnumerable<MethodBase> TargetMethods()
        {
            Type[] types = { typeof(Railcannon), typeof(SecondaryRevolver), typeof(ShotgunHammer), typeof(BlackHoleCannon), typeof(Vacuum) };
            foreach (Type type in types)
            {
                foreach (MethodInfo method in AccessTools.GetDeclaredMethods(type))
                {
                    if (method.GetMethodBody() != null && PatchProcessor.ReadMethodBody(method).Any(op => Equals(op.Value, CameraMain)))
                    {
                        yield return method;
                    }
                }
            }
        }

        private static IEnumerable<CodeInstruction> Transpiler(IEnumerable<CodeInstruction> instructions)
        {
            foreach (CodeInstruction instruction in instructions)
            {
                if (instruction.Calls(CameraMain))
                {
                    instruction.operand = AccessTools.Method(typeof(CameraMainPatch), nameof(CurrentMain));
                }
                yield return instruction;
            }
        }

        public static Camera CurrentMain()
        {
            SplitSession session = SplitSession.Current;
            if (session != null && PlayerContext.Active)
            {
                Camera cam = session.Rigs[PlayerContext.Current]?.MainCamera;
                if (cam != null)
                {
                    return cam;
                }
            }
            return Camera.main;
        }
    }

    /// <summary>
    /// Per-player camera lock while a weapon wheel is open. The wheel registers a game state that locks "the"
    /// camera, which would freeze both players' cameras. In split-screen that lock is dropped from the shared
    /// state and kept for the wheel's own player only (the rest of the state, like the timer, stays).
    /// </summary>
    internal static class SplitState
    {
        private static readonly GameObject[] OpenWheels = new GameObject[2];

        public static void WheelOpened(int slot, GameObject wheel)
        {
            OpenWheels[slot] = wheel;
        }

        public static bool CameraLocked(GameStateManager manager)
        {
            if (manager.CameraLocked)
            {
                return true;
            }
            if (!PlayerContext.Active)
            {
                return false;
            }
            GameObject wheel = OpenWheels[PlayerContext.Current];
            return wheel != null && wheel.activeInHierarchy;
        }
    }

    [HarmonyPatch(typeof(GameStateManager), nameof(GameStateManager.RegisterState))]
    internal static class WheelStatePatch
    {
        private static void Prefix(GameState newState)
        {
            if (PlayerContext.Active && newState != null && newState.key == "weapon-wheel")
            {
                newState.cameraInputLock = LockMode.None;
                SplitState.WheelOpened(PlayerContext.Current, newState.trackedObject);
            }
        }
    }

    [HarmonyPatch(typeof(CameraController), "LateUpdate")]
    internal static class CameraLockPatch
    {
        private static IEnumerable<CodeInstruction> Transpiler(IEnumerable<CodeInstruction> instructions)
        {
            MethodInfo locked = AccessTools.PropertyGetter(typeof(GameStateManager), nameof(GameStateManager.CameraLocked));
            int replaced = 0;
            foreach (CodeInstruction instruction in instructions)
            {
                if (instruction.Calls(locked))
                {
                    instruction.opcode = System.Reflection.Emit.OpCodes.Call;
                    instruction.operand = AccessTools.Method(typeof(SplitState), nameof(SplitState.CameraLocked));
                    replaced++;
                }
                yield return instruction;
            }
            if (replaced == 0)
            {
                Plugin.Log.LogWarning("CameraController.LateUpdate: camera lock check not found");
            }
        }
    }
}
