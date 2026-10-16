using System;
using System.Collections.Generic;
using System.Reflection;
using HarmonyLib;
using UnityEngine;

namespace UltrakillSplitscreen
{
    /// <summary>Shop terminals keep each player's state apart (<see cref="SplitZones"/>).</summary>
    [HarmonyPatch(typeof(ScreenZone), "OnTriggerEnter")]
    internal static class ScreenZoneEnterPatch
    {
        private static bool Prefix(ScreenZone __instance, Collider other, out int __state)
        {
            __state = -1;
            int slot = PlayerContext.Active && other != null && other.CompareTag("Player") ? Owners.BodyOf(other) : Owners.None;
            return slot < 0 || SplitZones.BeforeEnter(__instance, other, slot, out __state);
        }

        private static void Postfix(ScreenZone __instance, int __state)
        {
            if (__state >= 0)
            {
                SplitZones.After(__instance, __state);
            }
        }
    }

    [HarmonyPatch(typeof(ScreenZone), "OnTriggerExit")]
    internal static class ScreenZoneExitPatch
    {
        private static bool Prefix(ScreenZone __instance, Collider other, out int __state)
        {
            __state = -1;
            int slot = PlayerContext.Active && other != null && other.CompareTag("Player") ? Owners.BodyOf(other) : Owners.None;
            return slot < 0 || SplitZones.BeforeExit(__instance, slot, out __state);
        }

        private static void Postfix(ScreenZone __instance, int __state)
        {
            if (__state >= 0)
            {
                SplitZones.After(__instance, __state);
            }
        }
    }

    [HarmonyPatch(typeof(ScreenZone), "Update")]
    internal static class ScreenZoneUpdatePatch
    {
        private static bool Prefix(ScreenZone __instance)
        {
            return !PlayerContext.Active || SplitZones.Update(__instance);
        }
    }

    [HarmonyPatch(typeof(ScreenZone), "OnDisable")]
    internal static class ScreenZoneDisablePatch
    {
        private static bool Prefix(ScreenZone __instance)
        {
            return !PlayerContext.Active || SplitZones.OnDisable(__instance);
        }
    }

    /// <summary>The game's own ScreenZone.Update, unpatched, so <see cref="SplitZones"/> can run it once per player.</summary>
    [HarmonyPatch]
    internal static class ScreenZoneOriginal
    {
        [HarmonyReversePatch]
        [HarmonyPatch(typeof(ScreenZone), "Update")]
        public static void Update(ScreenZone instance)
        {
            throw new NotImplementedException("replaced by Harmony with ScreenZone.Update");
        }
    }

    /// <summary>A door's trigger stays "player inside" while either player is in it (<see cref="SplitRooms"/>).</summary>
    [HarmonyPatch(typeof(DoorController), "OnTriggerEnter")]
    internal static class DoorEnterPatch
    {
        private static void Postfix(DoorController __instance, Collider other)
        {
            int slot = PlayerContext.Active && other != null && other.CompareTag("Player") ? Owners.BodyOf(other) : Owners.None;
            if (slot >= 0)
            {
                SplitRooms.EnteredDoor(__instance, slot);
            }
        }
    }

    [HarmonyPatch(typeof(DoorController), "OnTriggerExit")]
    internal static class DoorExitPatch
    {
        private static bool Prefix(DoorController __instance, Collider other)
        {
            int slot = PlayerContext.Active && other != null && other.CompareTag("Player") ? Owners.BodyOf(other) : Owners.None;
            return slot < 0 || !SplitRooms.LeftDoor(__instance, slot);
        }
    }

    [HarmonyPatch(typeof(DoorController), nameof(DoorController.ForcePlayerOut))]
    internal static class DoorForceOutPatch
    {
        private static void Postfix(DoorController __instance)
        {
            SplitRooms.ClearDoor(__instance);
        }
    }

    /// <summary>Remembers which door trigger is running, so turning rooms off knows who's at the door.</summary>
    [HarmonyPatch(typeof(DoorController), "Update")]
    internal static class DoorUpdatePatch
    {
        private static void Prefix(DoorController __instance, out DoorController __state)
        {
            __state = SplitRooms.RunningController;
            SplitRooms.RunningController = __instance;
        }

        private static Exception Finalizer(Exception __exception, DoorController __state)
        {
            SplitRooms.RunningController = __state;
            return __exception;
        }
    }

    /// <summary>Turning rooms off at a door leaves on the rooms the other player is in or near.</summary>
    [HarmonyPatch(typeof(Door), nameof(Door.Optimize))]
    internal static class DoorOptimizePatch
    {
        private static bool Prefix(Door __instance)
        {
            if (!PlayerContext.Active || SplitSession.Current == null || __instance.deactivatedRooms == null)
            {
                return true;
            }
            SplitRooms.Optimize(__instance);
            return false;
        }
    }

    /// <summary>
    /// Opening a door turns its rooms on (they're the game's again), and closes the other open doors: remembered,
    /// so a door a player stands in stays open (<see cref="SplitRooms.MayClose"/>).
    /// </summary>
    [HarmonyPatch(typeof(Door), nameof(Door.Open))]
    internal static class DoorOpenPatch
    {
        private static void Prefix(Door __instance, out Door __state)
        {
            __state = SplitRooms.OpeningDoor;
            SplitRooms.OpeningDoor = __instance;
            if (PlayerContext.Active && __instance.activatedRooms != null)
            {
                SplitRooms.Opened(__instance);
            }
        }

        private static Exception Finalizer(Exception __exception, Door __state)
        {
            SplitRooms.OpeningDoor = __state;
            return __exception;
        }
    }

    /// <summary>
    /// Level objects that switch themselves on and off by their distance to "the" player (far-away props, gore,
    /// lights by doors) measure from the nearest player instead, so they stay on while either player is near.
    /// </summary>
    [HarmonyPatch]
    internal static class NearestPlayerPatch
    {
        private static IEnumerable<MethodBase> TargetMethods()
        {
            yield return AccessTools.Method(typeof(DisableAtDistance), "Update");
            yield return AccessTools.Method(typeof(GoreZone), "Update");
            yield return AccessTools.Method(typeof(DoorLightsHider), "SlowUpdate");
            // A checkpoint taken re-arms itself once "the player" walks far enough away: once both have.
            yield return AccessTools.Method(typeof(CheckPoint), "Update");
        }

        // First in, last out: these must nest around the current-player wrapper on the same method (patches of
        // equal priority restore in the order they switched, so the later restore would win with a stale player).
        [HarmonyPriority(Priority.First)]
        private static void Prefix(Component __instance, out int __state)
        {
            __state = PlayerContext.Current;
            SplitSession session = SplitSession.Current;
            if (PlayerContext.Active && session != null)
            {
                PlayerContext.Enter(session.NearestSlot(__instance.transform.position));
            }
        }

        [HarmonyPriority(Priority.Last)]
        private static Exception Finalizer(Exception __exception, int __state)
        {
            PlayerContext.Exit(__state);
            return __exception;
        }
    }

    /// <summary>A light that fades with distance remembers "the" camera when it starts; it uses the nearest player's.</summary>
    [HarmonyPatch(typeof(LightDistanceFade), "Update")]
    internal static class LightDistanceFadePatch
    {
        private static readonly AccessTools.FieldRef<LightDistanceFade, Transform> Player = AccessTools.FieldRefAccess<LightDistanceFade, Transform>("player");

        private static void Prefix(LightDistanceFade __instance)
        {
            SplitSession session = SplitSession.Current;
            if (PlayerContext.Active && session != null && Player(__instance) != null)
            {
                Camera camera = session.Rigs[session.NearestSlot(__instance.transform.position)].MainCamera;
                if (camera != null)
                {
                    Player(__instance) = camera.transform;
                }
            }
        }
    }

    /// <summary>
    /// The lights on either side of a closed door are only shown on the player's side. With the players on
    /// opposite sides, both sides stay lit.
    /// </summary>
    [HarmonyPatch(typeof(DoorLightsHider), nameof(DoorLightsHider.SetSide))]
    internal static class DoorLightsSidePatch
    {
        private static readonly AccessTools.FieldRef<DoorLightsHider, bool> OverridePreviousSide = AccessTools.FieldRefAccess<DoorLightsHider, bool>("overridePreviousSide");

        private static bool Prefix(DoorLightsHider __instance)
        {
            SplitSession session = SplitSession.Current;
            if (!PlayerContext.Active || session == null || !PlayersOnBothSides(__instance, session))
            {
                return true;
            }
            foreach (GameObject light in __instance.sideA)
            {
                light.SetActive(true);
            }
            foreach (GameObject light in __instance.sideB)
            {
                light.SetActive(true);
            }
            // So the next normal call puts one side back.
            OverridePreviousSide(__instance) = true;
            return false;
        }

        private static bool PlayersOnBothSides(DoorLightsHider hider, SplitSession session)
        {
            if (hider.sideA.Length == 0 || hider.sideB.Length == 0)
            {
                return false;
            }
            Vector3 a = Vector3.zero;
            Vector3 b = Vector3.zero;
            foreach (GameObject light in hider.sideA)
            {
                a += light.transform.position;
            }
            foreach (GameObject light in hider.sideB)
            {
                b += light.transform.position;
            }
            a /= hider.sideA.Length;
            b /= hider.sideB.Length;
            bool? firstSideIsA = null;
            foreach (PlayerRig rig in session.Rigs)
            {
                Vector3 position = rig.MainCamera.transform.position;
                if (Vector3.Distance(hider.transform.position, position) > 200f)
                {
                    continue;
                }
                bool sideIsA = Vector3.Distance(a, position) <= Vector3.Distance(b, position);
                if (firstSideIsA.HasValue && firstSideIsA.Value != sideIsA)
                {
                    return true;
                }
                firstSideIsA = sideIsA;
            }
            return false;
        }
    }

    /// <summary>
    /// A pool of water keeps one "the player is touching me" flag, so with both players in it the second one out
    /// was never taken out of it (they kept swimming on dry land). Leaving a pool now acts for the player whose
    /// collider left, with the flag set to whether that player is in it; afterwards the flag says whether anyone is.
    /// </summary>
    [HarmonyPatch(typeof(Water), "RemoveFromWater")]
    internal static class WaterLeavePatch
    {
        private static readonly AccessTools.FieldRef<Water, bool> Touching = AccessTools.FieldRefAccess<Water, bool>("isPlayerTouchingWater");

        // First in, last out around any current-player wrapper (see NearestPlayerPatch).
        [HarmonyPriority(Priority.First)]
        private static void Prefix(Water __instance, Collider col, out int __state)
        {
            __state = -1;
            SplitSession session = SplitSession.Current;
            int slot = PlayerContext.Active && session != null && col != null ? Owners.BodyOf(col) : Owners.None;
            if (slot < 0)
            {
                return;
            }
            __state = PlayerContext.Save();
            PlayerContext.Enter(slot);
            Touching(__instance) = session.Rigs[slot].Movement.touchingWaters.Contains(__instance);
        }

        [HarmonyPriority(Priority.Last)]
        private static Exception Finalizer(Water __instance, Exception __exception, int __state)
        {
            if (__state >= 0)
            {
                PlayerContext.Restore(__state);
                Touching(__instance) = SplitWater.AnyPlayerIn(__instance);
            }
            return __exception;
        }
    }

    /// <summary>
    /// Electricity in water (a zap) hurts "the player" if anyone stands in the water: that was whoever's code made
    /// the zap, maybe the shooter on dry land. It hurts the players actually in the water, each once.
    /// </summary>
    [HarmonyPatch(typeof(EnemyIdentifier), nameof(EnemyIdentifier.Zap))]
    internal static class WaterZapPatch
    {
        [HarmonyPriority(Priority.First)]
        private static void Prefix(EnemyIdentifier sourceEid, Water sourceWater, out int __state)
        {
            __state = -1;
            int inWater = PlayerContext.Active ? SplitWater.PlayersIn(sourceWater, sourceEid) : 0;
            if (inWater == 0)
            {
                return;
            }
            __state = PlayerContext.Save();
            // The game's own code hurts the current player: make that one of the players in the water.
            if ((inWater & (1 << PlayerContext.Current)) == 0)
            {
                PlayerContext.Enter(1 - PlayerContext.Current);
            }
            SplitWater.ZapSecond = inWater & ~(1 << PlayerContext.Current);
        }

        private static void Postfix(Vector3 position)
        {
            int second = SplitWater.ZapSecond;
            SplitWater.ZapSecond = 0;
            for (int slot = 0; slot < 2; slot++)
            {
                if ((second & (1 << slot)) != 0)
                {
                    SplitWater.Shock(slot, position);
                }
            }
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
    /// The muffled underwater sound is one switch on the game's mixer, and the sound is heard from player 1's
    /// position (the game has one listener): it follows player 1 going under and coming up.
    /// </summary>
    [HarmonyPatch(typeof(AudioMixerController), nameof(AudioMixerController.IsInWater))]
    internal static class UnderwaterSoundPatch
    {
        private static bool Prefix()
        {
            return !PlayerContext.Active || PlayerContext.Current == PlayerContext.P1;
        }
    }
}
