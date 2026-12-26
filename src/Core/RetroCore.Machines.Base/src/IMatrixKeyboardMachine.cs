//
// SPDX-License-Identifier: MIT
// Copyright (c) 1985-2026 Ronny Hansen
// RetroCore Labs — https://github.com/RetroCoreLabs
// RetroCore -- Emulating yesterday's technology with today's code
//

namespace RetroCore.Machines.Base
{
    /// <summary>
    /// Opt-in capability interface for machines whose keyboard is a scanned
    /// matrix (Dragon 32/64, C64, ZX Spectrum, TIKI-100, most 8-bit micros).
    /// When a machine implements both <see cref="IInputMachine"/> AND this
    /// interface, the default <see cref="IInputMachine.TextInput(char)"/>
    /// implementation routes each character into <see cref="QueueChar(char)"/>
    /// — which is expected to feed the machine's matrix keyboard so the
    /// guest's scan loop can see one character per scan window. Shift and
    /// Ctrl synthesis live in the matrix keyboard itself (it knows its own
    /// modifier cells); callers never have to worry about them.
    ///
    /// <para>Machines that instead latch characters directly into a keyboard
    /// chip (Apple I <c>$D010</c>, Apple II <c>$C000</c>, CP/M BDOS) should
    /// skip this interface and override <see cref="IInputMachine.TextInput"/>
    /// themselves — the direct latch is simpler and matches their hardware.</para>
    /// </summary>
    public interface IMatrixKeyboardMachine
    {
        /// <summary>Queue one character for scan-paced playback into the matrix keyboard. Unknown characters are silently dropped.</summary>
        /// <param name="c">Character to queue.</param>
        void QueueChar(char c);
    }
}
