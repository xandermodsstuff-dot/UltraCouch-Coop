using System.Collections.Generic;
using System.Reflection;
using HarmonyLib;
using UnityEngine;

namespace UltrakillSplitscreen
{
    /// <summary>
    /// Weapons and arms are created at runtime (in each player's first frame, and again when the loadout changes).
    /// Their component types must be wrapped by the current-player switch before their own first frame runs,
    /// or player 2's gun would read player 1's controls. So right after the game creates them, wrap any new types.
    /// The new hands also take their player's V1 colours.
    /// </summary>
    [HarmonyPatch]
    internal static class RigSpawnPatches
    {
        private static IEnumerable<MethodBase> TargetMethods()
        {
            yield return AccessTools.Method(typeof(GunSetter), nameof(GunSetter.ResetWeapons));
            yield return AccessTools.Method(typeof(FistControl), nameof(FistControl.ResetFists));
        }

        private static void Postfix(Component __instance)
        {
            if (PlayerContext.Active)
            {
                ContextPatcher.PatchTypesUnder(__instance.gameObject);
                V1Colors.ArmsRebuilt(__instance);
            }
        }
    }
}
