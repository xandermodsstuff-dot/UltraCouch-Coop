using System.Reflection;
using HarmonyLib;
using UnityEngine;

namespace UltrakillSplitscreen
{
    /// <summary>
    /// The level end. The first player to reach the final pit finishes the level for both:
    /// <list type="bullet">
    /// <item>The game's own end runs for player 1, whose HUD holds the results screen: if player 2 got there first,
    /// player 1 joins them in the pit (getting up first if they were down).</item>
    /// <item>Player 2 stops (no controls, no damage) and the screen shows player 1's view whole, with the results.</item>
    /// <item>A "fake" end that carries on later (a level that continues after a fall) gives player 2 back when the
    /// next level-start trigger activates player 1, next to them.</item>
    /// </list>
    /// Saving (the user's rule, after the stage 8 test): everything is saved as the game saves it (unlocks, secrets,
    /// shop points and the level's rank, so friends can P-rank a level together) except the level's time.
    /// </summary>
    internal static class SplitLevelEnd
    {
        private static readonly MethodInfo PitEnter = AccessTools.Method(typeof(FinalPit), "OnTriggerEnter");
        private static readonly AccessTools.FieldRef<FinalPit, GameObject> PitPlayer = AccessTools.FieldRefAccess<FinalPit, GameObject>("player");
        private static readonly AccessTools.FieldRef<FinalPit, StatsManager> PitStats = AccessTools.FieldRefAccess<FinalPit, StatsManager>("sm");
        private static readonly MethodInfo PitStart = AccessTools.Method(typeof(FinalPit), "Start");
        private static readonly MethodInfo WriteFile = AccessTools.Method(typeof(GameProgressSaver), "WriteFile");
        private static readonly MethodInfo CurrentLevelPath = AccessTools.PropertyGetter(typeof(GameProgressSaver), "resolveCurrentLevelPath");

        private static SplitSession session;

        /// <summary>True from the moment a player reaches the level end until the level carries on (a fake end) or unloads.</summary>
        public static bool Ended { get; private set; }

        /// <summary>The player who reached the end first, or -1.</summary>
        public static int Finisher { get; private set; } = Owners.None;

        /// <summary>Times the results screen was let go on without player 1 reaching the bottom pit.</summary>
        public static int ResultsUnstuck { get; private set; }

        private static float completeSince = -1f;

        /// <summary>The level end saved the rank with the previous time put back.</summary>
        public static bool TimeKept { get; private set; }

        public static void Begin(SplitSession current)
        {
            session = current;
            Ended = false;
            Finisher = Owners.None;
            TimeKept = false;
            ResultsUnstuck = 0;
            completeSince = -1f;
        }

        /// <summary>
        /// Every frame after the level end: the results screen only goes on to the next level once player 1 has fallen
        /// into the bottom pit. If the tally has been finished for 10 s and they still haven't (stuck on something,
        /// moved by a level script), it's let go on anyway, so the level end can never hang.
        /// </summary>
        public static void Tick()
        {
            if (session == null || !Ended)
            {
                return;
            }
            FinalRank results = MonoSingleton<StatsManager>.Instance?.fr;
            if (results == null || !results.isActiveAndEnabled || !results.complete || results.reachedSecondPit)
            {
                completeSince = -1f;
                return;
            }
            if (completeSince < 0f)
            {
                completeSince = Time.unscaledTime;
            }
            else if (Time.unscaledTime - completeSince > 10f)
            {
                results.finalPitPos = session.P1.Movement.transform.position;
                results.reachedSecondPit = true;
                ResultsUnstuck++;
                Plugin.Log.LogWarning("Level end: player 1 never reached the bottom pit; the results screen goes on anyway");
            }
        }

        public static void End()
        {
            session = null;
            Ended = false;
            Finisher = Owners.None;
        }

        /// <summary>
        /// A player touched a final pit. Player 1 (alive) goes on into the game's own end; player 2 brings player 1
        /// along, and the game's end then runs for player 1. False skips the game's handling of this touch.
        /// </summary>
        public static bool BeforePitEnter(FinalPit pit, int slot)
        {
            if (session == null)
            {
                return true;
            }
            if (PitStats(pit) == null)
            {
                // Switched on around a player, it's touched before its own first frame has set it up.
                int previous = PlayerContext.Enter(PlayerContext.P1);
                try
                {
                    PitStart.Invoke(pit, null);
                }
                finally
                {
                    PlayerContext.Exit(previous);
                }
            }
            // The pit remembered "the player" when it started; that's player 1 (the results screen is theirs).
            PitPlayer(pit) = session.P1.Root;
            NewMovement nm = session.Rigs[slot].Movement;
            if (nm.dead)
            {
                return false;
            }
            if (slot == PlayerContext.P1)
            {
                PlayerContext.Enter(PlayerContext.P1);
                if (Finisher < 0)
                {
                    Finisher = PlayerContext.P1;
                }
                return true;
            }
            if (Ended)
            {
                // Player 1 is already in; player 2 has nothing to do here.
                return false;
            }
            Finisher = PlayerContext.P2;
            PlayerRig p1 = session.P1;
            if (p1.Movement.dead)
            {
                SplitDeath.Revive(PlayerContext.P1);
            }
            Plugin.Log.LogInfo("Level end: player 2 reached it; player 1 joins them");
            // Player 1 drops into the pit where player 2 is, and the game's end runs for them.
            Vector3 spot = nm.transform.position;
            SplitRegroup.MoveTo(p1, spot, session.P2.MainCamera.transform.eulerAngles.y);
            p1.Movement.rb.velocity = nm.rb.velocity;
            Physics.SyncTransforms();
            PitEnter.Invoke(pit, new object[] { p1.Movement.playerCollider });
            return false;
        }

        /// <summary>After the game's end handling ran for player 1: the level is over for both.</summary>
        public static void AfterPitEnter()
        {
            if (session == null || Ended || !session.P1.Movement.levelOver)
            {
                return;
            }
            Ended = true;
            if (Finisher < 0)
            {
                Finisher = PlayerContext.P1;
            }
            Freeze(session.P2);
            SplitView.SetFullScreen(SplitView.FullScreenReason.LevelEnd, true);
            Plugin.Log.LogInfo($"Level end: reached by player {Finisher + 1}; finished for both, results on the whole screen");
        }

        /// <summary>A level-start trigger activated player 1 after a fake end: player 2 comes back next to them.</summary>
        public static void Resume()
        {
            if (session == null || !Ended || session.P1.Movement.levelOver)
            {
                return;
            }
            Ended = false;
            Finisher = Owners.None;
            SplitView.SetFullScreen(SplitView.FullScreenReason.LevelEnd, false);
            PlayerRig p2 = session.P2;
            p2.Movement.levelOver = false;
            if (!p2.Movement.dead)
            {
                SplitRegroup.MoveTo(p2, SplitDeath.SpotBeside(session.P1, p2), session.P1.MainCamera.transform.eulerAngles.y);
                SplitRooms.MovedNextTo(PlayerContext.P2, PlayerContext.P1);
            }
            Plugin.Log.LogInfo("Level end: the level carries on; player 2 is back next to player 1");
        }

        /// <summary>
        /// The game's "save this level's rank" at the end: in split-screen it saves the game's own record (the rank,
        /// with its kills and style, replacing the old one only when it's as good or better, as the game does; the
        /// secrets found) with the level's previous time put back. A level without a saved time keeps none (0).
        /// </summary>
        public static void SaveWithoutTime()
        {
            StatsManager stats = MonoSingleton<StatsManager>.Instance;
            if (stats == null || WriteFile == null || CurrentLevelPath == null)
            {
                Plugin.Log.LogWarning("Level end: can't save the rank without the time on this game version; nothing saved for the level");
                return;
            }
            int difficulty = MonoSingleton<PrefsManager>.Instance.GetInt("difficulty");
            // Read before the game builds its record: it updates the previous record's objects in place.
            RankData previous = GameProgressSaver.GetRank(returnNull: true);
            RankScoreData previousStats = previous != null && previous.levelNumber == stats.levelNumber && previous.stats != null && difficulty < previous.stats.Length
                ? previous.stats[difficulty]
                : null;
            float previousTime = previousStats != null ? previousStats.time : 0f;
            RankData data = new RankData(stats);
            if (data.stats != null && difficulty < data.stats.Length && data.stats[difficulty] != null)
            {
                data.stats[difficulty].time = previousTime;
            }
            WriteFile.Invoke(null, new object[] { (string)CurrentLevelPath.Invoke(null, null), data });
            TimeKept = true;
            Plugin.Log.LogInfo($"Level end: saved the rank ({(data.ranks != null && difficulty < data.ranks.Length ? data.ranks[difficulty] : -1)}); the level's time stays {previousTime:F2} s");
        }

        /// <summary>Stops a player for the rest of the level: no controls, no damage, no weapon.</summary>
        private static void Freeze(PlayerRig rig)
        {
            NewMovement nm = rig.Movement;
            int previous = PlayerContext.Enter(rig.Slot);
            try
            {
                nm.levelOver = true;
                if (nm.dead)
                {
                    return;
                }
                if (nm.sliding)
                {
                    nm.StopSlide();
                }
                nm.activated = false;
                rig.CameraController.activated = false;
                nm.rb.velocity = new Vector3(0f, Mathf.Min(0f, nm.rb.velocity.y), 0f);
            }
            finally
            {
                PlayerContext.Exit(previous);
            }
        }
    }
}
