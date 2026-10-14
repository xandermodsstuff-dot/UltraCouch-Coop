using System;
using System.Collections.Generic;
using System.Linq;
using System.Reflection;
using HarmonyLib;
using UnityEngine;
using Object = UnityEngine.Object;

namespace UltrakillSplitscreen
{
    /// <summary>
    /// Anything created while player 2 is current (their bullets, coins, rockets, nails, explosions) is tagged as
    /// player 2's, so its own code later runs as player 2: a coin ricochets toward player 2's targets, a rocket
    /// freezes with player 2's rocket freeze, and style and screen shake go to player 2 (PLAN.md section 2).
    /// Unity's Instantiate overloads all funnel into the non-generic ones, except Instantiate&lt;T&gt;(T).
    /// </summary>
    [HarmonyPatch]
    internal static class SpawnPatches
    {
        private static IEnumerable<MethodBase> TargetMethods()
        {
            foreach (MethodInfo method in typeof(Object).GetMethods(BindingFlags.Public | BindingFlags.Static))
            {
                if (method.Name != nameof(Object.Instantiate))
                {
                    continue;
                }
                if (!method.IsGenericMethodDefinition)
                {
                    yield return method;
                }
                else if (method.GetParameters().Length == 1)
                {
                    // Instantiate<T>(T) clones directly. Reference-type instantiations share one compiled body.
                    yield return method.MakeGenericMethod(typeof(Object));
                }
            }
        }

        private static void Postfix(object __result, object original)
        {
            if (!PlayerContext.Active)
            {
                return;
            }
            GameObject spawned = __result as GameObject ?? (__result as Component)?.gameObject;
            if (spawned == null)
            {
                return;
            }
            // Explosions, muzzle flashes and level pieces with lights that light the gun light player 2's gun too.
            ViewIsolation.FixSpawnedLights(original as Object, spawned);
            if (PlayerContext.Current != PlayerContext.P2)
            {
                return;
            }
            // Spawned inside player 2's own tree (weapons under the guns, arms under the fist): already player 2's.
            if (Owners.Of(spawned.transform) == PlayerContext.P2)
            {
                ContextPatcher.EnsureTypesForSpawn(original as Object, spawned);
                return;
            }
            Owners.MarkSpawned(spawned, PlayerContext.P2);
            ContextPatcher.EnsureTypesForSpawn(original as Object, spawned);
        }
    }
}
