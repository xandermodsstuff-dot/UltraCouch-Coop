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
    /// Level objects that switch themselves on and off by their distance to "the" player (far-away props, lights by
    /// doors) measure from the nearest player instead, so they stay on while either player is near.
    /// </summary>
    [HarmonyPatch]
    internal static class NearestPlayerPatch
    {
        private static IEnumerable<MethodBase> TargetMethods()
        {
            yield return AccessTools.Method(typeof(DisableAtDistance), "Update");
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

    /// <summary>
    /// A gore zone hides its blood and gibs while "the" camera is farther than its render distance from it and from
    /// its extra check points. With two players it stays shown while either player is near any of them (measuring
    /// from the nearest player to the zone itself missed a player standing at one of its check points).
    /// </summary>
    [HarmonyPatch(typeof(GoreZone), "Update")]
    internal static class GoreZoneRangePatch
    {
        private static bool Prefix(GoreZone __instance)
        {
            SplitSession session = SplitSession.Current;
            if (!PlayerContext.Active || session == null)
            {
                return true;
            }
            float range = __instance.goreRenderDistance;
            if (range == 0f)
            {
                return false;
            }
            bool near = false;
            foreach (PlayerRig rig in session.Rigs)
            {
                if (rig?.MainCamera == null)
                {
                    continue;
                }
                Vector3 eye = rig.MainCamera.transform.position;
                if (Near(eye, __instance.transform.position, range))
                {
                    near = true;
                    break;
                }
                Transform[] checkers = __instance.extraGoreRenderDistanceCheckers;
                for (int i = 0; checkers != null && i < checkers.Length && !near; i++)
                {
                    near = checkers[i] != null && Near(eye, checkers[i].position, range);
                }
                if (near)
                {
                    break;
                }
            }
            if (near == __instance.goreUnrendered)
            {
                __instance.goreUnrendered = !near;
                __instance.goreZone.gameObject.SetActive(near);
                __instance.gibZone.gameObject.SetActive(near);
            }
            return false;
        }

        private static bool Near(Vector3 a, Vector3 b, float range)
        {
            return (a - b).sqrMagnitude <= range * range;
        }
    }

    /// <summary>
    /// The SIMPLIFY ENEMIES option outlines enemies farther than a set distance from "the" player, whom each enemy
    /// remembers when it starts: with two players that was whichever one it started with. It measures from the
    /// nearest player now. Outside split-screen a remembered player that's gone (player 2) is replaced by the game's.
    /// </summary>
    [HarmonyPatch(typeof(EnemySimplifier), nameof(EnemySimplifier.SetOutline))]
    internal static class EnemySimplifierPlayerPatch
    {
        private static readonly AccessTools.FieldRef<EnemySimplifier, GameObject> Player = AccessTools.FieldRefAccess<EnemySimplifier, GameObject>("player");

        private static void Prefix(EnemySimplifier __instance)
        {
            SplitSession session = SplitSession.Current;
            if (PlayerContext.Active && session != null)
            {
                NewMovement nearest = session.Rigs[session.NearestSlot(__instance.transform.position)].Movement;
                if (nearest != null)
                {
                    Player(__instance) = nearest.gameObject;
                }
            }
            else if (Player(__instance) == null && MonoSingleton<NewMovement>.Instance != null)
            {
                Player(__instance) = MonoSingleton<NewMovement>.Instance.gameObject;
            }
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
    /// A terminal's screen is used with an invisible pointer in the middle of "the" camera's view and the fire button.
    /// It acts for the player using a terminal (<see cref="SplitZones.TerminalUser"/>): their view, their fire button
    /// (a controller's trigger for player 2), and the screen of the terminal they're at. Player 1 if both are.
    /// The screen's events come from its canvas's camera, player 1's "Shop Camera" (a child of their camera): player 2
    /// gets their own copy of it.
    /// </summary>
    [HarmonyPatch]
    internal static class ShopPointerPatch
    {
        private static readonly System.Type PointerType = AccessTools.TypeByName("ControllerPointer");
        private static readonly FieldInfo Raycasters = AccessTools.Field(PointerType, "raycasters");

        // Each terminal's screen, and the camera it had (player 1's).
        private static readonly Dictionary<ScreenZone, UnityEngine.UI.GraphicRaycaster> Screens = new Dictionary<ScreenZone, UnityEngine.UI.GraphicRaycaster>();
        private static readonly Dictionary<Canvas, Camera> OriginalCameras = new Dictionary<Canvas, Camera>();

        /// <summary>Who the pointer acted for last, and how many times it ran for a terminal's user, for the test bridge.</summary>
        public static int LastUser = -1;

        public static int Runs;

        public static void End()
        {
            Screens.Clear();
            OriginalCameras.Clear();
            LastUser = -1;
            Runs = 0;
        }

        private static MethodBase TargetMethod()
        {
            return AccessTools.Method(PointerType, "Update");
        }

        [HarmonyPriority(Priority.First)]
        private static void Prefix(out int __state)
        {
            __state = -1;
            SplitSession session = SplitSession.Current;
            if (!PlayerContext.Active || session == null)
            {
                return;
            }
            int user = SplitZones.TerminalUser(out ScreenZone zone);
            if (user < 0)
            {
                return;
            }
            __state = PlayerContext.Save();
            PlayerContext.Enter(user);
            LastUser = user;
            Runs++;
            if (!Screens.TryGetValue(zone, out UnityEngine.UI.GraphicRaycaster screen) || screen == null)
            {
                screen = zone.GetComponentInChildren<UnityEngine.UI.GraphicRaycaster>(true);
                Screens[zone] = screen;
            }
            if (screen == null)
            {
                return;
            }
            // The pointer uses the last screen that came on: the one the user is at goes last.
            if (Raycasters.GetValue(null) is List<UnityEngine.UI.GraphicRaycaster> list && list.Contains(screen) && list[list.Count - 1] != screen)
            {
                list.Remove(screen);
                list.Add(screen);
            }
            Canvas canvas = screen.GetComponent<Canvas>();
            if (canvas == null)
            {
                return;
            }
            if (!OriginalCameras.TryGetValue(canvas, out Camera original))
            {
                original = canvas.worldCamera;
                OriginalCameras[canvas] = original;
            }
            Camera wanted = user == PlayerContext.P1 ? original : Player2Copy(session, original);
            if (wanted != null && canvas.worldCamera != wanted)
            {
                canvas.worldCamera = wanted;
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

        /// <summary>Player 2's camera in the place of player 1's <paramref name="camera"/> (same path under the rig), or their main camera.</summary>
        private static Camera Player2Copy(SplitSession session, Camera camera)
        {
            if (camera == null || !camera.transform.IsChildOf(session.P1.Root.transform))
            {
                return session.P2.MainCamera;
            }
            string path = Dump.PathOf(camera.transform).Substring(Dump.PathOf(session.P1.Root.transform).Length).TrimStart('/');
            Transform twin = session.P2.Root.transform.Find(path);
            return twin != null && twin.GetComponent<Camera>() is Camera found ? found : session.P2.MainCamera;
        }
    }

    /// <summary>A terminal turning on gets the V1 colour page if it hasn't got it yet (<see cref="V1ColorTerminal"/>).</summary>
    [HarmonyPatch(typeof(ShopZone), nameof(ShopZone.TurnOn))]
    internal static class ShopV1ColorPagePatch
    {
        private static void Prefix(ShopZone __instance)
        {
            if (PlayerContext.Active)
            {
                V1ColorTerminal.AddTo(__instance);
            }
        }
    }

    /// <summary>A player walking into a fog area: it's their fog (<see cref="SplitFog"/>).</summary>
    [HarmonyPatch(typeof(FogEnabler), "OnTriggerEnter")]
    internal static class FogAreaTouchPatch
    {
        private static void Prefix(Collider other, out int __state)
        {
            __state = Owners.None;
            SplitSession session = SplitSession.Current;
            int slot = PlayerContext.Active && session != null && other != null ? Owners.BodyOf(other) : Owners.None;
            // The player's own body collider (their other parts touching it don't count, as in the game).
            if (slot >= 0 && other.transform == session.Rigs[slot].Movement.transform)
            {
                __state = slot;
                SplitFog.BeforeTouch(slot);
            }
        }

        private static void Postfix(FogEnabler __instance, int __state)
        {
            if (__state >= 0)
            {
                SplitFog.AfterTouch(__instance, __state);
            }
        }
    }

    /// <summary>A fog area changing the world's fog: the other player keeps theirs (<see cref="SplitFog"/>).</summary>
    [HarmonyPatch(typeof(FogEnabler), nameof(FogEnabler.Activate))]
    internal static class FogAreaActivatePatch
    {
        private static void Prefix(FogEnabler __instance)
        {
            if (PlayerContext.Active)
            {
                SplitFog.BeforeActivate(__instance);
            }
        }
    }
}
