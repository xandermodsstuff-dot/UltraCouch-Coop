using System.Collections.Generic;
using System.Reflection;
using HarmonyLib;
using UnityEngine;

namespace UltrakillSplitscreen
{
    /// <summary>
    /// Test bridge only: counts player actions (jumps, slides, shots, punches, weapon switches) per player, so a
    /// test can check exactly who did what after sending input. Patched in only when the bridge is on.
    /// </summary>
    internal static class DevCounters
    {
        private static readonly Dictionary<string, int[]> Counts = new Dictionary<string, int[]>();

        public static void Register()
        {
            Count(typeof(NewMovement), "Jump", "jump");
            Count(typeof(NewMovement), "StartSlide", "slide");
            Count(typeof(NewMovement), "Dodge", "dash");
            Count(typeof(Revolver), "Shoot", "shoot");
            Count(typeof(Shotgun), "Shoot", "shoot");
            Count(typeof(ShotgunHammer), "Impact", "shoot");
            Count(typeof(Nailgun), "Shoot", "shoot");
            Count(typeof(RocketLauncher), "Shoot", "shoot");
            Count(typeof(Railcannon), "Shoot", "shoot");
            Count(typeof(Punch), "PunchStart", "punch");
            Count(typeof(GunControl), "SwitchWeapon", "switchWeapon");
            Count(typeof(Revolver), "ThrowCoin", "coin");
            Count(typeof(Shotgun), "Pump", "pump");
            Count(typeof(ShotgunHammer), "Pump", "pump");
            Count(typeof(Nailgun), "ShootMagnet", "magnet");
            Count(typeof(RocketLauncher), "FreezeRockets", "freeze");
            Count(typeof(RocketLauncher), "ShootCannonball", "cannonball");
            Count(typeof(FistControl), "ArmChange", "armChange");
            DevBridge.Register("counts", args =>
            {
                Dictionary<string, int[]> copy = new Dictionary<string, int[]>();
                foreach (KeyValuePair<string, int[]> pair in Counts)
                {
                    copy[pair.Key] = (int[])pair.Value.Clone();
                }
                if (args.Length > 0 && args[0] == "reset")
                {
                    Counts.Clear();
                }
                return copy;
            });
        }

        private static void Count(System.Type type, string method, string label)
        {
            MethodInfo target = AccessTools.Method(type, method);
            if (target == null)
            {
                Plugin.Log.LogWarning($"Dev counters: {type.Name}.{method} not found");
                return;
            }
            HarmonyMethod postfix = new HarmonyMethod(typeof(DevCounters), nameof(Postfix));
            Plugin.Harmony.Patch(target, postfix: postfix);
            Labels[target] = label;
        }

        private static readonly Dictionary<MethodBase, string> Labels = new Dictionary<MethodBase, string>();

        private static void Postfix(Component __instance, MethodBase __originalMethod)
        {
            if (!Labels.TryGetValue(__originalMethod, out string label))
            {
                return;
            }
            if (!Counts.TryGetValue(label, out int[] perPlayer))
            {
                perPlayer = Counts[label] = new int[3];
            }
            int owner = Owners.Of(__instance);
            perPlayer[owner < 0 ? 2 : owner]++;
        }
    }
}
