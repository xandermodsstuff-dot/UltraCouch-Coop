using HarmonyLib;
using UnityEngine;

namespace UltrakillSplitscreen
{
    /// <summary>
    /// The level stats panel (time, kills, style, secrets; shown when replaying a level) for each player. The game has
    /// one panel on the shared overlay, opened by player 1's Tab (hold to show, double tap to keep open). Each half
    /// shows a copy (<see cref="SharedHudMirror"/>), and each copy opens with its own player's stats button: Tab, or
    /// View on the controller, the same way. The panel itself stays on (hidden) while either player has theirs open,
    /// so its numbers keep updating. Holding the button for 2 s still regroups (<see cref="SplitRegroup"/>).
    /// </summary>
    internal static class SplitLevelStats
    {
        private static readonly AccessTools.FieldRef<LevelStatsEnabler, GameObject> Panel = AccessTools.FieldRefAccess<LevelStatsEnabler, GameObject>("levelStats");
        private static readonly AccessTools.FieldRef<LevelStatsEnabler, bool> KeepOpen = AccessTools.FieldRefAccess<LevelStatsEnabler, bool>("keepOpen");

        private static readonly bool[] Showing = new bool[2];
        private static GameObject panel;
        private static bool p2KeepOpen;
        private static float p2DoubleTap;

        public static void End()
        {
            Showing[0] = Showing[1] = false;
            panel = null;
            p2KeepOpen = false;
            p2DoubleTap = 0f;
        }

        /// <summary>The panel's object (its copies show per player).</summary>
        public static bool IsPanel(Transform t)
        {
            return panel != null && t != null && t.gameObject == panel;
        }

        /// <summary>Whether a player has their level stats open.</summary>
        public static bool Shows(int slot)
        {
            return Showing[slot];
        }

        /// <summary>After the game's own stats button handling (player 1's): work out both players' and keep the panel on for either.</summary>
        public static void AfterEnablerUpdate(LevelStatsEnabler enabler)
        {
            SplitSession session = SplitSession.Current;
            panel = Panel(enabler);
            if (session == null || panel == null)
            {
                return;
            }
            InputManager p1 = (InputManager)PlayerContext.InstanceFor(typeof(InputManager), PlayerContext.P1);
            InputManager p2 = (InputManager)PlayerContext.InstanceFor(typeof(InputManager), PlayerContext.P2);
            Showing[0] = KeepOpen(enabler) || (p1 != null && p1.InputSource.Stats.IsPressed);
            if (p2 != null && SplitMenu.Owner < 0)
            {
                InputActionState stats = p2.InputSource.Stats;
                if (stats.WasPerformedThisFrame)
                {
                    // As the game does for Tab: a double tap keeps it open, the next press closes it.
                    if (p2KeepOpen)
                    {
                        p2KeepOpen = false;
                    }
                    else if (p2DoubleTap > 0f)
                    {
                        p2KeepOpen = true;
                    }
                    else
                    {
                        p2DoubleTap = 0.5f;
                    }
                }
                p2DoubleTap = Mathf.MoveTowards(p2DoubleTap, 0f, Time.deltaTime);
                Showing[1] = p2KeepOpen || stats.IsPressed;
            }
            bool any = Showing[0] || Showing[1];
            if (panel.activeSelf != any)
            {
                panel.SetActive(any);
            }
        }
    }
}
