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
            // The restart rebuilds the checkpoint's rooms: player 2 mustn't be inside one (on a moving platform).
            Transform p2 = session.P2.Movement.transform;
            if (p2.parent != null)
            {
                p2.SetParent(null, true);
            }
            SplitArenas.Reset();
            SplitRooms.RestartViews();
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

    /// <summary>A checkpoint taken while a player is down brings them back next to their partner (<see cref="SplitDeath"/>).</summary>
    [HarmonyPatch(typeof(CheckPoint), nameof(CheckPoint.ActivateCheckPoint))]
    internal static class CheckpointRevivePatch
    {
        private static void Postfix(CheckPoint __instance)
        {
            if (PlayerContext.Active)
            {
                SplitDeath.CheckpointTaken(__instance);
            }
        }
    }

    /// <summary>
    /// Blood a player picks up (a splatter touching them) heals that player and counts toward reviving their
    /// partner, at its own amount, before the game's healing rules (full health, difficulty, assists) see it. A
    /// downed player's body doesn't take blood at all: the game gives a splatter to the first player body it
    /// touches, so a body lying near a kill would use up the blood the living partner needs.
    /// </summary>
    [HarmonyPatch(typeof(Bloodsplatter), "Collide")]
    internal static class BloodPickupPatch
    {
        private static readonly AccessTools.FieldRef<Bloodsplatter, bool> CanCollide = AccessTools.FieldRefAccess<Bloodsplatter, bool>("canCollide");

        /// <summary>The player switched away from (-1: none), and whether the blood could still be taken.</summary>
        internal struct Pickup
        {
            public int Saved;
            public bool Takeable;
        }

        /// <summary>
        /// Runs after any other player switch on this method, so the game's "heal the player" always heals whoever
        /// touched the blood, whatever spawned it.
        /// </summary>
        [HarmonyPriority(Priority.Last)]
        private static bool Prefix(Bloodsplatter __instance, Collider other, out Pickup __state)
        {
            __state = new Pickup { Saved = -1 };
            SplitSession session = SplitSession.Current;
            if (!PlayerContext.Active || session == null || other == null || !other.CompareTag("Player"))
            {
                return true;
            }
            int slot = Owners.BodyOf(other);
            if (slot < 0)
            {
                return true;
            }
            __state.Takeable = __instance.ready && CanCollide(__instance);
            if (__state.Takeable && session.Rigs[slot].Movement.dead)
            {
                return false;
            }
            __state.Saved = PlayerContext.Save();
            PlayerContext.Enter(slot);
            return true;
        }

        private static void Postfix(Bloodsplatter __instance, Collider other, Pickup __state)
        {
            // The game takes the blood (switches it off) when a player touches it.
            if (__state.Saved >= 0 && __state.Takeable && !CanCollide(__instance))
            {
                SplitDeath.BloodCollected(Owners.BodyOf(other), __instance.hpAmount);
            }
        }

        [HarmonyPriority(Priority.First)]
        private static Exception Finalizer(Exception __exception, Pickup __state)
        {
            if (__state.Saved >= 0)
            {
                PlayerContext.Restore(__state.Saved);
            }
            return __exception;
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

    /// <summary>
    /// Instant-kill zones (pits, saws) kill the player who touched them: the game remembered the first player to
    /// touch one and hurt them on every later touch.
    /// </summary>
    [HarmonyPatch(typeof(DeathZone), "GotHit")]
    internal static class DeathZoneHitPatch
    {
        private static readonly AccessTools.FieldRef<DeathZone, NewMovement> Player = AccessTools.FieldRefAccess<DeathZone, NewMovement>("pm");

        private static void Prefix(DeathZone __instance, Collider other)
        {
            SplitSession session = SplitSession.Current;
            int slot = PlayerContext.Active && session != null && other != null ? Owners.BodyOf(other) : Owners.None;
            if (slot >= 0)
            {
                Player(__instance) = session.Rigs[slot].Movement;
            }
        }
    }

    /// <summary>
    /// Zones that also catch a player who fell below them (without touching) look at both players; the game looked
    /// at the one player it found when the zone started.
    /// </summary>
    [HarmonyPatch(typeof(DeathZone), "SlowUpdate")]
    internal static class DeathZoneFallPatch
    {
        private static readonly AccessTools.FieldRef<DeathZone, Transform> Player = AccessTools.FieldRefAccess<DeathZone, Transform>("player");
        private static readonly Action<DeathZone, Collider> GotHit = AccessTools.MethodDelegate<Action<DeathZone, Collider>>(AccessTools.Method(typeof(DeathZone), "GotHit"));

        private static void Prefix(DeathZone __instance)
        {
            SplitSession session = SplitSession.Current;
            if (!PlayerContext.Active || session == null)
            {
                return;
            }
            // The game's own check below handles player 1.
            Player(__instance) = session.P1.Movement.transform;
            NewMovement p2 = session.P2.Movement;
            if (__instance.checkForPlayerOutsideTrigger && __instance.gameObject.activeInHierarchy && !p2.dead
                && p2.transform.position.y < __instance.transform.position.y)
            {
                int previous = PlayerContext.Enter(PlayerContext.P2);
                try
                {
                    GotHit(__instance, p2.playerCollider);
                }
                finally
                {
                    PlayerContext.Exit(previous);
                }
            }
        }
    }
}
