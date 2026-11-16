using System;
using System.Linq;
using System.Reflection;
using HarmonyLib;
using UnityEngine;
using UnityEngine.InputSystem;
using UnityEngine.InputSystem.Utilities;

namespace UltrakillSplitscreen
{
    /// <summary>
    /// The input split (PLAN.md 3.3). Each player's input manager has its own copy of the controls; Unity's
    /// per-asset device list makes the keyboard player's copy hear only keyboards and mice, and the controller
    /// player's only their gamepad. So a key press can't reach the controller player and a stick can't reach the
    /// keyboard player. Which player has which is the "keyboard and mouse" option (player 1 by default). The
    /// controller is the first gamepad connected; it's re-chosen when gamepads come and go.
    /// </summary>
    internal static class SplitInput
    {
        private static SplitSession session;
        private static MethodInfo lastButtonDeviceSetter;

        /// <summary>The player whose controls currently get the controller.</summary>
        private static int assignedPadSlot = PlayerContext.P2;

        /// <summary>A change of the option made while paused; it takes effect when the menu closes.</summary>
        private static bool changePending;

        /// <summary>The controller player's gamepad, or null if none is connected.</summary>
        public static Gamepad Pad { get; private set; }

        /// <summary>Test bridge only: a gamepad to use for the controller player even when a real one is connected.</summary>
        public static Gamepad PreferredPad { get; set; }

        /// <summary>The player who uses the controller (player 2 unless the option gives player 2 the keyboard).</summary>
        public static int PadSlot => session != null ? assignedPadSlot : ConfiguredPadSlot;

        /// <summary>The player who uses the keyboard and mouse.</summary>
        public static int KeyboardSlot => 1 - PadSlot;

        private static int ConfiguredPadSlot => ModConfig.Controls.Value == ControlsSetting.Player1Controller ? PlayerContext.P1 : PlayerContext.P2;

        public static void Begin(SplitSession splitSession)
        {
            session = splitSession;
            changePending = false;
            lastButtonDeviceSetter = AccessTools.PropertySetter(typeof(InputManager), nameof(InputManager.LastButtonDevice));
            // Player 2's controls were made with the controller layout; if player 1 has the controller, theirs get it.
            assignedPadSlot = PlayerContext.P2;
            SwapRoles(ConfiguredPadSlot);
            InputSystem.onDeviceChange += OnDeviceChange;
            Assign();
        }

        /// <summary>Split-screen is ending: player 1's controls hear every device again, as in the normal game.</summary>
        public static void End()
        {
            InputSystem.onDeviceChange -= OnDeviceChange;
            InputManager p1 = session?.P1.Input;
            if (p1 != null && p1.InputSource != null)
            {
                p1.InputSource.Actions.asset.devices = null;
                // The game's own controls get the game's controller layout back (the game never saves one).
                if (assignedPadSlot == PlayerContext.P1 && p1.defaultActions != null)
                {
                    JsonBindingMap.From(p1.defaultActions, p1.InputSource.Actions.GamepadScheme).ApplyTo(p1.InputSource.Actions.asset);
                }
            }
            session = null;
            Pad = null;
            assignedPadSlot = PlayerContext.P2;
            changePending = false;
        }

        /// <summary>
        /// The option changed. In a level it takes effect at once, or when the pause menu closes if it's open (the
        /// menu stays with the device that opened it until then).
        /// </summary>
        public static void ControlsChanged()
        {
            if (session == null)
            {
                return;
            }
            if (SplitMenu.Owner >= 0)
            {
                changePending = true;
                return;
            }
            ApplyControls();
        }

        /// <summary>The pause menu closed: a change of the option made in it takes effect now.</summary>
        public static void MenuClosed()
        {
            if (changePending)
            {
                changePending = false;
                ApplyControls();
            }
        }

        private static void ApplyControls()
        {
            if (session == null || ConfiguredPadSlot == assignedPadSlot)
            {
                return;
            }
            SwapRoles(ConfiguredPadSlot);
            Assign();
            SplitMenu.DevicesChanged(session);
        }

        /// <summary>
        /// Makes <paramref name="padSlot"/> the controller player. Controls follow the device: the controller
        /// layout moves to the new controller player's controls and the keyboard binds to the keyboard player's.
        /// </summary>
        private static void SwapRoles(int padSlot)
        {
            if (padSlot == assignedPadSlot)
            {
                return;
            }
            InputManager oldPad = session.Rigs[assignedPadSlot]?.Input;
            InputManager newPad = session.Rigs[padSlot]?.Input;
            if (oldPad?.InputSource != null && newPad?.InputSource != null)
            {
                InputActionAsset from = oldPad.InputSource.Actions.asset;
                InputActionAsset to = newPad.InputSource.Actions.asset;
                JsonBindingMap.From(from, oldPad.InputSource.Actions.GamepadScheme).ApplyTo(to);
                JsonBindingMap.From(to, newPad.InputSource.Actions.KeyboardMouseScheme).ApplyTo(from);
            }
            assignedPadSlot = padSlot;
            Plugin.Log.LogInfo($"Controls: keyboard and mouse for player {KeyboardSlot + 1}, controller for player {PadSlot + 1}");
        }

        private static void OnDeviceChange(InputDevice device, InputDeviceChange change)
        {
            switch (change)
            {
                case InputDeviceChange.Added:
                case InputDeviceChange.Removed:
                case InputDeviceChange.Reconnected:
                case InputDeviceChange.Disconnected:
                case InputDeviceChange.Enabled:
                case InputDeviceChange.Disabled:
                    Assign();
                    break;
            }
        }

        /// <summary>The keyboard and mice (everything that isn't a gamepad or joystick).</summary>
        public static InputDevice[] KeyboardAndMouse()
        {
            return InputSystem.devices.Where(d => !(d is Gamepad) && !(d is Joystick)).ToArray();
        }

        /// <summary>Gives each player's controls their devices.</summary>
        private static void Assign()
        {
            if (session == null || session.P2.Input?.InputSource == null || session.P1.Input?.InputSource == null)
            {
                return;
            }
            InputDevice[] keyboardAndMouse = KeyboardAndMouse();
            InputManager keysManager = session.Rigs[KeyboardSlot].Input;
            keysManager.InputSource.Actions.asset.devices = new ReadOnlyArray<InputDevice>(keyboardAndMouse);

            Gamepad previous = Pad;
            if (PreferredPad != null && PreferredPad.added)
            {
                Pad = PreferredPad;
            }
            else
            {
                Pad = previous != null && previous.added && Gamepad.all.Contains(previous) ? previous : Gamepad.all.FirstOrDefault();
            }
            InputManager padManager = session.Rigs[PadSlot].Input;
            if (Pad != null)
            {
                padManager.InputSource.Actions.asset.devices = new ReadOnlyArray<InputDevice>(new InputDevice[] { Pad });
                padManager.InputSource.Enable();
                lastButtonDeviceSetter.Invoke(padManager, new object[] { Pad });
            }
            else
            {
                // No controller: nothing reaches the controller player's controls.
                padManager.InputSource.Actions.asset.devices = new ReadOnlyArray<InputDevice>(new InputDevice[0]);
            }
            lastButtonDeviceSetter.Invoke(keysManager, new object[] { Keyboard.current });
            if (previous != Pad)
            {
                Plugin.Log.LogInfo($"Controls: player {PadSlot + 1} controller {(Pad != null ? Pad.displayName + " (" + Pad.name + ")" : "none")}; " +
                    $"player {KeyboardSlot + 1}: {string.Join(", ", keyboardAndMouse.Select(d => d.name))}");
            }
        }

        /// <summary>
        /// Which player a device belongs to: the controller player's gamepad is theirs, keyboards and mice the
        /// keyboard player's, any other gamepad nobody's (-1).
        /// </summary>
        public static int OwnerOf(InputDevice device)
        {
            if (device is Gamepad || device is Joystick)
            {
                return device == Pad ? PadSlot : Owners.None;
            }
            return KeyboardSlot;
        }

        public static void SetLastButtonDevice(int slot, InputDevice device)
        {
            InputManager manager = session?.Rigs[slot].Input;
            if (manager != null)
            {
                lastButtonDeviceSetter.Invoke(manager, new object[] { device });
            }
        }

        public static InputManager ManagerFor(int slot)
        {
            return session?.Rigs[slot].Input;
        }

        /// <summary>The mouse wheel, for whoever is current: nothing for the controller player.</summary>
        public static Vector2 MouseScroll()
        {
            if (PlayerContext.Active && PlayerContext.Current == PadSlot)
            {
                return Vector2.zero;
            }
            Mouse mouse = Mouse.current;
            return mouse != null ? mouse.scroll.ReadValue() : Vector2.zero;
        }

        /// <summary>The gamepad that rumbles: the controller player's in split-screen, else the game's choice.</summary>
        public static Gamepad RumblePad()
        {
            return session != null ? Pad : Gamepad.current;
        }

        /// <summary>True if either player pressed their pause button this frame (PLAN.md 3.12: either player can pause).</summary>
        public static bool PausePressed(InputActionState pause)
        {
            if (session == null)
            {
                return pause.WasPerformedThisFrame;
            }
            // While paused, only the player who opened the menu can close it (and its sub-menus).
            foreach (PlayerRig rig in session.Rigs)
            {
                if (rig?.Input != null && rig.Input.InputSource != null && rig.Input.InputSource.Pause.WasPerformedThisFrame && SplitMenu.OwnerOnly(rig.Slot))
                {
                    SplitMenu.NotePausePressed(rig.Slot);
                    return true;
                }
            }
            return false;
        }
    }
}
