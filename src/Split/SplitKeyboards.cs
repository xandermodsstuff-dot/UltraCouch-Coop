using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using Newtonsoft.Json;
using Newtonsoft.Json.Linq;
using UnityEngine;
using UnityEngine.InputSystem;
using UnityEngine.InputSystem.LowLevel;

namespace UltrakillSplitscreen
{
    /// <summary>
    /// A keyboard and mouse for each player (the "both players" choice of the keyboard option).
    /// <list type="bullet">
    /// <item><see cref="RawInput"/> says which physical device each press came from. Each player gets a keyboard and
    /// a mouse of their own inside Unity's input system, fed only by the devices that are theirs; their controls hear
    /// nothing else (<see cref="SplitInput"/>).</item>
    /// <item>Which devices are whose: each player in turn presses a key and clicks (<see cref="KeyboardSetupHud"/>
    /// asks for it). Remembered in BepInEx\config\UltrakillSplitscreen\devices.json, so it's asked once, and again
    /// when one of them isn't plugged in.</item>
    /// <item>Everything is also handed on to Unity's own keyboard and mouse, which the menus use: Windows has one
    /// mouse pointer, so either mouse moves it there.</item>
    /// </list>
    /// </summary>
    internal static class SplitKeyboards
    {
        /// <summary>Raw input without a device: Windows itself (a laptop's touchpad on some PCs).</summary>
        private const string WindowsPath = "(windows)";

        /// <summary>One player's devices, and the keyboard and mouse their controls listen to.</summary>
        private sealed class Seat
        {
            public string KeyboardPath = "";
            public string KeyboardContainer = "";
            public string MousePath = "";
            public string MouseContainer = "";
            public Keyboard Keys;
            public Mouse Pointer;
            public readonly HashSet<Key> Held = new HashSet<Key>();
            public ushort Buttons;
            public Vector2 Moved;
        }

        private sealed class Source
        {
            public bool Mouse;
            public string Path;
            public string Container;
            public int Slot = Owners.None;

            // For mice that report where they are instead of how far they moved (remote desktops, tablets).
            public Vector2? LastAbsolute;
        }

        private static readonly Seat[] Seats = { new Seat(), new Seat() };
        private static readonly Dictionary<IntPtr, Source> Sources = new Dictionary<IntPtr, Source>();
        private static readonly Dictionary<string, string> Containers = new Dictionary<string, string>();
        private static readonly HashSet<string> Present = new HashSet<string>();
        private static readonly List<RawInput.Packet> Packets = new List<RawInput.Packet>();
        private static readonly List<RawInput.Packet> ForUnity = new List<RawInput.Packet>();
        private static readonly Dictionary<IntPtr, Source> TestSources = new Dictionary<IntPtr, Source>();
        private static bool loaded;
        private static float nextCheck;
        private static float quietUntil;

        /// <summary>True while each player has a keyboard and mouse.</summary>
        public static bool On { get; private set; }

        /// <summary>The player being asked for a keyboard or mouse, or -1 when both players have theirs.</summary>
        public static int Turn
        {
            get
            {
                if (!On)
                {
                    return Owners.None;
                }
                return Missing(PlayerContext.P1) ? PlayerContext.P1 : Missing(PlayerContext.P2) ? PlayerContext.P2 : Owners.None;
            }
        }

        private static string FilePath => Path.Combine(PlayerStore.Folder, "devices.json");

        /// <summary>Starts reading devices separately. False if this PC won't let the mod (nothing changed then).</summary>
        public static bool Begin()
        {
            if (On)
            {
                return true;
            }
            if (!RawInput.Start())
            {
                return false;
            }
            Load();
            Keyboard unityKeys = NativeKeyboard();
            Mouse unityPointer = NativeMouse();
            for (int slot = 0; slot < Seats.Length; slot++)
            {
                Seats[slot].Held.Clear();
                Seats[slot].Buttons = 0;
                Seats[slot].Moved = Vector2.zero;
                Seats[slot].Keys = InputSystem.AddDevice<Keyboard>($"SplitscreenKeyboard{slot + 1}");
                Seats[slot].Pointer = InputSystem.AddDevice<Mouse>($"SplitscreenMouse{slot + 1}");
            }
            // The game asks for "the" keyboard and mouse in a few places: still the PC's.
            unityKeys?.MakeCurrent();
            unityPointer?.MakeCurrent();
            On = true;
            Refresh();
            InputSystem.onBeforeUpdate += Pump;
            Application.focusChanged += FocusChanged;
            Plugin.Log.LogInfo($"Controls: a keyboard and mouse for each player ({Sources.Values.Count(s => !s.Mouse)} keyboards and {Sources.Values.Count(s => s.Mouse)} mice connected, "
                + (Turn < 0 ? "both players' devices known" : $"asking player {Turn + 1} for theirs") + ")");
            return true;
        }

        public static void End()
        {
            if (!On)
            {
                return;
            }
            On = false;
            InputSystem.onBeforeUpdate -= Pump;
            Application.focusChanged -= FocusChanged;
            RawInput.Stop();
            foreach (Seat seat in Seats)
            {
                if (seat.Keys != null && seat.Keys.added)
                {
                    InputSystem.RemoveDevice(seat.Keys);
                }
                if (seat.Pointer != null && seat.Pointer.added)
                {
                    InputSystem.RemoveDevice(seat.Pointer);
                }
                seat.Keys = null;
                seat.Pointer = null;
                seat.Held.Clear();
                seat.Buttons = 0;
            }
            // Removing the last used keyboard leaves the game with none until the next key press.
            NativeKeyboard()?.MakeCurrent();
            NativeMouse()?.MakeCurrent();
            Sources.Clear();
        }

        /// <summary>The keyboard and mouse a player's controls listen to.</summary>
        public static InputDevice[] DevicesOf(int slot)
        {
            Seat seat = Seats[slot];
            return On && seat.Keys != null ? new InputDevice[] { seat.Keys, seat.Pointer } : new InputDevice[0];
        }

        /// <summary>The player whose own keyboard or mouse this is, or -1.</summary>
        public static int OwnerOf(InputDevice device)
        {
            for (int slot = 0; slot < Seats.Length; slot++)
            {
                if (device != null && (ReferenceEquals(device, Seats[slot].Keys) || ReferenceEquals(device, Seats[slot].Pointer)))
                {
                    return slot;
                }
            }
            return Owners.None;
        }

        public static Keyboard KeyboardOf(int slot)
        {
            return Seats[slot].Keys;
        }

        public static Mouse MouseOf(int slot)
        {
            return Seats[slot].Pointer;
        }

        /// <summary>True while a player has no (connected) keyboard, or mouse.</summary>
        public static bool NeedsKeyboard(int slot)
        {
            return !Present.Contains(Seats[slot].KeyboardPath);
        }

        public static bool NeedsMouse(int slot)
        {
            return !Present.Contains(Seats[slot].MousePath);
        }

        /// <summary>
        /// Escape on any keyboard, while a player has none: closes a pause menu whose owner was just asked again.
        /// </summary>
        public static bool AnyEscapePressed()
        {
            Keyboard keyboard = On && Turn >= 0 ? NativeKeyboard() : null;
            return keyboard != null && keyboard.escapeKey.wasPressedThisFrame;
        }

        private static bool Missing(int slot)
        {
            return NeedsKeyboard(slot) || NeedsMouse(slot);
        }

        /// <summary>Forgets whose device is whose: both players are asked again.</summary>
        public static void Forget()
        {
            Load();
            foreach (Seat seat in Seats)
            {
                seat.KeyboardPath = seat.KeyboardContainer = seat.MousePath = seat.MouseContainer = "";
                ReleaseAll(seat);
            }
            Save();
            Resolve();
            Plugin.Log.LogInfo("Controls: keyboards and mice will be asked for again");
        }

        private static Keyboard NativeKeyboard()
        {
            return InputSystem.devices.OfType<Keyboard>().FirstOrDefault(d => d.native);
        }

        private static Mouse NativeMouse()
        {
            return InputSystem.devices.OfType<Mouse>().FirstOrDefault(d => d.native);
        }

        private static void FocusChanged(bool focused)
        {
            // Keys let go while another window is in front are never reported.
            if (!focused && !ModConfig.DevBridge.Value)
            {
                foreach (Seat seat in Seats)
                {
                    ReleaseAll(seat);
                }
            }
        }

        /// <summary>
        /// Just before Unity reads its input for the frame: what the devices sent goes to their players' keyboards and
        /// mice (events queued here count for this same frame), and to Unity's own.
        /// </summary>
        private static void Pump()
        {
            if (!On)
            {
                return;
            }
            try
            {
                if (RawInput.TakeDevicesChanged())
                {
                    Refresh();
                }
                if (Time.unscaledTime >= nextCheck)
                {
                    nextCheck = Time.unscaledTime + 1f;
                    if (RawInput.KeepRegistered())
                    {
                        Plugin.Log.LogInfo("Controls: took keyboard and mouse input back from another part of the game");
                    }
                }
                Packets.Clear();
                RawInput.Drain(Packets);
                bool quiet = Rebinding();
                ForUnity.Clear();
                foreach (RawInput.Packet packet in Packets)
                {
                    RawInput.Reading reading = RawInput.Read(packet);
                    if (!quiet || !IsPress(reading))
                    {
                        ForUnity.Add(packet);
                    }
                    Take(reading);
                }
                foreach (Seat seat in Seats)
                {
                    SendMotion(seat);
                }
                RawInput.Forward(ForUnity, ForUnity.Count);
            }
            catch (Exception e)
            {
                Plugin.Log.LogError($"Controls: reading the keyboards and mice failed: {e}");
            }
        }

        /// <summary>
        /// While a player picks a new key for something, their press isn't handed to the menus as well: Enter or a
        /// click would press the menu's button again right after.
        /// </summary>
        private static bool Rebinding()
        {
            for (int slot = 0; slot < Seats.Length; slot++)
            {
                InputManager manager = SplitInput.ManagerFor(slot);
                if (manager != null && manager.IsRebinding)
                {
                    quietUntil = Time.unscaledTime + 0.15f;
                }
            }
            return Time.unscaledTime < quietUntil;
        }

        private static bool IsPress(RawInput.Reading reading)
        {
            // Mouse button downs: left, right, middle and the two side buttons.
            const int Downs = 0x0001 | 0x0004 | 0x0010 | 0x0040 | 0x0100;
            return reading.IsMouse ? (reading.ButtonFlags & Downs) != 0 : (reading.KeyFlags & 1) == 0 && reading.VirtualKey != 0xFF;
        }

        private static void Take(RawInput.Reading reading)
        {
            Source source = Find(reading);
            if (source == null)
            {
                return;
            }
            // Not in the pause menu: a click there is meant for the menu.
            int turn = SplitMenu.Owner < 0 ? Turn : Owners.None;
            if (turn >= 0 && source.Slot != 1 - turn && IsPress(reading) && Claim(source, turn))
            {
                // The press that says "this one's mine" does nothing else.
                return;
            }
            if (source.Slot < 0)
            {
                return;
            }
            if (reading.IsMouse)
            {
                TakeMouse(Seats[source.Slot], source, reading);
            }
            else
            {
                TakeKey(Seats[source.Slot], reading);
            }
        }

        private static void TakeKey(Seat seat, RawInput.Reading reading)
        {
            int code = reading.ScanCode;
            int flags = reading.KeyFlags;
            // 255 marks the fake keys Windows makes up around some real ones, and a keyboard with too many keys down.
            if (reading.VirtualKey == 0xFF || code == 0xFF)
            {
                return;
            }
            if (code == 0)
            {
                uint found = RawInput.ScanCodeOf(reading.VirtualKey);
                code = (int)(found & 0xFF);
                flags |= (found & 0xFF00) == 0xE000 ? ScanCodes.Extended0 : 0;
            }
            Key key = ScanCodes.KeyOf(code, flags);
            if (key == Key.None)
            {
                return;
            }
            bool changed = (reading.KeyFlags & 1) == 0 ? seat.Held.Add(key) : seat.Held.Remove(key);
            if (changed)
            {
                InputSystem.QueueStateEvent(seat.Keys, new KeyboardState(seat.Held.ToArray()));
            }
        }

        private static void TakeMouse(Seat seat, Source source, RawInput.Reading reading)
        {
            Vector2 at = new Vector2(reading.X, -reading.Y);
            if ((reading.MouseFlags & 1) != 0)
            {
                // Absolute: 0..65535 across the screen.
                at = new Vector2(reading.X / 65535f * Screen.width, -reading.Y / 65535f * Screen.height);
                seat.Moved += source.LastAbsolute.HasValue ? at - source.LastAbsolute.Value : Vector2.zero;
                source.LastAbsolute = at;
            }
            else
            {
                seat.Moved += at;
            }
            if (reading.ButtonFlags == 0)
            {
                return;
            }
            // Movement up to the click counts before it.
            SendMotion(seat);
            ushort before = seat.Buttons;
            Button(seat, reading.ButtonFlags, 0x0001, MouseButton.Left);
            Button(seat, reading.ButtonFlags, 0x0004, MouseButton.Right);
            Button(seat, reading.ButtonFlags, 0x0010, MouseButton.Middle);
            Button(seat, reading.ButtonFlags, 0x0040, MouseButton.Back);
            Button(seat, reading.ButtonFlags, 0x0100, MouseButton.Forward);
            Vector2 scroll = new Vector2((reading.ButtonFlags & 0x0800) != 0 ? reading.Wheel : 0f, (reading.ButtonFlags & 0x0400) != 0 ? reading.Wheel : 0f);
            if (seat.Buttons != before || scroll != Vector2.zero)
            {
                Send(seat, Vector2.zero, scroll);
            }
        }

        /// <summary>A button's down flag, and its up flag (the next bit).</summary>
        private static void Button(Seat seat, int flags, int down, MouseButton button)
        {
            if ((flags & down) != 0)
            {
                seat.Buttons |= (ushort)(1 << (int)button);
            }
            if ((flags & (down << 1)) != 0)
            {
                seat.Buttons &= (ushort)~(1 << (int)button);
            }
        }

        private static void SendMotion(Seat seat)
        {
            if (seat.Moved != Vector2.zero)
            {
                Send(seat, seat.Moved, Vector2.zero);
                seat.Moved = Vector2.zero;
            }
        }

        private static void Send(Seat seat, Vector2 delta, Vector2 scroll)
        {
            if (seat.Pointer == null)
            {
                return;
            }
            Mouse real = NativeMouse();
            InputSystem.QueueStateEvent(seat.Pointer, new MouseState
            {
                position = real != null ? real.position.ReadValue() : Vector2.zero,
                delta = delta,
                scroll = scroll,
                buttons = seat.Buttons,
            });
        }

        private static void ReleaseAll(Seat seat)
        {
            seat.Moved = Vector2.zero;
            seat.Held.Clear();
            seat.Buttons = 0;
            if (On && seat.Keys != null && seat.Keys.added)
            {
                InputSystem.QueueStateEvent(seat.Keys, default(KeyboardState));
                Send(seat, Vector2.zero, Vector2.zero);
            }
        }

        private static Source Find(RawInput.Reading reading)
        {
            // While a test drives made-up devices, the PC's real ones play nobody.
            if (TestSources.Count > 0)
            {
                return TestSources.TryGetValue(reading.Device, out Source made) ? made : null;
            }
            if (Sources.TryGetValue(reading.Device, out Source source))
            {
                return source;
            }
            // Plugged in a moment ago, or input Windows made without a device.
            source = new Source { Mouse = reading.IsMouse, Path = reading.Device == IntPtr.Zero ? WindowsPath : RawInput.PathOf(reading.Device) };
            source.Container = ContainerOf(source.Path);
            source.Slot = SlotFor(source);
            Present.Add(source.Path);
            if (reading.Device != IntPtr.Zero)
            {
                Sources[reading.Device] = source;
            }
            return source;
        }

        /// <summary>Lists the connected devices again and works out whose each one is.</summary>
        private static void Refresh()
        {
            Sources.Clear();
            Present.Clear();
            Present.Add(WindowsPath);
            foreach ((IntPtr handle, bool mouse, string path) in RawInput.Connected())
            {
                if (path.Length > 0)
                {
                    Sources[handle] = new Source { Mouse = mouse, Path = path, Container = ContainerOf(path) };
                    Present.Add(path);
                }
            }
            foreach (Source made in TestSources.Values)
            {
                Present.Add(made.Path);
            }
            for (int slot = 0; slot < Seats.Length; slot++)
            {
                if (Missing(slot))
                {
                    ReleaseAll(Seats[slot]);
                }
            }
            Resolve();
        }

        private static void Resolve()
        {
            foreach (Source source in Sources.Values.Concat(TestSources.Values))
            {
                source.Slot = SlotFor(source);
            }
        }

        /// <summary>
        /// Whose a device is: the one they picked; or another part of the same physical keyboard or mouse (many
        /// keyboards send some keys as a second keyboard); or a keyboard inside a player's mouse (its macro buttons).
        /// </summary>
        private static int SlotFor(Source source)
        {
            for (int slot = 0; slot < Seats.Length; slot++)
            {
                if (source.Path == (source.Mouse ? Seats[slot].MousePath : Seats[slot].KeyboardPath))
                {
                    return slot;
                }
            }
            int same = OnlySlot(s => SameThing(source.Container, source.Mouse ? s.MouseContainer : s.KeyboardContainer));
            if (same < 0 && !source.Mouse)
            {
                same = OnlySlot(s => SameThing(source.Container, s.MouseContainer));
            }
            return same;
        }

        private static bool SameThing(string container, string other)
        {
            return !string.IsNullOrEmpty(container) && container == other;
        }

        /// <summary>The one player this is true for; -1 for neither or both.</summary>
        private static int OnlySlot(Func<Seat, bool> test)
        {
            bool first = test(Seats[0]);
            bool second = test(Seats[1]);
            return first == second ? Owners.None : first ? 0 : 1;
        }

        private static string ContainerOf(string path)
        {
            if (!Containers.TryGetValue(path, out string container))
            {
                container = path == WindowsPath ? "" : RawInput.ContainerOf(path);
                Containers[path] = container;
            }
            return container;
        }

        /// <summary>A player who was asked pressed something on a device: it's theirs now, if they still need one.</summary>
        private static bool Claim(Source source, int slot)
        {
            Seat seat = Seats[slot];
            Seat other = Seats[1 - slot];
            if (source.Mouse)
            {
                if (!NeedsMouse(slot) || source.Path == other.MousePath)
                {
                    return false;
                }
                seat.MousePath = source.Path;
                seat.MouseContainer = source.Container;
            }
            else
            {
                if (!NeedsKeyboard(slot) || source.Path == other.KeyboardPath)
                {
                    return false;
                }
                seat.KeyboardPath = source.Path;
                seat.KeyboardContainer = source.Container;
            }
            Plugin.Log.LogInfo($"Controls: player {slot + 1} has a {(source.Mouse ? "mouse" : "keyboard")}");
            ReleaseAll(seat);
            Resolve();
            Save();
            return true;
        }

        private static void Load()
        {
            if (loaded)
            {
                return;
            }
            loaded = true;
            if (!File.Exists(FilePath))
            {
                return;
            }
            try
            {
                JObject file = JObject.Parse(File.ReadAllText(FilePath));
                for (int slot = 0; slot < Seats.Length; slot++)
                {
                    JToken saved = file[$"player{slot + 1}"];
                    Seats[slot].KeyboardPath = (string)saved?["keyboard"] ?? "";
                    Seats[slot].KeyboardContainer = (string)saved?["keyboardContainer"] ?? "";
                    Seats[slot].MousePath = (string)saved?["mouse"] ?? "";
                    Seats[slot].MouseContainer = (string)saved?["mouseContainer"] ?? "";
                }
            }
            catch (Exception e)
            {
                Plugin.Log.LogWarning($"Controls: couldn't read {FilePath}, asking for the keyboards and mice again: {e.Message}");
            }
        }

        private static void Save()
        {
            // A test's made-up devices never replace the players' real ones.
            if (TestSources.Count > 0)
            {
                return;
            }
            try
            {
                Directory.CreateDirectory(PlayerStore.Folder);
                JObject file = new JObject();
                for (int slot = 0; slot < Seats.Length; slot++)
                {
                    file[$"player{slot + 1}"] = new JObject
                    {
                        ["keyboard"] = Seats[slot].KeyboardPath,
                        ["keyboardContainer"] = Seats[slot].KeyboardContainer,
                        ["mouse"] = Seats[slot].MousePath,
                        ["mouseContainer"] = Seats[slot].MouseContainer,
                    };
                }
                File.WriteAllText(FilePath, file.ToString(Formatting.Indented));
            }
            catch (Exception e)
            {
                Plugin.Log.LogWarning($"Controls: couldn't save {FilePath}: {e.Message}");
            }
        }

        /// <summary>
        /// Test bridge: made-up keyboards and mice (name, whether it's a mouse, the physical thing it's part of). While
        /// there are any, real devices are left out and nothing is saved. An empty list goes back to the real ones.
        /// </summary>
        public static void SetTestDevices(IEnumerable<(IntPtr handle, bool mouse, string name, string container)> devices)
        {
            TestSources.Clear();
            foreach ((IntPtr handle, bool mouse, string name, string container) in devices)
            {
                TestSources[handle] = new Source { Mouse = mouse, Path = name, Container = container };
            }
            if (TestSources.Count == 0)
            {
                foreach (Seat seat in Seats)
                {
                    seat.KeyboardPath = seat.KeyboardContainer = seat.MousePath = seat.MouseContainer = "";
                }
                loaded = false;
                Load();
            }
            if (On)
            {
                Refresh();
            }
        }

        /// <summary>For the test bridge: who has what.</summary>
        public static object Describe()
        {
            return new
            {
                on = On,
                turn = Turn + 1,
                keyboards = Sources.Values.Count(s => !s.Mouse),
                mice = Sources.Values.Count(s => s.Mouse),
                physical = Sources.Values.Select(s => (s.Mouse ? "mouse " : "keyboard ") + s.Container).Distinct().Count(),
                raw = RawInput.Describe(),
                seats = Seats.Select((s, slot) => new
                {
                    player = slot + 1,
                    needsKeyboard = NeedsKeyboard(slot),
                    needsMouse = NeedsMouse(slot),
                    keys = s.Held.Select(k => k.ToString()).ToArray(),
                    buttons = s.Buttons,
                }).ToArray(),
            };
        }
    }
}
