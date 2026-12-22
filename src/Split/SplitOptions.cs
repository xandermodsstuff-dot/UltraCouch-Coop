using System;
using UnityEngine;

namespace UltrakillSplitscreen
{
    /// <summary>
    /// The split-screen options both players share (the SPLITSCREEN settings tab, <see cref="SplitOptionsTab"/>):
    /// how the screen is split, enemy and boss health, the blood a revive takes, PvP (and whether coins go for
    /// players), and which player has the keyboard. The settings page reads and
    /// writes them through the game's PrefsManager under keys starting with <see cref="Prefix"/>; those reads and
    /// writes are answered from the mod's own config (BepInEx\config), so the game's prefs files never see them.
    /// </summary>
    internal static class SplitOptions
    {
        public const string Prefix = "splitscreen.";
        public const string LayoutKey = Prefix + "layout";
        public const string EnemyHealthKey = Prefix + "enemyHealth";
        public const string ReviveBloodKey = Prefix + "reviveBlood";
        public const string PvpKey = Prefix + "pvp";
        public const string PvpCoinsKey = Prefix + "pvpCoins";
        public const string ControlsKey = Prefix + "controls";

        public const int MinBlood = 25;
        public const int MaxBlood = 500;

        /// <summary>The blood slider moves in steps of this much.</summary>
        public const int BloodStep = 25;

        /// <summary>Blood that brings a downed player back.</summary>
        public static float ReviveBlood => Mathf.Clamp(ModConfig.ReviveBlood.Value, MinBlood, MaxBlood);

        /// <summary>How many times their usual health enemies and bosses have (the game's own health buff, scaled).</summary>
        public static float EnemyHealthMultiplier => ModConfig.EnemyHealth.Value == EnemyHealthSetting.Double ? 2f : 1f;

        /// <summary>The players' weapons hurt each other.</summary>
        public static bool Pvp => ModConfig.Pvp.Value;

        /// <summary>With PvP on, coins bounce shots at the other player too.</summary>
        public static bool PvpCoins => ModConfig.Pvp.Value && ModConfig.PvpCoins.Value;

        public static bool Owns(string key)
        {
            return key != null && key.StartsWith(Prefix, StringComparison.Ordinal);
        }

        /// <summary>The dropdowns' values (their option's index).</summary>
        public static bool TryGetInt(string key, out int value)
        {
            value = 0;
            if (!Owns(key))
            {
                return false;
            }
            switch (key)
            {
                case LayoutKey:
                    value = (int)ModConfig.Layout.Value;
                    break;
                case EnemyHealthKey:
                    value = (int)ModConfig.EnemyHealth.Value;
                    break;
                case ReviveBloodKey:
                    value = Mathf.RoundToInt(ReviveBlood);
                    break;
                case PvpKey:
                    value = ModConfig.Pvp.Value ? 1 : 0;
                    break;
                case PvpCoinsKey:
                    value = ModConfig.PvpCoins.Value ? 1 : 0;
                    break;
                case ControlsKey:
                    value = (int)ModConfig.Controls.Value;
                    break;
            }
            return true;
        }

        /// <summary>The blood slider's value (the amount of blood).</summary>
        public static bool TryGetFloat(string key, out float value)
        {
            value = 0f;
            if (!Owns(key))
            {
                return false;
            }
            if (TryGetInt(key, out int whole))
            {
                value = whole;
            }
            return true;
        }

        /// <summary>A change from the settings page: saved to the mod's config and applied at once.</summary>
        public static bool TrySet(string key, object value)
        {
            if (!Owns(key))
            {
                return false;
            }
            int number = value is float f ? Mathf.RoundToInt(f) : value is int i ? i : value is bool b ? (b ? 1 : 0) : 0;
            switch (key)
            {
                case LayoutKey:
                    ModConfig.Layout.Value = number == 1 ? SplitLayout.TopAndBottom : SplitLayout.SideBySide;
                    Plugin.Log.LogInfo($"Options: screen split {ModConfig.Layout.Value}");
                    break;
                case EnemyHealthKey:
                    ModConfig.EnemyHealth.Value = number == 1 ? EnemyHealthSetting.Double : EnemyHealthSetting.Normal;
                    Plugin.Log.LogInfo($"Options: enemy and boss health {ModConfig.EnemyHealth.Value}");
                    break;
                case ReviveBloodKey:
                    int blood = Mathf.Clamp(Mathf.RoundToInt((float)number / BloodStep) * BloodStep, MinBlood, MaxBlood);
                    ModConfig.ReviveBlood.Value = blood;
                    ReviveHud.Refresh();
                    Plugin.Log.LogInfo($"Options: blood to revive {blood}");
                    break;
                case PvpKey:
                    ModConfig.Pvp.Value = number == 1;
                    Plugin.Log.LogInfo($"Options: PvP {(ModConfig.Pvp.Value ? "on" : "off")}");
                    break;
                case PvpCoinsKey:
                    ModConfig.PvpCoins.Value = number == 1;
                    Plugin.Log.LogInfo($"Options: coins target players {(ModConfig.PvpCoins.Value ? "on" : "off")}");
                    break;
                case ControlsKey:
                    ControlsSetting controls = number == 2 ? ControlsSetting.BothKeyboards : number == 1 ? ControlsSetting.Player1Controller : ControlsSetting.Player1Keyboard;
                    if (ModConfig.Controls.Value != controls)
                    {
                        ModConfig.Controls.Value = controls;
                        Plugin.Log.LogInfo($"Options: keyboard and mouse for {(number == 2 ? "both players" : $"player {number + 1}")}");
                        SplitInput.ControlsChanged();
                    }
                    break;
            }
            return true;
        }

        /// <summary>The value the settings page's "reset" button puts back.</summary>
        public static object DefaultFor(string key)
        {
            switch (key)
            {
                case LayoutKey:
                    return (int)(SplitLayout)ModConfig.Layout.DefaultValue;
                case EnemyHealthKey:
                    return (int)(EnemyHealthSetting)ModConfig.EnemyHealth.DefaultValue;
                case ReviveBloodKey:
                    return (float)(int)ModConfig.ReviveBlood.DefaultValue;
                case PvpKey:
                    return (bool)ModConfig.Pvp.DefaultValue ? 1 : 0;
                case PvpCoinsKey:
                    return (bool)ModConfig.PvpCoins.DefaultValue ? 1 : 0;
                case ControlsKey:
                    return (int)(ControlsSetting)ModConfig.Controls.DefaultValue;
                default:
                    return null;
            }
        }
    }
}
