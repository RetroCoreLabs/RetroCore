//
// SPDX-License-Identifier: MIT
// Copyright (c) 1985-2026 Ronny Hansen
// RetroCore Labs — https://github.com/RetroCoreLabs
// RetroCore -- Emulating yesterday's technology with today's code
//

using System;
using System.Runtime.CompilerServices;
using RetroCore.Abstractions.Scheduling;
using RetroCore.CPU.Base;

namespace RetroCore.CPU.MOS6502
{
    /// <summary>
    /// The 6502 that tells how many clocks have passed before it moves data, so a chip register is read
    /// or written in its own clock and not in the first one of the instruction.
    /// </summary>
    /// <remarks>
    /// Instructions run as in the normal way, on the NMOS 6502 and on the 65C02. Reported are the accesses
    /// to the byte an instruction works on. The bytes of the instruction itself, the stack and the pointers
    /// in page zero are not: they cost their clocks, but on every board they are plain memory.
    /// </remarks>
    public partial class CpuMOS6502
    {
        // Null while the machine gives the chips their time itself, after each instruction.
        private ICpuAccessClock? _accessClock;

        // The clocks of this instruction that have been reported.
        private int _clocksReported;

        /// <inheritdoc/>
        protected override bool HasAccessClock => _busClock != null || _accessClock != null;

        /// <summary>
        /// Makes the CPU report its clocks before each access to data and at the end of each instruction.
        /// </summary>
        /// <param name="clock">
        /// Receives the clocks. It moves the chips itself, so the machine's run loop must not. Null to stop.
        /// </param>
        /// <exception cref="InvalidOperationException">
        /// Thrown when <see cref="AttachBusClock"/> is in use: the chips would get every clock twice.
        /// </exception>
        public void AttachAccessClock(ICpuAccessClock? clock)
        {
            if (clock != null && _busClock != null)
            {
                throw new InvalidOperationException("The CPU already gives the chips every clock (AttachBusClock).");
            }
            _accessClock = clock;
        }

        /// <summary>
        /// Reports the clocks up to an access of the instruction that is running.
        /// </summary>
        /// <param name="clocksLeft">
        /// The clocks of the instruction that are left when the access begins, its own one included.
        /// </param>
        /// <param name="address">
        /// The address.
        /// </param>
        /// <param name="isWrite">
        /// True for a write.
        /// </param>
        [MethodImpl(MethodImplOptions.AggressiveInlining)]
        internal void ReportAccess(int clocksLeft, uint address, bool isWrite)
        {
            if (_accessClock != null) ReportAccessTo(_accessClock, clocksLeft, address, isWrite);
        }

        private void ReportAccessTo(ICpuAccessClock clock, int clocksLeft, uint address, bool isWrite)
        {
            int now = _regs.State.Cycles - clocksLeft;
            int waited = clock.BeforeAccess(now - _clocksReported, address, isWrite);
            _regs.State.Cycles += waited;
            _clocksReported = now + waited;
        }

        /// <summary>
        /// Whether the IRQ pin is a level: the parts on the board hold it until they are served, and the CPU
        /// takes the interrupt again while they do. A machine that gives the chips their time after each
        /// instruction sets the request anew each time instead.
        /// </summary>
        internal bool IrqIsHeldByTheParts => _accessClock != null;

        // WAI waits for any interrupt line, a masked IRQ too: the program then goes on after the WAI.
        private bool HasInterruptLine
            => _regs.ReadIrqFlag(IrqType.IRQ) || _regs.ReadIrqFlag(IrqType.NMI) || _regs.ReadIrqFlag(IrqType.RESET);

        private int ExecuteOneReported(ICpuAccessClock clock)
        {
            if ((_regs.State.stopMode & StopMode.WAIT) != 0)
            {
                if (!HasInterruptLine)
                {
                    clock.AfterInstruction(1);
                    return 1;
                }
                _regs.State.stopMode &= ~StopMode.WAIT;
            }
            _clocksReported = 0;
            int cycles = ExecuteInstruction();
            clock.AfterInstruction(cycles - _clocksReported);
            return cycles;
        }
    }
}
