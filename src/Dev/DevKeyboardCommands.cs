using System;
using System.Collections.Generic;
using System.Linq;
using System.Runtime.InteropServices;
using UnityEngine;
using UnityEngine.InputSystem;

namespace UltrakillSplitscreen
{
    /// <summary>
    /// Test-bridge commands for a keyboard and mouse for each player: made-up devices whose raw messages take the same
    /// path as real ones, and checks of what Unity itself makes of such messages.
    /// </summary>
    internal static class DevKeyboardCommands
    {
        /// <summary>
        /// Two players' desks: a keyboard that sends some keys as a second keyboard, a plain keyboard, a mouse, and a
        /// mouse with macro buttons (a keyboard of its own).
        /// </summary>
        private static readonly Dictionary<string, (int handle, bool mouse, string container)> Desk = new Dictionary<string, (int, bool, string)>
        {
            { "kb1", (0x10001, false, "thing-a") },
            { "kb1extra", (0x10002, false, "thing-a") },
            { "mouse1", (0x10003, true, "thing-b") },
            { "kb2", (0x10004, false, "thing-c") },
            { "mouse2", (0x10005, true, "thing-d") },
            { "mouse2keys", (0x10006, false, "thing-d") },
        };

        private static readonly List<KeyValuePair<float, RawInput.Packet>> Later = new List<KeyValuePair<float, RawInput.Packet>>();
        private static readonly Vector2[] Moved = new Vector2[3];
        private static readonly Vector2[] Scrolled = new Vector2[3];
        private static bool watching;

        public static void Register()
        {
            DevBridge.Register("rawdevices", args =>
            {
                // rawdevices test [name...]: only these made-up devices are plugged in (all of them without names).
                // rawdevices real: back to the PC's own.
                IEnumerable<string> names = args[0] == "real" ? Enumerable.Empty<string>() : args.Length > 1 ? args.Skip(1) : Desk.Keys;
                SplitKeyboards.SetTestDevices(names.Select(n => (new IntPtr(Desk[n].handle), Desk[n].mouse, "test-" + n, Desk[n].container)));
                return SplitKeyboards.Describe();
            });
            DevBridge.Register("rawstatus", args => new { state = SplitKeyboards.Describe(), prompts = KeyboardSetupHud.Describe() });
            DevBridge.Register("rawforget", args =>
            {
                SplitKeyboards.Forget();
                return SplitKeyboards.Describe();
            });
            DevBridge.Register("rawkey", args =>
            {
                // rawkey <device> <Key> [ms]: holds a key of a made-up keyboard (default 100 ms).
                (int code, int flags) = CodeOf((Key)Enum.Parse(typeof(Key), args[1], true));
                IntPtr device = new IntPtr(Desk[args[0]].handle);
                RawInput.Inject(RawInput.KeyboardPacket(device, (ushort)code, (ushort)flags, 0));
                After(args.Length > 2 ? float.Parse(args[2]) : 100f, RawInput.KeyboardPacket(device, (ushort)code, (ushort)(flags | 1), 0));
                return "holding";
            });
            DevBridge.Register("rawmouse", args =>
            {
                // rawmouse <device> <dx> <dy>: moves a made-up mouse (y down, as Windows counts).
                RawInput.Inject(RawInput.MousePacket(new IntPtr(Desk[args[0]].handle), int.Parse(args[1]), int.Parse(args[2]), 0, 0));
                return "moved";
            });
            DevBridge.Register("rawclick", args =>
            {
                // rawclick <device> left|right [ms]
                ushort down = (ushort)(args[1] == "right" ? 4 : 1);
                IntPtr device = new IntPtr(Desk[args[0]].handle);
                RawInput.Inject(RawInput.MousePacket(device, 0, 0, down, 0));
                After(args.Length > 2 ? float.Parse(args[2]) : 100f, RawInput.MousePacket(device, 0, 0, (ushort)(down << 1), 0));
                return "clicked";
            });
            DevBridge.Register("rawscroll", args =>
            {
                // rawscroll <device> <notches>
                RawInput.Inject(RawInput.MousePacket(new IntPtr(Desk[args[0]].handle), 0, 0, 0x0400, (short)(120 * int.Parse(args[1]))));
                return "scrolled";
            });
            DevBridge.Register("rawtotals", args =>
            {
                // rawtotals: how far Unity's own mouse and each player's moved and scrolled since the last call.
                if (!watching)
                {
                    watching = true;
                    InputSystem.onAfterUpdate += Watch;
                }
                object totals = new { unity = Text(0), player1 = Text(1), player2 = Text(2) };
                Array.Clear(Moved, 0, Moved.Length);
                Array.Clear(Scrolled, 0, Scrolled.Length);
                return totals;
            });
            DevBridge.Register("rebindkey", args =>
            {
                // rebindkey <player> <action>: waits for that player's next key, as clicking a row of the controls page
                // does (four keys in a row for Move).
                int slot = int.Parse(args[0]) - 1;
                InputManager manager = SplitInput.ManagerFor(slot);
                InputAction action = manager.InputSource.Actions.asset.FindAction(string.Join(" ", args.Skip(1)), true);
                InputControlScheme scheme = manager.InputSource.Actions.KeyboardMouseScheme;
                List<InputBinding> bindings = action.bindings.ToList();
                int index = bindings.FindIndex(b => b.groups != null && b.groups.Contains(scheme.bindingGroup));
                while (bindings[index].isPartOfComposite)
                {
                    // Four keys as one direction: the row is the whole set.
                    index--;
                }
                int previous = PlayerContext.Enter(slot);
                try
                {
                    if (action.bindings[index].isComposite)
                    {
                        manager.RebindComposite(action, index, part => { }, () => { }, () => { }, scheme);
                    }
                    else
                    {
                        manager.Rebind(action, index, () => { }, () => { }, scheme);
                    }
                }
                finally
                {
                    PlayerContext.Exit(previous);
                }
                return new { waiting = manager.IsRebinding };
            });
            DevBridge.Register("controlsclick", args =>
            {
                // controlsclick <row>: clicks the first key of a row of the open controls page (e.g. JUMP), as a player would.
                string row = string.Join(" ", args);
                ControlsOptionsKey found = Resources.FindObjectsOfTypeAll<ControlsOptionsKey>().FirstOrDefault(k => k.gameObject.activeInHierarchy && k.actionText.text == row)
                    ?? throw new ArgumentException("no such row on an open controls page: " + row);
                UnityEngine.UI.Button button = found.GetComponentsInChildren<UnityEngine.UI.Button>(false).First(b => b != found.restoreDefaultsButton);
                button.onClick.Invoke();
                return new { waiting = MonoSingleton<InputManager>.Instance.IsRebinding, text = button.GetComponentInChildren<TMPro.TMP_Text>()?.text };
            });
            DevBridge.Register("rawkeynames", args => Enumerable.Range(1, 0x7F).SelectMany(code => new[] { (code, flags: 0), (code, flags: 2), (code, flags: 4) })
                .Select(k => new { k.code, k.flags, key = ScanCodes.KeyOf(k.code, k.flags).ToString() }).Where(k => k.key != "None").ToArray());
            DevBridge.Register("unitykey", args =>
            {
                // unitykey <scan code> <flags> down|up: hands Unity a key message; unitykeys lists what its keyboard has down.
                ushort flags = (ushort)(int.Parse(args[1]) | (args[2] == "up" ? 1 : 0));
                ushort code = ushort.Parse(args[0]);
                RawInput.Forward(new List<RawInput.Packet> { RawInput.KeyboardPacket(new IntPtr(0x10001), code, flags, (ushort)VirtualKey(code, flags)) }, 1);
                return "sent";
            });
            DevBridge.Register("unitykeys", args => InputSystem.devices.OfType<Keyboard>().First(k => k.native).allKeys.Where(k => k != null && k.isPressed).Select(k => k.keyCode.ToString()).ToArray());
            DevBridge.Register("rawreal", args =>
            {
                // rawreal start|nudge|stop: listens to Windows itself even in the background, and asks it for a mouse
                // movement of zero (which moves nothing), to see that messages really arrive.
                if (args[0] == "start")
                {
                    RawInput.Stop();
                    RawInput.Start(whileInBackground: true);
                }
                else if (args[0] == "nudge")
                {
                    Input[] inputs = { new Input { Type = 0, Flags = 0x0001 } };
                    return SendInput(1, inputs, Marshal.SizeOf(typeof(Input)));
                }
                else
                {
                    RawInput.Stop();
                    if (SplitKeyboards.On)
                    {
                        RawInput.Start();
                    }
                }
                return RawInput.Describe();
            });
        }

        /// <summary>Every frame: releases what was held long enough.</summary>
        public static void Tick()
        {
            for (int i = 0; i < Later.Count; i++)
            {
                if (Time.unscaledTime >= Later[i].Key)
                {
                    RawInput.Inject(Later[i].Value);
                    Later.RemoveAt(i--);
                }
            }
        }

        private static void After(float ms, RawInput.Packet packet)
        {
            Later.Add(new KeyValuePair<float, RawInput.Packet>(Time.unscaledTime + (ms / 1000f), packet));
        }

        private static (int code, int flags) CodeOf(Key key)
        {
            foreach (int flags in new[] { 0, ScanCodes.Extended0, ScanCodes.Extended1 })
            {
                for (int code = 1; code < 0x80; code++)
                {
                    if (ScanCodes.KeyOf(code, flags) == key)
                    {
                        return (code, flags);
                    }
                }
            }
            throw new ArgumentException("no scan code for " + key);
        }

        private static uint VirtualKey(int code, int flags)
        {
            int prefix = (flags & 2) != 0 ? 0xE000 : (flags & 4) != 0 ? 0xE100 : 0;
            return MapVirtualKey((uint)(prefix | code), 3);
        }

        private static void Watch()
        {
            Mouse[] mice = { InputSystem.devices.OfType<Mouse>().FirstOrDefault(m => m.native), SplitKeyboards.MouseOf(0), SplitKeyboards.MouseOf(1) };
            for (int i = 0; i < mice.Length; i++)
            {
                if (mice[i] != null)
                {
                    Moved[i] += mice[i].delta.ReadValue();
                    Scrolled[i] += mice[i].scroll.ReadValue();
                }
            }
        }

        private static object Text(int index)
        {
            return new { x = Moved[index].x, y = Moved[index].y, scroll = Scrolled[index].y };
        }

        /// <summary>The mouse form of Windows' INPUT structure (64-bit).</summary>
        [StructLayout(LayoutKind.Sequential)]
        private struct Input
        {
            public uint Type;
            private readonly uint padding;
            public int X;
            public int Y;
            public uint Data;
            public uint Flags;
            public uint Time;
            public IntPtr Extra;
        }

        [DllImport("user32.dll", SetLastError = true)]
        private static extern uint SendInput(uint count, Input[] inputs, int size);

        [DllImport("user32.dll", EntryPoint = "MapVirtualKeyW")]
        private static extern uint MapVirtualKey(uint code, uint type);
    }
}
