using System;
using System.Collections.Generic;
using System.Reflection;
using HarmonyLib;
using UnityEngine;

namespace UltrakillSplitscreen
{
    /// <summary>
    /// A hit on a player's PvP stand-in becomes damage to that player; the game's enemy damage never runs on it
    /// (<see cref="SplitPvp"/>). After the hit's owner switch (<see cref="DamageOwnerPatch"/>, first).
    /// </summary>
    [HarmonyPatch(typeof(EnemyIdentifier), nameof(EnemyIdentifier.DeliverDamage))]
    internal static class PvpDamagePatch
    {
        [HarmonyPriority(Priority.High)]
        private static bool Prefix(EnemyIdentifier __instance, GameObject target, float multiplier, float critMultiplier, GameObject sourceWeapon, bool fromExplosion)
        {
            return SplitPvp.BeforeDeliverDamage(__instance, target, multiplier, critMultiplier, sourceWeapon, fromExplosion);
        }
    }

    /// <summary>
    /// Weapons that look for targets as they fire (beams, punches, the shotgun's close-range blast): while they
    /// do, the other player's hit-box is there to be found.
    /// </summary>
    [HarmonyPatch]
    internal static class PvpTargetWindowPatch
    {
        private static IEnumerable<MethodBase> TargetMethods()
        {
            yield return AccessTools.Method(typeof(RevolverBeam), "Shoot");
            yield return AccessTools.Method(typeof(Punch), "ActiveFrame");
            yield return AccessTools.Method(typeof(Shotgun), "Shoot");
        }

        private static void Prefix(Component __instance, out int __state)
        {
            __state = SplitPvp.On ? SplitPvp.Open(SplitPvp.AttackerOf(__instance)) : Owners.None;
        }

        private static Exception Finalizer(Exception __exception, int __state)
        {
            SplitPvp.Close(__state);
            return __exception;
        }
    }

    /// <summary>A player's projectile: watched for the other player's body each physics step.</summary>
    [HarmonyPatch]
    internal static class PvpProjectilePatch
    {
        private static IEnumerable<MethodBase> TargetMethods()
        {
            yield return AccessTools.Method(typeof(Projectile), "Start");
            yield return AccessTools.Method(typeof(Nail), "Start");
            yield return AccessTools.Method(typeof(Grenade), "Start");
            yield return AccessTools.Method(typeof(Cannonball), "Start");
            yield return AccessTools.Method(typeof(Harpoon), "Start");
            yield return AccessTools.Method(typeof(Chainsaw), "Start");
        }

        private static void Postfix(Component __instance)
        {
            if (SplitSession.Current != null)
            {
                SplitPvp.Track(__instance);
            }
        }
    }

    /// <summary>With "coins target players", a coin may bounce a shot at the other player.</summary>
    [HarmonyPatch(typeof(Coin), nameof(Coin.ReflectRevolver))]
    internal static class PvpCoinPatch
    {
        private static bool Prefix(Coin __instance)
        {
            return SplitPvp.BeforeCoinBounce(__instance);
        }
    }
}
