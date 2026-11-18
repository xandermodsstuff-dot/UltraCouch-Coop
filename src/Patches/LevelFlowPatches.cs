using System;
using System.Collections.Generic;
using System.Reflection;
using HarmonyLib;
using UnityEngine;

namespace UltrakillSplitscreen
{
    /// <summary>Who a teleport moved, and from where (kept between a patch's prefix and postfix).</summary>
    internal struct MoveState
    {
        public int Slot;
        public Vector3 Before;
    }

    /// <summary>A player walking into an arena's trigger counts as being in that combat room (<see cref="SplitArenas"/>).</summary>
    [HarmonyPatch(typeof(ActivateArena), "OnTriggerEnter")]
    internal static class ArenaTriggerPatch
    {
        private static void Prefix(ActivateArena __instance, Collider other, out ActivateArena __state)
        {
            __state = SplitArenas.RunningArena;
            SplitArenas.RunningArena = __instance;
            if (PlayerContext.Active && !__instance.forEnemy && other != null && other.CompareTag("Player"))
            {
                SplitArenas.Touched(__instance.gameObject, Owners.BodyOf(other));
            }
        }

        private static Exception Finalizer(Exception __exception, ActivateArena __state)
        {
            SplitArenas.RunningArena = __state;
            return __exception;
        }
    }

    /// <summary>An arena that waits for a status starts from its own frame; that start can be held back too.</summary>
    [HarmonyPatch(typeof(ActivateArena), "Update")]
    internal static class ArenaUpdatePatch
    {
        private static void Prefix(ActivateArena __instance, out ActivateArena __state)
        {
            __state = SplitArenas.RunningArena;
            SplitArenas.RunningArena = __instance;
        }

        private static Exception Finalizer(Exception __exception, ActivateArena __state)
        {
            SplitArenas.RunningArena = __state;
            return __exception;
        }
    }

    /// <summary>A combat room's fight waits until every living player is in.</summary>
    [HarmonyPatch(typeof(ActivateArena), nameof(ActivateArena.Activate))]
    internal static class ArenaActivatePatch
    {
        private static bool Prefix(ActivateArena __instance)
        {
            return !PlayerContext.Active || SplitArenas.AllowArena(__instance);
        }
    }

    /// <summary>
    /// A player walking into an event trigger: for combat rooms and for rooms its events turn off; and if it doesn't
    /// fire for them (it already fired for their partner), they still get its rooms (<see cref="SplitRooms.AfterTouchedActivator"/>).
    /// </summary>
    [HarmonyPatch(typeof(ObjectActivator), "OnTriggerEnter")]
    internal static class ActivatorTriggerPatch
    {
        private static bool Prefix(ObjectActivator __instance, Collider other, out int __state)
        {
            __state = Owners.None;
            if (!PlayerContext.Active || __instance.forEnemies || other == null || !other.CompareTag("Player"))
            {
                return true;
            }
            int slot = Owners.BodyOf(other);
            if (slot >= 0)
            {
                // Two players can make a pair of switch boxes fire each other forever (SplitTriggerLoops).
                if (!SplitTriggerLoops.AllowEnter(__instance, other, slot))
                {
                    return false;
                }
                __state = slot;
                SplitRooms.TouchedActivator(__instance.gameObject, slot);
                SplitArenas.Touched(__instance.gameObject, slot);
            }
            return true;
        }

        private static void Postfix(ObjectActivator __instance, int __state)
        {
            if (__state >= 0 && PlayerContext.Active)
            {
                SplitRooms.AfterTouchedActivator(__instance, __state);
            }
        }
    }

    /// <summary>A player leaving an event trigger box whose entry was ignored as a loop: ignored too, so its count stays right.</summary>
    [HarmonyPatch(typeof(ObjectActivator), "OnTriggerExit")]
    internal static class ActivatorTriggerExitPatch
    {
        private static bool Prefix(ObjectActivator __instance, Collider other)
        {
            if (!PlayerContext.Active || __instance.forEnemies || other == null || !other.CompareTag("Player"))
            {
                return true;
            }
            int slot = Owners.BodyOf(other);
            return slot < 0 || SplitTriggerLoops.AllowExit(__instance, slot);
        }
    }

    /// <summary>
    /// An event trigger firing: held back if it starts a combat room not everyone is in yet; otherwise its events
    /// run knowing which trigger fired them (<see cref="SplitRooms.FilterEventRooms"/>).
    /// </summary>
    [HarmonyPatch(typeof(ObjectActivator), nameof(ObjectActivator.Activate), typeof(bool))]
    internal static class ActivatorActivatePatch
    {
        private static bool Prefix(ObjectActivator __instance, out ObjectActivator __state)
        {
            __state = SplitRooms.RunningActivator;
            if (!PlayerContext.Active)
            {
                return true;
            }
            if (!SplitArenas.AllowActivator(__instance))
            {
                return false;
            }
            SplitRooms.RunningActivator = __instance;
            return true;
        }

        private static Exception Finalizer(Exception __exception, ObjectActivator __state)
        {
            SplitRooms.RunningActivator = __state;
            return __exception;
        }
    }

    /// <summary>
    /// A level event doesn't switch off a room another player can still see, or the floor under a player who isn't
    /// at its trigger (<see cref="SplitRooms.FilterEventRooms"/>).
    /// </summary>
    [HarmonyPatch(typeof(UltrakillEvent), nameof(UltrakillEvent.Invoke))]
    internal static class EventRoomsPatch
    {
        private static void Prefix(UltrakillEvent __instance, out GameObject[] __state)
        {
            __state = null;
            if (!PlayerContext.Active)
            {
                return;
            }
            GameObject[] filtered = SplitRooms.FilterEventRooms(__instance);
            if (filtered != null)
            {
                __state = __instance.toDisActivateObjects;
                __instance.toDisActivateObjects = filtered;
            }
        }

        private static Exception Finalizer(Exception __exception, UltrakillEvent __instance, GameObject[] __state)
        {
            if (__state != null)
            {
                __instance.toDisActivateObjects = __state;
            }
            return __exception;
        }
    }

    /// <summary>A level event undone (an event trigger's "turn back"): the rooms it turns back on are the game's again.</summary>
    [HarmonyPatch(typeof(UltrakillEvent), nameof(UltrakillEvent.Revert))]
    internal static class EventRevertPatch
    {
        private static void Prefix(UltrakillEvent __instance)
        {
            if (PlayerContext.Active)
            {
                SplitRooms.EventReverted(__instance);
            }
        }
    }

    /// <summary>Opening a door closes the other open doors, except one a player is standing in.</summary>
    [HarmonyPatch(typeof(Door), nameof(Door.Close))]
    internal static class DoorClosePatch
    {
        private static bool Prefix(Door __instance, bool force)
        {
            return !PlayerContext.Active || SplitRooms.MayClose(__instance, force);
        }
    }

    /// <summary>A downed player's body can't take a checkpoint; either living player can (for both).</summary>
    [HarmonyPatch(typeof(CheckPoint), "OnTriggerEnter")]
    internal static class CheckpointTouchPatch
    {
        private static bool Prefix(Collider other)
        {
            SplitSession session = SplitSession.Current;
            int slot = PlayerContext.Active && session != null && other != null ? Owners.BodyOf(other) : Owners.None;
            return slot < 0 || !session.Rigs[slot].Movement.dead;
        }

        private static void Postfix(CheckPoint __instance, Collider other)
        {
            int slot = PlayerContext.Active && other != null ? Owners.BodyOf(other) : Owners.None;
            if (slot >= 0 && __instance.activated && MonoSingleton<StatsManager>.Instance?.currentCheckPoint == __instance && SplitLevelFlowStats.LastCheckpoint != __instance)
            {
                SplitLevelFlowStats.LastCheckpoint = __instance;
                SplitLevelFlowStats.CheckpointTakenBy = slot;
                Plugin.Log.LogInfo($"Checkpoints: player {slot + 1} took {__instance.name} (for both)");
            }
        }
    }

    /// <summary>What happened at the level's checkpoints, for the log and the test bridge.</summary>
    internal static class SplitLevelFlowStats
    {
        public static CheckPoint LastCheckpoint;
        public static int CheckpointTakenBy = Owners.None;

        public static void Reset()
        {
            LastCheckpoint = null;
            CheckpointTakenBy = Owners.None;
        }
    }

    /// <summary>The level end: the first player in finishes it for both (<see cref="SplitLevelEnd"/>).</summary>
    [HarmonyPatch(typeof(FinalPit), "OnTriggerEnter")]
    internal static class FinalPitEnterPatch
    {
        // First in, last out: the player switch made here must nest around any other on this method.
        [HarmonyPriority(Priority.First)]
        private static bool Prefix(FinalPit __instance, Collider other, out int __state)
        {
            __state = PlayerContext.Save();
            int slot = PlayerContext.Active && other != null ? Owners.BodyOf(other) : Owners.None;
            return slot < 0 || SplitLevelEnd.BeforePitEnter(__instance, slot);
        }

        private static void Postfix()
        {
            if (PlayerContext.Active)
            {
                SplitLevelEnd.AfterPitEnter();
            }
        }

        [HarmonyPriority(Priority.Last)]
        private static Exception Finalizer(Exception __exception, int __state)
        {
            PlayerContext.Restore(__state);
            return __exception;
        }
    }

    /// <summary>The pit pulls player 1 to its middle and turns their view: that runs as player 1.</summary>
    [HarmonyPatch(typeof(FinalPit), "OnTriggerStay")]
    internal static class FinalPitStayPatch
    {
        [HarmonyPriority(Priority.First)]
        private static bool Prefix(Collider other, out int __state)
        {
            __state = PlayerContext.Save();
            int slot = PlayerContext.Active && other != null ? Owners.BodyOf(other) : Owners.None;
            if (slot == PlayerContext.P1)
            {
                PlayerContext.Enter(PlayerContext.P1);
            }
            return slot != PlayerContext.P2;
        }

        [HarmonyPriority(Priority.Last)]
        private static Exception Finalizer(Exception __exception, int __state)
        {
            PlayerContext.Restore(__state);
            return __exception;
        }
    }

    /// <summary>Co-op runs save everything the game saves at the level end except the level's time (PLAN.md 3.14).</summary>
    [HarmonyPatch(typeof(GameProgressSaver), nameof(GameProgressSaver.SaveRank))]
    internal static class SaveRankPatch
    {
        private static bool Prefix()
        {
            if (!SplitRunner.IsSplit)
            {
                return true;
            }
            SplitLevelEnd.SaveWithoutTime();
            return false;
        }
    }

    /// <summary>A level script teleporting "the player" teleports both players (<see cref="SplitTeleports"/>).</summary>
    [HarmonyPatch]
    internal static class LevelTeleportPatch
    {
        private static MethodBase TargetMethod()
        {
            return AccessTools.Method(typeof(TeleportPlayer), nameof(TeleportPlayer.PerformTheTeleport), Type.EmptyTypes);
        }

        private static void Prefix(out MoveState __state)
        {
            NewMovement nm = MonoSingleton<NewMovement>.Instance;
            __state = new MoveState
            {
                Slot = PlayerContext.Active && nm != null ? Owners.BodyOf(nm) : Owners.None,
                Before = nm != null ? nm.transform.position : Vector3.zero,
            };
        }

        private static void Postfix(TeleportPlayer __instance, MoveState __state)
        {
            if (__state.Slot >= 0 && !__instance.OOBTeleport)
            {
                SplitTeleports.LevelMoved(__state.Slot, __state.Before);
            }
        }
    }

    /// <summary>A level script moving a player's body somewhere (TeleportObject) brings the other player along.</summary>
    [HarmonyPatch(typeof(TeleportObject), nameof(TeleportObject.Teleport))]
    internal static class TeleportObjectPatch
    {
        private static void Prefix(Transform target, out MoveState __state)
        {
            SplitSession session = SplitSession.Current;
            __state = new MoveState { Slot = Owners.None, Before = target != null ? target.position : Vector3.zero };
            if (PlayerContext.Active && session != null && target != null)
            {
                foreach (PlayerRig rig in session.Rigs)
                {
                    if (target == rig.Movement.transform)
                    {
                        __state.Slot = rig.Slot;
                    }
                }
            }
        }

        private static void Postfix(MoveState __state)
        {
            if (__state.Slot >= 0)
            {
                SplitTeleports.LevelMoved(__state.Slot, __state.Before);
            }
        }
    }

    /// <summary>Falling out of bounds moves only the player who fell, next to their partner when that's safe.</summary>
    [HarmonyPatch(typeof(OutOfBounds), "OnTriggerEnter")]
    internal static class OutOfBoundsPatch
    {
        private static void Prefix(OutOfBounds __instance, Collider other, out MoveState __state)
        {
            SplitSession session = SplitSession.Current;
            int slot = PlayerContext.Active && session != null && other != null && other.CompareTag("Player") ? Owners.BodyOf(other) : Owners.None;
            __state = new MoveState { Slot = slot, Before = slot >= 0 ? session.Rigs[slot].Movement.transform.position : Vector3.zero };
            if (__instance.overrideResetPosition != Vector3.zero)
            {
                // A spot the level chose on purpose (a puzzle's start): as the game does.
                __state.Slot = Owners.None;
            }
        }

        private static void Postfix(MoveState __state)
        {
            if (__state.Slot >= 0)
            {
                SplitTeleports.FellOut(__state.Slot, __state.Before);
            }
        }
    }

    /// <summary>Level scripts that freeze, hide or show "the player" for a cutscene do it to both players.</summary>
    [HarmonyPatch]
    internal static class PlayerUtilitiesMirrorPatch
    {
        private static System.Collections.Generic.IEnumerable<MethodBase> TargetMethods()
        {
            yield return AccessTools.Method(typeof(PlayerUtilities), nameof(PlayerUtilities.FreezePlayer));
            yield return AccessTools.Method(typeof(PlayerUtilities), nameof(PlayerUtilities.UnfreezePlayer));
            yield return AccessTools.Method(typeof(PlayerUtilities), nameof(PlayerUtilities.DisablePlayer));
            yield return AccessTools.Method(typeof(PlayerUtilities), nameof(PlayerUtilities.EnablePlayer));
        }

        private static void Postfix(MethodBase __originalMethod)
        {
            if (!PlayerContext.Active)
            {
                return;
            }
            string what = __originalMethod.Name == nameof(PlayerUtilities.FreezePlayer) ? "freeze"
                : __originalMethod.Name == nameof(PlayerUtilities.UnfreezePlayer) ? "unfreeze"
                : __originalMethod.Name == nameof(PlayerUtilities.DisablePlayer) ? "disable" : "enable";
            SplitCutscenes.Mirror(what, Owners.BodyOf(MonoSingleton<NewMovement>.Instance));
        }
    }

    /// <summary>A level script deactivating or activating player 1 (for a cutscene) does the same to player 2.</summary>
    [HarmonyPatch]
    internal static class PlayerActivationMirrorPatch
    {
        private static System.Collections.Generic.IEnumerable<MethodBase> TargetMethods()
        {
            yield return AccessTools.Method(typeof(NewMovement), nameof(NewMovement.DeactivatePlayer));
            yield return AccessTools.Method(typeof(NewMovement), nameof(NewMovement.ActivatePlayer));
        }

        private static void Postfix(NewMovement __instance, MethodBase __originalMethod)
        {
            if (PlayerContext.Active)
            {
                SplitCutscenes.Mirror(__originalMethod.Name == nameof(NewMovement.DeactivatePlayer) ? "deactivate" : "activate", Owners.BodyOf(__instance));
            }
        }
    }

    /// <summary>
    /// The results screen sits in player 1's HUD and listened to player 1's fire button only: player 2 pressing
    /// theirs did nothing, and the level looked stuck at the end. Either player's fire button now skips the tally
    /// and goes on to the next level, as player 1's does.
    /// </summary>
    [HarmonyPatch(typeof(FinalRank), "Update")]
    internal static class ResultsContinuePatch
    {
        private static readonly AccessTools.FieldRef<FinalRank, bool> Skipping = AccessTools.FieldRefAccess<FinalRank, bool>("skipping");
        private static readonly AccessTools.FieldRef<FinalRank, float> TimeBetween = AccessTools.FieldRefAccess<FinalRank, float>("timeBetween");

        private static void Postfix(FinalRank __instance)
        {
            SplitSession session = SplitSession.Current;
            // The game's own press may have moved on already (the screen switches itself off).
            if (!PlayerContext.Active || session == null || !__instance.isActiveAndEnabled || Time.timeScale == 0f)
            {
                return;
            }
            PlayerInput input = session.P2.Input?.InputSource;
            if (input == null || !input.Fire1.WasPerformedThisFrame)
            {
                return;
            }
            if (__instance.complete && __instance.reachedSecondPit)
            {
                Plugin.Log.LogInfo("Level end: player 2 pressed fire on the results; next level");
                __instance.LevelChange();
            }
            else if (!__instance.complete)
            {
                Skipping(__instance) = true;
                TimeBetween(__instance) = 0.01f;
            }
        }
    }

    /// <summary>
    /// A level switching the sky on or off (an outdoor area, 4-4's outro) sets "the" camera's clear mode: player 1's.
    /// Player 2's camera gets the same, or their sky stayed black.
    /// </summary>
    [HarmonyPatch(typeof(SkyboxEnabler), nameof(SkyboxEnabler.Activate))]
    internal static class SkyboxBothPatch
    {
        private static void Postfix()
        {
            SplitSession session = SplitSession.Current;
            if (!PlayerContext.Active || session == null)
            {
                return;
            }
            // Whatever the game just did to the camera it changed (the current player's), the other camera gets too.
            Camera changed = session.Rigs[PlayerContext.Current]?.MainCamera;
            if (changed == null)
            {
                return;
            }
            CameraClearFlags flags = changed.clearFlags;
            foreach (PlayerRig rig in session.Rigs)
            {
                if (rig?.MainCamera != null)
                {
                    rig.MainCamera.clearFlags = flags;
                }
            }
        }
    }

    /// <summary>
    /// A platformer section (4-S) is played by player 1 alone, on the whole screen (its camera counts as a cutscene's);
    /// player 2 sits it out. When player 1 is back in V1, player 2 joins them (<see cref="SplitRegroup.AfterPlatformer"/>).
    /// </summary>
    [HarmonyPatch]
    internal static class PlatformerSectionPatch
    {
        private static IEnumerable<MethodBase> TargetMethods()
        {
            yield return AccessTools.Method(typeof(PlayerTracker), nameof(PlayerTracker.ChangeToFPS));
            yield return AccessTools.Method(typeof(PlayerTracker), nameof(PlayerTracker.ChangeToPlatformer), new[] { typeof(bool) });
        }

        private static void Prefix(PlayerTracker __instance, out PlayerType __state)
        {
            __state = __instance.playerType;
        }

        private static void Postfix(PlayerTracker __instance, PlayerType __state)
        {
            if (!PlayerContext.Active || __instance != PlayerContext.InstanceFor(typeof(PlayerTracker), PlayerContext.P1) || __instance.playerType == __state)
            {
                return;
            }
            if (__instance.playerType == PlayerType.Platformer)
            {
                Plugin.Log.LogInfo("Platformer: player 1 plays the platformer part on the whole screen; player 2 sits it out");
            }
            else if (!SplitLevelEnd.Ended)
            {
                SplitRegroup.AfterPlatformer();
            }
        }
    }
}
