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
    /// freezes with player 2's rocket freeze, and style and screen shake go to player 2.
    /// Player 1's own spawns are tagged too (for friendly fire and kill credit), and spawned enemies get a target.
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
            Tag(spawned, original as Object);
            // Enemies in it (a copy of an enemy, a spawner's wave) follow a target of their own.
            SplitEnemies.OnSpawned(original as Object, spawned);
        }

        /// <summary>
        /// Who a spawned object acts for. A player's own code spawning something makes it that player's (their
        /// attack). Anything else spawned while acting for player 2 (an enemy's shot at player 2) acts for player 2
        /// but isn't theirs. Things spawned for player 1 by shared or enemy code stay as the game has them. A copy of
        /// something placed in the level (a checkpoint rebuilding its rooms) is the level's, like the original: tagged,
        /// everything in the room, pickups included, would act for the player who set off the restart.
        /// </summary>
        private static void Tag(GameObject spawned, Object original)
        {
            int slot = PlayerContext.Current;
            bool playersOwn = PlayerContext.Actor == PlayerContext.ActorKind.Player;
            if (slot != PlayerContext.P2 && !playersOwn)
            {
                return;
            }
            // Blood is the world's, not anyone's: the game pools it and hands it out again for every later kill, so
            // a tag from the kill that first made it would send its healing to that player forever.
            if (spawned.TryGetComponent(out Bloodsplatter _))
            {
                return;
            }
            // Spawned inside a tree that already has an owner: a player's own (weapons under the guns, arms under
            // the fist), or an enemy's (it follows the enemy's target).
            SplitOwner existing = Owners.OwnerOf(spawned.transform);
            if ((object)existing != null && (existing.FollowsTarget || existing.Slot == slot))
            {
                if (slot == PlayerContext.P2 || existing.FollowsTarget)
                {
                    ContextPatcher.EnsureTypesForSpawn(original, spawned);
                }
                return;
            }
            if ((object)existing == null && IsLevelContent(original))
            {
                return;
            }
            Owners.MarkSpawned(spawned, slot, playersOwn);
            if (slot == PlayerContext.P2)
            {
                ContextPatcher.EnsureTypesForSpawn(original, spawned);
            }
        }

        /// <summary>An object placed in a scene that acts for nobody (a prefab isn't in any scene).</summary>
        private static bool IsLevelContent(Object original)
        {
            GameObject source = original as GameObject ?? (original as Component)?.gameObject;
            return source != null && source.scene.IsValid() && (object)Owners.OwnerOf(source.transform) == null;
        }
    }
}
