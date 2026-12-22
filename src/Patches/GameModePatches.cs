using System;
using HarmonyLib;
using Sandbox.Arm;
using ULTRAKILL.Cheats;
using UnityEngine;
using UnityEngine.InputSystem;

namespace UltrakillSplitscreen
{
    /// <summary>The Cyber Grind's end of a run: only when both players are down (<see cref="SplitCyberGrind"/>).</summary>
    [HarmonyPatch(typeof(FinalCyberRank), nameof(FinalCyberRank.GameOver))]
    internal static class CyberGrindGameOverPatch
    {
        private static bool Prefix(FinalCyberRank __instance)
        {
            return SplitCyberGrind.BeforeGameOver(__instance);
        }
    }

    /// <summary>A new Cyber Grind wave: both players are refilled and a downed player comes back.</summary>
    [HarmonyPatch(typeof(EndlessGrid), "NextWave")]
    internal static class CyberGrindWavePatch
    {
        private static void Postfix()
        {
            SplitCyberGrind.WaveStarted();
        }
    }

    /// <summary>The Sandbox's spawner arm: player 2 gets their own when the game hands it out (<see cref="SplitSandbox"/>).</summary>
    [HarmonyPatch(typeof(SummonSandboxArm), nameof(SummonSandboxArm.Enable))]
    internal static class SpawnerArmOnPatch
    {
        private static void Postfix(SummonSandboxArm __instance, CheatsManager manager)
        {
            SplitSandbox.AfterEnable(__instance, manager);
        }
    }

    [HarmonyPatch(typeof(SummonSandboxArm), nameof(SummonSandboxArm.Disable))]
    internal static class SpawnerArmOffPatch
    {
        private static void Postfix(SummonSandboxArm __instance)
        {
            SplitSandbox.AfterDisable(__instance);
        }
    }

    /// <summary>A spawner arm's frame: remembered, so the spawn menu knows who opened it.</summary>
    [HarmonyPatch(typeof(SandboxArm), "Update")]
    internal static class SpawnerArmUpdatePatch
    {
        private static void Prefix(SandboxArm __instance)
        {
            if (SplitSession.Current != null)
            {
                SplitSandbox.ArmUpdating(__instance);
            }
        }
    }

    [HarmonyPatch(typeof(SpawnMenu), "OnEnable")]
    internal static class SpawnMenuOpenPatch
    {
        private static void Postfix()
        {
            SplitSandbox.MenuOpened();
        }
    }

    [HarmonyPatch(typeof(SpawnMenu), "OnDisable")]
    internal static class SpawnMenuClosePatch
    {
        private static void Postfix()
        {
            SplitSandbox.MenuClosed();
        }
    }

    /// <summary>The spawn menu's frame runs as its owner, so their pause button closes it.</summary>
    [HarmonyPatch(typeof(SpawnMenu), "Update")]
    internal static class SpawnMenuUpdatePatch
    {
        private static void Prefix(out int __state)
        {
            __state = SplitSession.Current != null && PlayerContext.Active ? PlayerContext.Enter(SplitSandbox.MenuSlot) : -1;
        }

        private static Exception Finalizer(Exception __exception, int __state)
        {
            if (__state >= 0)
            {
                PlayerContext.Exit(__state);
            }
            return __exception;
        }
    }

    /// <summary>What's picked in the spawn menu goes to the arm of the player who opened it.</summary>
    [HarmonyPatch(typeof(SpawnMenu), "SelectObject")]
    internal static class SpawnMenuPickPatch
    {
        private static void Prefix(SpawnMenu __instance, out int __state)
        {
            __state = -1;
            if (SplitSession.Current == null || !PlayerContext.Active)
            {
                return;
            }
            int slot = SplitSandbox.MenuSlot;
            SummonSandboxArm arms = SplitSandbox.ArmsFor(slot);
            if (arms != null)
            {
                __instance.armManager = arms;
            }
            __state = PlayerContext.Enter(slot);
        }

        private static Exception Finalizer(SpawnMenu __instance, Exception __exception, int __state)
        {
            if (__state >= 0)
            {
                PlayerContext.Exit(__state);
                SummonSandboxArm main = SplitSandbox.ArmsFor(PlayerContext.P1);
                if (main != null)
                {
                    __instance.armManager = main;
                }
            }
            return __exception;
        }
    }

    /// <summary>Freezing "the player" for a menu freezes each player, as themselves (<see cref="SplitSandbox.FreezeEach"/>).</summary>
    [HarmonyPatch(typeof(OptionsManager), nameof(OptionsManager.Freeze))]
    internal static class FreezePatch
    {
        private static bool Prefix(OptionsManager __instance)
        {
            return SplitSandbox.FreezeEach(__instance, true);
        }
    }

    [HarmonyPatch(typeof(OptionsManager), nameof(OptionsManager.UnFreeze))]
    internal static class UnfreezePatch
    {
        private static bool Prefix(OptionsManager __instance)
        {
            return SplitSandbox.FreezeEach(__instance, false);
        }
    }

    /// <summary>
    /// The cheat menu opens on the keyboard keys (Home, ~) or the controller's View + right trigger; the menu then
    /// belongs to whoever pressed them, like the pause menu.
    /// </summary>
    [HarmonyPatch(typeof(CheatsController), nameof(CheatsController.Update))]
    internal static class CheatMenuOwnerPatch
    {
        private static void Prefix()
        {
            if (SplitSession.Current == null)
            {
                return;
            }
            if (Input.GetKeyDown(KeyCode.Home) || Input.GetKeyDown(KeyCode.Tilde) || Input.GetKeyDown(KeyCode.BackQuote))
            {
                SplitMenu.NotePausePressed(SplitInput.KeyboardPlayerPressing(Key.Home, Key.Backquote));
                return;
            }
            Gamepad pad = Gamepad.current;
            if (pad != null && pad.selectButton.isPressed && pad.rightTrigger.wasPressedThisFrame)
            {
                int slot = SplitInput.OwnerOf(pad);
                if (slot >= 0)
                {
                    SplitMenu.NotePausePressed(slot);
                }
            }
        }
    }
}
