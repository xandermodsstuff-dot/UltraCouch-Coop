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

            Harmony.PatchAll(typeof(Plugin).Assembly);

            // BepInEx's own manager object isn't guaranteed to survive scene loads, so the mod keeps its own.
            GameObject runner = new GameObject("UltrakillSplitscreen");
            runner.hideFlags = HideFlags.HideAndDontSave;
            Object.DontDestroyOnLoad(runner);
            runner.AddComponent<SplitRunner>();
            if (ModConfig.DevBridge.Value)
            {
                runner.AddComponent<DevBridge>();
            }

            Log.LogInfo($"{Name} {Version} loaded (split layout: {ModConfig.Layout.Value})");
        }
    }
}
