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

    /// <summary>Which player has the keyboard and mouse (the other has the controller), or both, with one each.</summary>
    public enum ControlsSetting
    {
        Player1Keyboard,
        Player1Controller,
        BothKeyboards,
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
        public static ConfigEntry<bool> Pvp;
        public static ConfigEntry<bool> PvpCoins;
        public static ConfigEntry<ControlsSetting> Controls;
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
            Pvp = config.Bind("Split-screen", "Pvp", false,
                "PvP: the players' weapons hurt each other (shots, punches, explosions...). Also on the game's SPLITSCREEN settings tab.");
            PvpCoins = config.Bind("Split-screen", "PvpCoins", true,
                "With PvP on, coins can bounce shots at the other player as they do at enemies. Also on the game's SPLITSCREEN settings tab.");
            Controls = config.Bind("Split-screen", "Controls", ControlsSetting.Player1Keyboard,
                "Player1Keyboard: player 1 (left/top) uses the keyboard and mouse, player 2 the controller. Player1Controller: the other way round. BothKeyboards: each player has their own keyboard and mouse (two of each plugged in); the game asks whose is whose. Also on the game's SPLITSCREEN settings tab.");
            DevBridge = config.Bind("Developer", "TestBridge", false,
                "Testing tool: lets a script on this PC load levels and read the game's state. Only reachable from this PC.");
            DevBridgePort = config.Bind("Developer", "TestBridgePort", 27631,
                "Port of the testing tool, on 127.0.0.1 only.");
        }
    }
}
