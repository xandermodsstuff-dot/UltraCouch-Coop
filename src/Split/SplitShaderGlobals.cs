using System.Collections.Generic;
using System.Linq;
using System.Reflection;
using HarmonyLib;
using UnityEngine;

namespace UltrakillSplitscreen
{
    /// <summary>
    /// Some screen effects are global shader values that the final screen pass reads: the red hurt flash, the
    /// power-up vignette, the underwater tint and the death fade (PLAN.md 3.2), and the global UNDERWATER switch
    /// (the underwater look of the world and the screen). Set globally, player 2 getting hurt would flash both
    /// halves, and one player diving put both views underwater. In split-screen those values are kept per player
    /// when that player's code sets them, and each player's values are applied just before their own cameras draw.
    /// </summary>
    internal static class SplitShaderGlobals
    {
        private static readonly HashSet<string> PerPlayer = new HashSet<string>
        {
            "_HurtScreenColor", "_VignetteColor", "_UnderwaterOverlay", "_Deathness", "_Sharpness",
        };

        private static readonly HashSet<string> PerPlayerKeywords = new HashSet<string> { "UNDERWATER" };

        private static readonly Dictionary<string, Color>[] Colors = { new Dictionary<string, Color>(), new Dictionary<string, Color>() };
        private static readonly Dictionary<string, bool>[] Keywords = { new Dictionary<string, bool>(), new Dictionary<string, bool>() };
        private static readonly Dictionary<string, float>[] Floats = { new Dictionary<string, float>(), new Dictionary<string, float>() };
        private static SplitSession session;

        /// <summary>Whose screen values each player's screen shows (a downed player's half shows their partner's).</summary>
        private static readonly int[] Viewer = { 0, 1 };

        private static readonly string[] DeathValues = { "_Deathness", "_Sharpness" };

        public static void Begin(SplitSession splitSession)
        {
            End();
            session = splitSession;
            Viewer[0] = 0;
            Viewer[1] = 1;
            // Both players start from whatever the game has right now.
            foreach (string name in PerPlayer)
            {
                for (int slot = 0; slot < 2; slot++)
                {
                    Colors[slot][name] = Shader.GetGlobalColor(name);
                    Floats[slot][name] = Shader.GetGlobalFloat(name);
                }
            }
            foreach (string keyword in PerPlayerKeywords)
            {
                for (int slot = 0; slot < 2; slot++)
                {
                    Keywords[slot][keyword] = Shader.IsKeywordEnabled(keyword);
                }
            }
            Camera.onPreCull += OnPreCull;
        }

        /// <summary>Each player's stored values, for the test bridge.</summary>
        public static object Describe()
        {
            return Enumerable.Range(0, 2).Select(slot => new
            {
                player = slot + 1,
                colors = Colors[slot].ToDictionary(p => p.Key, p => p.Value.ToString("F2")),
                floats = Floats[slot].ToDictionary(p => p.Key, p => p.Value),
                keywords = Keywords[slot].ToDictionary(p => p.Key, p => p.Value),
            }).ToArray();
        }

        public static void End()
        {
            Camera.onPreCull -= OnPreCull;
            // Leave the game with player 1's values, as if split-screen had never been on.
            if (session != null)
            {
                foreach (KeyValuePair<string, Color> pair in Colors[0])
                {
                    Shader.SetGlobalColor(pair.Key, pair.Value);
                }
                foreach (KeyValuePair<string, float> pair in Floats[0])
                {
                    Shader.SetGlobalFloat(pair.Key, pair.Value);
                }
                foreach (KeyValuePair<string, bool> pair in Keywords[0])
                {
                    SetKeyword(pair.Key, pair.Value);
                }
            }
            session = null;
            foreach (Dictionary<string, Color> table in Colors)
            {
                table.Clear();
            }
            foreach (Dictionary<string, float> table in Floats)
            {
                table.Clear();
            }
            foreach (Dictionary<string, bool> table in Keywords)
            {
                table.Clear();
            }
        }

        public static void EnableKeyword(string keyword)
        {
            if (session != null && PlayerContext.Active && PerPlayerKeywords.Contains(keyword))
            {
                Keywords[PlayerContext.Current][keyword] = true;
                return;
            }
            Shader.EnableKeyword(keyword);
        }

        public static void DisableKeyword(string keyword)
        {
            if (session != null && PlayerContext.Active && PerPlayerKeywords.Contains(keyword))
            {
                Keywords[PlayerContext.Current][keyword] = false;
                return;
            }
            Shader.DisableKeyword(keyword);
        }

        private static void SetKeyword(string keyword, bool on)
        {
            if (on)
            {
                Shader.EnableKeyword(keyword);
            }
            else
            {
                Shader.DisableKeyword(keyword);
            }
        }

        public static void SetGlobalColor(string name, Color value)
        {
            if (session != null && PlayerContext.Active && PerPlayer.Contains(name))
            {
                Colors[PlayerContext.Current][name] = value;
                return;
            }
            Shader.SetGlobalColor(name, value);
        }

        public static void SetGlobalFloat(string name, float value)
        {
            if (session != null && PlayerContext.Active && PerPlayer.Contains(name))
            {
                Floats[PlayerContext.Current][name] = value;
                // With both players down, the game's death fade is everyone's.
                if (SplitDeath.BothDown && System.Array.IndexOf(DeathValues, name) >= 0)
                {
                    Floats[1 - PlayerContext.Current][name] = value;
                }
                return;
            }
            Shader.SetGlobalFloat(name, value);
        }

        /// <summary>A downed player's screen shows <paramref name="viewer"/>'s values (their partner's picture).</summary>
        public static void SetViewer(int slot, int viewer)
        {
            Viewer[slot] = viewer;
        }

        /// <summary>After a restart: no player is dead any more.</summary>
        public static void ClearDeath()
        {
            foreach (Dictionary<string, float> table in Floats)
            {
                foreach (string name in DeathValues)
                {
                    table[name] = 0f;
                }
            }
        }

        private static void OnPreCull(Camera cam)
        {
            if (session == null)
            {
                return;
            }
            foreach (PlayerRig rig in session.Rigs)
            {
                if (rig != null && (cam == rig.MainCamera || cam == rig.HudCamera || cam == rig.VirtualCamera))
                {
                    // The screen camera draws the finished picture, which is the viewed player's.
                    int slot = cam == rig.VirtualCamera ? Viewer[rig.Slot] : rig.Slot;
                    foreach (KeyValuePair<string, Color> pair in Colors[slot])
                    {
                        Shader.SetGlobalColor(pair.Key, pair.Value);
                    }
                    foreach (KeyValuePair<string, float> pair in Floats[slot])
                    {
                        Shader.SetGlobalFloat(pair.Key, pair.Value);
                    }
                    foreach (KeyValuePair<string, bool> pair in Keywords[slot])
                    {
                        if (Shader.IsKeywordEnabled(pair.Key) != pair.Value)
                        {
                            SetKeyword(pair.Key, pair.Value);
                        }
                    }
                    return;
                }
            }
        }
    }

    /// <summary>Routes the per-player screen effects' global shader writes through <see cref="SplitShaderGlobals"/>.</summary>
    [HarmonyPatch]
    internal static class ShaderGlobalsPatch
    {
        private static readonly MethodInfo SetColor = AccessTools.Method(typeof(Shader), nameof(Shader.SetGlobalColor), new[] { typeof(string), typeof(Color) });
        private static readonly MethodInfo SetFloat = AccessTools.Method(typeof(Shader), nameof(Shader.SetGlobalFloat), new[] { typeof(string), typeof(float) });
        private static readonly MethodInfo Enable = AccessTools.Method(typeof(Shader), nameof(Shader.EnableKeyword), new[] { typeof(string) });
        private static readonly MethodInfo Disable = AccessTools.Method(typeof(Shader), nameof(Shader.DisableKeyword), new[] { typeof(string) });

        private static IEnumerable<MethodBase> TargetMethods()
        {
            System.Type[] types = { typeof(NewMovement), typeof(PowerUpMeter), typeof(UnderwaterController), typeof(DeathSequence), typeof(PostProcessV2_Handler) };
            foreach (System.Type type in types)
            {
                foreach (MethodInfo method in AccessTools.GetDeclaredMethods(type))
                {
                    if (method.GetMethodBody() != null && PatchProcessor.ReadMethodBody(method).Any(op => Equals(op.Value, SetColor) || Equals(op.Value, SetFloat) || Equals(op.Value, Enable) || Equals(op.Value, Disable)))
                    {
                        yield return method;
                    }
                }
            }
        }

        private static IEnumerable<CodeInstruction> Transpiler(IEnumerable<CodeInstruction> instructions)
        {
            foreach (CodeInstruction instruction in instructions)
            {
                if (instruction.Calls(SetColor))
                {
                    instruction.operand = AccessTools.Method(typeof(SplitShaderGlobals), nameof(SplitShaderGlobals.SetGlobalColor));
                }
                else if (instruction.Calls(SetFloat))
                {
                    instruction.operand = AccessTools.Method(typeof(SplitShaderGlobals), nameof(SplitShaderGlobals.SetGlobalFloat));
                }
                else if (instruction.Calls(Enable))
                {
                    instruction.operand = AccessTools.Method(typeof(SplitShaderGlobals), nameof(SplitShaderGlobals.EnableKeyword));
                }
                else if (instruction.Calls(Disable))
                {
                    instruction.operand = AccessTools.Method(typeof(SplitShaderGlobals), nameof(SplitShaderGlobals.DisableKeyword));
                }
                yield return instruction;
            }
        }
    }
}
