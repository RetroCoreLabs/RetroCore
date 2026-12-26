//
// SPDX-License-Identifier: MIT
// Copyright (c) 1985-2026 Ronny Hansen
// RetroCore Labs — https://github.com/RetroCoreLabs
// RetroCore -- Emulating yesterday's technology with today's code
//

namespace RetroCore.Abstractions.Input
{
    /// <summary>
    /// US-ANSI printable-ASCII to <see cref="HostKey"/> reverse map. Used by
    /// machines whose programmatic <c>IInputMachine.InjectText</c> path
    /// synthesises a HostKey + optional Shift modifier and cycles their
    /// physical-key scancode emitter — covering CLI <c>kb.queue</c>,
    /// <c>kb.paste</c>, file-drop fallback, and <c>PasteQueue</c> drip-feed
    /// for any machine without its own dedicated char-to-scancode mapper.
    /// </summary>
    /// <remarks>
    /// <para>Lives in Abstractions.Input so every machine package and host
    /// sees the same single source of truth — replaces per-machine copies
    /// of the same printable-ASCII switch. Machines with a richer dedicated
    /// mapper (Sun-3 / Sun-4m use <c>SunKeyboardMapper.MapCharToSun</c>)
    /// continue to prefer their own; this exists for the common path.</para>
    /// <para>Strict US-ANSI layout — the host layer is responsible for
    /// applying the user's keyboard layout BEFORE programmatic injection
    /// reaches the machine (SDL_TEXTINPUT already does this for live
    /// typing; CLI <c>kb.queue "string"</c> arguments are typed by the
    /// user into the overlay editor which has the layout applied).</para>
    /// </remarks>
    public static class AsciiHostKeyMap
    {
        /// <summary>
        /// Map <paramref name="c"/> to a US-ANSI <see cref="HostKey"/> plus
        /// the Shift requirement.
        /// </summary>
        /// <param name="c">Printable ASCII character.</param>
        /// <param name="key">Out: the resolved key, or <see cref="HostKey.None"/> when unmappable.</param>
        /// <param name="needsShift">Out: true when the host produces this glyph with Shift held on a US-ANSI keyboard.</param>
        /// <returns><see langword="true"/> when a mapping exists; <see langword="false"/> when the caller should drop the character silently.</returns>
        public static bool TryMap(char c, out HostKey key, out bool needsShift)
        {
            needsShift = false;
            if (c >= 'a' && c <= 'z') { key = (HostKey)((int)HostKey.A + (c - 'a')); return true; }
            if (c >= 'A' && c <= 'Z') { needsShift = true; key = (HostKey)((int)HostKey.A + (c - 'A')); return true; }
            if (c >= '0' && c <= '9') { key = (HostKey)((int)HostKey.D0 + (c - '0')); return true; }
            switch (c)
            {
                case ' ': key = HostKey.Space; return true;
                case '\r': key = HostKey.Return; return true;
                case '\n': key = HostKey.Return; return true;
                case '\t': key = HostKey.Tab; return true;
                case '\b': key = HostKey.Back; return true;
                case '\x1B': key = HostKey.Escape; return true;
                case '-': key = HostKey.OemMinus; return true;
                case '_': needsShift = true; key = HostKey.OemMinus; return true;
                case '=': key = HostKey.OemPlus; return true;
                case '+': needsShift = true; key = HostKey.OemPlus; return true;
                case '[': key = HostKey.Oem4; return true;
                case '{': needsShift = true; key = HostKey.Oem4; return true;
                case ']': key = HostKey.Oem6; return true;
                case '}': needsShift = true; key = HostKey.Oem6; return true;
                case '\\': key = HostKey.Oem5; return true;
                case '|': needsShift = true; key = HostKey.Oem5; return true;
                case ';': key = HostKey.Oem1; return true;
                case ':': needsShift = true; key = HostKey.Oem1; return true;
                case '\'': key = HostKey.Oem7; return true;
                case '"': needsShift = true; key = HostKey.Oem7; return true;
                case '`': key = HostKey.Oem3; return true;
                case '~': needsShift = true; key = HostKey.Oem3; return true;
                case ',': key = HostKey.OemComma; return true;
                case '<': needsShift = true; key = HostKey.OemComma; return true;
                case '.': key = HostKey.OemPeriod; return true;
                case '>': needsShift = true; key = HostKey.OemPeriod; return true;
                case '/': key = HostKey.Oem2; return true;
                case '?': needsShift = true; key = HostKey.Oem2; return true;
                case '!': needsShift = true; key = HostKey.D1; return true;
                case '@': needsShift = true; key = HostKey.D2; return true;
                case '#': needsShift = true; key = HostKey.D3; return true;
                case '$': needsShift = true; key = HostKey.D4; return true;
                case '%': needsShift = true; key = HostKey.D5; return true;
                case '^': needsShift = true; key = HostKey.D6; return true;
                case '&': needsShift = true; key = HostKey.D7; return true;
                case '*': needsShift = true; key = HostKey.D8; return true;
                case '(': needsShift = true; key = HostKey.D9; return true;
                case ')': needsShift = true; key = HostKey.D0; return true;
                default: key = HostKey.None; return false;
            }
        }
    }
}
