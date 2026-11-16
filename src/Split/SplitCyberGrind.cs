using UnityEngine;

namespace UltrakillSplitscreen
{
    /// <summary>
    /// The Cyber Grind with two players. The game ends a run the moment "the player" dies and starts each wave by
    /// refilling "the player" (cached once: player 1). In split-screen:
    /// <list type="bullet">
    /// <item>A player who dies while their partner lives goes down, as in a level (blood revive): the run only ends
    /// when both are down. The results then show on the whole screen, from player 1's HUD as in a level end.</item>
    /// <item>A new wave is the Cyber Grind's checkpoint: a downed player comes back next to their partner, and both
    /// players get the wave's refill (health, stamina, hard damage, weapon charges).</item>
    /// </list>
    /// </summary>
    internal static class SplitCyberGrind
    {
        /// <summary>For the test bridge: waves started and runs ended in split-screen.</summary>
        public static int Waves { get; private set; }

        public static int GameOvers { get; private set; }

        public static bool Over { get; private set; }

        public static void Begin()
        {
            Waves = 0;
            GameOvers = 0;
            Over = false;
        }

        public static void End()
        {
            if (Over)
            {
                SplitView.SetFullScreen(SplitView.FullScreenReason.LevelEnd, false);
            }
            Over = false;
        }

        /// <summary>
        /// Before a player's results screen starts the end of the run (from the dying player's GetHurt, before the
        /// game marks them dead). False: the run goes on (the partner is still up, or player 1's screen takes over).
        /// </summary>
        public static bool BeforeGameOver(FinalCyberRank rank)
        {
            SplitSession session = SplitSession.Current;
            if (session == null || !PlayerContext.Active)
            {
                return true;
            }
            int slot = Owners.Of(rank);
            if (slot < 0)
            {
                return true;
            }
            NewMovement partner = session.Rigs[1 - slot].Movement;
            if (partner != null && !partner.dead && partner.hp > 0 && partner.gameObject.activeInHierarchy)
            {
                Plugin.Log.LogInfo($"Cyber Grind: player {slot + 1} is down, the run goes on");
                return false;
            }
            if (slot != PlayerContext.P1)
            {
                // The results screen everyone sees is player 1's.
                FinalCyberRank first = session.P1.Root.GetComponentInChildren<FinalCyberRank>(true);
                if (first != null)
                {
                    int previous = PlayerContext.Enter(PlayerContext.P1);
                    try
                    {
                        first.GameOver();
                    }
                    finally
                    {
                        PlayerContext.Exit(previous);
                    }
                }
                return false;
            }
            Over = true;
            GameOvers++;
            SplitView.SetFullScreen(SplitView.FullScreenReason.LevelEnd, true);
            Plugin.Log.LogInfo("Cyber Grind: both players are down; the run is over, results on the whole screen");
            return true;
        }

        /// <summary>A new wave started (after the game refilled player 1).</summary>
        public static void WaveStarted()
        {
            SplitSession session = SplitSession.Current;
            if (session == null || Over)
            {
                return;
            }
            Waves++;
            PlayerRig p2 = session.P2;
            if (p2.Movement != null && !p2.Movement.dead && p2.Movement.hp > 0)
            {
                int previous = PlayerContext.Enter(PlayerContext.P2);
                try
                {
                    // What the game's wave start does for "the player".
                    p2.Movement.ResetHardDamage();
                    p2.Movement.exploded = false;
                    p2.Movement.GetHealth(999, true);
                    p2.Movement.FullStamina();
                    MonoSingleton<WeaponCharges>.Instance?.MaxCharges();
                }
                finally
                {
                    PlayerContext.Exit(previous);
                }
            }
            SplitDeath.ComeBackSoon("a new Cyber Grind wave");
        }
    }
}
