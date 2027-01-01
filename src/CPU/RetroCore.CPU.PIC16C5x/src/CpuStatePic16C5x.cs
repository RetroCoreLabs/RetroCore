//
// SPDX-License-Identifier: MIT
// Copyright (c) 1985-2026 Ronny Hansen
// RetroCore Labs — https://github.com/RetroCoreLabs
// RetroCore -- Emulating yesterday's technology with today's code
//

using RetroCore.CPU.Base;

namespace RetroCore.CPU.PIC16C5x
{
    /// <summary>
    /// Everything the CPU remembers, except the program and the RAM, which are arrays in
    /// <see cref="Pic16C5xCpu"/>. <see cref="Pic16C5xRegisters"/> shows these fields to the debugger.
    /// </summary>
    /// <remarks>
    /// A struct with public fields, so that the run loop reaches them without a call.
    /// </remarks>
    public struct CpuStatePic16C5x
    {
        /// <summary>
        /// The working register.
        /// </summary>
        public byte W;

        /// <summary>
        /// File 03h. On the NMOS parts a program reads bits 3 to 7 as ones whatever is here.
        /// </summary>
        public StatusBits STATUS;

        /// <summary>
        /// File 04h, the address for indirect access and, on the PIC16C57 and C58, the RAM bank.
        /// </summary>
        public byte FSR;

        /// <summary>
        /// The OPTION register. The NMOS parts have none; they keep the reset value, which makes the timer
        /// count falling edges one to one, as theirs does.
        /// </summary>
        public OptionBits OPTION;

        /// <summary>
        /// File 01h, the timer. General Instrument calls it RTCC.
        /// </summary>
        public byte TMR0;

        /// <summary>
        /// The configuration word of the CMOS parts.
        /// </summary>
        public ConfigBits CONFIG;

        /// <summary>
        /// The program counter. While an instruction runs it is the address of the next one.
        /// </summary>
        public ushort PC;

        /// <summary>
        /// Level 1 of the return stack, the one RETLW takes.
        /// </summary>
        public ushort StackLevel1;

        /// <summary>
        /// Level 2 of the return stack.
        /// </summary>
        public ushort StackLevel2;

        /// <summary>
        /// Instruction cycles since the watchdog was cleared or last ran out.
        /// </summary>
        public int WatchdogCycles;

        /// <summary>
        /// The 8-bit counter that the timer and the watchdog share.
        /// </summary>
        public byte Prescaler;

        /// <summary>
        /// Instruction cycles during which the timer still stands still after a write to it.
        /// </summary>
        public int TimerHoldCycles;

        /// <summary>
        /// The level of the T0CKI pin (RTCC on the NMOS parts).
        /// </summary>
        public bool ClockPinHigh;

        /// <summary>
        /// Edges on the T0CKI pin that the timer has not counted yet.
        /// </summary>
        public int ClockPinEdges;

        /// <summary>
        /// The 12-bit word of the instruction that runs.
        /// </summary>
        public ushort Opcode;

        /// <summary>
        /// Cycles of the instruction that runs: 1, or 2 when it changes the program counter or skips.
        /// </summary>
        public int Cycles;

        /// <summary>
        /// Output latch of port A.
        /// </summary>
        public byte LatchA;

        /// <summary>
        /// Output latch of port B.
        /// </summary>
        public byte LatchB;

        /// <summary>
        /// Output latch of port C.
        /// </summary>
        public byte LatchC;

        /// <summary>
        /// Output latch of port D (PIC1650A).
        /// </summary>
        public byte LatchD;

        /// <summary>
        /// Direction of port A, a 1 for an input. The NMOS parts have no such register.
        /// </summary>
        public byte TrisA;

        /// <summary>
        /// Direction of port B, a 1 for an input. The NMOS parts have no such register.
        /// </summary>
        public byte TrisB;

        /// <summary>
        /// Direction of port C, a 1 for an input. The NMOS parts have no such register.
        /// </summary>
        public byte TrisC;

        /// <summary>
        /// Instructions since the last <see cref="Pic16C5xCpu.Reset"/>.
        /// </summary>
        public long TotalInstructionsExecuted;

        /// <summary>
        /// <see cref="StopMode.WAIT"/> after SLEEP until a reset, otherwise <see cref="StopMode.NONE"/>.
        /// </summary>
        public StopMode stopMode;
    }
}
