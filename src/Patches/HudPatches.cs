using System;
using HarmonyLib;
using UnityEngine;

namespace UltrakillSplitscreen
{
    /// <summary>
    /// A hit on an enemy runs as the player whose weapon made it (PLAN.md 3.6). Kills, style points, weapon
    /// freshness and multikill chains then go to that player's style meter, even when the hit arrives from
    /// somewhere neutral (a delayed explosion, a chain reaction, a ricochet). The enemy's own code it calls (its
    /// death) keeps that player (it counts as game code calling in, see <see cref="PlayerContext.Depth"/>), and the
    /// enemy turns on whoever hurt it (<see cref="SplitEnemies.HurtBy"/>).
    /// </summary>
    [HarmonyPatch(typeof(EnemyIdentifier), nameof(EnemyIdentifier.DeliverDamage))]
    internal static class DamageOwnerPatch
    {
        // First in, last out around any current-player wrapper on the same method (see NearestPlayerPatch).
        [HarmonyPriority(Priority.First)]
        private static void Prefix(EnemyIdentifier __instance, GameObject sourceWeapon, out int __state)
        {
            __state = PlayerContext.Save();
            PlayerContext.Depth++;
            if (!PlayerContext.Active)
            {
                return;
            }
            int attacker = Owners.None;
            SplitOwner owner = sourceWeapon != null ? Owners.OwnerOf(sourceWeapon.transform) : null;
            if ((object)owner != null && owner.IsPlayers)
            {
                attacker = owner.Slot;
                PlayerContext.Enter(attacker);
                PlayerContext.Actor = PlayerContext.ActorKind.Player;
            }
            else if (PlayerContext.Actor == PlayerContext.ActorKind.Player
                || (PlayerContext.Actor == PlayerContext.ActorKind.None && SplitDamage.IsPlayerHitter(__instance.hitter)))
            {
                // A player's own code hitting it (a punch, a parried shot), or a player's kind of hit from shared code.
                attacker = PlayerContext.Current;
            }
            SplitEnemies.HurtBy(__instance, attacker);
        }

        [HarmonyPriority(Priority.Last)]
        private static Exception Finalizer(Exception __exception, int __state)
        {
            PlayerContext.Depth--;
            PlayerContext.Restore(__state);
            return __exception;
        }
    }

    /// <summary>
    /// Each crosshair registers itself as "the" crosshair with the level's StatsManager, which hides it at the
    /// level end. Player 2's must not replace player 1's there; player 2's is hidden alongside instead.
    /// </summary>
    [HarmonyPatch(typeof(Crosshair), "Start")]
    internal static class CrosshairRegisterPatch
    {
        private static void Prefix(Crosshair __instance, out GameObject __state)
        {
            StatsManager stats = MonoSingleton<StatsManager>.Instance;
            __state = Owners.Of(__instance) == PlayerContext.P2 && stats != null ? stats.crosshair : null;
        }

        private static void Postfix(Crosshair __instance, GameObject __state)
        {
            if (__state != null && Owners.Of(__instance) == PlayerContext.P2)
            {
                MonoSingleton<StatsManager>.Instance.crosshair = __state;
            }
        }
    }

    [HarmonyPatch(typeof(StatsManager), nameof(StatsManager.HideShit))]
    internal static class HideHudPatch
    {
        private static void Postfix()
        {
            SplitSession.Current?.SetPlayer2HudHidden(true);
        }
    }

    [HarmonyPatch(typeof(StatsManager), nameof(StatsManager.UnhideShit))]
    internal static class UnhideHudPatch
    {
        private static void Postfix()
        {
            SplitSession.Current?.SetPlayer2HudHidden(false);
        }
    }

    /// <summary>
    /// The parry flash belongs to the game's one clock (TimeController), which holds the flash of the overlay it
    /// started with: player 1's. A parry shows the parrying player's own flash; each hide (a tenth of a second
    /// later, in the same order) takes away the flash it belongs to.
    /// </summary>
    [HarmonyPatch(typeof(TimeController), nameof(TimeController.ParryFlash))]
    internal static class ParryFlashPatch
    {
        public static readonly AccessTools.FieldRef<TimeController, GameObject> Flash = AccessTools.FieldRefAccess<TimeController, GameObject>("parryFlash");

        /// <summary>Flashes shown and not hidden yet, oldest first.</summary>
        public static readonly System.Collections.Generic.Queue<GameObject> Shown = new System.Collections.Generic.Queue<GameObject>();

        private static void Prefix(TimeController __instance)
        {
            GameObject mine = PlayerContext.Active ? SplitSession.Current?.Overlay?.Piece(PlayerContext.Current, "ParryFlash") : null;
            if (mine == null)
            {
                return;
            }
            Flash(__instance) = mine;
            if (__instance.parryFlashEnabled)
            {
                Shown.Enqueue(mine);
            }
        }
    }

    [HarmonyPatch(typeof(TimeController), "HideFlash")]
    internal static class ParryFlashHidePatch
    {
        private static void Prefix(TimeController __instance)
        {
            if (ParryFlashPatch.Shown.Count > 0)
            {
                ParryFlashPatch.Flash(__instance) = ParryFlashPatch.Shown.Dequeue();
            }
        }
    }

    /// <summary>A level message naming a control: each player's version is worked out (<see cref="SplitHudText"/>).</summary>
    [HarmonyPatch(typeof(HudMessage), nameof(HudMessage.PlayMessage))]
    internal static class MessageControlsPatch
    {
        private static void Prefix(HudMessage __instance)
        {
            if (!PlayerContext.Active)
            {
                return;
            }
            if (__instance.advancedMessage && __instance.actionReferences != null)
            {
                SplitHudText.Prepare(null, null, null, __instance.message, __instance.actionReferences);
            }
            else if (__instance.actionReference != null)
            {
                SplitHudText.Prepare(__instance.message, __instance.actionReference, __instance.message2, null, null);
            }
        }
    }

    /// <summary>
    /// The shop's variation tip and the level stats tip name a key in the game's own text: each half shows its own
    /// player's key or button (<see cref="SplitHudText.PrepareFixedKeys"/>).
    /// </summary>
    [HarmonyPatch(typeof(HudMessageReceiver), nameof(HudMessageReceiver.SendHudMessage))]
    internal static class FixedKeyMessagePatch
    {
        private static void Prefix(ref string newmessage, ref string newinput, ref string newmessage2, bool inputBeenProcessed)
        {
            if (!PlayerContext.Active || inputBeenProcessed)
            {
                return;
            }
            string full = SplitHudText.PrepareFixedKeys(newmessage, newinput, newmessage2);
            if (full != null)
            {
                newmessage = full;
                newinput = "";
                newmessage2 = "";
            }
        }
    }

    /// <summary>The message box put a message together: its copies on each half show each player's version of it.</summary>
    [HarmonyPatch(typeof(HudMessageReceiver), "ShowHudMessage")]
    internal static class MessageShownPatch
    {
        private static readonly AccessTools.FieldRef<HudMessageReceiver, string> FullMessage = AccessTools.FieldRefAccess<HudMessageReceiver, string>("fullMessage");

        private static void Postfix(HudMessageReceiver __instance)
        {
            if (PlayerContext.Active)
            {
                SplitHudText.Showing(__instance.text, FullMessage(__instance));
            }
        }
    }

    /// <summary>The level stats panel opens for either player's stats button, each on their own half (<see cref="SplitLevelStats"/>).</summary>
    [HarmonyPatch(typeof(LevelStatsEnabler), "Update")]
    internal static class LevelStatsPatch
    {
        private static void Postfix(LevelStatsEnabler __instance)
        {
            if (PlayerContext.Active)
            {
                SplitLevelStats.AfterEnablerUpdate(__instance);
            }
        }
    }
}
