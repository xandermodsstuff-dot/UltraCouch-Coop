using BepInEx;
using BepInEx.Logging;
using HarmonyLib;
using UnityEngine;

namespace UltrakillSplitscreen
{
    /// <summary>
    /// Entry point: reads the config, applies the always-on patches (score and stats blocking) and creates the
    /// runner object that drives split-screen. Everything game-facing is done with in-memory Harmony patches.
    /// </summary>
    [BepInPlugin(Guid, Name, Version)]
    public class Plugin : BaseUnityPlugin
    {
        public const string Guid = "ultrakill.splitscreen";
        public const string Name = "ULTRAKILL Split-Screen";
        public const string Version = "0.1.0";

        internal static ManualLogSource Log;
        internal static Harmony Harmony;

        private void Awake()
        {
            Log = this.Logger;
            ModConfig.Bind(this.Config);
            Harmony = new Harmony(Guid);

            // Leaderboards and Steam stats are blocked for as long as the mod is loaded, whatever else fails.
            ScoreBlock.Apply(Harmony);

            // One patch class at a time, so a game update that breaks one patch doesn't stop the rest.
            int failed = 0;
            foreach (System.Type type in AccessTools.GetTypesFromAssembly(typeof(Plugin).Assembly))
            {
                if (!type.IsDefined(typeof(HarmonyPatch), true))
                {
                    continue;
                }
                try
                {
                    Harmony.CreateClassProcessor(type).Patch();
                }
                catch (System.Exception e)
                {
                    failed++;
                    Log.LogError($"Patch {type.Name} failed: {e.GetBaseException().Message}");
                }
            }
            if (failed > 0)
            {
                Log.LogError($"{failed} patch group(s) failed; split-screen may misbehave on this game version");
            }

            // BepInEx's own manager object isn't guaranteed to survive scene loads, so the mod keeps its own.
            GameObject runner = new GameObject("UltrakillSplitscreen");
            runner.hideFlags = HideFlags.HideAndDontSave;
            Object.DontDestroyOnLoad(runner);
            runner.AddComponent<SplitRunner>();
            if (ModConfig.DevBridge.Value)
            {
                // Tests never write the user's saves or settings (Steam Cloud would upload them).
                DevSandbox.On = true;
                runner.AddComponent<DevBridge>();
                Log.LogInfo("Test bridge on: saves and Prefs.json are kept in memory, not written");
            }

            Log.LogInfo($"{Name} {Version} loaded (split layout: {ModConfig.Layout.Value})");
        }
    }
}
