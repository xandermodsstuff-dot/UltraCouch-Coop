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
        private static readonly List<KeyValuePair<float, System.Action<GamepadState>>> PadResets = new List<KeyValuePair<float, System.Action<GamepadState>>>();
        private static Gamepad testPad;
        private static GamepadState padState;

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
            DevBridge.Register("pad", args => Pad(args));
            DevBridge.Register("devices", args => InputSystem.devices.Select(d => new
            {
                name = d.name,
                type = d.GetType().Name,
                enabled = d.enabled,
                owner = SplitSession.Current != null ? SplitInput.OwnerOf(d) + 1 : 0,
            }).ToArray());
            DevBridge.Register("bindings", args =>
            {
                // bindings <player>: each action and the controls it's bound to right now (devices applied).
                InputManager manager = SplitSession.Current != null ? SplitInput.ManagerFor(int.Parse(args[0]) - 1) : MonoSingleton<InputManager>.Instance;
                return manager.InputSource.Actions.asset.Select(a => a.name + " = " + string.Join(", ", a.controls.Select(c => c.path))).ToArray();
            });
            DevBridge.Register("scroll", args =>
            {
                // scroll <notches>: one frame of mouse wheel (positive = up).
                float notches = float.Parse(args[0]);
                InputSystem.QueueStateEvent(Mouse.current, new MouseState { scroll = new Vector2(0f, notches * 120f), position = Mouse.current.position.ReadValue() });
                InputSystem.QueueStateEvent(Mouse.current, new MouseState { position = Mouse.current.position.ReadValue() });
                return notches;
            });
            DevBridge.Register("click", args =>
            {
                // click [left|right] [ms]: holds a mouse button.
                bool right = args.Length > 0 && args[0].ToLowerInvariant() == "right";
                float ms = args.Length > 1 ? float.Parse(args[1]) : 100f;
                MouseState down = new MouseState { position = Mouse.current.position.ReadValue() }.WithButton(right ? MouseButton.Right : MouseButton.Left, true);
                InputSystem.QueueStateEvent(Mouse.current, down);
                MouseReleaseAt = Time.unscaledTime + ms / 1000f;
                return right ? "right" : "left";
            });
            DevBridge.Register("action", args =>
            {
                // action <player> <field>: the state of one of that player's controls, e.g. "action 2 Punch".
                InputManager manager = SplitSession.Current != null ? SplitInput.ManagerFor(int.Parse(args[0]) - 1) : MonoSingleton<InputManager>.Instance;
                InputActionState state = (InputActionState)HarmonyLib.AccessTools.Field(typeof(PlayerInput), args[1]).GetValue(manager.InputSource);
                return new
                {
                    state.IsPressed,
                    state.PerformedFrame,
                    frame = Time.frameCount,
                    enabled = state.Action.enabled,
                    phase = state.Action.phase.ToString(),
                    controls = state.Action.controls.Select(c => c.path + "=" + c.ReadValueAsObject()).ToArray(),
                    interactions = state.Action.interactions,
                };
            });
            DevBridge.Register("mouse", args =>
            {
                // mouse <dx> <dy>: one frame of mouse movement, in pixels.
                Vector2 delta = new Vector2(float.Parse(args[0]), float.Parse(args[1]));
                InputSystem.QueueStateEvent(Mouse.current, new MouseState { delta = delta, position = Mouse.current.position.ReadValue() });
                return delta.ToString();
            });
        }

        /// <summary>
        /// A virtual gamepad inside Unity's input system, for driving player 2 without a real controller.
        ///   pad add | pad remove
        ///   pad stick left|right x y [ms]      (-1..1; held until changed, or released after ms)
        ///   pad button South|East|North|West|LeftShoulder|RightShoulder|Start|Select|LeftStick|RightStick|DpadUp... [ms]
        ///   pad trigger left|right value [ms]
        /// </summary>
        private static object Pad(string[] args)
        {
            switch (args[0].ToLowerInvariant())
            {
                case "add":
                    if (testPad == null || !testPad.added)
                    {
                        padState = new GamepadState();
                        Gamepad pad = InputSystem.AddDevice<Gamepad>("SplitscreenTestPad");
                        testPad = pad;
                        // Prefer it for player 2 over any real controller, and re-assign now.
                        SplitInput.PreferredPad = pad;
                        InputSystem.QueueStateEvent(pad, padState);
                    }
                    return testPad.name;
                case "remove":
                    SplitInput.PreferredPad = null;
                    if (testPad != null && testPad.added)
                    {
                        InputSystem.RemoveDevice(testPad);
                    }
                    testPad = null;
                    return "removed";
            }
            if (testPad == null || !testPad.added)
            {
                throw new System.InvalidOperationException("no test pad: run 'pad add' first");
            }
            float ms = 0f;
            switch (args[0].ToLowerInvariant())
            {
                case "stick":
                    bool left = args[1].ToLowerInvariant() == "left";
                    Vector2 value = new Vector2(float.Parse(args[2]), float.Parse(args[3]));
                    if (left)
                    {
                        padState.leftStick = value;
                    }
                    else
                    {
                        padState.rightStick = value;
                    }
                    ms = args.Length > 4 ? float.Parse(args[4]) : 0f;
                    if (ms > 0f)
                    {
                        AddReset(ms, s => { if (left) { padState.leftStick = Vector2.zero; } else { padState.rightStick = Vector2.zero; } });
                    }
                    break;
                case "button":
                    GamepadButton button = (GamepadButton)System.Enum.Parse(typeof(GamepadButton), args[1], true);
                    padState = padState.WithButton(button, true);
                    ms = args.Length > 2 ? float.Parse(args[2]) : 100f;
                    AddReset(ms, s => padState = padState.WithButton(button, false));
                    break;
                case "trigger":
                    bool leftTrigger = args[1].ToLowerInvariant() == "left";
                    float amount = float.Parse(args[2]);
                    if (leftTrigger)
                    {
                        padState.leftTrigger = amount;
                    }
                    else
                    {
                        padState.rightTrigger = amount;
                    }
                    ms = args.Length > 3 ? float.Parse(args[3]) : 100f;
                    AddReset(ms, s => { if (leftTrigger) { padState.leftTrigger = 0f; } else { padState.rightTrigger = 0f; } });
                    break;
                default:
                    throw new System.ArgumentException("pad add|remove|stick|button|trigger");
            }
            InputSystem.QueueStateEvent(testPad, padState);
            return args;
        }

        private static void AddReset(float ms, System.Action<GamepadState> reset)
        {
            PadResets.Add(new KeyValuePair<float, System.Action<GamepadState>>(Time.unscaledTime + ms / 1000f, reset));
        }

        /// <summary>Releases keys and pad inputs whose time is up. Called every frame by the bridge.</summary>
        private static float MouseReleaseAt = -1f;

        public static void Tick()
        {
            if (MouseReleaseAt > 0f && Time.unscaledTime >= MouseReleaseAt)
            {
                MouseReleaseAt = -1f;
                InputSystem.QueueStateEvent(Mouse.current, new MouseState { position = Mouse.current.position.ReadValue() });
            }
            if (PadResets.Count > 0)
            {
                bool padChanged = false;
                for (int i = PadResets.Count - 1; i >= 0; i--)
                {
                    if (Time.unscaledTime >= PadResets[i].Key)
                    {
                        PadResets[i].Value(padState);
                        PadResets.RemoveAt(i);
                        padChanged = true;
                    }
                }
                if (padChanged && testPad != null && testPad.added)
                {
                    InputSystem.QueueStateEvent(testPad, padState);
                }
            }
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
