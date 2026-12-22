using System;
using System.Collections.Generic;
using System.Globalization;
using System.Linq;
using System.Reflection;
using System.Reflection.Emit;
using HarmonyLib;
using Newtonsoft.Json.Linq;

namespace UltrakillSplitscreen
{
    /// <summary>
    /// Reads of per-player settings return the current player's own value (when they've saved one; otherwise the
    /// game's value, which is the starting point for both players). The SPLITSCREEN tab's options come from the
    /// mod's own config (<see cref="SplitOptions"/>). One patch class per value type, because a patch's __result
    /// must have the method's exact return type. Values are read straight from the stored token (the game reads
    /// some of these every frame or every hit, and Newtonsoft's Value&lt;T&gt; boxes a new object each time).
    /// </summary>
    [HarmonyPatch]
    internal static class SettingsReadFloatPatch
    {
        private static IEnumerable<MethodBase> TargetMethods()
        {
            yield return AccessTools.Method(typeof(PrefsManager), nameof(PrefsManager.GetFloat));
            yield return AccessTools.Method(typeof(PrefsManager), nameof(PrefsManager.GetFloatLocal));
        }

        private static bool Prefix(string key, ref float __result)
        {
            if (SplitOptions.TryGetFloat(key, out float option))
            {
                __result = option;
                return false;
            }
            if (SplitSettings.IsRouted(key) && SplitSettings.TryGet(key, out JToken value) && (value.Type == JTokenType.Float || value.Type == JTokenType.Integer))
            {
                __result = Convert.ToSingle(((JValue)value).Value, CultureInfo.InvariantCulture);
                return false;
            }
            return true;
        }
    }

    [HarmonyPatch]
    internal static class SettingsReadBoolPatch
    {
        private static IEnumerable<MethodBase> TargetMethods()
        {
            yield return AccessTools.Method(typeof(PrefsManager), nameof(PrefsManager.GetBool));
            yield return AccessTools.Method(typeof(PrefsManager), nameof(PrefsManager.GetBoolLocal));
        }

        private static bool Prefix(string key, ref bool __result)
        {
            if (SplitSettings.IsRouted(key) && SplitSettings.TryGet(key, out JToken value) && value.Type == JTokenType.Boolean)
            {
                __result = (bool)((JValue)value).Value;
                return false;
            }
            return true;
        }
    }

    [HarmonyPatch]
    internal static class SettingsReadIntPatch
    {
        private static IEnumerable<MethodBase> TargetMethods()
        {
            yield return AccessTools.Method(typeof(PrefsManager), nameof(PrefsManager.GetInt));
            yield return AccessTools.Method(typeof(PrefsManager), nameof(PrefsManager.GetIntLocal));
        }

        private static bool Prefix(string key, ref int __result)
        {
            if (SplitOptions.TryGetInt(key, out int option))
            {
                __result = option;
                return false;
            }
            if (SplitSettings.IsRouted(key) && SplitSettings.TryGet(key, out JToken value) && value.Type == JTokenType.Integer)
            {
                __result = Convert.ToInt32(((JValue)value).Value, CultureInfo.InvariantCulture);
                return false;
            }
            return true;
        }
    }

    /// <summary>
    /// Writes of per-player settings go to the current player's file (during a pause, that's the player who
    /// paused) and only that player's objects hear about the change; the SPLITSCREEN tab's options go to the mod's
    /// config. The game's prefs files aren't touched.
    /// </summary>
    [HarmonyPatch]
    internal static class SettingsWriteFloatPatch
    {
        private static IEnumerable<MethodBase> TargetMethods()
        {
            yield return AccessTools.Method(typeof(PrefsManager), nameof(PrefsManager.SetFloat));
            yield return AccessTools.Method(typeof(PrefsManager), nameof(PrefsManager.SetFloatLocal));
        }

        private static bool Prefix(string key, float content)
        {
            if (SplitOptions.TrySet(key, content))
            {
                return false;
            }
            if (!SplitSettings.IsRouted(key))
            {
                return true;
            }
            SplitSettings.Set(key, content);
            return false;
        }
    }

    [HarmonyPatch]
    internal static class SettingsWriteBoolPatch
    {
        private static IEnumerable<MethodBase> TargetMethods()
        {
            yield return AccessTools.Method(typeof(PrefsManager), nameof(PrefsManager.SetBool));
            yield return AccessTools.Method(typeof(PrefsManager), nameof(PrefsManager.SetBoolLocal));
        }

        private static bool Prefix(string key, bool content)
        {
            if (SplitOptions.TrySet(key, content))
            {
                return false;
            }
            if (!SplitSettings.IsRouted(key))
            {
                return true;
            }
            SplitSettings.Set(key, content);
            return false;
        }
    }

    [HarmonyPatch]
    internal static class SettingsWriteIntPatch
    {
        private static IEnumerable<MethodBase> TargetMethods()
        {
            yield return AccessTools.Method(typeof(PrefsManager), nameof(PrefsManager.SetInt));
            yield return AccessTools.Method(typeof(PrefsManager), nameof(PrefsManager.SetIntLocal));
        }

        private static bool Prefix(string key, int content)
        {
            if (SplitOptions.TrySet(key, content))
            {
                return false;
            }
            if (!SplitSettings.IsRouted(key))
            {
                return true;
            }
            SplitSettings.Set(key, content);
            return false;
        }
    }

    /// <summary>The camera's look speed is the current player's (the controller player: their stick sensitivity).</summary>
    [HarmonyPatch(typeof(CameraController), "LateUpdate")]
    internal static class SensitivityPatch
    {
        private static IEnumerable<CodeInstruction> Transpiler(IEnumerable<CodeInstruction> instructions)
        {
            FieldInfo sensitivity = AccessTools.Field(typeof(OptionsManager), nameof(OptionsManager.mouseSensitivity));
            int replaced = 0;
            foreach (CodeInstruction instruction in instructions)
            {
                if (instruction.LoadsField(sensitivity))
                {
                    instruction.opcode = OpCodes.Call;
                    instruction.operand = AccessTools.Method(typeof(SplitSettings), nameof(SplitSettings.Sensitivity));
                    replaced++;
                }
                yield return instruction;
            }
            if (replaced == 0)
            {
                Plugin.Log.LogWarning("CameraController.LateUpdate: sensitivity read not found");
            }
        }
    }

    /// <summary>
    /// The controls page is built for the keyboard-and-mouse scheme. For the controller player's menu it shows (and
    /// rebinds, and resets) the controller scheme instead, on that player's own controls.
    /// </summary>
    [HarmonyPatch]
    internal static class ControlsSchemePatch
    {
        private static readonly MethodInfo KeyboardScheme = AccessTools.PropertyGetter(typeof(InputActions), nameof(InputActions.KeyboardMouseScheme));

        private static IEnumerable<MethodBase> TargetMethods()
        {
            foreach (Type type in new[] { typeof(ControlsOptions), typeof(ControlsOptionsKey) })
            {
                foreach (MethodBase method in AccessTools.GetDeclaredMethods(type).Cast<MethodBase>().Concat(NestedMethods(type)))
                {
                    if (method.GetMethodBody() != null && PatchProcessor.ReadMethodBody(method).Any(op => Equals(op.Value, KeyboardScheme)))
                    {
                        yield return method;
                    }
                }
            }
            yield return AccessTools.Method(typeof(InputManager), nameof(InputManager.ResetToDefault), Type.EmptyTypes);
        }

        /// <summary>Lambdas (button callbacks) compile into nested classes.</summary>
        private static IEnumerable<MethodBase> NestedMethods(Type type)
        {
            foreach (Type nested in type.GetNestedTypes(BindingFlags.NonPublic | BindingFlags.Public))
            {
                foreach (MethodInfo method in AccessTools.GetDeclaredMethods(nested))
                {
                    if (!method.IsGenericMethodDefinition && !nested.IsGenericTypeDefinition)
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
                if (instruction.Calls(KeyboardScheme))
                {
                    instruction.opcode = OpCodes.Call;
                    instruction.operand = AccessTools.Method(typeof(SplitSettings), nameof(SplitSettings.Scheme));
                }
                yield return instruction;
            }
        }
    }

    /// <summary>A settings item built while the controller player has the menu gets their label (stick sensitivity).</summary>
    [HarmonyPatch(typeof(SettingsMenu.Components.SettingsItemBuilder), nameof(SettingsMenu.Components.SettingsItemBuilder.ConfigureFrom))]
    internal static class SettingsLabelPatch
    {
        private static void Postfix(SettingsMenu.Components.SettingsItemBuilder __instance)
        {
            SplitMenu.LabelForOwner(__instance);
        }
    }

    /// <summary>
    /// A settings menu made after its scene loaded (the platformer sections' own) gets the SPLITSCREEN tab just
    /// before it first lists its pages.
    /// </summary>
    [HarmonyPatch(typeof(SettingsMenu.Components.SettingsMenu), nameof(SettingsMenu.Components.SettingsMenu.Initialize))]
    internal static class OptionsTabLatePatch
    {
        private static void Prefix(SettingsMenu.Components.SettingsMenu __instance)
        {
            try
            {
                SplitOptionsTab.AddTo(__instance);
            }
            catch (Exception e)
            {
                Plugin.Log.LogWarning($"Options: couldn't add the SPLITSCREEN tab: {e.Message}");
            }
        }
    }

    /// <summary>The SPLITSCREEN tab's reset buttons put back the mod's defaults (the game only knows its own).</summary>
    [HarmonyPatch(typeof(SettingsRestoreDefaultButton), "Start")]
    internal static class OptionDefaultsPatch
    {
        private static readonly AccessTools.FieldRef<SettingsRestoreDefaultButton, float?> DefaultFloat = AccessTools.FieldRefAccess<SettingsRestoreDefaultButton, float?>("defaultFloat");
        private static readonly AccessTools.FieldRef<SettingsRestoreDefaultButton, int?> DefaultInt = AccessTools.FieldRefAccess<SettingsRestoreDefaultButton, int?>("defaultInt");

        private static void Prefix(SettingsRestoreDefaultButton __instance)
        {
            object value = SplitOptions.Owns(__instance.settingKey) ? SplitOptions.DefaultFor(__instance.settingKey) : null;
            if (value is float number)
            {
                DefaultFloat(__instance) = number;
            }
            else if (value is int choice)
            {
                DefaultInt(__instance) = choice;
            }
        }
    }

    /// <summary>
    /// The controls page keeps "the" player's controls from when it was first opened. It takes the menu owner's each
    /// time it's shown: otherwise it showed, and changed, the keys of whoever had opened it first.
    /// </summary>
    [HarmonyPatch]
    internal static class ControlsPageOwnerPatch
    {
        private static readonly AccessTools.FieldRef<ControlsOptions, InputManager> Controls = AccessTools.FieldRefAccess<ControlsOptions, InputManager>("inman");

        private static IEnumerable<MethodBase> TargetMethods()
        {
            yield return AccessTools.Method(typeof(ControlsOptions), "OnEnable");
            yield return AccessTools.Method(typeof(ControlsOptions), "Rebuild");
            yield return AccessTools.Method(typeof(ControlsOptions), nameof(ControlsOptions.ResetToDefault));
        }

        private static void Prefix(ControlsOptions __instance)
        {
            if (PlayerContext.Active)
            {
                Controls(__instance) = MonoSingleton<InputManager>.Instance;
            }
        }
    }

    /// <summary>"Reset all" on the controls page is kept at once, like every other change (<see cref="SplitInput"/>).</summary>
    [HarmonyPatch(typeof(InputManager), nameof(InputManager.ResetToDefault), new Type[0])]
    internal static class ControlsResetSavePatch
    {
        private static void Postfix(InputManager __instance)
        {
            if (SplitSession.Current != null)
            {
                __instance.SaveBindings(__instance.InputSource.Actions.asset);
            }
        }
    }

    /// <summary>
    /// Rebinding for the controller player listens to their controller only; when both players have keyboards, to the
    /// player's own keyboard and mouse (the PC's hears every key too, and would count each press twice).
    /// </summary>
    [HarmonyPatch(typeof(InputManager), nameof(InputManager.WaitForButton))]
    internal static class Player2RebindPatch
    {
        private static void Prefix(InputManager __instance, ref List<string> allowedPaths)
        {
            int slot = PlayerContext.Active ? Owners.Of(__instance) : Owners.None;
            if (SplitInput.UsesPad(slot))
            {
                allowedPaths = new List<string> { "<Gamepad>" };
            }
            else if (slot >= 0 && SplitInput.BothKeyboards)
            {
                allowedPaths = SplitKeyboards.DevicesOf(slot).Select(d => d.path).ToList();
            }
        }
    }

    /// <summary>
    /// Pausing and unpausing act on "the" player: always player 1 here, whoever pressed the button, and then the
    /// same is done for player 2 (<see cref="SplitMenu"/>).
    /// </summary>
    [HarmonyPatch(typeof(OptionsManager), nameof(OptionsManager.Pause))]
    internal static class PausePatch
    {
        [HarmonyPriority(Priority.First)]
        private static void Prefix()
        {
            PlayerContext.Enter(PlayerContext.P1);
        }

        private static void Postfix(OptionsManager __instance)
        {
            if (SplitSession.Current != null && !__instance.mainMenu)
            {
                SplitMenu.OnPaused(SplitSession.Current);
            }
        }

        [HarmonyPriority(Priority.Last)]
        private static Exception Finalizer(Exception __exception)
        {
            PlayerContext.Exit(PlayerContext.Baseline);
            return __exception;
        }
    }

    [HarmonyPatch(typeof(OptionsManager), nameof(OptionsManager.UnPause))]
    internal static class UnpausePatch
    {
        [HarmonyPriority(Priority.First)]
        private static void Prefix()
        {
            PlayerContext.Enter(PlayerContext.P1);
        }

        private static void Postfix()
        {
            if (SplitSession.Current != null)
            {
                SplitMenu.OnUnpaused(SplitSession.Current);
            }
        }

        [HarmonyPriority(Priority.Last)]
        private static Exception Finalizer(Exception __exception)
        {
            PlayerContext.Exit(PlayerContext.Baseline);
            return __exception;
        }
    }
}
