using System;
using System.Collections.Generic;
using System.Runtime.InteropServices;
using System.Text;
using System.Threading;

namespace UltrakillSplitscreen
{
    /// <summary>
    /// Windows' raw keyboard and mouse input, which says which device each press came from (Unity merges all
    /// keyboards into one and all mice into one). Windows sends raw input to one window per game, normally Unity's:
    /// while this runs it goes to a hidden window of the mod's instead, and <see cref="SplitKeyboards"/> hands
    /// everything on to Unity, so menus and the rest of the game work as before. <see cref="Stop"/> gives Unity its
    /// raw input back. Windows only sends it while the game is the window in front.
    /// </summary>
    internal static unsafe class RawInput
    {
        /// <summary>Sizes of the 64-bit RAWINPUT structure: its header, and the whole for a mouse.</summary>
        public const int HeaderSize = 24;

        public const int PacketSize = 48;

        public const uint TypeMouse = 0;
        public const uint TypeKeyboard = 1;

        /// <summary>One raw input message as Windows sent it (a RAWINPUT structure).</summary>
        public struct Packet
        {
            public fixed byte Data[PacketSize];
            public int Size;
        }

        /// <summary>The fields of a packet the mod uses.</summary>
        public struct Reading
        {
            public IntPtr Device;
            public bool IsMouse;

            // Keyboard.
            public ushort ScanCode;
            public ushort KeyFlags;
            public ushort VirtualKey;

            // Mouse.
            public ushort MouseFlags;
            public ushort ButtonFlags;
            public short Wheel;
            public int X;
            public int Y;
        }

        private const uint WmInput = 0x00FF;
        private const uint WmInputDeviceChange = 0x00FE;
        private const uint WmQuit = 0x0012;
        private const uint RidInput = 0x10000003;
        private const uint RidiDeviceName = 0x20000007;
        private const uint FlagRemove = 0x00000001;
        private const uint FlagInputSink = 0x00000100;
        private const uint FlagDeviceNotify = 0x00002000;
        private const ushort PageGeneric = 1;
        private const ushort UsageMouse = 2;
        private const ushort UsageKeyboard = 6;
        private static readonly IntPtr MessageOnly = new IntPtr(-3);

        private static readonly object Gate = new object();
        private static readonly List<Packet> Queue = new List<Packet>();
        private static Thread thread;
        private static uint threadId;
        private static IntPtr window;
        private static List<RawInputDevice> unitys;
        private static volatile bool devicesChanged;
        private static bool inputSink;

        public static bool Running => thread != null && window != IntPtr.Zero;

        /// <summary>Messages received since the start (test bridge).</summary>
        public static int Received { get; private set; }

        /// <summary>Takes over raw input. False if Windows refused; Unity then keeps it.</summary>
        public static bool Start(bool whileInBackground = false)
        {
            if (Running)
            {
                return true;
            }
            if (IntPtr.Size != 8)
            {
                Plugin.Log.LogError("Two keyboards need the 64-bit game");
                return false;
            }
            inputSink = whileInBackground;
            unitys = Registered();
            Received = 0;
            string error = null;
            using (ManualResetEventSlim ready = new ManualResetEventSlim())
            {
                Thread worker = new Thread(() => Run(ready, ref error)) { IsBackground = true, Name = "Splitscreen raw input" };
                thread = worker;
                worker.Start();
                ready.Wait(3000);
            }
            if (window == IntPtr.Zero)
            {
                Plugin.Log.LogError($"Couldn't read keyboards and mice separately: {error ?? "no answer from Windows"}");
                thread = null;
                return false;
            }
            return true;
        }

        /// <summary>Gives raw input back to Unity.</summary>
        public static void Stop()
        {
            Thread worker = thread;
            if (worker == null)
            {
                return;
            }
            List<RawInputDevice> back = new List<RawInputDevice>();
            foreach (ushort usage in new[] { UsageMouse, UsageKeyboard })
            {
                int index = unitys != null ? unitys.FindIndex(d => d.UsagePage == PageGeneric && d.Usage == usage) : -1;
                back.Add(index >= 0 ? unitys[index] : new RawInputDevice { UsagePage = PageGeneric, Usage = usage, Flags = FlagRemove });
            }
            if (!Register(back.ToArray()))
            {
                Plugin.Log.LogWarning($"Couldn't give keyboard and mouse input back to the game (error {Marshal.GetLastWin32Error()})");
            }
            PostThreadMessage(threadId, WmQuit, IntPtr.Zero, IntPtr.Zero);
            worker.Join(1000);
            thread = null;
            window = IntPtr.Zero;
            lock (Gate)
            {
                Queue.Clear();
            }
        }

        /// <summary>
        /// Takes raw input again if something else in the game registered for it since (Windows keeps only the last).
        /// True if it had been lost.
        /// </summary>
        public static bool KeepRegistered()
        {
            if (!Running)
            {
                return false;
            }
            bool lost = false;
            foreach (ushort usage in new[] { UsageMouse, UsageKeyboard })
            {
                int index = Registered().FindIndex(d => d.UsagePage == PageGeneric && d.Usage == usage);
                lost |= index < 0 || Registered()[index].Target != window;
            }
            if (lost)
            {
                Register(Mine());
            }
            return lost;
        }

        /// <summary>Moves everything received since the last call into <paramref name="into"/>.</summary>
        public static void Drain(List<Packet> into)
        {
            lock (Gate)
            {
                into.AddRange(Queue);
                Queue.Clear();
            }
        }

        /// <summary>Adds a message as if Windows had sent it (test bridge).</summary>
        public static void Inject(Packet packet)
        {
            lock (Gate)
            {
                Queue.Add(packet);
            }
        }

        /// <summary>True once after a keyboard or mouse was plugged in or out.</summary>
        public static bool TakeDevicesChanged()
        {
            bool changed = devicesChanged;
            devicesChanged = false;
            return changed;
        }

        public static Reading Read(Packet packet)
        {
            byte* data = packet.Data;
            Reading reading = new Reading { IsMouse = *(uint*)data == TypeMouse, Device = *(IntPtr*)(data + 8) };
            byte* body = data + HeaderSize;
            if (reading.IsMouse)
            {
                reading.MouseFlags = *(ushort*)body;
                reading.ButtonFlags = *(ushort*)(body + 4);
                reading.Wheel = *(short*)(body + 6);
                reading.X = *(int*)(body + 12);
                reading.Y = *(int*)(body + 16);
            }
            else
            {
                reading.ScanCode = *(ushort*)body;
                reading.KeyFlags = *(ushort*)(body + 2);
                reading.VirtualKey = *(ushort*)(body + 6);
            }
            return reading;
        }

        /// <summary>A keyboard message (test bridge).</summary>
        public static Packet KeyboardPacket(IntPtr device, ushort scanCode, ushort flags, ushort virtualKey)
        {
            Packet packet = default(Packet);
            packet.Size = HeaderSize + 16;
            byte* data = packet.Data;
            *(uint*)data = TypeKeyboard;
            *(uint*)(data + 4) = (uint)packet.Size;
            *(IntPtr*)(data + 8) = device;
            byte* body = data + HeaderSize;
            *(ushort*)body = scanCode;
            *(ushort*)(body + 2) = flags;
            *(ushort*)(body + 6) = virtualKey;
            // WM_KEYDOWN / WM_KEYUP
            *(uint*)(body + 8) = (flags & 1) != 0 ? 0x0101u : 0x0100u;
            return packet;
        }

        /// <summary>A mouse message (test bridge).</summary>
        public static Packet MousePacket(IntPtr device, int x, int y, ushort buttonFlags, short wheel)
        {
            Packet packet = default(Packet);
            packet.Size = PacketSize;
            byte* data = packet.Data;
            *(uint*)data = TypeMouse;
            *(uint*)(data + 4) = (uint)packet.Size;
            *(IntPtr*)(data + 8) = device;
            byte* body = data + HeaderSize;
            *(ushort*)(body + 4) = buttonFlags;
            *(short*)(body + 6) = wheel;
            *(int*)(body + 12) = x;
            *(int*)(body + 16) = y;
            return packet;
        }

        /// <summary>Hands messages on to Unity, as if they had gone to its own window.</summary>
        public static void Forward(List<Packet> packets, int count)
        {
            if (count == 0)
            {
                return;
            }
            byte[] buffer = new byte[count * PacketSize];
            uint[] headers = new uint[count];
            uint[] bodies = new uint[count];
            fixed (byte* to = buffer)
            {
                for (int i = 0; i < count; i++)
                {
                    Packet packet = packets[i];
                    for (int b = 0; b < packet.Size; b++)
                    {
                        to[(i * PacketSize) + b] = packet.Data[b];
                    }
                    headers[i] = (uint)(i * PacketSize);
                    bodies[i] = (uint)((i * PacketSize) + HeaderSize);
                }
                fixed (uint* headerIndices = headers)
                fixed (uint* bodyIndices = bodies)
                {
                    UnityEngine.Windows.Input.ForwardRawInput(headerIndices, bodyIndices, (uint)count, to, (uint)buffer.Length);
                }
            }
        }

        /// <summary>Every keyboard and mouse connected right now: its handle, whether it's a mouse, and its path.</summary>
        public static List<(IntPtr handle, bool mouse, string path)> Connected()
        {
            List<(IntPtr, bool, string)> found = new List<(IntPtr, bool, string)>();
            uint count = 0;
            uint size = (uint)Marshal.SizeOf(typeof(RawInputDeviceListEntry));
            GetRawInputDeviceList(null, ref count, size);
            if (count == 0)
            {
                return found;
            }
            // A few spare, in case one is plugged in between the two calls.
            RawInputDeviceListEntry[] list = new RawInputDeviceListEntry[count + 8];
            count = (uint)list.Length;
            uint got = GetRawInputDeviceList(list, ref count, size);
            if (got == uint.MaxValue)
            {
                return found;
            }
            for (int i = 0; i < got; i++)
            {
                if (list[i].Type == TypeMouse || list[i].Type == TypeKeyboard)
                {
                    found.Add((list[i].Device, list[i].Type == TypeMouse, PathOf(list[i].Device)));
                }
            }
            return found;
        }

        /// <summary>A device's path: the same every time it's plugged into the same port.</summary>
        public static string PathOf(IntPtr device)
        {
            uint length = 0;
            GetRawInputDeviceInfo(device, RidiDeviceName, null, ref length);
            if (length == 0 || length > 4096)
            {
                return "";
            }
            StringBuilder name = new StringBuilder((int)length + 1);
            return GetRawInputDeviceInfo(device, RidiDeviceName, name, ref length) == uint.MaxValue ? "" : name.ToString();
        }

        /// <summary>
        /// The physical thing a device is part of. A gaming keyboard shows up as several keyboards (and a mouse with
        /// macro buttons as a keyboard too); Windows gives all the parts of one thing the same container id. "" if unknown.
        /// </summary>
        public static string ContainerOf(string path)
        {
            // \\?\HID#VID_046D&PID_C33F&MI_00#7&1a2b&0&0000#{guid} -> HID\VID_046D&PID_C33F&MI_00\7&1a2b&0&0000
            if (string.IsNullOrEmpty(path) || path.Length < 5)
            {
                return "";
            }
            string id = path.Substring(4);
            int end = id.LastIndexOf('#');
            if (end > 0)
            {
                id = id.Substring(0, end);
            }
            id = id.Replace('#', '\\');
            if (CM_Locate_DevNode(out uint node, id, 0) != 0)
            {
                return "";
            }
            PropertyKey key = new PropertyKey { Id = new Guid("8c7ed206-3f8a-4827-b3ab-ae9e1faefc6c"), Pid = 2 };
            Guid container = Guid.Empty;
            uint size = 16;
            return CM_Get_DevNode_Property(node, ref key, out uint _, out container, ref size, 0) == 0 ? container.ToString() : "";
        }

        /// <summary>The scan code of a key a keyboard only reported by its virtual key.</summary>
        public static uint ScanCodeOf(ushort virtualKey)
        {
            return MapVirtualKey(virtualKey, 4);
        }

        /// <summary>For the test bridge: who raw keyboard and mouse input goes to right now.</summary>
        public static object Describe()
        {
            List<object> targets = new List<object>();
            foreach (RawInputDevice device in Registered())
            {
                targets.Add(new
                {
                    usage = device.UsagePage == PageGeneric && device.Usage == UsageMouse ? "mouse" : device.UsagePage == PageGeneric && device.Usage == UsageKeyboard ? "keyboard" : $"{device.UsagePage}/{device.Usage}",
                    mods = window != IntPtr.Zero && device.Target == window,
                    flags = device.Flags,
                });
            }
            return new { running = Running, received = Received, targets };
        }

        private static RawInputDevice[] Mine()
        {
            uint flags = FlagDeviceNotify | (inputSink ? FlagInputSink : 0);
            return new[]
            {
                new RawInputDevice { UsagePage = PageGeneric, Usage = UsageMouse, Flags = flags, Target = window },
                new RawInputDevice { UsagePage = PageGeneric, Usage = UsageKeyboard, Flags = flags, Target = window },
            };
        }

        private static bool Register(RawInputDevice[] devices)
        {
            return RegisterRawInputDevices(devices, (uint)devices.Length, (uint)Marshal.SizeOf(typeof(RawInputDevice)));
        }

        private static List<RawInputDevice> Registered()
        {
            uint size = (uint)Marshal.SizeOf(typeof(RawInputDevice));
            uint count = 0;
            GetRegisteredRawInputDevices(null, ref count, size);
            if (count == 0)
            {
                return new List<RawInputDevice>();
            }
            RawInputDevice[] list = new RawInputDevice[count];
            uint got = GetRegisteredRawInputDevices(list, ref count, size);
            return got == uint.MaxValue ? new List<RawInputDevice>() : new List<RawInputDevice>(list);
        }

        /// <summary>
        /// The hidden window's thread. Raw input arrives here however long a game frame takes; the game takes it once
        /// a frame (<see cref="Drain"/>). Nothing here may touch Unity.
        /// </summary>
        private static void Run(ManualResetEventSlim ready, ref string error)
        {
            threadId = GetCurrentThreadId();
            IntPtr made = CreateWindowEx(0, "STATIC", "Splitscreen raw input", 0, 0, 0, 0, 0, MessageOnly, IntPtr.Zero, IntPtr.Zero, IntPtr.Zero);
            if (made == IntPtr.Zero)
            {
                error = $"no window (error {Marshal.GetLastWin32Error()})";
                ready.Set();
                return;
            }
            window = made;
            if (!Register(Mine()))
            {
                error = $"not registered (error {Marshal.GetLastWin32Error()})";
                window = IntPtr.Zero;
                DestroyWindow(made);
                ready.Set();
                return;
            }
            ready.Set();
            Packet packet = default(Packet);
            while (GetMessage(out Message message, IntPtr.Zero, 0, 0) > 0)
            {
                if (message.Id == WmInput)
                {
                    uint size = PacketSize;
                    uint got = GetRawInputData(message.LParam, RidInput, packet.Data, ref size, HeaderSize);
                    if (got != uint.MaxValue && got > HeaderSize)
                    {
                        packet.Size = (int)got;
                        lock (Gate)
                        {
                            // A game stopped for a long while (loading) keeps the latest, not a backlog of minutes.
                            if (Queue.Count > 20000)
                            {
                                Queue.RemoveRange(0, 10000);
                            }
                            Queue.Add(packet);
                            Received++;
                        }
                    }
                }
                else if (message.Id == WmInputDeviceChange)
                {
                    devicesChanged = true;
                }
                DispatchMessage(ref message);
            }
            DestroyWindow(made);
        }

        [StructLayout(LayoutKind.Sequential)]
        private struct RawInputDevice
        {
            public ushort UsagePage;
            public ushort Usage;
            public uint Flags;
            public IntPtr Target;
        }

        [StructLayout(LayoutKind.Sequential)]
        private struct RawInputDeviceListEntry
        {
            public IntPtr Device;
            public uint Type;
        }

        [StructLayout(LayoutKind.Sequential)]
        private struct Message
        {
            public IntPtr Window;
            public uint Id;
            public IntPtr WParam;
            public IntPtr LParam;
            public uint Time;
            public int X;
            public int Y;
            public uint Private;
        }

        [StructLayout(LayoutKind.Sequential)]
        private struct PropertyKey
        {
            public Guid Id;
            public uint Pid;
        }

        [DllImport("user32.dll", SetLastError = true)]
        [return: MarshalAs(UnmanagedType.Bool)]
        private static extern bool RegisterRawInputDevices([In] RawInputDevice[] devices, uint count, uint size);

        [DllImport("user32.dll", SetLastError = true)]
        private static extern uint GetRegisteredRawInputDevices([Out] RawInputDevice[] devices, ref uint count, uint size);

        [DllImport("user32.dll", SetLastError = true)]
        private static extern uint GetRawInputDeviceList([Out] RawInputDeviceListEntry[] list, ref uint count, uint size);

        [DllImport("user32.dll", SetLastError = true, CharSet = CharSet.Unicode, EntryPoint = "GetRawInputDeviceInfoW")]
        private static extern uint GetRawInputDeviceInfo(IntPtr device, uint command, StringBuilder data, ref uint size);

        [DllImport("user32.dll", SetLastError = true)]
        private static extern uint GetRawInputData(IntPtr input, uint command, byte* data, ref uint size, uint headerSize);

        [DllImport("user32.dll", SetLastError = true, CharSet = CharSet.Unicode, EntryPoint = "CreateWindowExW")]
        private static extern IntPtr CreateWindowEx(uint exStyle, string className, string title, uint style, int x, int y, int width, int height, IntPtr parent, IntPtr menu, IntPtr instance, IntPtr param);

        [DllImport("user32.dll")]
        private static extern bool DestroyWindow(IntPtr window);

        [DllImport("user32.dll", EntryPoint = "GetMessageW")]
        private static extern int GetMessage(out Message message, IntPtr window, uint min, uint max);

        [DllImport("user32.dll", EntryPoint = "DispatchMessageW")]
        private static extern IntPtr DispatchMessage(ref Message message);

        [DllImport("user32.dll", EntryPoint = "PostThreadMessageW")]
        private static extern bool PostThreadMessage(uint thread, uint message, IntPtr wParam, IntPtr lParam);

        [DllImport("user32.dll", EntryPoint = "MapVirtualKeyW")]
        private static extern uint MapVirtualKey(uint code, uint type);

        [DllImport("kernel32.dll")]
        private static extern uint GetCurrentThreadId();

        [DllImport("cfgmgr32.dll", CharSet = CharSet.Unicode, EntryPoint = "CM_Locate_DevNodeW")]
        private static extern uint CM_Locate_DevNode(out uint node, string id, uint flags);

        [DllImport("cfgmgr32.dll", EntryPoint = "CM_Get_DevNode_PropertyW")]
        private static extern uint CM_Get_DevNode_Property(uint node, ref PropertyKey key, out uint type, out Guid value, ref uint size, uint flags);
    }
}
