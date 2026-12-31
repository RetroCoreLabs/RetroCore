//
// SPDX-License-Identifier: MIT
// Copyright (c) 1985-2026 Ronny Hansen
// RetroCore Labs — https://github.com/RetroCoreLabs
// RetroCore -- Emulating yesterday's technology with today's code
//

using RetroCore.Abstractions.Input;

namespace RetroCore.Hosting
{
    /// <summary>
    /// Translates host key presses into the raw bytes a serial console / remote tty expects.
    /// </summary>
    /// <remarks>
    /// <para>A machine that exposes console ports but no keyboard (ACCP, CP/M, ND-100) receives
    /// input as a byte stream, not as key events. Printable characters arrive as text input, but
    /// the control keys and Ctrl chords never produce a character, so they must be translated
    /// here or they are dropped entirely — which is exactly why typing into such a machine
    /// appeared to do nothing.</para>
    /// <para>Lifted out of the SDL3 host so every UI shares one translation table.</para>
    /// </remarks>
    public static class ConsoleKeyBytes
    {
        /// <summary>
        /// Translate a bare control key into its raw byte.
        /// </summary>
        /// <param name="key">The pressed key.</param>
        /// <param name="value">The byte to send when this returns <see langword="true"/>.</param>
        /// <returns><see langword="true"/> when the key maps to a console byte.</returns>
        public static bool TryTranslateControlKey(HostKey key, out byte value)
        {
            switch (key)
            {
                case HostKey.Enter: value = 0x0D; return true;   // CR
                case HostKey.Back: value = 0x08; return true;    // BS
                case HostKey.Tab: value = 0x09; return true;     // HT
                case HostKey.Escape: value = 0x1B; return true;  // ESC
                default: value = 0; return false;
            }
        }

        /// <summary>
        /// Translate a Ctrl+&lt;key&gt; chord into its ASCII control byte.
        /// </summary>
        /// <param name="key">The key pressed while Ctrl is held.</param>
        /// <param name="value">The control byte when this returns <see langword="true"/>.</param>
        /// <returns><see langword="true"/> when the chord has a control-code equivalent.</returns>
        /// <remarks>
        /// Classic ASCII mapping: Ctrl+A..Ctrl+Z produce 0x01..0x1A; Ctrl+@ is NUL; Ctrl+[ is ESC;
        /// Ctrl+\ is FS; Ctrl+] is GS; Ctrl+^ is RS; Ctrl+_ is US. A host never raises a text-input
        /// event for these, so without this table Ctrl+C could not interrupt a guest program.
        /// </remarks>
        public static bool TryTranslateCtrlChord(HostKey key, out byte value)
        {
            // HostKey.A..Z are contiguous, so the control code is simple arithmetic.
            if (key >= HostKey.A && key <= HostKey.Z)
            {
                value = (byte)(key - HostKey.A + 1);
                return true;
            }

            switch (key)
            {
                case HostKey.D2: value = 0x00; return true;        // Ctrl+@  (US: Ctrl+2) -> NUL
                case HostKey.Oem4: value = 0x1B; return true;      // Ctrl+[  -> ESC
                case HostKey.Oem5: value = 0x1C; return true;      // Ctrl+\  -> FS
                case HostKey.Oem6: value = 0x1D; return true;      // Ctrl+]  -> GS
                case HostKey.D6: value = 0x1E; return true;        // Ctrl+^  (US: Ctrl+6) -> RS
                case HostKey.OemMinus: value = 0x1F; return true;  // Ctrl+_  (US: Ctrl+-) -> US
                default: value = 0; return false;
            }
        }
    }
}
