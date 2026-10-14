using System;
using System.Reflection;
using System.Threading.Tasks;
using HarmonyLib;
using Steamworks;
using Steamworks.Data;

namespace UltrakillSplitscreen
{
    /// <summary>
    /// Stops every leaderboard submission and Steam stat change while the mod is loaded, in or out of split-screen.
    /// Two layers: the game's own submit methods, and the Steam library calls underneath them, so a code path the
    /// first layer misses still can't reach Steam. Reading leaderboards (the level-end board) still works.
    /// </summary>
    internal static class ScoreBlock
    {
        public static void Apply(Harmony harmony)
        {
            int count = 0;
            count += Patch(harmony, typeof(LeaderboardController), "get_LeaderboardsBlocked", nameof(ForceTrue));
            count += Patch(harmony, typeof(LeaderboardController), nameof(LeaderboardController.SubmitLevelScore), nameof(Skip));
            count += Patch(harmony, typeof(LeaderboardController), nameof(LeaderboardController.SubmitCyberGrindScore), nameof(Skip));
            count += Patch(harmony, typeof(LeaderboardController), nameof(LeaderboardController.SubmitFishSize), nameof(Skip));
            count += Patch(harmony, typeof(LeaderboardController), nameof(LeaderboardController.ResetLeaderboardScore), nameof(SkipTask));
            count += Patch(harmony, typeof(SteamController), nameof(SteamController.AddToStatInt), nameof(Skip));
            count += Patch(harmony, typeof(SteamController), nameof(SteamController.UpdateTimeInSandbox), nameof(Skip));

            foreach (MethodInfo method in typeof(SteamUserStats).GetMethods(BindingFlags.Public | BindingFlags.Static))
            {
                switch (method.Name)
                {
                    case nameof(SteamUserStats.AddStat):
                    case nameof(SteamUserStats.SetStat):
                    case nameof(SteamUserStats.StoreStats):
                    case nameof(SteamUserStats.ResetAll):
                    case nameof(SteamUserStats.IndicateAchievementProgress):
                        count += Patch(harmony, method, nameof(ReturnFalse));
                        break;
                }
            }
            count += Patch(harmony, typeof(Achievement), nameof(Achievement.Trigger), nameof(ReturnFalse));
            count += Patch(harmony, typeof(Achievement), nameof(Achievement.Clear), nameof(ReturnFalse));
            count += Patch(harmony, typeof(Leaderboard), nameof(Leaderboard.SubmitScoreAsync), nameof(SkipLeaderboardUpdate));
            count += Patch(harmony, typeof(Leaderboard), nameof(Leaderboard.ReplaceScore), nameof(SkipLeaderboardUpdate));
            count += Patch(harmony, typeof(Leaderboard), nameof(Leaderboard.AttachUgc), nameof(SkipAttach));

            Plugin.Log.LogInfo($"Score block: {count} leaderboard/stat methods blocked");
        }

        private static int Patch(Harmony harmony, Type type, string methodName, string prefix)
        {
            MethodInfo method = AccessTools.Method(type, methodName);
            if (method == null)
            {
                Plugin.Log.LogError($"Score block: {type.Name}.{methodName} not found; this game version may submit scores");
                return 0;
            }
            return Patch(harmony, method, prefix);
        }

        private static int Patch(Harmony harmony, MethodInfo method, string prefix)
        {
            harmony.Patch(method, prefix: new HarmonyMethod(typeof(ScoreBlock), prefix));
            return 1;
        }

        private static bool ForceTrue(ref bool __result)
        {
            __result = true;
            return false;
        }

        private static bool Skip()
        {
            return false;
        }

        private static bool ReturnFalse(ref bool __result)
        {
            __result = false;
            return false;
        }

        private static bool SkipTask(ref Task __result)
        {
            __result = Task.CompletedTask;
            return false;
        }

        private static bool SkipLeaderboardUpdate(ref Task<LeaderboardUpdate?> __result)
        {
            __result = Task.FromResult<LeaderboardUpdate?>(null);
            return false;
        }

        private static bool SkipAttach(ref Task<Result> __result)
        {
            __result = Task.FromResult(Result.AccessDenied);
            return false;
        }
    }
}
