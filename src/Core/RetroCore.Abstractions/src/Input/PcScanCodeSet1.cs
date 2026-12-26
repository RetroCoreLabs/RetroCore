//
// SPDX-License-Identifier: MIT
// Copyright (c) 1985-2026 Ronny Hansen
// RetroCore Labs — https://github.com/RetroCoreLabs
// RetroCore -- Emulating yesterday's technology with today's code
//

namespace RetroCore.Abstractions.Input
{
    /// <summary>
    /// IBM PC keyboard scan-code set 1 host-key / character mapping, shared by every
    /// x86-family machine (IBM PC/XT via the serial keyboard, IBM PC/AT via the 8042).
    /// Both machines emit the SAME set-1 make codes, so the tables live here once instead
    /// of being copied per machine. A make code OR'd with 0x80 is the break code.
    /// </summary>
    /// <remarks>
    /// The functions are pure (no state) and US-layout. Shifted characters report
    /// <c>needsShift = true</c> so the caller can wrap the make/break in a Shift make/break
    /// (the AT/8042 and the XT serial keyboard both need the physical Shift chord for
    /// uppercase / shifted symbols). Non-US characters that only exist as a Code Page 437
    /// glyph (Nordic <c>æ ø å</c>, accented letters) are resolved by <see cref="TryMapToCp437"/>
    /// for the caller to enter via the BIOS ALT+numpad method.
    /// </remarks>
    public static class PcScanCodeSet1
    {
        /// <summary>
        /// Map a host key to its IBM PC scan-code-set-1 make code.
        /// </summary>
        /// <param name="key">The host key.</param>
        /// <param name="scanCode">Receives the set-1 make code when the method returns true.</param>
        /// <returns><c>true</c> when the key has a set-1 make code; <c>false</c> otherwise.</returns>
        public static bool TryMapHostKey(HostKey key, out byte scanCode)
            => TryMapHostKey(key, out scanCode, out _);

        /// <summary>
        /// Map a host key to its IBM PC scan-code-set-1 make code, reporting whether the key
        /// is part of the E0-prefixed EXTENDED group.
        /// </summary>
        /// <remarks>
        /// On the 101/102-key AT keyboard the "gray" navigation cluster (the dedicated
        /// arrows and Insert/Delete/Home/End/PageUp/PageDown that sit apart from the numeric
        /// keypad), plus the right-hand Ctrl / Alt, the keypad <c>/</c> and keypad Enter, are
        /// sent as a two-byte sequence: the prefix byte <c>0xE0</c> followed by the base make
        /// code (the break is <c>0xE0</c> then <c>make | 0x80</c>). Their base code is shared
        /// with a numeric-keypad key (gray Home 0x47 == keypad-7 0x47, gray Left 0x4B ==
        /// keypad-4 0x4B, …); the <c>0xE0</c> prefix is the ONLY thing that tells the BIOS
        /// "this is the gray key, not the keypad key". Emitting the bare code (no prefix) makes
        /// the BIOS read the arrows/nav keys as keypad presses instead — which is exactly why
        /// they misbehave without this.
        /// </remarks>
        /// <param name="key">The host key.</param>
        /// <param name="scanCode">Receives the set-1 base make code when the method returns true.</param>
        /// <param name="extended">Receives <c>true</c> when the key needs the <c>0xE0</c> prefix.</param>
        /// <returns><c>true</c> when the key has a set-1 make code; <c>false</c> otherwise.</returns>
        public static bool TryMapHostKey(HostKey key, out byte scanCode, out bool extended)
        {
            extended = false;
            switch (key)
            {
                // ── E0-prefixed EXTENDED keys ───────────────────────────────────────
                // Right-hand Ctrl / Alt are E0-prefixed variants of the left ones.
                case HostKey.RightCtrl: extended = true; scanCode = 0x1D; return true;
                case HostKey.RightAlt: extended = true; scanCode = 0x38; return true;   // AltGr on non-US keyboards
                // Gray navigation cluster — E0 + the keypad base code. Without the E0
                // prefix these read as the numeric-keypad keys (see remarks).
                case HostKey.Home: extended = true; scanCode = 0x47; return true;
                case HostKey.Up: extended = true; scanCode = 0x48; return true;
                case HostKey.PageUp: extended = true; scanCode = 0x49; return true;
                case HostKey.Left: extended = true; scanCode = 0x4B; return true;
                case HostKey.Right: extended = true; scanCode = 0x4D; return true;
                case HostKey.End: extended = true; scanCode = 0x4F; return true;
                case HostKey.Down: extended = true; scanCode = 0x50; return true;
                case HostKey.PageDown: extended = true; scanCode = 0x51; return true;
                case HostKey.Insert: extended = true; scanCode = 0x52; return true;
                case HostKey.Delete: extended = true; scanCode = 0x53; return true;
                // Keypad Enter and keypad '/' are the E0-prefixed twins of Return (0x1C)
                // and the main-row '/' (0x35).
                case HostKey.NumPadEnter: extended = true; scanCode = 0x1C; return true;
                case HostKey.Divide: extended = true; scanCode = 0x35; return true;
                // Windows / Application (Menu) keys — E0 5B / 5C / 5D.
                case HostKey.LWin: extended = true; scanCode = 0x5B; return true;
                case HostKey.RWin: extended = true; scanCode = 0x5C; return true;
                case HostKey.Apps: extended = true; scanCode = 0x5D; return true;

                // ── Numeric keypad (NON-extended — bare codes, no E0) ───────────────
                // With NumLock ON the BIOS reads these as digits; with NumLock OFF as the
                // secondary navigation function printed on the keycap.
                case HostKey.NumPad7: scanCode = 0x47; return true;
                case HostKey.NumPad8: scanCode = 0x48; return true;
                case HostKey.NumPad9: scanCode = 0x49; return true;
                case HostKey.Subtract: scanCode = 0x4A; return true;   // keypad '-'
                case HostKey.NumPad4: scanCode = 0x4B; return true;
                case HostKey.NumPad5: scanCode = 0x4C; return true;
                case HostKey.NumPad6: scanCode = 0x4D; return true;
                case HostKey.Add: scanCode = 0x4E; return true;        // keypad '+'
                case HostKey.NumPad1: scanCode = 0x4F; return true;
                case HostKey.NumPad2: scanCode = 0x50; return true;
                case HostKey.NumPad3: scanCode = 0x51; return true;
                case HostKey.NumPad0: scanCode = 0x52; return true;
                case HostKey.Decimal: scanCode = 0x53; return true;    // keypad '.'
                case HostKey.Multiply: scanCode = 0x37; return true;   // keypad '*'
            }

            switch (key)
            {
                case HostKey.Escape: scanCode = 0x01; return true;
                case HostKey.D1: scanCode = 0x02; return true;
                case HostKey.D2: scanCode = 0x03; return true;
                case HostKey.D3: scanCode = 0x04; return true;
                case HostKey.D4: scanCode = 0x05; return true;
                case HostKey.D5: scanCode = 0x06; return true;
                case HostKey.D6: scanCode = 0x07; return true;
                case HostKey.D7: scanCode = 0x08; return true;
                case HostKey.D8: scanCode = 0x09; return true;
                case HostKey.D9: scanCode = 0x0A; return true;
                case HostKey.D0: scanCode = 0x0B; return true;
                case HostKey.OemMinus: scanCode = 0x0C; return true;
                case HostKey.OemPlus: scanCode = 0x0D; return true;
                case HostKey.Back: scanCode = 0x0E; return true;
                case HostKey.Tab: scanCode = 0x0F; return true;
                case HostKey.Q: scanCode = 0x10; return true;
                case HostKey.W: scanCode = 0x11; return true;
                case HostKey.E: scanCode = 0x12; return true;
                case HostKey.R: scanCode = 0x13; return true;
                case HostKey.T: scanCode = 0x14; return true;
                case HostKey.Y: scanCode = 0x15; return true;
                case HostKey.U: scanCode = 0x16; return true;
                case HostKey.I: scanCode = 0x17; return true;
                case HostKey.O: scanCode = 0x18; return true;
                case HostKey.P: scanCode = 0x19; return true;
                case HostKey.Oem4: scanCode = 0x1A; return true;
                case HostKey.Oem6: scanCode = 0x1B; return true;
                case HostKey.Return: scanCode = 0x1C; return true;
                case HostKey.LeftCtrl: scanCode = 0x1D; return true;
                case HostKey.A: scanCode = 0x1E; return true;
                case HostKey.S: scanCode = 0x1F; return true;
                case HostKey.D: scanCode = 0x20; return true;
                case HostKey.F: scanCode = 0x21; return true;
                case HostKey.G: scanCode = 0x22; return true;
                case HostKey.H: scanCode = 0x23; return true;
                case HostKey.J: scanCode = 0x24; return true;
                case HostKey.K: scanCode = 0x25; return true;
                case HostKey.L: scanCode = 0x26; return true;
                case HostKey.Oem1: scanCode = 0x27; return true;
                case HostKey.Oem7: scanCode = 0x28; return true;
                case HostKey.Oem3: scanCode = 0x29; return true;
                case HostKey.LeftShift: scanCode = 0x2A; return true;
                case HostKey.Oem5: scanCode = 0x2B; return true;
                case HostKey.Z: scanCode = 0x2C; return true;
                case HostKey.X: scanCode = 0x2D; return true;
                case HostKey.C: scanCode = 0x2E; return true;
                case HostKey.V: scanCode = 0x2F; return true;
                case HostKey.B: scanCode = 0x30; return true;
                case HostKey.N: scanCode = 0x31; return true;
                case HostKey.M: scanCode = 0x32; return true;
                case HostKey.OemComma: scanCode = 0x33; return true;
                case HostKey.OemPeriod: scanCode = 0x34; return true;
                case HostKey.Oem2: scanCode = 0x35; return true;
                case HostKey.RightShift: scanCode = 0x36; return true;
                case HostKey.LeftAlt: scanCode = 0x38; return true;
                case HostKey.Space: scanCode = 0x39; return true;
                case HostKey.CapsLock: scanCode = 0x3A; return true;
                case HostKey.F1: scanCode = 0x3B; return true;
                case HostKey.F2: scanCode = 0x3C; return true;
                case HostKey.F3: scanCode = 0x3D; return true;
                case HostKey.F4: scanCode = 0x3E; return true;
                case HostKey.F5: scanCode = 0x3F; return true;
                case HostKey.F6: scanCode = 0x40; return true;
                case HostKey.F7: scanCode = 0x41; return true;
                case HostKey.F8: scanCode = 0x42; return true;
                case HostKey.F9: scanCode = 0x43; return true;
                case HostKey.F10: scanCode = 0x44; return true;
                // F11 / F12 exist only on the 101/102-key Enhanced keyboard (not the 84-key AT):
                // set-1 make codes 0x57 / 0x58. The Bochs rombios waits for F12 (scan 0x58 ->
                // BIOS key 0x86) to open its boot menu; without these rows F12 was dropped here.
                case HostKey.F11: scanCode = 0x57; return true;
                case HostKey.F12: scanCode = 0x58; return true;
                // NOTE: the gray navigation cluster (Home/End/arrows/Ins/Del/PgUp/PgDn),
                // the right-hand Ctrl/Alt, keypad Enter, keypad '/', and the numeric keypad
                // are all handled in the FIRST switch above (they need the E0-prefix / NumLock
                // distinction), so they are intentionally absent here.
                default: scanCode = 0; return false;
            }
        }

        /// <summary>
        /// Map a printable US-layout character to its set-1 make code plus whether the
        /// character requires the Shift chord. Covers letters, digits, whitespace and the
        /// full US shifted/unshifted symbol set.
        /// </summary>
        /// <param name="c">The character.</param>
        /// <param name="scanCode">Receives the set-1 make code when the method returns true.</param>
        /// <param name="needsShift">Receives <c>true</c> when the character requires Shift on a US layout.</param>
        /// <returns><c>true</c> when the character has a set-1 scan code; <c>false</c> otherwise.</returns>
        public static bool TryMapChar(char c, out byte scanCode, out bool needsShift)
        {
            needsShift = false;

            // Lowercase letters → unshifted; uppercase → same key WITH Shift.
            if (c >= 'a' && c <= 'z') return TryMapHostKey((HostKey)(HostKey.A + (c - 'a')), out scanCode);
            if (c >= 'A' && c <= 'Z')
            {
                needsShift = true;
                return TryMapHostKey((HostKey)(HostKey.A + (c - 'A')), out scanCode);
            }

            switch (c)
            {
                // Control / whitespace.
                case ' ': scanCode = 0x39; return true;
                case '\r': scanCode = 0x1C; return true;
                case '\n': scanCode = 0x1C; return true;
                case '\b': scanCode = 0x0E; return true;
                case '\t': scanCode = 0x0F; return true;
                // Escape (1Bh) is the Esc key, as HostKey.Escape. Without it a typed Escape
                // had no key and the PC never saw it (NetWare 3.12's install, 2026-11-22).
                case '\x1B': scanCode = 0x01; return true;

                // Digit row — unshifted.
                case '1': scanCode = 0x02; return true;
                case '2': scanCode = 0x03; return true;
                case '3': scanCode = 0x04; return true;
                case '4': scanCode = 0x05; return true;
                case '5': scanCode = 0x06; return true;
                case '6': scanCode = 0x07; return true;
                case '7': scanCode = 0x08; return true;
                case '8': scanCode = 0x09; return true;
                case '9': scanCode = 0x0A; return true;
                case '0': scanCode = 0x0B; return true;

                // Digit row — shifted symbols (same scan codes, Shift held).
                case '!': needsShift = true; scanCode = 0x02; return true;
                case '@': needsShift = true; scanCode = 0x03; return true;
                case '#': needsShift = true; scanCode = 0x04; return true;
                case '$': needsShift = true; scanCode = 0x05; return true;
                case '%': needsShift = true; scanCode = 0x06; return true;
                case '^': needsShift = true; scanCode = 0x07; return true;
                case '&': needsShift = true; scanCode = 0x08; return true;
                case '*': needsShift = true; scanCode = 0x09; return true;
                case '(': needsShift = true; scanCode = 0x0A; return true;
                case ')': needsShift = true; scanCode = 0x0B; return true;

                // Punctuation keys — unshifted (left column) / shifted (right column).
                case '-': scanCode = 0x0C; return true;
                case '_': needsShift = true; scanCode = 0x0C; return true;
                case '=': scanCode = 0x0D; return true;
                case '+': needsShift = true; scanCode = 0x0D; return true;
                case '[': scanCode = 0x1A; return true;
                case '{': needsShift = true; scanCode = 0x1A; return true;
                case ']': scanCode = 0x1B; return true;
                case '}': needsShift = true; scanCode = 0x1B; return true;
                case ';': scanCode = 0x27; return true;
                case ':': needsShift = true; scanCode = 0x27; return true;
                case '\'': scanCode = 0x28; return true;
                case '"': needsShift = true; scanCode = 0x28; return true;
                case '`': scanCode = 0x29; return true;
                case '~': needsShift = true; scanCode = 0x29; return true;
                case '\\': scanCode = 0x2B; return true;
                case '|': needsShift = true; scanCode = 0x2B; return true;
                case ',': scanCode = 0x33; return true;
                case '<': needsShift = true; scanCode = 0x33; return true;
                case '.': scanCode = 0x34; return true;
                case '>': needsShift = true; scanCode = 0x34; return true;
                case '/': scanCode = 0x35; return true;
                case '?': needsShift = true; scanCode = 0x35; return true;

                default: scanCode = 0; return false;
            }
        }

        /// <summary>
        /// Map a Unicode character to its Code Page 437 byte for the characters a Nordic
        /// typist needs (and a few common accented letters). CP437 is PC-DOS's default code
        /// page, so the byte renders to the correct glyph via the MDA/CGA/VGA font. The
        /// caller enters it via the BIOS ALT+numpad method (works with the stock US BIOS
        /// keyboard table, no KEYB driver required).
        /// </summary>
        /// <param name="c">The character.</param>
        /// <param name="cp437">Receives the CP437 byte when the method returns true.</param>
        /// <returns><c>true</c> when the character has a CP437 representation; <c>false</c> otherwise.</returns>
        public static bool TryMapToCp437(char c, out byte cp437)
        {
            switch (c)
            {
                case 'Ç': cp437 = 0x80; return true;
                case 'ü': cp437 = 0x81; return true;
                case 'é': cp437 = 0x82; return true;
                case 'å': cp437 = 0x86; return true;
                case 'ä': cp437 = 0x84; return true;
                case 'à': cp437 = 0x85; return true;
                case 'ç': cp437 = 0x87; return true;
                case 'ë': cp437 = 0x89; return true;
                case 'è': cp437 = 0x8A; return true;
                case 'ï': cp437 = 0x8B; return true;
                case 'Å': cp437 = 0x8F; return true;
                case 'É': cp437 = 0x90; return true;
                case 'æ': cp437 = 0x91; return true;
                case 'Æ': cp437 = 0x92; return true;
                case 'ô': cp437 = 0x93; return true;
                case 'ö': cp437 = 0x94; return true;
                case 'ò': cp437 = 0x95; return true;
                case 'ù': cp437 = 0x97; return true;
                case 'ÿ': cp437 = 0x98; return true;
                case 'Ö': cp437 = 0x99; return true;
                case 'Ü': cp437 = 0x9A; return true;
                case 'ø': cp437 = 0x9B; return true;
                case 'Ø': cp437 = 0x9D; return true;
                case 'á': cp437 = 0xA0; return true;
                case 'í': cp437 = 0xA1; return true;
                case 'ó': cp437 = 0xA2; return true;
                case 'ú': cp437 = 0xA3; return true;
                case 'ñ': cp437 = 0xA4; return true;
                case 'Ñ': cp437 = 0xA5; return true;
                default: cp437 = 0; return false;
            }
        }
    }
}
