//
// SPDX-License-Identifier: MIT
// Copyright (c) 1985-2026 Ronny Hansen
// RetroCore Labs — https://github.com/RetroCoreLabs
// RetroCore -- Emulating yesterday's technology with today's code
//

namespace RetroCore.Abstractions.Input
{
    /// <summary>
    /// Pure classification helpers over the <see cref="HostKey"/> enum.
    /// Lives next to the enum so any host (SDL3, Avalonia, future Blazor)
    /// shares the same answer to "does pressing this key normally produce
    /// a text character?" — used by hosts to decide whether to route a
    /// physical-key event to a matrix machine in <c>input.mode text</c>
    /// (the answer is generally <see langword="false"/> for the keys this
    /// classifier reports as char-producing, because the matching
    /// SDL_TEXTINPUT / Avalonia <c>TextInput</c> event already carries the
    /// layout-correct character).
    /// </summary>
    public static class HostKeyClassification
    {
        /// <summary>
        /// Reports whether <paramref name="hk"/> normally produces a printable
        /// character on a standard PC keyboard. Used by hosts that have a
        /// dual KEYDOWN + TEXTINPUT event model so they can suppress the
        /// physical-key event for matrix-keyboard machines in text mode —
        /// the layout-correct character arrives via the TEXTINPUT companion
        /// instead, and feeding both would either double-press a cell or
        /// press the wrong cell on non-US layouts.
        /// </summary>
        /// <remarks>
        /// <para>Char-producing categories:</para>
        /// <list type="bullet">
        ///   <item><description>Letters <see cref="HostKey.A"/>..<see cref="HostKey.Z"/>.</description></item>
        ///   <item><description>Top-row digits <see cref="HostKey.D0"/>..<see cref="HostKey.D9"/>.</description></item>
        ///   <item><description>OEM punctuation <see cref="HostKey.Oem1"/>..<see cref="HostKey.Oem8"/>, <see cref="HostKey.OemPlus"/>, <see cref="HostKey.OemMinus"/>, <see cref="HostKey.OemComma"/>, <see cref="HostKey.OemPeriod"/>, <see cref="HostKey.Oem102"/>.</description></item>
        ///   <item><description><see cref="HostKey.Space"/>.</description></item>
        ///   <item><description>Nordic alpha keys <see cref="HostKey.NordicAA"/>, <see cref="HostKey.NordicAE"/>, <see cref="HostKey.NordicOE"/>.</description></item>
        /// </list>
        /// <para>Shift is NOT char-producing: the physical Shift key must reach a
        /// matrix machine so its cell is held while a TextInput character plays
        /// (e.g. the C64 Shift+A graphic needs the held Shift cell to decode).</para>
        /// <para>NumPad digits and arithmetic operators are <b>not</b> char-producing
        /// in this classifier: most retro matrix machines lack a numpad and
        /// host-side TEXTINPUT for these keys is layout-dependent. Control
        /// keys (Return, Escape, Backspace, Tab, arrows, F-keys, Ctrl, Alt)
        /// also return <see langword="false"/>; they always flow through the
        /// physical-key path and machines map them directly.</para>
        /// </remarks>
        /// <param name="hk">Host key to classify.</param>
        /// <returns><see langword="true"/> when the key normally has a TEXTINPUT companion event.</returns>
        public static bool IsCharProducing(HostKey hk)
        {
            if (hk >= HostKey.A && hk <= HostKey.Z) return true;
            if (hk >= HostKey.D0 && hk <= HostKey.D9) return true;
            if (hk >= HostKey.Oem1 && hk <= HostKey.Oem8) return true;
            if (hk == HostKey.OemPlus || hk == HostKey.OemMinus
                || hk == HostKey.OemComma || hk == HostKey.OemPeriod
                || hk == HostKey.Oem102) return true;
            if (hk == HostKey.Space) return true;
            if (hk == HostKey.NordicAA || hk == HostKey.NordicAE || hk == HostKey.NordicOE) return true;
            // Shift is deliberately NOT char-producing: a scanned-matrix machine needs
            // the physical Shift key to reach the matrix so its cell is held while the
            // (TextInput-derived) character plays. Otherwise the guest's keyboard
            // decode never sees Shift and e.g. the C64's Shift+A graphic (a spade)
            // collapses to a plain 'A'. Letters route through QueueChar's UNSHIFTED
            // cell, so the held Shift cell — not a queue-synthesised one — is what the
            // ROM decodes, and there is no double-press.
            return false;
        }
    }
}
