using UnityEngine;
using UnityEngine.InputSystem;
using UnityEngine.SceneManagement;

namespace UltrakillSplitscreen
{
    /// <summary>
    /// Lives for the whole session. Starts split-screen when a level loads (before the level's first frame) and
    /// ends it when the level unloads; keeps the cameras on their halves every frame.
    /// </summary>
    [DefaultExecutionOrder(-32000)]
    internal class SplitRunner : MonoBehaviour
    {
        public static bool IsSplit => SplitSession.Current != null;

        /// <summary>Frames that ended with the current-player switch not put back (a bug if it ever goes up).</summary>
        public static int ContextLeaks { get; private set; }

        private void OnEnable()
        {
            SceneManager.sceneLoaded += this.OnSceneLoaded;
            SceneManager.sceneUnloaded += this.OnSceneUnloaded;
        }

        private void OnDisable()
        {
            SceneManager.sceneLoaded -= this.OnSceneLoaded;
            SceneManager.sceneUnloaded -= this.OnSceneUnloaded;
        }

        private void OnSceneLoaded(Scene scene, LoadSceneMode mode)
        {
            Plugin.Log.LogInfo($"Scene loaded: {scene.name} ({mode}), current level: {SceneHelper.CurrentScene}");
            // The shared options are on the settings menu everywhere (main menu included), split or not.
            SplitOptionsTab.AddTo(scene);
            if (IsSplit || !ShouldSplit())
            {
                return;
            }
            NewMovement player = MonoSingleton<NewMovement>.Instance;
            if (player == null || player.gameObject.scene != scene)
            {
                return;
            }
            try
            {
                SplitSession.Start(player);
            }
            catch (System.Exception e)
            {
                Plugin.Log.LogError($"Couldn't start split-screen, the level continues single-player: {e}");
                SplitSession.End();
            }
        }

        private void OnSceneUnloaded(Scene scene)
        {
            SplitSession session = SplitSession.Current;
            if (session != null && (session.P1.Root == null || session.P1.Root.scene == scene))
            {
                SplitSession.End();
                Plugin.Log.LogInfo("Split-screen ended (level unloaded)");
            }
        }

        /// <summary>2-S is a visual novel (text and choices, no V1): it plays single-screen.</summary>
        private const string VisualNovelLevel = "Level 2-S";

        /// <summary>The Cyber Grind's scene.</summary>
        public const string CyberGrindScene = "Endless";

        /// <summary>The Sandbox's scene.</summary>
        public const string SandboxScene = "uk_construct";

        public static bool InCyberGrind => SceneHelper.CurrentScene == CyberGrindScene;

        public static bool InSandbox => SceneHelper.CurrentScene == SandboxScene;

        private static bool ShouldSplit()
        {
            if (!ModConfig.Enabled.Value)
            {
                return false;
            }
            string level = SceneHelper.CurrentScene ?? "";
            bool campaign = level.StartsWith("Level ", System.StringComparison.Ordinal) && level != VisualNovelLevel;
            if (!campaign && level != CyberGrindScene && level != SandboxScene)
            {
                return false;
            }
            return Gamepad.all.Count > 0 || ModConfig.SplitWithoutController.Value
                || ModConfig.Controls.Value == ControlsSetting.BothKeyboards;
        }

        private void Update()
        {
            long lap = DevPerf.On ? DevPerf.Now : 0;
            // A death or revive since the last frame may change who shared code acts for.
            SplitDeath.Tick();
            if (DevPerf.On) DevPerf.Lap(ref lap, "SplitDeath.Tick");
            // Every wrapped method switches back when it ends, so between frames the baseline player must be current.
            if (PlayerContext.Active && PlayerContext.Current != PlayerContext.Baseline)
            {
                if (ContextLeaks++ < 20)
                {
                    Plugin.Log.LogWarning($"Current player was left on player {PlayerContext.Current + 1} between frames; switching back");
                }
                PlayerContext.Exit(PlayerContext.Baseline);
            }
            if (PlayerContext.Depth != 0 || PlayerContext.Actor != PlayerContext.ActorKind.None)
            {
                if (ContextLeaks++ < 20)
                {
                    Plugin.Log.LogWarning($"Context depth {PlayerContext.Depth} / actor {PlayerContext.Actor} left over between frames; reset");
                }
                PlayerContext.Depth = 0;
                PlayerContext.Actor = PlayerContext.ActorKind.None;
                ContextPatcher.ResetTouches();
            }
            // Enemies pick their targets before their own frame runs.
            SplitEnemies.Tick();
            if (DevPerf.On) DevPerf.Lap(ref lap, "SplitEnemies.Tick");
        }

        private void FixedUpdate()
        {
            // Before the game's own physics step code: projectiles' last moves are checked against the players.
            SplitPvp.FixedTick();
        }

        private void LateUpdate()
        {
            SplitSession session = SplitSession.Current;
            if (session == null)
            {
                return;
            }
            if (session.P2.Root == null)
            {
                SplitSession.End();
                return;
            }
            // Test bridge timing (DevPerf): each step's share of the frame.
            long lap = DevPerf.On ? DevPerf.Now : 0;
            SplitView.Apply(session);
            if (DevPerf.On) DevPerf.Lap(ref lap, "SplitView.Apply");
            session.Overlay?.Update();
            if (DevPerf.On) DevPerf.Lap(ref lap, "Overlay.Update");
            ViewIsolation.Tick(session);
            if (DevPerf.On) DevPerf.Lap(ref lap, "ViewIsolation.Tick");
            session.CatchUpActivation();
            if (DevPerf.On) DevPerf.Lap(ref lap, "CatchUpActivation");
            session.SyncSharedAssists();
            if (DevPerf.On) DevPerf.Lap(ref lap, "SyncSharedAssists");
            SplitRooms.Tick();
            if (DevPerf.On) DevPerf.Lap(ref lap, "SplitRooms.Tick");
            SplitEnemies.RepointWoken();
            if (DevPerf.On) DevPerf.Lap(ref lap, "SplitEnemies.RepointWoken");
            SplitCutscenes.Tick();
            if (DevPerf.On) DevPerf.Lap(ref lap, "SplitCutscenes.Tick");
            SplitArenas.Tick();
            if (DevPerf.On) DevPerf.Lap(ref lap, "SplitArenas.Tick");
            SplitRegroup.Tick();
            if (DevPerf.On) DevPerf.Lap(ref lap, "SplitRegroup.Tick");
            SplitLevelEnd.Tick();
            if (DevPerf.On) DevPerf.Lap(ref lap, "SplitLevelEnd.Tick");
            SplitLoadout.Tick();
            if (DevPerf.On) DevPerf.Lap(ref lap, "SplitLoadout.Tick");
            SplitTheatreSky.Tick();
            if (DevPerf.On) DevPerf.Lap(ref lap, "SplitTheatreSky.Tick");
            SplitPvp.Follow();
            SplitPvp.ApplyPending();
            if (DevPerf.On) DevPerf.Lap(ref lap, "SplitPvp");
            session.HudMirror?.Update();
            if (DevPerf.On) DevPerf.Lap(ref lap, "HudMirror.Update");
            HintHud.Apply();
            KeyboardSetupHud.Tick();
            if (DevPerf.On) DevPerf.Lap(ref lap, "HintHud.Apply");
            if (Time.frameCount % 120 == 0)
            {
                ContextPatcher.SweepLateTypes(session.P2.Root);
            }
            ContextWarmUp.Step();
            if (DevPerf.On) DevPerf.Lap(ref lap, "ContextWarmUp.Step");
            if (Time.frameCount % 600 == 0)
            {
                PlayerStore.FlushAll();
            }
        }
    }
}
