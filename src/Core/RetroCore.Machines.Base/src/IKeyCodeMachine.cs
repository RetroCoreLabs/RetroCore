//
// SPDX-License-Identifier: MIT
// Copyright (c) 1985-2026 Ronny Hansen
// RetroCore Labs — https://github.com/RetroCoreLabs
// RetroCore -- Emulating yesterday's technology with today's code
//

namespace RetroCore.Machines.Base
{
    /// <summary>
    /// Opt-in for machines whose keyboard sends key codes of its own down a line (a terminal's
    /// serial keyboard: the Tandberg TDV-2215, the ND-320), so that a key with no host key to
    /// stand in for it (ROLL UP, DEL CHAR, ER LINE, ER PAGE, CLEAR) can still be pressed.
    /// </summary>
    /// <remarks>
    /// The on-screen keyboard's <c>KeyOutput.Code</c> outputs arrive here, one byte per press.
    /// Live typing and paste stay on <see cref="IInputMachine"/>: a code is not a character and
    /// never goes through <see cref="IInputMachine.TextInput"/>. A machine implements this beside
    /// <see cref="IInputMachine"/>, never instead of it.
    /// </remarks>
    public interface IKeyCodeMachine
    {
        /// <summary>
        /// Sends one key code exactly as pressing the key that carries it would.
        /// </summary>
        /// <param name="code">
        /// The key code from the keyboard's own table.
        /// </param>
        void SendKeyCode(byte code);
    }
}
