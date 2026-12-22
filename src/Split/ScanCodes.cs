using UnityEngine.InputSystem;

namespace UltrakillSplitscreen
{
    /// <summary>
    /// Which key a keyboard's scan code is. Both name the key's place on the keyboard, not the letter printed on it,
    /// so binds work the same on every layout, as with Unity's own keyboard.
    /// </summary>
    internal static class ScanCodes
    {
        /// <summary>A key sent with the E0 or E1 prefix (raw input's key flags).</summary>
        public const int Extended0 = 2;

        public const int Extended1 = 4;

        private static readonly Key[] Plain = MakePlain();
        private static readonly Key[] Extended = MakeExtended();

        /// <summary>The key, or Key.None for codes that aren't one (the fake shifts sent around the arrow keys).</summary>
        public static Key KeyOf(int scanCode, int flags)
        {
            if ((flags & Extended1) != 0)
            {
                // Pause sends E1 1D, then a plain 45 that raw input leaves out.
                return scanCode == 0x1D ? Key.Pause : Key.None;
            }
            Key[] table = (flags & Extended0) != 0 ? Extended : Plain;
            return scanCode > 0 && scanCode < table.Length ? table[scanCode] : Key.None;
        }

        private static Key[] MakePlain()
        {
            Key[] keys = new Key[0x80];
            Row(keys, 0x01, Key.Escape, Key.Digit1, Key.Digit2, Key.Digit3, Key.Digit4, Key.Digit5, Key.Digit6, Key.Digit7,
                Key.Digit8, Key.Digit9, Key.Digit0, Key.Minus, Key.Equals, Key.Backspace, Key.Tab);
            Row(keys, 0x10, Key.Q, Key.W, Key.E, Key.R, Key.T, Key.Y, Key.U, Key.I, Key.O, Key.P, Key.LeftBracket,
                Key.RightBracket, Key.Enter, Key.LeftCtrl);
            Row(keys, 0x1E, Key.A, Key.S, Key.D, Key.F, Key.G, Key.H, Key.J, Key.K, Key.L, Key.Semicolon, Key.Quote,
                Key.Backquote, Key.LeftShift, Key.Backslash);
            Row(keys, 0x2C, Key.Z, Key.X, Key.C, Key.V, Key.B, Key.N, Key.M, Key.Comma, Key.Period, Key.Slash,
                Key.RightShift, Key.NumpadMultiply, Key.LeftAlt, Key.Space, Key.CapsLock);
            Row(keys, 0x3B, Key.F1, Key.F2, Key.F3, Key.F4, Key.F5, Key.F6, Key.F7, Key.F8, Key.F9, Key.F10, Key.NumLock,
                Key.ScrollLock);
            Row(keys, 0x47, Key.Numpad7, Key.Numpad8, Key.Numpad9, Key.NumpadMinus, Key.Numpad4, Key.Numpad5, Key.Numpad6,
                Key.NumpadPlus, Key.Numpad1, Key.Numpad2, Key.Numpad3, Key.Numpad0, Key.NumpadPeriod);
            // The extra key next to the left shift on European keyboards.
            keys[0x56] = Key.OEM1;
            keys[0x57] = Key.F11;
            keys[0x58] = Key.F12;
            keys[0x59] = Key.NumpadEquals;
            // The extra key by the right shift on Brazilian keyboards.
            keys[0x73] = Key.OEM2;
            return keys;
        }

        private static Key[] MakeExtended()
        {
            Key[] keys = new Key[0x80];
            keys[0x1C] = Key.NumpadEnter;
            keys[0x1D] = Key.RightCtrl;
            keys[0x35] = Key.NumpadDivide;
            keys[0x37] = Key.PrintScreen;
            keys[0x38] = Key.RightAlt;
            // Num Lock comes as extended from some keyboards' raw input.
            keys[0x45] = Key.NumLock;
            // Ctrl+Pause.
            keys[0x46] = Key.Pause;
            keys[0x47] = Key.Home;
            keys[0x48] = Key.UpArrow;
            keys[0x49] = Key.PageUp;
            keys[0x4B] = Key.LeftArrow;
            keys[0x4D] = Key.RightArrow;
            keys[0x4F] = Key.End;
            keys[0x50] = Key.DownArrow;
            keys[0x51] = Key.PageDown;
            keys[0x52] = Key.Insert;
            keys[0x53] = Key.Delete;
            keys[0x5B] = Key.LeftMeta;
            keys[0x5C] = Key.RightMeta;
            keys[0x5D] = Key.ContextMenu;
            return keys;
        }

        private static void Row(Key[] keys, int first, params Key[] row)
        {
            row.CopyTo(keys, first);
        }
    }
}
