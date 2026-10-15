using BepInEx.Configuration;

namespace UltrakillSplitscreen
{
    /// <summary>How the screen is divided between the two players.</summary>
    public enum SplitLayout
    {
        SideBySide,
        TopAndBottom,
    }

    /// <summary>How much health enemies and bosses have in split-screen.</summary>
    public enum EnemyHealthSetting
    {
        Normal,
        Double,
    }

    /// <summary>
    /// The mod's own settings, stored in the r2modman profile's BepInEx\config folder (editable in r2modman's
    /// Config editor, and the shared ones on the SPLITSCREEN tab of the game's settings). Per-player game settings
    /// live in separate files (stage 5), never here.
    /// </summary>
    internal static class ModConfig
    {
        public static ConfigEntry<bool> Enabled;
        public static ConfigEntry<SplitLayout> Layout;
        public static ConfigEntry<EnemyHealthSetting> EnemyHealth;
        public static ConfigEntry<int> ReviveBlood;
        public static ConfigEntry<bool> SplitWithoutController;
        public static ConfigEntry<bool> FriendlyFire;
        public static ConfigEntry<bool> DevBridge;
        public static ConfigEntry<int> DevBridgePort;

        public static void Bind(ConfigFile config)
        {
            Enabled = config.Bind("Split-screen", "Enabled", true,
                "Split the screen for two players when a level starts.");
            Layout = config.Bind("Split-screen", "Layout", SplitLayout.SideBySide,
                "SideBySide: player 1 left, player 2 right. TopAndBottom: player 1 top, player 2 bottom. Also on the game's SPLITSCREEN settings tab.");
            EnemyHealth = config.Bind("Split-screen", "EnemyHealth", EnemyHealthSetting.Normal,
                "Double: enemies and bosses take twice the damage to kill, for two players. Also on the game's SPLITSCREEN settings tab.");
            ReviveBlood = config.Bind("Split-screen", "ReviveBlood", 200,
                new ConfigDescription("Blood the living player collects (within 15 seconds) to bring a downed partner back. Also on the game's SPLITSCREEN settings tab.",
                    new AcceptableValueRange<int>(SplitOptions.MinBlood, SplitOptions.MaxBlood)));
            SplitWithoutController = config.Bind("Split-screen", "SplitWithoutController", false,
                "Split the screen even when no controller is connected (player 2 then can't move).");
            FriendlyFire = config.Bind("Split-screen", "FriendlyFire", false,
                "Players' explosions hurt the other player too. Off: they only hurt enemies, and yourself (rocket jumps still cost health).");
            DevBridge = config.Bind("Developer", "TestBridge", false,
                "Testing tool: lets a script on this PC load levels and read the game's state. Only reachable from this PC.");
            DevBridgePort = config.Bind("Developer", "TestBridgePort", 27631,
                "Port of the testing tool, on 127.0.0.1 only.");
        }
    }
}
