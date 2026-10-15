using System;
using System.Collections.Generic;
using System.Reflection;
using System.Reflection.Emit;
using HarmonyLib;
using UnityEngine;

namespace UltrakillSplitscreen
{
    /// <summary>A player's health reaching 0 goes to <see cref="SplitDeath"/> (down, or both down).</summary>
    [HarmonyPatch(typeof(NewMovement), nameof(NewMovement.GetHurt))]
    internal static class PlayerDeathPatch
    {
        private static void Prefix(NewMovement __instance, out bool __state)
        {
            __state = __instance.dead;
        }

        private static void Postfix(NewMovement __instance, bool __state)
        {
            if (PlayerContext.Active && !__state && __instance.dead)
            {
                SplitDeath.Died(Owners.BodyOf(__instance));
            }
        }
    }

    /// <summary>
    /// "Press R / fire to restart" only when both players are down; player 2's fire button restarts too.
    /// </summary>
    [HarmonyPatch(typeof(StatsManager), "Update")]
    internal static class RestartCheckPatch
    {
        private static IEnumerable<CodeInstruction> Transpiler(IEnumerable<CodeInstruction> instructions)
        {
            FieldInfo hp = AccessTools.Field(typeof(NewMovement), nameof(NewMovement.hp));
            int replaced = 0;
            foreach (CodeInstruction instruction in instructions)
            {
                if (instruction.LoadsField(hp))
                {
                    instruction.opcode = OpCodes.Call;
                    instruction.operand = AccessTools.Method(typeof(SplitDeath), nameof(SplitDeath.HpForRestart));
                    replaced++;
                }
                yield return instruction;
            }
            if (replaced == 0)
            {
                Plugin.Log.LogWarning("StatsManager.Update: the restart's health check wasn't found; one player down may offer a restart");
            }
        }

        private static void Postfix(StatsManager __instance)
        {
            if (PlayerContext.Active)
            {
                SplitDeath.CheckPlayer2Restart(__instance);
            }
        }
    }

    /// <summary>
    /// A checkpoint restart moves player 1 (always player 1, whoever the checkpoint first saw) back to the
    /// checkpoint; player 2 then comes back beside them.
    /// </summary>
    [HarmonyPatch(typeof(CheckPoint), nameof(CheckPoint.OnRespawn))]
    internal static class CheckpointRespawnPatch
    {
        private static readonly AccessTools.FieldRef<CheckPoint, GameObject> Player = AccessTools.FieldRefAccess<CheckPoint, GameObject>("player");
        private static readonly AccessTools.FieldRef<CheckPoint, NewMovement> Movement = AccessTools.FieldRefAccess<CheckPoint, NewMovement>("nm");

        [HarmonyPriority(Priority.First)]
        private static void Prefix(CheckPoint __instance, out int __state)
        {
            __state = PlayerContext.Save();
            SplitSession session = SplitSession.Current;
            if (!PlayerContext.Active || session == null)
            {
                return;
            }
            Player(__instance) = session.P1.Root;
            Movement(__instance) = session.P1.Movement;
            PlayerContext.Enter(PlayerContext.P1);
        }

        private static void Postfix(CheckPoint __instance)
        {
            if (PlayerContext.Active && SplitSession.Current != null)
            {
                SplitDeath.CheckpointRestart(__instance);
            }
        }

        [HarmonyPriority(Priority.Last)]
        private static Exception Finalizer(Exception __exception, int __state)
        {
            PlayerContext.Restore(__state);
            return __exception;
        }
    }

    /// <summary>
    /// Blood a player picks up (a splatter touching them) counts toward reviving their partner, at its own amount,
    /// before the game's healing rules (full health, difficulty, assists) see it.
    /// </summary>
    [HarmonyPatch(typeof(Bloodsplatter), "Collide")]
    internal static class BloodPickupPatch
    {
        private static readonly AccessTools.FieldRef<Bloodsplatter, bool> CanCollide = AccessTools.FieldRefAccess<Bloodsplatter, bool>("canCollide");

        private static void Prefix(Bloodsplatter __instance, out bool __state)
        {
            __state = PlayerContext.Active && __instance.ready && CanCollide(__instance);
        }

        private static void Postfix(Bloodsplatter __instance, Collider other, bool __state)
        {
            // The game takes the blood (switches it off) when a player touches it.
            if (__state && !CanCollide(__instance) && other != null && other.CompareTag("Player"))
            {
                SplitDeath.BloodCollected(Owners.BodyOf(other), __instance.hpAmount);
            }
        }
    }

    /// <summary>
    /// Blood drops landing on a player heal that player (the game heals "the player", whoever was hit) and count
    /// toward a revive.
    /// </summary>
    [HarmonyPatch(typeof(Bloodsplatter), nameof(Bloodsplatter.CreateBloodstain))]
    internal static class BloodDropPatch
    {
        [HarmonyPriority(Priority.First)]
        private static void Prefix(Bloodsplatter __instance, ref RaycastHit hit, out int __state)
        {
            __state = -1;
            if (!PlayerContext.Active || !__instance.ready || !__instance.hpOnParticleCollision || hit.collider == null)
            {
                return;
            }
            GameObject touched = hit.rigidbody != null ? hit.rigidbody.gameObject : hit.collider.gameObject;
            int slot = Owners.BodyOf(touched);
            if (slot < 0 || !touched.CompareTag("Player"))
            {
                return;
            }
            __state = PlayerContext.Save();
            PlayerContext.Enter(slot);
            SplitDeath.BloodCollected(slot, 3f);
        }

        [HarmonyPriority(Priority.Last)]
        private static Exception Finalizer(Exception __exception, int __state)
        {
            if (__state >= 0)
            {
                PlayerContext.Restore(__state);
            }
            return __exception;
        }
    }
}
