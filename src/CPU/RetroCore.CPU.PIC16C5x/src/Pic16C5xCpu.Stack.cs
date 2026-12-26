//
// SPDX-License-Identifier: MIT
// Copyright (c) 1985-2026 Ronny Hansen
// RetroCore Labs — https://github.com/RetroCoreLabs
// RetroCore -- Emulating yesterday's technology with today's code
//

namespace RetroCore.CPU.PIC16C5x
{
    public partial class Pic16C5xCpu
    {
        /// <summary>
        /// Set the program counter, masked to the variant's program width.
        /// </summary>
        /// <param name="address">
        /// New PC value (will be masked).
        /// </param>
        internal void SetPc(ushort address)
        {
            _regs.State.PC = (ushort)(address & _profile.ProgramMask);
        }

        /// <summary>
        /// Push <paramref name="data"/> onto the 2-level hardware return stack. The old
        /// top (STACK1) drops to STACK0; the new value becomes the top. There is no
        /// overflow detection — a third nested CALL silently overwrites STACK0, exactly
        /// as on real silicon.
        /// </summary>
        /// <param name="data">
        /// Return address to push (masked to program width).
        /// </param>
        internal void PushStack(ushort data)
        {
            _regs.State.Stack0 = _regs.State.Stack1;
            _regs.State.Stack1 = (ushort)(data & _profile.ProgramMask);
        }

        /// <summary>
        /// Pop the 2-level hardware return stack. Returns the current top (STACK1) and
        /// pulls STACK0 up into STACK1.
        /// </summary>
        /// <returns>
        /// The popped return address (masked to program width).
        /// </returns>
        internal ushort PopStack()
        {
            ushort data = _regs.State.Stack1;
            _regs.State.Stack1 = _regs.State.Stack0;
            return (ushort)(data & _profile.ProgramMask);
        }
    }
}
