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
    /// register it a second time, so portals would render twice a frame and fail. Portals in player 2's view are
    /// stage 9 work; until then only player 1's renderer registers the hook.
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
