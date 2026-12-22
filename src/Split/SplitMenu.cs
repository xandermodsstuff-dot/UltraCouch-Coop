using System.Collections.Generic;
using System.Linq;
using System.Reflection;
using HarmonyLib;
using TMPro;
using UnityEngine;
using UnityEngine.InputSystem;
using UnityEngine.InputSystem.UI;
using UnityEngine.InputSystem.Utilities;

namespace UltrakillSplitscreen
{
    /// <summary>
    /// The pause menu in split-screen. Either player's pause button pauses both players. The menu
    /// then belongs to whoever pressed it:
    /// - only their device moves through it (the menus' own controls are limited to that device);
    /// - only their pause button closes it;
    /// - shared code acts for them while it's open, so the settings pages show and change their settings, and the
    ///   controls page shows their keys (the keyboard player) or controller layout (the controller player).
    /// </summary>
    internal static class SplitMenu
    {
        private static int pressedBy = PlayerContext.P1;
        private static int pressedFrame = -1;
        private static readonly Dictionary<TMP_Text, string> OriginalTitles = new Dictionary<TMP_Text, string>();
        private static readonly Dictionary<TMP_Text, (float size, float min, float max, bool wrap, bool auto)> OriginalSizes =
            new Dictionary<TMP_Text, (float, float, float, bool, bool)>();

        /// <summary>Who has the pause menu, or -1 when the game isn't paused by a player.</summary>
        public static int Owner { get; private set; } = -1;

        /// <summary>Called when a player's pause button is read as pressed.</summary>
        public static void NotePausePressed(int slot)
        {
            pressedBy = slot;
            pressedFrame = Time.frameCount;
        }

        public static void OnPaused(SplitSession session)
        {
            Owner = pressedFrame >= Time.frameCount - 1 ? pressedBy : PlayerContext.P1;
            int previous = PlayerContext.Enter(PlayerContext.P2);
            try
            {
                // Pause stops "the" player; stop player 2 too.
                PlayerRig p2 = session.P2;
                p2.Movement.enabled = false;
                p2.CameraController.activated = false;
                GunControl gc = p2.Root.GetComponentInChildren<GunControl>(true);
                if (gc != null)
                {
                    gc.activated = false;
                }
            }
            finally
            {
                PlayerContext.Exit(previous);
            }
            LimitMenuDevices(session, Owner);
            PlayerContext.SetBaseline(Owner);
            RefreshPerPlayerItems();
            SetTitles(Owner);
            Plugin.Log.LogInfo($"Paused by player {Owner + 1}");
        }

        public static void OnUnpaused(SplitSession session)
        {
            Owner = -1;
            PlayerContext.SetBaseline(SplitDeath.LivingBaseline());
            int previous = PlayerContext.Enter(PlayerContext.P2);
            try
            {
                PlayerRig p2 = session.P2;
                // At the level end player 2 stays stopped (results on screen).
                if (!p2.Movement.dead && !SplitLevelEnd.Ended)
                {
                    p2.Movement.enabled = true;
                    p2.CameraController.activated = true;
                    GunControl gc = p2.Root.GetComponentInChildren<GunControl>(true);
                    FistControl fc = p2.Root.GetComponentInChildren<FistControl>(true);
                    if (fc == null || !fc.shopping)
                    {
                        if (gc != null && !gc.stayUnarmed)
                        {
                            gc.activated = true;
                        }
                        if (fc != null)
                        {
                            fc.activated = true;
                        }
                    }
                }
            }
            finally
            {
                PlayerContext.Exit(previous);
            }
            Owner = -1;
            LimitMenuDevices(session, PlayerContext.P1);
            SetTitles(-1);
            SplitInput.MenuClosed();
        }

        /// <summary>Who has which device changed (the option): the menus' own controls follow.</summary>
        public static void DevicesChanged(SplitSession session)
        {
            LimitMenuDevices(session, Owner >= 0 ? Owner : PlayerContext.P1);
        }

        /// <summary>While paused, only the owner's pause button counts (it closes the menu and sub-menus).</summary>
        public static bool OwnerOnly(int slot)
        {
            // If the owner's controller (or keyboard) disconnects while they have the menu, the other player can close it.
            return Owner < 0 || slot == Owner || (SplitInput.UsesPad(Owner) && SplitInput.Pad == null)
                || (SplitInput.BothKeyboards && SplitKeyboards.NeedsKeyboard(Owner));
        }

        public static void End()
        {
            InputSystemUIInputModule module = Object.FindObjectOfType<InputSystemUIInputModule>();
            if (module != null && module.actionsAsset != null)
            {
                module.actionsAsset.devices = null;
            }
            SetTitles(-1);
            OriginalTitles.Clear();
            OriginalSizes.Clear();
            Owner = -1;
        }

        /// <summary>
        /// The menus' own controls hear only the menu owner's devices. Outside the menu they hear the keyboard and
        /// mouse (shop terminals' mouse clicks); the controller player points with the terminal's own pointer. When both
        /// players have keyboards, the menus hear both: Windows has one mouse pointer. The settings are still the owner's.
        /// </summary>
        private static void LimitMenuDevices(SplitSession session, int slot)
        {
            SetMenuDevices(SplitMenu.Owner >= 0 && SplitInput.UsesPad(slot));
        }

        /// <summary>
        /// Another full-screen menu (the Sandbox's spawn menu) opened by a player: the menus' own controls hear
        /// that player's devices until it closes (-1: back to the keyboard and mouse).
        /// </summary>
        public static void GiveMenuTo(int slot)
        {
            if (Owner >= 0)
            {
                return;
            }
            SetMenuDevices(SplitInput.UsesPad(slot));
        }

        private static void SetMenuDevices(bool pad)
        {
            InputSystemUIInputModule module = Object.FindObjectOfType<InputSystemUIInputModule>();
            if (module == null || module.actionsAsset == null)
            {
                return;
            }
            InputDevice[] devices = pad
                ? (SplitInput.Pad != null ? new InputDevice[] { SplitInput.Pad } : new InputDevice[0])
                : SplitInput.KeyboardAndMouse();
            module.actionsAsset.devices = new ReadOnlyArray<InputDevice>(devices);
        }

        /// <summary>
        /// Settings pages read their values once, when built (rebuilding them while the menu is hidden breaks them).
        /// Instead, the per-player items are set to the new owner's values in place, without triggering a save; we're
        /// already acting as the owner, so the reads return the owner's values.
        /// </summary>
        private static void RefreshPerPlayerItems()
        {
            foreach (SettingsMenu.Components.SettingsItemBuilder item in Resources.FindObjectsOfTypeAll<SettingsMenu.Components.SettingsItemBuilder>())
            {
                if (item == null || !item.gameObject.scene.IsValid() || item.asset == null || !SplitSettings.PerPlayerKeys.Contains(item.asset.preferenceKey.key))
                {
                    continue;
                }
                SettingsMenu.Models.PreferenceKey key = item.asset.preferenceKey;
                LabelForOwner(item);
                UnityEngine.UI.Slider slider = item.GetComponentInChildren<UnityEngine.UI.Slider>(true);
                UnityEngine.UI.Toggle toggle = item.GetComponentInChildren<UnityEngine.UI.Toggle>(true);
                TMP_Dropdown dropdown = item.GetComponentInChildren<TMP_Dropdown>(true);
                if (slider != null)
                {
                    slider.SetValueWithoutNotify(key.GetFloatValue() * item.asset.valueDisplayMultiplayer);
                }
                else if (toggle != null)
                {
                    toggle.SetIsOnWithoutNotify(key.GetBoolValue());
                }
                else if (dropdown != null)
                {
                    dropdown.SetValueWithoutNotify(key.GetIntValue());
                }
            }
        }

        private static readonly AccessTools.FieldRef<SettingsMenu.Components.SettingsItemBuilder, TMP_Text> ItemLabel =
            AccessTools.FieldRefAccess<SettingsMenu.Components.SettingsItemBuilder, TMP_Text>("label");

        /// <summary>For the controller player the game's look sensitivity is their stick's, so the slider says so.</summary>
        public static void LabelForOwner(SettingsMenu.Components.SettingsItemBuilder item)
        {
            if (item?.asset == null || item.asset.preferenceKey.key != "mouseSensitivity")
            {
                return;
            }
            TMP_Text label = ItemLabel(item);
            if (label != null)
            {
                label.text = PlayerContext.Active && SplitInput.UsesPad(PlayerContext.Current) ? "STICK SENSITIVITY" : item.asset.GetLabel();
            }
        }

        /// <summary>"PAUSED: PLAYER 2" / "--PLAYER 2 OPTIONS--", so it's clear whose settings these are.</summary>
        private static void SetTitles(int slot)
        {
            Canvas shared = SplitSession.Current?.Overlay?.Shared;
            if (shared == null)
            {
                return;
            }
            foreach (string path in new[] { "PauseMenu/Text", "OptionsMenu/Text" })
            {
                TMP_Text text = shared.transform.Find(path)?.GetComponent<TMP_Text>();
                if (text == null)
                {
                    continue;
                }
                if (!OriginalTitles.TryGetValue(text, out string original))
                {
                    OriginalTitles[text] = original = text.text;
                    OriginalSizes[text] = (text.fontSize, text.fontSizeMin, text.fontSizeMax, text.enableWordWrapping, text.enableAutoSizing);
                }
                (float size, float min, float max, bool wrap, bool auto) look = OriginalSizes[text];
                if (slot < 0)
                {
                    text.text = original;
                    text.enableAutoSizing = look.auto;
                    text.enableWordWrapping = look.wrap;
                    text.fontSizeMin = look.min;
                    text.fontSizeMax = look.max;
                    text.fontSize = look.size;
                    continue;
                }
                text.text = original.StartsWith("--") && original.EndsWith("--")
                    ? $"--PLAYER {slot + 1} {original.Trim('-').Trim()}--"
                    : $"{original}: PLAYER {slot + 1}";
                // The longer title stays on one line, a little smaller if it has to, so it doesn't run into the
                // heading below it.
                text.enableWordWrapping = false;
                text.fontSizeMax = look.size;
                text.fontSizeMin = look.size * 0.4f;
                text.enableAutoSizing = true;
            }
        }
    }
}
