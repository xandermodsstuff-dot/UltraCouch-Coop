using System;
using System.Collections.Generic;
using System.Reflection;
using HarmonyLib;
using UnityEngine;

namespace UltrakillSplitscreen
{
    /// <summary>
    /// Each placed sound is mixed for both players' heads (<see cref="SplitAudio"/>): where the game's mixer adds the
    /// listener's output for a sound, it adds player 2's head too, and listens from player 2's head instead of player
    /// 1's while player 1 is down. (A transpiler on the mixer's loop rather than a patch on the small method it calls,
    /// which the runtime may inline.)
    /// </summary>
    [HarmonyPatch(typeof(VirtualAudioManager), "UpdateSources")]
    internal static class SoundListenersPatch
    {
        private static readonly MethodInfo AddOutput = AccessTools.Method(typeof(VirtualAudioFilter), "AddOutput", new[] { typeof(Vector3), typeof(Vector3), typeof(Vector3), typeof(float) });
        private static readonly Action<VirtualAudioFilter, Vector3, Vector3, Vector3, float> AddOne =
            AccessTools.MethodDelegate<Action<VirtualAudioFilter, Vector3, Vector3, Vector3, float>>(AddOutput);

        // A level script switching both players off (a cutscene) leaves no listener: the mixer, which normally only
        // runs in portal levels, would fail on it every frame. Nothing is heard then anyway.
        private static bool Prefix(AudioListener audioListener)
        {
            return audioListener != null;
        }

        private static IEnumerable<CodeInstruction> Transpiler(IEnumerable<CodeInstruction> instructions)
        {
            int replaced = 0;
            foreach (CodeInstruction instruction in instructions)
            {
                if (instruction.Calls(AddOutput))
                {
                    instruction.opcode = System.Reflection.Emit.OpCodes.Call;
                    instruction.operand = AccessTools.Method(typeof(SoundListenersPatch), nameof(AddOutputs));
                    replaced++;
                }
                yield return instruction;
            }
            if (replaced == 0)
            {
                Plugin.Log.LogWarning("Sound: the mixer's listener output wasn't found; sounds follow player 1 only");
            }
        }

        /// <summary>The game's call for one sound, with both players' heads.</summary>
        private static void AddOutputs(VirtualAudioFilter filter, Vector3 listenerPosition, Vector3 listenerRight, Vector3 position, float initialDistance)
        {
            if (!PlayerContext.Active)
            {
                AddOne(filter, listenerPosition, listenerRight, position, initialDistance);
                return;
            }
            // Each player's head, whatever listener the mixer found.
            int main = SplitAudio.MainSlot();
            Transform first = SplitAudio.Ears(main);
            if (first != null)
            {
                listenerPosition = first.position;
                listenerRight = first.right;
            }
            if (main != PlayerContext.P1)
            {
                SplitAudio.CountMoved();
            }
            AddOne(filter, listenerPosition, listenerRight, position, initialDistance);
            Transform p2 = SplitAudio.Ears(PlayerContext.P2);
            if (p2 != null && SplitAudio.Listening() == 3)
            {
                AddOne(filter, p2.position, p2.right, position, initialDistance);
                SplitAudio.CountSecond();
            }
        }
    }

    /// <summary>
    /// The mixer looks for "the" audio listener as any one on an active object: it found player 2's (switched off, but
    /// on an active camera). It's player 1's, the one Unity hears with.
    /// </summary>
    [HarmonyPatch(typeof(VirtualAudioManager), nameof(VirtualAudioManager.GetAudioListener))]
    internal static class SoundListenerPatch
    {
        private static readonly AccessTools.FieldRef<VirtualAudioManager, AudioListener> Listener = AccessTools.FieldRefAccess<VirtualAudioManager, AudioListener>("m_Listener");

        private static void Postfix(VirtualAudioManager __instance, ref AudioListener __result)
        {
            if (!PlayerContext.Active || __result == null || __result.enabled)
            {
                return;
            }
            Transform ears = SplitAudio.Ears(PlayerContext.P1);
            AudioListener p1 = ears != null ? ears.GetComponent<AudioListener>() : null;
            if (p1 != null && p1.isActiveAndEnabled)
            {
                Listener(__instance) = p1;
                __result = p1;
            }
        }
    }

    /// <summary>
    /// The game only runs its own mixer in levels with portals (elsewhere Unity places sounds for its one listener,
    /// player 1's head): the portal system switches it on or off every frame. In split-screen it stays on, so sounds
    /// can be mixed for both players. (Switching it off wipes every sound's mixing state, so the switch itself is
    /// replaced rather than undone afterwards.)
    /// </summary>
    [HarmonyPatch(typeof(ULTRAKILL.Portal.PortalManagerV2), "Update")]
    internal static class SoundMixerOnPatch
    {
        private static readonly MethodInfo SetEnabled = AccessTools.PropertySetter(typeof(Behaviour), nameof(Behaviour.enabled));

        private static IEnumerable<CodeInstruction> Transpiler(IEnumerable<CodeInstruction> instructions)
        {
            int replaced = 0;
            foreach (CodeInstruction instruction in instructions)
            {
                if (instruction.Calls(SetEnabled))
                {
                    instruction.opcode = System.Reflection.Emit.OpCodes.Call;
                    instruction.operand = AccessTools.Method(typeof(SoundMixerOnPatch), nameof(SetMixerEnabled));
                    replaced++;
                }
                yield return instruction;
            }
            if (replaced == 0)
            {
                Plugin.Log.LogWarning("Sound: the portal system's mixer switch wasn't found; sounds follow player 1 only");
            }
        }

        private static void SetMixerEnabled(Behaviour behaviour, bool enabled)
        {
            if (PlayerContext.Active && SplitSession.Current != null && behaviour is VirtualAudioManager)
            {
                enabled = true;
            }
            if (behaviour.enabled != enabled)
            {
                behaviour.enabled = enabled;
            }
        }
    }

    /// <summary>
    /// The muffled underwater sound is one switch on the game's mixer: it follows the player whose head the game's own
    /// listener stands for (player 1, or player 2 while player 1 is down) going under and coming up.
    /// </summary>
    [HarmonyPatch(typeof(AudioMixerController), nameof(AudioMixerController.IsInWater))]
    internal static class UnderwaterSoundPatch
    {
        private static bool Prefix()
        {
            return !PlayerContext.Active || PlayerContext.Current == SplitAudio.MainSlot();
        }
    }
}
