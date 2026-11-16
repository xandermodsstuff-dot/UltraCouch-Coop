using System;
using HarmonyLib;
using ULTRAKILL.Portal;
using UnityEngine;
using UnityEngine.Rendering;

namespace UltrakillSplitscreen
{
    /// <summary>
    /// The portal manager remembers one player to move through portals. Player 2's V1 registering itself would take
    /// that over from player 1, so it's kept aside and checked separately (<see cref="SplitPortals.CheckPlayer2"/>).
    /// </summary>
    [HarmonyPatch(typeof(PortalManagerV2), nameof(PortalManagerV2.AddPlayer))]
    internal static class PortalAddPlayerPatch
    {
        private static bool Prefix(IPortalTraveller traveller)
        {
            return !SplitPortals.TakePlayer2(traveller);
        }
    }

    /// <summary>Player 2 moved through a portal by crouching: their portal check starts from where they are now.</summary>
    [HarmonyPatch(typeof(PortalManagerV2), nameof(PortalManagerV2.UpdateTraveller))]
    internal static class PortalUpdateTravellerPatch
    {
        private static void Postfix(IPortalTraveller traveller)
        {
            SplitPortals.Player2Updated(traveller);
        }
    }

    /// <summary>Each physics step the game checks whether its player crossed a portal; then player 2 is checked.</summary>
    [HarmonyPatch(typeof(PortalManagerV2), "FixedUpdate")]
    internal static class PortalFixedUpdatePatch
    {
        private static void Postfix(PortalManagerV2 __instance)
        {
            if (SplitPortals.Active)
            {
                SplitPortals.CheckPlayer2(__instance, frame: false);
            }
        }
    }

    /// <summary>
    /// The end of the portal manager's frame: the game checks its player's crossing and sets up the portal views for
    /// player 1's camera; then the same for player 2. Player 1's set-up runs as player 1 (with the field of view and
    /// fog their camera draws with), whoever shared code acts for, and is skipped while nobody sees player 1's picture.
    /// </summary>
    [HarmonyPatch(typeof(PortalManagerV2), "LateUpdate")]
    internal static class PortalLateUpdatePatch
    {
        private static readonly AccessTools.FieldRef<PortalManagerV2, bool> Initialized = AccessTools.FieldRefAccess<PortalManagerV2, bool>("initialized");

        private struct State
        {
            public bool Switched;
            public int Saved;
            public bool SkippedSetup;
            public bool OwnFog;
            public Camera Camera;
            public float Fov;
        }

        private static void Prefix(PortalManagerV2 __instance, out State __state)
        {
            __state = default;
            if (!SplitPortals.Active || !SplitPortals.HasPortals)
            {
                return;
            }
            __state.Switched = true;
            __state.Saved = PlayerContext.Save();
            PlayerContext.Enter(PlayerContext.P1);
            if (SplitPortals.Player1Hidden() && Initialized(__instance))
            {
                Initialized(__instance) = false;
                __state.SkippedSetup = true;
            }
            else
            {
                __state.Camera = SplitSession.Current?.P1.MainCamera;
                if (__state.Camera != null)
                {
                    __state.Fov = __state.Camera.fieldOfView;
                    SplitView.ApplyDrawFov(__state.Camera, PlayerContext.P1);
                }
                __state.OwnFog = SplitFog.PushOwn(PlayerContext.P1);
                SplitPortals.SizeLimit(PlayerContext.P1);
            }
        }

        private static void Postfix(PortalManagerV2 __instance, ref State __state)
        {
            if (!__state.Switched)
            {
                return;
            }
            Undo(__instance, ref __state);
            SplitPortals.CheckPlayer2(__instance, frame: true);
            SplitPortals.SetupPlayer2(__instance);
        }

        private static Exception Finalizer(Exception __exception, PortalManagerV2 __instance, State __state)
        {
            if (__state.Switched)
            {
                Undo(__instance, ref __state);
                PlayerContext.Restore(__state.Saved);
            }
            return __exception;
        }

        private static void Undo(PortalManagerV2 manager, ref State state)
        {
            if (state.SkippedSetup)
            {
                Initialized(manager) = true;
                state.SkippedSetup = false;
            }
            if (state.Camera != null)
            {
                state.Camera.fieldOfView = state.Fov;
                state.Camera = null;
            }
            if (state.OwnFog)
            {
                SplitFog.PopOwn();
                state.OwnFog = false;
            }
        }
    }

    /// <summary>
    /// Player 2's portal renderer keeps its own copy of the renderer's static working list (see
    /// <see cref="SplitPortals.BeforePlayer2Start"/>), and never destroys lists it didn't make.
    /// </summary>
    [HarmonyPatch(typeof(PortalRenderV2), "Start")]
    internal static class PortalRenderStartPatch
    {
        private static void Prefix(PortalRenderV2 __instance, out bool __state)
        {
            __state = SplitPortals.IsPlayer2Render(__instance);
            if (__state)
            {
                SplitPortals.BeforePlayer2Start();
            }
        }

        private static Exception Finalizer(Exception __exception, bool __state)
        {
            if (__state)
            {
                SplitPortals.AfterPlayer2Start(__exception == null);
                if (__exception != null)
                {
                    Plugin.Log.LogError($"Portals: player 2's portal renderer didn't start; their half won't show portals: {__exception}");
                    return null;
                }
            }
            return __exception;
        }
    }

    /// <summary>
    /// Player 2's portal renderer, destroyed with the level, disposes only its own copy of the static working list
    /// (and nothing at all if it never started), so player 1's list is never disposed twice.
    /// </summary>
    [HarmonyPatch(typeof(PortalRenderV2), "OnDestroy")]
    internal static class PortalRenderDestroyPatch
    {
        private static bool Prefix(PortalRenderV2 __instance, out bool __state)
        {
            __state = SplitPortals.IsPlayer2RenderObject(__instance);
            if (!__state)
            {
                return true;
            }
            return SplitPortals.BeforePlayer2Destroy();
        }

        private static Exception Finalizer(Exception __exception, bool __state)
        {
            if (__state)
            {
                SplitPortals.AfterPlayer2Destroy();
            }
            return __exception;
        }
    }

    /// <summary>Player 2's renderer going away mustn't switch off the portal lights player 1's still uses.</summary>
    [HarmonyPatch(typeof(PortalRenderV2), "OnDisable")]
    internal static class PortalRenderDisablePatch
    {
        private static void Postfix(PortalRenderV2 __instance)
        {
            PortalRenderV2 player1 = SplitPortals.RenderOf(PlayerContext.P1);
            if (SplitPortals.IsPlayer2Render(__instance) && player1 != null && player1.isActiveAndEnabled)
            {
                Shader.EnableKeyword("PORTAL_LIGHTS");
            }
        }
    }

    /// <summary>
    /// The portal renderer's occlusion read-back reports to "the" portal renderer; with two, each result goes to the
    /// renderer that asked for it.
    /// </summary>
    [HarmonyPatch(typeof(PortalRenderV2), "OnOcclusionReadbackCompleted")]
    internal static class PortalOcclusionReadbackPatch
    {
        private static readonly AccessTools.FieldRef<PortalRenderV2, AsyncGPUReadbackRequest> Request = AccessTools.FieldRefAccess<PortalRenderV2, AsyncGPUReadbackRequest>("occlusionReadback");
        private static readonly AccessTools.FieldRef<PortalRenderV2, ulong> Bitset = AccessTools.FieldRefAccess<PortalRenderV2, ulong>("occlusionBitset");

        private static bool Prefix(AsyncGPUReadbackRequest request)
        {
            if (!SplitPortals.Active)
            {
                return true;
            }
            for (int slot = 0; slot < 2; slot++)
            {
                PortalRenderV2 render = SplitPortals.RenderOf(slot);
                if (render != null && Request(render).Equals(request))
                {
                    if (!request.hasError)
                    {
                        Bitset(render) = request.GetData<ulong>()[0];
                    }
                    return false;
                }
            }
            return true;
        }
    }

    /// <summary>
    /// Counts each player's portal crossings (test bridge), and tells the fog code who is crossing: a portal can set the
    /// fog and sky of its far side as a player comes through.
    /// </summary>
    [HarmonyPatch(typeof(NewMovement), nameof(NewMovement.OnTravel))]
    internal static class PlayerPortalTravelPatch
    {
        /// <summary>The player crossing a portal right now, or -1.</summary>
        public static int Travelling = -1;

        private static void Prefix(NewMovement __instance, out int __state)
        {
            __state = Travelling;
            Travelling = PlayerContext.Active ? Owners.BodyOf(__instance) : -1;
        }

        private static void Postfix(NewMovement __instance, bool? __result)
        {
            int slot = Owners.BodyOf(__instance);
            if (__result == true && slot >= 0 && slot < 2)
            {
                SplitPortals.Travels[slot]++;
            }
        }

        private static Exception Finalizer(Exception __exception, int __state)
        {
            Travelling = __state;
            return __exception;
        }
    }

    /// <summary>A portal's far-side fog, set as a player comes through it, is that player's (the other keeps theirs).</summary>
    [HarmonyPatch(typeof(Portal), "SetUpdatedSkyFog", typeof(bool))]
    internal static class PortalFogPatch
    {
        private static void Prefix(Portal __instance, bool isEnter)
        {
            int slot = PlayerPortalTravelPatch.Travelling;
            if (slot < 0 || !__instance.enableOverrideFog)
            {
                return;
            }
            SplitFog.PlayerChanged(
                slot,
                isEnter ? __instance.useFogEnter : __instance.useFogExit,
                isEnter ? __instance.overrideFogColorEnter : __instance.overrideFogColorExit,
                isEnter ? __instance.overrideFogStartEnter : __instance.overrideFogStartExit,
                isEnter ? __instance.overrideFogEndEnter : __instance.overrideFogEndExit);
        }
    }
}

namespace UltrakillSplitscreen
{
    /// <summary>A theatre sky (Fraud) that comes on gets player 2's twin (<see cref="SplitTheatreSky"/>).</summary>
    [HarmonyPatch(typeof(FraudTheatreSkybox), "OnEnable")]
    internal static class TheatreSkyEnablePatch
    {
        private static void Postfix(FraudTheatreSkybox __instance)
        {
            if (PlayerContext.Active)
            {
                SplitTheatreSky.Add(__instance);
            }
        }
    }

    /// <summary>
    /// The theatre sky's picture is made the size of the whole screen; in split-screen each is the size of its
    /// player's half (it's only ever shown there).
    /// </summary>
    [HarmonyPatch(typeof(FraudTheatreSkybox), "InitializeRT")]
    internal static class TheatreSkySizePatch
    {
        private static System.Collections.Generic.IEnumerable<CodeInstruction> Transpiler(System.Collections.Generic.IEnumerable<CodeInstruction> instructions)
        {
            System.Reflection.MethodInfo width = AccessTools.PropertyGetter(typeof(Screen), nameof(Screen.width));
            System.Reflection.MethodInfo height = AccessTools.PropertyGetter(typeof(Screen), nameof(Screen.height));
            int replaced = 0;
            foreach (CodeInstruction instruction in instructions)
            {
                if (instruction.Calls(width))
                {
                    instruction.operand = AccessTools.Method(typeof(SplitView), nameof(SplitView.ScreenWidth));
                    replaced++;
                }
                else if (instruction.Calls(height))
                {
                    instruction.operand = AccessTools.Method(typeof(SplitView), nameof(SplitView.ScreenHeight));
                    replaced++;
                }
                yield return instruction;
            }
            if (replaced == 0)
            {
                Plugin.Log.LogWarning("Theatre sky: no Screen.width/height reads found to size per player");
            }
        }
    }
}

namespace UltrakillSplitscreen
{
    /// <summary>
    /// Some portals switch off while "the player" is far from both of their sides (<c>Portal.disableRange</c>, measured
    /// from player 1 when the portal scene is rebuilt each frame): one next to player 2 stayed off. Such a portal is
    /// kept on while either player is in range.
    /// </summary>
    [HarmonyPatch(typeof(PortalScene), nameof(PortalScene.Sync))]
    internal static class PortalRangePatch
    {
        private static readonly System.Collections.Generic.List<(Portal portal, float range)> Changed = new System.Collections.Generic.List<(Portal, float)>();

        private static void Prefix(System.Collections.Generic.List<Portal> portals)
        {
            Changed.Clear();
            SplitSession session = SplitSession.Current;
            if (!PlayerContext.Active || session == null || portals == null)
            {
                return;
            }
            for (int i = 0; i < portals.Count; i++)
            {
                Portal portal = portals[i];
                if ((object)portal == null || portal.disableRange <= 0f || !portal || portal.entry == null || portal.exit == null)
                {
                    continue;
                }
                float range = portal.disableRange * portal.disableRange;
                foreach (PlayerRig rig in session.Rigs)
                {
                    if (rig?.Movement == null || rig.Movement.dead)
                    {
                        continue;
                    }
                    Vector3 at = rig.Movement.transform.position;
                    if ((at - portal.entry.position).sqrMagnitude <= range || (at - portal.exit.position).sqrMagnitude <= range)
                    {
                        Changed.Add((portal, portal.disableRange));
                        portal.disableRange = 0f;
                        break;
                    }
                }
            }
        }

        private static Exception Finalizer(Exception __exception)
        {
            foreach ((Portal portal, float range) in Changed)
            {
                if (portal != null)
                {
                    portal.disableRange = range;
                }
            }
            Changed.Clear();
            return __exception;
        }
    }
}
