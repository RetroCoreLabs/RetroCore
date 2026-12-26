//
// SPDX-License-Identifier: MIT
// Copyright (c) 1985-2026 Ronny Hansen
// RetroCore Labs — https://github.com/RetroCoreLabs
// RetroCore -- Emulating yesterday's technology with today's code
//

// Port note (2026-05): lifted from Emulated.HW/Sun/Keyboard/SunKeyboardMapper.cs.
// Legacy class consumed SDL2 SDL_Scancode directly; the NuGet ecosystem uses the
// UI-neutral HostKey enum from RetroCore.Abstractions.Input. The SDL2
// host (Sdl2KeyTranslation) and any Avalonia host translate the toolkit's native
// scancode to HostKey BEFORE handing the key event to this mapper, keeping Sun
// machines independent of any UI toolkit.
//
// The Sun keyboard scancode table itself is preserved verbatim from the legacy port —
// only the key enum changed.

using RetroCore.Abstractions.Input;

namespace RetroCore.Chips.Sun
{
    /// <summary>
    /// Maps host keyboard <see cref="HostKey"/> values to Sun keyboard scancodes
    /// (Type-2 / 3 / 4 / 5 compatible). Shared by Sun-2, Sun-3, and SPARC
    /// machines — all use the same scancode table.
    /// </summary>
    /// <remarks>
    /// References:
    ///   Sun Type 5 Keyboard Product Notes (800-6802-12), Figure 7
    ///   https://deskthority.net/wiki/Sun_Type_5
    ///   https://github.com/tmk/tmk_keyboard/blob/master/converter/sun_usb/keymap.c
    ///
    /// Special keys:
    ///   F11 = L1 / Stop  (used with A for the L1-A "Stop-A" abort sequence)
    ///   F1..F10 = L2..L10
    ///   Key-up is indicated by setting bit 7 (|= 0x80)
    ///   Scancode 0x7F = keyboard idle (no keys pressed)
    ///
    /// Note: F11 was chosen over F12 because retrocore-cli consumes F12 for the
    /// command-overlay toggle; F11 also fits the F1..F10 -> L2..L10 pattern
    /// (next function key = next L-strip key).
    /// </remarks>
    public static class SunKeyboardMapper
    {
        /// <summary>Sun keyboard idle scancode — sent when no keys are pressed.</summary>
        public const byte SUN_KEY_IDLE = 0x7F;

        /// <summary>
        /// The key hint every Sun machine puts in its metadata ([Machine] KeyHints): PC key F11 is
        /// the Sun L1 (Stop) key, see <see cref="MapHostKeyToSun(HostKey)"/>, so F11 held with A is the
        /// L1-A abort to the PROM monitor. Written here, beside the mapping it describes, so the
        /// text and the mapping change together.
        /// </summary>
        public const string AbortKeyHint = "F11+A = abort (Sun L1-A)";

        /// <summary>Sun L1 key scancode (used for L1-A abort).</summary>
        public const byte SUN_KEY_L1 = 1;

        /// <summary>Sun 'A' key scancode (used for L1-A abort).</summary>
        public const byte SUN_KEY_A = 77;

        /// <summary>Sun Left Shift scancode — used by typewriter mode to wrap shifted glyphs.</summary>
        public const byte SUN_KEY_LEFT_SHIFT = 99;

        /// <summary>Sun Right Shift scancode. 111 is the Line Feed key, not Right Shift.</summary>
        public const byte SUN_KEY_RIGHT_SHIFT = 110;

        /// <summary>Sun Control scancode.</summary>
        public const byte SUN_KEY_CONTROL = 76;

        /// <summary>
        /// Map a host key to the scancode a <b>Sun-2 keyboard</b> sends, as decoded by the Sun-2
        /// boot PROM.
        /// </summary>
        /// <param name="key">Host key value.</param>
        /// <returns>Sun-2 make code, or <c>0</c> for an unmapped key.</returns>
        /// <remarks>
        /// <para>The same as <see cref="MapHostKeyToSun(HostKey)"/> except for the four arrow
        /// keys. The Sun-2 keyboard has no separate arrow block: the arrows are printed on the
        /// right-hand function pad, R8 (up) = 69, R10 (left) = 91, R12 (right) = 93 and
        /// R14 (down) = 113. The shared table sends 20/24/26/27 instead, which the Sun-2 PROM
        /// does not decode as arrows at all.</para>
        /// <para>Source: the translation table inside the three Sun-2 boot PROMs (Multibus
        /// Rev 1.0F offset 0xC548, Multibus Rev R offset 0x7190, VME Rev Q offset 0x6C74). All
        /// three are identical, carry special arrow codes 0xB1..0xB4 at exactly those four
        /// positions, and agree with the shared table for every letter, digit and punctuation
        /// key. The banner of the same PROMs names the keyboard ("Sun-2 keyboard").</para>
        /// </remarks>
        public static byte MapHostKeyToSun2(HostKey key)
        {
            switch (key)
            {
                case HostKey.Up: return 69;     // R8
                case HostKey.Left: return 91;   // R10
                case HostKey.Right: return 93;  // R12
                case HostKey.Down: return 113;  // R14
                default: return MapHostKeyToSun(key);
            }
        }

        /// <summary>
        /// Bit OR'd into a Sun scancode to signal a key-up event.
        /// Callers can either OR <see cref="KEY_UP_BIT"/> themselves into the
        /// scancode returned by the single-argument <c>MapHostKeyToSun</c>, or
        /// pass <c>isKeyDown=false</c> to the two-argument overload.
        /// </summary>
        public const byte KEY_UP_BIT = 0x80;

        /// <summary>
        /// Map a host key to a Sun keyboard scancode (make code, no key-up bit).
        /// </summary>
        /// <param name="key">
        /// UI-neutral host key value translated by the front-end (SDL2 host,
        /// Avalonia host, etc.) from its native scancode.
        /// </param>
        /// <returns>
        /// Sun scancode, or <c>0</c> for an unmapped key. The caller ORs
        /// <see cref="KEY_UP_BIT"/> for key-up events.
        /// </returns>
        public static byte MapHostKeyToSun(HostKey key)
        {
            switch (key)
            {
                // ── Letters ──
                case HostKey.A: return 77;
                case HostKey.B: return 104;
                case HostKey.C: return 102;
                case HostKey.D: return 79;
                case HostKey.E: return 56;
                case HostKey.F: return 80;
                case HostKey.G: return 81;
                case HostKey.H: return 82;
                case HostKey.I: return 61;
                case HostKey.J: return 83;
                case HostKey.K: return 84;
                case HostKey.L: return 85;
                case HostKey.M: return 106;
                case HostKey.N: return 105;
                case HostKey.O: return 62;
                case HostKey.P: return 63;
                case HostKey.Q: return 54;
                case HostKey.R: return 57;
                case HostKey.S: return 78;
                case HostKey.T: return 58;
                case HostKey.U: return 60;
                case HostKey.V: return 103;
                case HostKey.W: return 55;
                case HostKey.X: return 101;
                case HostKey.Y: return 59;
                case HostKey.Z: return 100;

                // ── Numbers ──
                case HostKey.D1: return 30;
                case HostKey.D2: return 31;
                case HostKey.D3: return 32;
                case HostKey.D4: return 33;
                case HostKey.D5: return 34;
                case HostKey.D6: return 35;
                case HostKey.D7: return 36;
                case HostKey.D8: return 37;
                case HostKey.D9: return 38;
                case HostKey.D0: return 39;

                // ── Control keys ──
                case HostKey.Return: return 89;        // Return / Enter (main keyboard)
                case HostKey.Escape: return 29;
                case HostKey.Back: return 43;          // Backspace
                case HostKey.Tab: return 53;
                case HostKey.Space: return 121;

                // ── Punctuation ──
                case HostKey.OemMinus: return 40;
                case HostKey.OemPlus: return 41;       // legacy mapped SDL_EQUALS → 41
                case HostKey.Oem4: return 64;          // '[' on ANSI
                case HostKey.Oem6: return 65;          // ']' on ANSI
                case HostKey.Oem5: return 88;          // '\' on ANSI
                case HostKey.Oem1: return 86;          // ';' on ANSI
                case HostKey.Oem7: return 87;          // single-quote on ANSI
                case HostKey.Oem3: return 42;          // backtick on ANSI
                case HostKey.OemComma: return 107;
                case HostKey.OemPeriod: return 108;
                case HostKey.Oem2: return 109;         // '/' on ANSI

                // ── Modifier keys ──
                case HostKey.LeftCtrl: return 76;
                case HostKey.RightCtrl: return 76;
                case HostKey.LeftShift: return 99;
                // Right Shift is 110. It was 111, which is the LINE FEED key: the boot PROMs'
                // own translation tables say so (Sun-2 Rev Q VME PROM offset 0x6C74 and the
                // Sun-3/60 v3.0.1 PROM offset 0xCD28 both decode 110 as a shift key and 111 as
                // 0x0A), so a host Right Shift typed a line feed instead of shifting.
                case HostKey.RightShift: return SUN_KEY_RIGHT_SHIFT;

                // ── Arrow keys (Sun Type-2/3 R-series keys) ──
                case HostKey.Left: return 24;          // R10 / Left
                case HostKey.Right: return 26;         // R12 / Right
                case HostKey.Up: return 20;            // R8 / Up
                case HostKey.Down: return 27;          // R14 / Down

                // ── Function keys ──
                case HostKey.F1: return 5;             // L2
                case HostKey.F2: return 6;             // L3
                case HostKey.F3: return 8;             // L4
                case HostKey.F4: return 10;            // L5
                case HostKey.F5: return 12;            // L6
                case HostKey.F6: return 14;            // L7
                case HostKey.F7: return 16;            // L8
                case HostKey.F8: return 17;            // L9
                case HostKey.F9: return 18;            // L10
                case HostKey.F11: return 1;            // L1 / Stop  (host F12 is reserved for retrocore-cli overlay toggle)
                case HostKey.Delete: return 66;        // Delete

                // ── Keypad ──
                case HostKey.Subtract: return 40;      // KP '-'
                case HostKey.NumPadEnter: return 89;
                case HostKey.NumPadEquals: return 41;  // KP '='
                case HostKey.NumPadBackspace: return 43;

                // ── Unmapped — return 0 ──
                default: return 0;
            }
        }

        /// <summary>
        /// Map a host key plus key-up state to a Sun scancode in one call.
        /// </summary>
        /// <param name="key">
        /// Host key value.
        /// </param>
        /// <param name="isKeyDown">
        /// <c>true</c> for key-down (make code); <c>false</c> for key-up
        /// (<see cref="KEY_UP_BIT"/> OR'd into the make code).
        /// </param>
        /// <returns>
        /// Sun scancode with the key-up bit set when <paramref name="isKeyDown"/>
        /// is <c>false</c>; <c>0</c> for unmapped keys.
        /// </returns>
        public static byte MapHostKeyToSun(HostKey key, bool isKeyDown)
        {
            byte code = MapHostKeyToSun(key);
            if (code == 0) return 0;
            return isKeyDown ? code : (byte)(code | KEY_UP_BIT);
        }

        /// <summary>
        /// Check if the given host key is the Sun L1 (Stop) key. Combined with
        /// the user pressing 'A' while holding L1 it forms the L1-A abort
        /// sequence that drops a running SunOS / OpenBoot to the PROM monitor.
        /// On PC keyboards we bind L1 to <see cref="HostKey.F11"/>; the host
        /// F12 key is reserved by retrocore-cli for its command-overlay toggle.
        /// </summary>
        /// <param name="key">Host key value to test.</param>
        /// <returns><c>true</c> when <paramref name="key"/> is <see cref="HostKey.F11"/>.</returns>
        public static bool IsAbortKey(HostKey key)
        {
            return key == HostKey.F11;
        }

        /// <summary>
        /// Map a printable character to the Sun scancode that types it on a
        /// US ANSI Sun Type-5 layout, plus the Shift requirement. Used by
        /// "typewriter" / symbolic input mode where the host OS has already
        /// translated the user's keyboard layout (Nordic / German / French /
        /// Dvorak / ...) into a Unicode character — we then look up which
        /// Sun key + Shift produces that character on the real Sun keyboard.
        /// </summary>
        /// <param name="c">
        /// Printable Unicode character the host TextInput pump delivered.
        /// Characters outside the Sun ANSI repertoire return <c>0</c>; the
        /// caller must drop them.
        /// </param>
        /// <param name="needsShift">
        /// Set to <c>true</c> when the character requires holding Shift while
        /// pressing the returned scancode (e.g. <c>'A'</c> = lowercase-A's
        /// scancode + Shift; <c>'@'</c> = '2' scancode + Shift). False for
        /// unshifted glyphs.
        /// </param>
        /// <returns>
        /// Sun scancode (without any KEY_UP_BIT modifier — caller chooses
        /// make/break). <c>0</c> when the character has no Sun-keyboard
        /// equivalent (e.g. Unicode æ / ø / å, em-dashes, fancy quotes).
        /// </returns>
        public static byte MapCharToSun(char c, out bool needsShift)
        {
            needsShift = false;

            // ── Letters (uppercase needs Shift, lowercase doesn't) ──
            if (c >= 'a' && c <= 'z')
            {
                return MapHostKeyToSun((HostKey)((int)HostKey.A + (c - 'a')));
            }
            if (c >= 'A' && c <= 'Z')
            {
                needsShift = true;
                return MapHostKeyToSun((HostKey)((int)HostKey.A + (c - 'A')));
            }

            // ── Digits (number row — unshifted) ──
            if (c >= '0' && c <= '9')
            {
                return MapHostKeyToSun((HostKey)((int)HostKey.D0 + (c - '0')));
            }

            // ── Whitespace + control ──
            switch (c)
            {
                case ' ':  return MapHostKeyToSun(HostKey.Space);
                case '\r': return MapHostKeyToSun(HostKey.Return);
                case '\n': return MapHostKeyToSun(HostKey.Return);
                case '\t': return MapHostKeyToSun(HostKey.Tab);
                case '\b': return MapHostKeyToSun(HostKey.Back);
                case (char)0x1B: return MapHostKeyToSun(HostKey.Escape);
            }

            // ── Punctuation: unshifted glyphs on US ANSI Sun Type-5 ──
            switch (c)
            {
                case '-':  return MapHostKeyToSun(HostKey.OemMinus);
                case '=':  return MapHostKeyToSun(HostKey.OemPlus);
                case '[':  return MapHostKeyToSun(HostKey.Oem4);
                case ']':  return MapHostKeyToSun(HostKey.Oem6);
                case '\\': return MapHostKeyToSun(HostKey.Oem5);
                case ';':  return MapHostKeyToSun(HostKey.Oem1);
                case '\'': return MapHostKeyToSun(HostKey.Oem7);
                case '`':  return MapHostKeyToSun(HostKey.Oem3);
                case ',':  return MapHostKeyToSun(HostKey.OemComma);
                case '.':  return MapHostKeyToSun(HostKey.OemPeriod);
                case '/':  return MapHostKeyToSun(HostKey.Oem2);
            }

            // ── Punctuation: shifted glyphs on US ANSI Sun Type-5 ──
            // (number-row Shift+digit set + the Shift+OemN set)
            needsShift = true;
            switch (c)
            {
                case '!':  return MapHostKeyToSun(HostKey.D1);
                case '@':  return MapHostKeyToSun(HostKey.D2);
                case '#':  return MapHostKeyToSun(HostKey.D3);
                case '$':  return MapHostKeyToSun(HostKey.D4);
                case '%':  return MapHostKeyToSun(HostKey.D5);
                case '^':  return MapHostKeyToSun(HostKey.D6);
                case '&':  return MapHostKeyToSun(HostKey.D7);
                case '*':  return MapHostKeyToSun(HostKey.D8);
                case '(':  return MapHostKeyToSun(HostKey.D9);
                case ')':  return MapHostKeyToSun(HostKey.D0);
                case '_':  return MapHostKeyToSun(HostKey.OemMinus);
                case '+':  return MapHostKeyToSun(HostKey.OemPlus);
                case '{':  return MapHostKeyToSun(HostKey.Oem4);
                case '}':  return MapHostKeyToSun(HostKey.Oem6);
                case '|':  return MapHostKeyToSun(HostKey.Oem5);
                case ':':  return MapHostKeyToSun(HostKey.Oem1);
                case '"':  return MapHostKeyToSun(HostKey.Oem7);
                case '~':  return MapHostKeyToSun(HostKey.Oem3);
                case '<':  return MapHostKeyToSun(HostKey.OemComma);
                case '>':  return MapHostKeyToSun(HostKey.OemPeriod);
                case '?':  return MapHostKeyToSun(HostKey.Oem2);
            }

            // Unknown — Unicode outside Sun ANSI repertoire.
            needsShift = false;
            return 0;
        }
    }

    // ────────────────────────────────────────────────────────────────────
    //  Known limitations / legacy preservation notes
    // ────────────────────────────────────────────────────────────────────
    //
    //  - Modifier-aware mapping (Shift+key, Ctrl+key) is intentionally NOT
    //    performed inside the mapper. The Sun keyboard returns RAW make/break
    //    scancodes — the SunOS keyboard driver applies modifier semantics. The
    //    KeyModifiers value is therefore not part of the mapping function
    //    signature; consumers that need it (rare) can read it directly from
    //    the host event.
    //
    //  - Sun Type-5 keyboards have extra keys (L1-L10 left strip; Stop / Again
    //    / Front / Open / Find / Cut / Copy / Paste / Compose / AltGraph /
    //    Help / Meta). The legacy table maps only the most common subset
    //    needed for Sun-3/60 SunOS boot. Extending the table to cover the rest
    //    is a future task; per the porting brief, the table is lifted verbatim
    //    and unchanged keys remain unmapped (return 0).
    //
    //  - L1-A abort sequence -- bound to host F11 + A, NOT F12 + A. The
    //    retrocore-cli runner consumes F12 for its command-overlay toggle so
    //    F12 can never reach the guest. F11 also fits the F1..F10 -> L2..L10
    //    pattern (next function key = next L-strip key). The legacy
    //    Emulated.HW codebase bound this to F12; the new package rebound
    //    to F11 when IInputMachine wiring landed for Sun-3 / Sun-4m. See
    //    case HostKey.F11 in MapHostKeyToSun (~line 159) and IsAbortKey
    //    (returns true iff key == HostKey.F11).
}
