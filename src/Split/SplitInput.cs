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
    /// per-asset device list makes player 1's copy hear only keyboards and mice, and player 2's only their
    /// gamepad. So a key press can't reach player 2's controls and a stick can't reach player 1's.
    /// Player 2's gamepad is the first one connected; it's re-chosen when gamepads come and go.
    /// </summary>
    internal static class SplitInput
    {
        private static SplitSession session;
        private static MethodInfo lastButtonDeviceSetter;

        /// <summary>Player 2's gamepad, or null if none is connected.</summary>
        public static Gamepad Player2Pad { get; private set; }

        /// <summary>Test bridge only: a gamepad to use for player 2 even when a real one is connected.</summary>
        public static Gamepad PreferredPad { get; set; }

        public static void Begin(SplitSession splitSession)
        {
            session = splitSession;
            lastButtonDeviceSetter = AccessTools.PropertySetter(typeof(InputManager), nameof(InputManager.LastButtonDevice));
            InputSystem.onDeviceChange += OnDeviceChange;
            Assign();
        }

        /// <summary>Split-screen is ending: player 1's controls hear every device again, as in the normal game.</summary>
        public static void End()
        {
            InputSystem.onDeviceChange -= OnDeviceChange;
            if (session?.P1.Input != null && session.P1.Input.InputSource != null)
            {
                session.P1.Input.InputSource.Actions.asset.devices = null;
            }
            session = null;
            Player2Pad = null;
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

        /// <summary>Gives each player's controls their devices.</summary>
        private static void Assign()
        {
            if (session == null || session.P2.Input == null || session.P2.Input.InputSource == null)
            {
                return;
            }
            InputDevice[] keyboardAndMouse = InputSystem.devices.Where(d => !(d is Gamepad) && !(d is Joystick)).ToArray();
            session.P1.Input.InputSource.Actions.asset.devices = new ReadOnlyArray<InputDevice>(keyboardAndMouse);

            Gamepad previous = Player2Pad;
            if (PreferredPad != null && PreferredPad.added)
            {
                Player2Pad = PreferredPad;
            }
            else
            {
                Player2Pad = previous != null && previous.added && Gamepad.all.Contains(previous) ? previous : Gamepad.all.FirstOrDefault();
            }
            PlayerInput p2 = session.P2.Input.InputSource;
            if (Player2Pad != null)
            {
                p2.Actions.asset.devices = new ReadOnlyArray<InputDevice>(new InputDevice[] { Player2Pad });
                p2.Enable();
                lastButtonDeviceSetter.Invoke(session.P2.Input, new object[] { Player2Pad });
            }
            else
            {
                p2.Disable();
            }
            lastButtonDeviceSetter.Invoke(session.P1.Input, new object[] { Keyboard.current });
            if (previous != Player2Pad)
            {
                Plugin.Log.LogInfo($"Player 2 controller: {(Player2Pad != null ? Player2Pad.displayName + " (" + Player2Pad.name + ")" : "none")}; player 1: {string.Join(", ", keyboardAndMouse.Select(d => d.name))}");
            }
        }

        /// <summary>Which player a device belongs to: player 2's gamepad is player 2's, everything else player 1's.</summary>
        public static int OwnerOf(InputDevice device)
        {
            return device != null && device == Player2Pad ? PlayerContext.P2 : PlayerContext.P1;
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

        /// <summary>The mouse wheel, for whoever is current: nothing for player 2 (the mouse is player 1's).</summary>
        public static Vector2 MouseScroll()
        {
            if (PlayerContext.Active && PlayerContext.Current == PlayerContext.P2)
            {
                return Vector2.zero;
            }
            Mouse mouse = Mouse.current;
            return mouse != null ? mouse.scroll.ReadValue() : Vector2.zero;
        }

        /// <summary>The gamepad that rumbles: player 2's in split-screen (player 1 has none), else the game's choice.</summary>
        public static Gamepad RumblePad()
        {
            return session != null ? Player2Pad : Gamepad.current;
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
