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

    /// <summary>A player's weapons rebuilt (pickup, shop, forced loadout): the partner's are rebuilt too (<see cref="SplitLoadout"/>).</summary>
    [HarmonyPatch(typeof(GunSetter), nameof(GunSetter.ResetWeapons))]
    internal static class SharedWeaponsPatch
    {
        private static void Postfix(GunSetter __instance, bool firstTime)
        {
            SplitLoadout.WeaponsReset(__instance, firstTime);
        }
    }

    /// <summary>A player's arms rebuilt: the partner's are rebuilt too (<see cref="SplitLoadout"/>).</summary>
    [HarmonyPatch(typeof(FistControl), nameof(FistControl.ResetFists))]
    internal static class SharedArmsPatch
    {
        private static void Postfix(FistControl __instance)
        {
            SplitLoadout.FistsReset(__instance);
        }
    }

    /// <summary>
    /// A shop terminal's weapon entry remembers "the player" when it starts, and a purchase or equip change rebuilt,
    /// switched and lowered that player's gun, whoever pressed the button. It now acts on the player pressing it
    /// (whoever shared code is acting for: player 1, or player 2 while player 1 is down); the partner's arsenal
    /// follows (<see cref="SplitLoadout"/>).
    /// </summary>
    [HarmonyPatch]
    internal static class ShopBuyerPatch
    {
        private static readonly AccessTools.FieldRef<VariationInfo, GameObject> Player = AccessTools.FieldRefAccess<VariationInfo, GameObject>("player");
        private static readonly AccessTools.FieldRef<VariationInfo, GunSetter> Guns = AccessTools.FieldRefAccess<VariationInfo, GunSetter>("gs");
        private static readonly AccessTools.FieldRef<VariationInfo, FistControl> Arms = AccessTools.FieldRefAccess<VariationInfo, FistControl>("fc");

        private static IEnumerable<MethodBase> TargetMethods()
        {
            yield return AccessTools.Method(typeof(VariationInfo), nameof(VariationInfo.WeaponBought));
            yield return AccessTools.Method(typeof(VariationInfo), nameof(VariationInfo.ChangeEquipment));
        }

        private static void Prefix(VariationInfo __instance)
        {
            SplitSession session = SplitSession.Current;
            if (!PlayerContext.Active || session == null)
            {
                return;
            }
            GameObject buyer = session.Rigs[PlayerContext.Current].Movement.gameObject;
            if (Player(__instance) != buyer)
            {
                Player(__instance) = buyer;
                Guns(__instance) = null;
                Arms(__instance) = null;
            }
        }
    }

    /// <summary>A weapon builder already built by <see cref="SplitLoadout"/> doesn't build again in its own first frame.</summary>
    [HarmonyPatch(typeof(GunSetter), "Start")]
    internal static class PrebuiltGunsPatch
    {
        private static bool Prefix(GunSetter __instance)
        {
            return !SplitLoadout.Prebuilt.Remove(__instance);
        }
    }

    /// <summary>A weapon picked up in a level reaches the partner too (<see cref="SplitLoadout.PickedUp"/>).</summary>
    [HarmonyPatch(typeof(WeaponPickUp), "GotActivated")]
    internal static class WeaponPickupPatch
    {
        private static void Postfix(WeaponPickUp __instance)
        {
            if (PlayerContext.Active)
            {
                SplitLoadout.PickedUp(__instance, PlayerContext.Current);
            }
        }
    }

    /// <summary>An arm's first build in its own Start isn't a loadout change, so it isn't copied to the partner.</summary>
    [HarmonyPatch(typeof(FistControl), "Start")]
    internal static class ArmsStartPatch
    {
        private static void Prefix()
        {
            SplitLoadout.FistStarting++;
        }

        private static Exception Finalizer(Exception __exception)
        {
            SplitLoadout.FistStarting--;
            return __exception;
        }
    }
}
