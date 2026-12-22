using System;
using System.Collections.Generic;
using System.IO;
using Newtonsoft.Json;
using Newtonsoft.Json.Linq;
using UnityEngine;
using UnityEngine.InputSystem;

namespace UltrakillSplitscreen
{
    /// <summary>
    /// Per-player settings. In split-screen, the game's reads and writes of these settings go to
    /// the current player's own file (BepInEx\config\UltrakillSplitscreen\player&lt;n&gt;.json) instead of the game's
    /// prefs. A setting never saved for a player falls back to the game's value, so both start as copies of the
    /// user's own settings. Outside split-screen nothing changes.
    /// </summary>
    internal static class SplitSettings
    {
        /// <summary>
        /// Settings each player has their own of. Everything else (graphics, sound, gore, game speed, boss
        /// difficulty override, cheats) is shared, because it's one machine and one world.
        /// </summary>
        public static readonly HashSet<string> PerPlayerKeys = new HashSet<string>
        {
            // Camera and controls. For player 2, mouseSensitivity is their stick sensitivity: the game scales the
            // stick by the same value.
            "fieldOfView", "mouseSensitivity", "mouseReverseX", "mouseReverseY", "cameraTilt", "screenShake",
            // Assists that only affect the player who has them on.
            "majorAssist", "hideMajorAssistPopup", "damageTaken", "infiniteStamina", "disableHardDamage",
            "disableWhiplashHardDamage", "disableWeaponFreshness", "autoAim", "autoAimAmount",
        };

        /// <summary>Assist values that act on the whole world: copied from player 1's to player 2's every frame.</summary>
        public static readonly string[] SharedAssistFields = { "gameSpeed", "difficultyOverride", "cheatsEnabled" };

        public static bool IsRouted(string key)
        {
            return PlayerContext.Active && key != null && PerPlayerKeys.Contains(key);
        }

        /// <summary>
        /// Look sensitivity belongs to the device, not the player: the mouse's is kept in player 1's file and the
        /// stick's in player 2's (where they were before players could swap devices), whoever has them. When both
        /// players have a mouse, player 2's is kept in their file too (<see cref="SecondMouseKey"/>).
        /// </summary>
        private static int StoreFor(string key, int slot)
        {
            if (key == "mouseSensitivity" && !SplitInput.BothKeyboards)
            {
                return SplitInput.UsesPad(slot) ? PlayerContext.P2 : PlayerContext.P1;
            }
            return slot;
        }

        /// <summary>Player 2's mouse sensitivity when both players have a mouse (theirs under the usual name is the stick's).</summary>
        private const string SecondMouseKey = "mouseSensitivity.mouse";

        private static bool IsSecondMouse(string key, int slot)
        {
            return key == "mouseSensitivity" && slot == PlayerContext.P2 && SplitInput.BothKeyboards;
        }

        public static bool TryGet(string key, out JToken value)
        {
            int slot = PlayerContext.Current;
            if (IsSecondMouse(key, slot))
            {
                // Until they change it, the same as player 1's mouse.
                return PlayerStore.For(slot).TryGet(SecondMouseKey, out value) || PlayerStore.For(PlayerContext.P1).TryGet(key, out value);
            }
            return PlayerStore.For(StoreFor(key, slot)).TryGet(key, out value);
        }

        /// <summary>
        /// Saves a per-player setting for the current player and tells that player's objects (and neutral ones,
        /// like the settings page) about it. The other player's objects aren't told, so their camera, assists and
        /// HUD keep their own values.
        /// </summary>
        public static void Set(string key, object value)
        {
            int slot = PlayerContext.Current;
            PlayerStore.For(StoreFor(key, slot)).Set(IsSecondMouse(key, slot) ? SecondMouseKey : key, JToken.FromObject(value));
            Action<string, object> handlers = PrefsManager.onPrefChanged;
            if (handlers == null)
            {
                return;
            }
            foreach (Delegate handler in handlers.GetInvocationList())
            {
                int owner = handler.Target is Component component ? Owners.Of(component) : Owners.None;
                if (owner != Owners.None && owner != slot)
                {
                    continue;
                }
                int previous = PlayerContext.Enter(owner == Owners.None ? slot : owner);
                try
                {
                    ((Action<string, object>)handler)(key, value);
                }
                catch (Exception e)
                {
                    Debug.LogException(e);
                }
                finally
                {
                    PlayerContext.Exit(previous);
                }
            }
        }

        /// <summary>The camera's look sensitivity for whoever is current (the controller player: their stick sensitivity).</summary>
        public static float Sensitivity(OptionsManager options)
        {
            if (!PlayerContext.Active)
            {
                return options.mouseSensitivity;
            }
            return MonoSingleton<PrefsManager>.Instance.GetFloatLocal("mouseSensitivity", options.mouseSensitivity);
        }

        /// <summary>The controls page shows keyboard and mouse for the keyboard player and the controller for the controller player.</summary>
        public static InputControlScheme Scheme(InputActions actions)
        {
            return PlayerContext.Active && SplitInput.UsesPad(PlayerContext.Current) ? actions.GamepadScheme : actions.KeyboardMouseScheme;
        }

        /// <summary>The controller layout's file (named from when only player 2 could have the controller).</summary>
        private static string Player2BindsPath => Path.Combine(PlayerStore.Folder, "player2-controller.json");

        /// <summary>Player 2's own keyboard binds, for when both players have a keyboard.</summary>
        private static string Player2KeyboardPath => Path.Combine(PlayerStore.Folder, "player2-keyboard.json");

        private static bool forwarding;

        /// <summary>Player 2's input manager (kept after split-screen ends, until the level's objects are gone).</summary>
        public static InputManager Player2Manager;

        /// <summary>
        /// Before an input manager saves its binds (after a rebind or reset). Controls follow the device:
        /// <list type="bullet">
        /// <item>the controller player's controls save the controller layout to the mod's file;</item>
        /// <item>the keyboard binds go to the game's Binds.json as in the normal game, always written by the game's
        /// own input manager (player 1's): if player 2 has the keyboard, their binds are copied to player 1's
        /// controls first, so the game's manager never writes back older ones;</item>
        /// <item>when both players have a keyboard, player 2's binds have a file of their own.</item>
        /// </list>
        /// Player 2's controls never write anything once split-screen has ended (they're switched off as the level
        /// unloads, after the mod has let go of them): every change was saved when it was made, and theirs may be
        /// older than player 1's.
        /// False skips the game's own save.
        /// </summary>
        public static bool BeforeSave(InputManager manager)
        {
            if (forwarding)
            {
                return true;
            }
            SplitSession session = SplitSession.Current;
            bool player2 = ReferenceEquals(manager, Player2Manager);
            if (session == null || manager.InputSource == null)
            {
                return !player2;
            }
            int slot = player2 ? PlayerContext.P2 : PlayerContext.P1;
            if (SplitInput.UsesPad(slot))
            {
                SavePlayer2Bindings(manager);
                return slot == PlayerContext.P1;
            }
            if (slot == PlayerContext.P2 && SplitInput.BothKeyboards)
            {
                SaveBinds(manager, Player2KeyboardPath, manager.InputSource.Actions.KeyboardMouseScheme, "keyboard binds");
                return false;
            }
            if (slot == PlayerContext.P2)
            {
                InputManager p1 = session.P1.Input;
                if (p1?.InputSource != null)
                {
                    JsonBindingMap.From(manager.InputSource.Actions.asset, manager.InputSource.Actions.KeyboardMouseScheme).ApplyTo(p1.InputSource.Actions.asset);
                    forwarding = true;
                    try
                    {
                        p1.SaveBindings(p1.InputSource.Actions.asset);
                    }
                    finally
                    {
                        forwarding = false;
                    }
                }
                return false;
            }
            return true;
        }

        /// <summary>The controller layout, from the mod's own file (the game only saves keyboard binds).</summary>
        public static void LoadPlayer2Bindings(InputManager manager)
        {
            LoadBinds(manager, Player2BindsPath, "controller layout");
        }

        public static void SavePlayer2Bindings(InputManager manager)
        {
            SaveBinds(manager, Player2BindsPath, manager.InputSource.Actions.GamepadScheme, "controller layout");
        }

        /// <summary>Player 2's own keyboard binds. The first time they start as a copy of player 1's.</summary>
        public static void LoadPlayer2Keyboard(InputManager manager)
        {
            if (manager?.InputSource != null && File.Exists(Player2KeyboardPath))
            {
                // The file holds what differs from the game's defaults, so start from those.
                JsonBindingMap.From(manager.defaultActions, manager.InputSource.Actions.KeyboardMouseScheme).ApplyTo(manager.InputSource.Actions.asset);
                LoadBinds(manager, Player2KeyboardPath, "keyboard binds");
            }
        }

        private static void LoadBinds(InputManager manager, string path, string what)
        {
            if (!File.Exists(path))
            {
                return;
            }
            try
            {
                JsonConvert.DeserializeObject<JsonBindingMap>(File.ReadAllText(path)).ApplyTo(manager.InputSource.Actions.asset);
                Plugin.Log.LogInfo($"Loaded player 2's {what}");
            }
            catch (Exception e)
            {
                Plugin.Log.LogError($"Couldn't load {path}, using the default {what}: {e.Message}");
            }
        }

        /// <summary>Saves the binds that differ from the game's defaults, as the game does.</summary>
        private static void SaveBinds(InputManager manager, string path, InputControlScheme scheme, string what)
        {
            try
            {
                Directory.CreateDirectory(PlayerStore.Folder);
                JsonBindingMap map = JsonBindingMap.From(manager.InputSource.Actions.asset, manager.defaultActions, scheme);
                File.WriteAllText(path, JsonConvert.SerializeObject(map, Formatting.Indented));
            }
            catch (Exception e)
            {
                Plugin.Log.LogError($"Couldn't save player 2's {what}: {e.Message}");
            }
        }

        /// <summary>
        /// Split-screen ending: the shared OptionsManager may hold player 2's sensitivity (it hears every change);
        /// give it back the game's own value.
        /// </summary>
        public static void End()
        {
            // Not MonoSingleton<T>.Instance: this runs while the level unloads, and asking for a destroyed singleton
            // there makes the game search once, find nothing and remember that, so the next level's objects get null.
            OptionsManager options = MonoSingleton.GetInstance(typeof(OptionsManager)) as OptionsManager;
            PrefsManager prefs = MonoSingleton.GetInstance(typeof(PrefsManager)) as PrefsManager;
            if (options != null && prefs != null)
            {
                options.mouseSensitivity = prefs.GetFloatLocal("mouseSensitivity", options.mouseSensitivity);
            }
            PlayerStore.FlushAll();
        }
    }
}
