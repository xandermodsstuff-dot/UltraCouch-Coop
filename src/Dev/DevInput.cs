using System.Collections.Generic;
using System.Linq;
using UnityEngine;
using UnityEngine.InputSystem;
using UnityEngine.InputSystem.LowLevel;

namespace UltrakillSplitscreen
{
    /// <summary>
    /// Test-bridge input: presses keys and moves the mouse inside Unity's input system, the same path real devices
    /// take, without touching the PC's real keyboard or mouse and without needing the game window focused.
    /// </summary>
    internal static class DevInput
    {
        private static readonly HashSet<Key> HeldKeys = new HashSet<Key>();
        private static readonly List<KeyValuePair<float, Key>> Releases = new List<KeyValuePair<float, Key>>();

        public static void Register()
        {
            // With the bridge on, keep processing input while another window has focus.
            InputSystem.settings.backgroundBehavior = InputSettings.BackgroundBehavior.IgnoreFocus;

            DevBridge.Register("key", args =>
            {
                // key <Key> [ms]: hold a key (Unity key name, e.g. W, Space, LeftShift) for ms (default 100).
                Key key = (Key)System.Enum.Parse(typeof(Key), args[0], true);
                float seconds = (args.Length > 1 ? float.Parse(args[1]) : 100f) / 1000f;
                HeldKeys.Add(key);
                SendKeyboard();
                Releases.Add(new KeyValuePair<float, Key>(Time.unscaledTime + seconds, key));
                return $"holding {key} for {seconds:F2} s";
            });
            DevBridge.Register("mouse", args =>
            {
                // mouse <dx> <dy>: one frame of mouse movement, in pixels.
                Vector2 delta = new Vector2(float.Parse(args[0]), float.Parse(args[1]));
                InputSystem.QueueStateEvent(Mouse.current, new MouseState { delta = delta, position = Mouse.current.position.ReadValue() });
                return delta.ToString();
            });
        }

        /// <summary>Releases keys whose time is up. Called every frame by the bridge.</summary>
        public static void Tick()
        {
            if (Releases.Count == 0)
            {
                return;
            }
            bool changed = false;
            for (int i = Releases.Count - 1; i >= 0; i--)
            {
                if (Time.unscaledTime >= Releases[i].Key)
                {
                    HeldKeys.Remove(Releases[i].Value);
                    Releases.RemoveAt(i);
                    changed = true;
                }
            }
            if (changed)
            {
                SendKeyboard();
            }
        }

        private static void SendKeyboard()
        {
            InputSystem.QueueStateEvent(Keyboard.current, new KeyboardState(HeldKeys.ToArray()));
        }
    }
}
