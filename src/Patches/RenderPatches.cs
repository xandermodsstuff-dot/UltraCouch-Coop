using System;
using System.Collections.Generic;
using System.Linq;
using System.Reflection;
using System.Reflection.Emit;
using HarmonyLib;
using UnityEngine;

namespace UltrakillSplitscreen
{
    /// <summary>
    /// The renderer sizes its textures (and outline widths) from the full screen. In split-screen each player's
    /// renderer should use that player's half, so its reads of Screen.width/height go through <see cref="SplitView"/>.
    /// </summary>
    [HarmonyPatch]
    internal static class RendererScreenSizePatch
    {
        private static IEnumerable<MethodBase> TargetMethods()
        {
            yield return AccessTools.Method(typeof(PostProcessV2_Handler), "SetupRTs");
            yield return AccessTools.Method(typeof(PostProcessV2_Handler), "SetupOutlines");
        }

        private static IEnumerable<CodeInstruction> Transpiler(IEnumerable<CodeInstruction> instructions, MethodBase original)
        {
            MethodInfo width = AccessTools.PropertyGetter(typeof(Screen), nameof(Screen.width));
            MethodInfo height = AccessTools.PropertyGetter(typeof(Screen), nameof(Screen.height));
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
                Plugin.Log.LogWarning($"{original.Name}: no Screen.width/height reads found to redirect");
            }
        }
    }

    /// <summary>
    /// The outdoor light (the sun) is re-masked as players walk in and out of buildings, to light the gun only
    /// while someone's outside. Lighting the gun layer also lights player 2's gun layer, or player 2's gun goes dark
    /// outdoors.
    /// </summary>
    [HarmonyPatch]
    internal static class LightMaskPatch
    {
        private static readonly MethodInfo SetCullingMask = AccessTools.PropertySetter(typeof(Light), nameof(Light.cullingMask));

        private static IEnumerable<MethodBase> TargetMethods()
        {
            foreach (MethodInfo method in AccessTools.GetDeclaredMethods(typeof(OutdoorLightMaster)))
            {
                if (method.GetMethodBody() != null && PatchProcessor.ReadMethodBody(method).Any(op => Equals(op.Value, SetCullingMask)))
                {
                    yield return method;
                }
            }
        }

        private static IEnumerable<CodeInstruction> Transpiler(IEnumerable<CodeInstruction> instructions)
        {
            foreach (CodeInstruction instruction in instructions)
            {
                if (instruction.Calls(SetCullingMask))
                {
                    instruction.opcode = OpCodes.Call;
                    instruction.operand = AccessTools.Method(typeof(ViewIsolation), nameof(ViewIsolation.SetLightMask));
                }
                yield return instruction;
            }
        }
    }

    /// <summary>
    /// When a renderer starts it registers the portal system's per-camera hook. Player 2's renderer starting would
    /// register it a second time, so portals would render twice a frame and fail. Only player 1's renderer registers
    /// it; the one hook serves both players' cameras (<see cref="SkyboxPlayer2CameraPatch"/>, <see cref="SplitPortals"/>).
    /// </summary>
    [HarmonyPatch(typeof(ULTRAKILL.Portal.PortalManagerV2), "InitCam")]
    internal static class PortalInitCamPatch
    {
        private static bool Prefix()
        {
            return PlayerContext.Current != PlayerContext.P2;
        }
    }

    /// <summary>
    /// The Limbo and space skies are drawn from "the" camera, before it draws (the portal system's per-camera hook, or
    /// the renderer's when a level has no portal system), for player 1's renderer only: player 2's half showed player
    /// 1's sky picture, turned the way player 1 looks. Each sky now registers with both players' renderers, and player
    /// 2's renderer draws them for player 2's camera.
    /// </summary>
    [HarmonyPatch]
    internal static class SkyboxBothRenderersPatch
    {
        private static readonly MethodInfo AddLimbo = AccessTools.Method(typeof(PostProcessV2_Handler), "AddLimboSkybox");
        private static readonly MethodInfo AddSpace = AccessTools.Method(typeof(PostProcessV2_Handler), "AddSpaceSkybox");

        private static IEnumerable<MethodBase> TargetMethods()
        {
            yield return AccessTools.Method(typeof(LimboSkybox), "OnEnable");
            yield return AccessTools.Method(typeof(SpaceSkybox), "OnEnable");
        }

        private static void Postfix(MonoBehaviour __instance)
        {
            if (!PlayerContext.Active)
            {
                return;
            }
            PostProcessV2_Handler p2 = (PostProcessV2_Handler)PlayerContext.InstanceFor(typeof(PostProcessV2_Handler), PlayerContext.P2);
            if (p2 != null && p2 != MonoSingleton<PostProcessV2_Handler>.Instance)
            {
                (__instance is LimboSkybox ? AddLimbo : AddSpace).Invoke(p2, new object[] { __instance });
            }
        }

        /// <summary>A sky that came on before player 2's renderer existed (at the level start) is added to it now.</summary>
        public static void AddExisting(PostProcessV2_Handler p2)
        {
            foreach (LimboSkybox sky in UnityEngine.Object.FindObjectsOfType<LimboSkybox>())
            {
                AddLimbo.Invoke(p2, new object[] { sky });
            }
            foreach (SpaceSkybox sky in UnityEngine.Object.FindObjectsOfType<SpaceSkybox>())
            {
                AddSpace.Invoke(p2, new object[] { sky });
            }
        }
    }

    /// <summary>
    /// The portal system's per-camera hook, just before a camera draws: for "the" renderer's camera it draws the
    /// portal views, then the skies. It now runs as the player whose camera is drawing, so for player 2's camera it
    /// draws player 2's portal views (<see cref="SplitPortals"/>) and skies with player 2's renderer, and each
    /// camera first binds its own portal pictures. In a level without portals player 2's skies are drawn directly.
    /// </summary>
    [HarmonyPatch(typeof(ULTRAKILL.Portal.PortalManagerV2), "OnPreRenderCallback")]
    internal static class SkyboxPlayer2CameraPatch
    {
        private static readonly MethodInfo RenderSkyboxes = AccessTools.Method(typeof(PostProcessV2_Handler), "RenderSkyboxes");

        /// <summary>Times player 2's skies were drawn, for the test bridge.</summary>
        public static int Drawn;

        private const int NotSwitched = -1;

        private static void Prefix(Camera cam, out int __state)
        {
            __state = NotSwitched;
            if (!PlayerContext.Active || !SplitPortals.HasPortals)
            {
                return;
            }
            int slot = SplitPortals.SlotOfCamera(cam);
            if (slot < 0 || (slot == PlayerContext.P2 && (!SplitPortals.Player2RenderStarted || SplitPortals.DevOff)))
            {
                return;
            }
            __state = PlayerContext.Save();
            PlayerContext.Enter(slot);
            SplitPortals.BindTextures(slot);
        }

        private static void Postfix(Camera cam, int __state)
        {
            SplitSession session = SplitSession.Current;
            if (!PlayerContext.Active || session == null || cam == null)
            {
                return;
            }
            if (__state != NotSwitched)
            {
                SplitFog.Reapply(cam);
                if (cam == session.P2.MainCamera)
                {
                    Drawn++;
                    SplitPortals.Player2Draws++;
                }
                return;
            }
            if (cam != session.P2.MainCamera || session.P2.Renderer == null)
            {
                return;
            }
            int previous = PlayerContext.Enter(PlayerContext.P2);
            try
            {
                RenderSkyboxes.Invoke(session.P2.Renderer, null);
                Drawn++;
            }
            finally
            {
                PlayerContext.Exit(previous);
            }
        }

        private static Exception Finalizer(Exception __exception, int __state)
        {
            if (__state != NotSwitched)
            {
                PlayerContext.Restore(__state);
            }
            return __exception;
        }
    }

    /// <summary>
    /// Player 2's input manager must never write the game's Binds.json (PLAN.md 3.15); player 2's controller layout
    /// goes to player 2's own file instead.
    /// </summary>
    [HarmonyPatch(typeof(InputManager), nameof(InputManager.SaveBindings))]
    internal static class InputManagerSavePatch
    {
        private static bool Prefix(InputManager __instance)
        {
            if (Owners.Of(__instance) != PlayerContext.P2)
            {
                return true;
            }
            SplitSettings.SavePlayer2Bindings(__instance);
            return false;
        }
    }
}
