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
    /// Per-player settings (PLAN.md 3.7, 3.8). In split-screen, the game's reads and writes of these settings go to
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

        public static bool TryGet(string key, out JToken value)
        {
            return PlayerStore.For(PlayerContext.Current).TryGet(key, out value);
        }

        /// <summary>
        /// Saves a per-player setting for the current player and tells that player's objects (and neutral ones,
        /// like the settings page) about it. The other player's objects aren't told, so their camera, assists and
        /// HUD keep their own values.
        /// </summary>
        public static void Set(string key, object value)
        {
            int slot = PlayerContext.Current;
            PlayerStore.For(slot).Set(key, JToken.FromObject(value));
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

        /// <summary>The camera's look sensitivity for whoever is current (player 2: their stick sensitivity).</summary>
        public static float Sensitivity(OptionsManager options)
        {
            if (!PlayerContext.Active)
            {
                return options.mouseSensitivity;
            }
            return MonoSingleton<PrefsManager>.Instance.GetFloatLocal("mouseSensitivity", options.mouseSensitivity);
        }

        /// <summary>The controls page shows keyboard and mouse for player 1 and the controller for player 2.</summary>
        public static InputControlScheme Scheme(InputActions actions)
        {
            return PlayerContext.Active && PlayerContext.Current == PlayerContext.P2 ? actions.GamepadScheme : actions.KeyboardMouseScheme;
        }

        private static string Player2BindsPath => Path.Combine(PlayerStore.Folder, "player2-controller.json");

        /// <summary>Player 2's controller layout, from player 2's own file (the game only saves keyboard binds).</summary>
        public static void LoadPlayer2Bindings(InputManager manager)
        {
            if (!File.Exists(Player2BindsPath))
            {
                return;
            }
            try
            {
                JsonConvert.DeserializeObject<JsonBindingMap>(File.ReadAllText(Player2BindsPath)).ApplyTo(manager.InputSource.Actions.asset);
                Plugin.Log.LogInfo("Loaded player 2's controller layout");
            }
            catch (Exception e)
            {
                Plugin.Log.LogError($"Couldn't load {Player2BindsPath}, using the default controller layout: {e.Message}");
            }
        }

        public static void SavePlayer2Bindings(InputManager manager)
        {
            try
            {
                Directory.CreateDirectory(PlayerStore.Folder);
                JsonBindingMap map = JsonBindingMap.From(manager.InputSource.Actions.asset, manager.defaultActions, manager.InputSource.Actions.GamepadScheme);
                File.WriteAllText(Player2BindsPath, JsonConvert.SerializeObject(map, Formatting.Indented));
            }
            catch (Exception e)
            {
                Plugin.Log.LogError($"Couldn't save player 2's controller layout: {e.Message}");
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
