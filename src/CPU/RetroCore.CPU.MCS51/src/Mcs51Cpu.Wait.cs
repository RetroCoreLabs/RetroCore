//
// SPDX-License-Identifier: MIT
// Copyright (c) 1985-2026 Ronny Hansen
// RetroCore Labs -- https://github.com/RetroCoreLabs
// RetroCore -- Emulating yesterday's technology with today's code
//

using System;
using RetroCore.CPU.Base;

namespace RetroCore.CPU.MCS51
{
    /// <summary>
    /// Waiting: a program that stands on one JB or JNB instruction, jumping to itself until a pin changes
    /// or an interrupt comes. A board that clocks the core can pass that time in one step.
    /// </summary>
    public partial class Mcs51Cpu
    {
        // Machine cycles of JB and JNB (MCS-51 User's Manual, page 2-22: 24 oscillator periods).
        private const int WaitLoopCycles = 2;

        /// <summary>
        /// Gets how many machine cycles from now the program is sure to go on waiting where it stands, while
        /// no pin changes. 0 when it does not wait.
        /// </summary>
        /// <remarks>
        /// <para>The last instruction was a JB or JNB that jumped to itself. The next one does the same if
        /// its bit is still the same and no interrupt is called. RAM and most special function registers
        /// change only by instructions; the bits that change by themselves are the flags of the timers, of
        /// the external interrupts and of the serial port. So the answer ends before a timer sets a flag
        /// that is clear, and is 0 while a change at a pin has not worked its way through yet, a serial byte
        /// is on its way, or an interrupt request is waiting for its polling cycle (page 3-24).</para>
        /// <para>It is also 0 while a breakpoint, a trace or a register watch is set: they must see every
        /// instruction. The recent addresses lose nothing: an instruction that jumps to itself is in them
        /// once.</para>
        /// </remarks>
        /// <returns>
        /// The machine cycles, a whole number of loops.
        /// </returns>
        public int WaitCycles()
        {
            ref CpuStateMcs51 s = ref _regs.State;
            if (s.PC != s.PrevPC || (s.Opcode != 0x20 && s.Opcode != 0x30)) return 0;
            if (s.PendingVector != 0 || s.stopMode != StopMode.NONE) return 0;
            if (IsObserved && !WantsOnlyRecentAddresses) return 0;
            if (InterruptRequests(in s) != s.PolledRequests || s.IP != s.PolledPriority) return 0;
            if (!PinsAreSteady(in s) || !SerialPortIsIdle(in s)) return 0;
            // The bit may have changed since the instruction read it.
            bool bit = ReadBit(_bus.PeekPhysical((uint)(s.PC + 1) & 0xFFFF, CodeSpace));
            if (bit != (s.Opcode == 0x20)) return 0;

            // Mode 3 of timer 0 (page 3-11), which splits it in two, is left to the ordinary clocks.
            int mode0 = s.TMOD & 3;
            int mode1 = (s.TMOD >> 4) & 3;
            if (mode0 == 3) return 0;
            int cycles = 0x10000;
            if (Timer0Runs(in s) && (s.TCON & Mcs51Sfr.TconTF0) == 0)
            {
                cycles = Math.Min(cycles, CyclesToOverflow(s.TL0, s.TH0, mode0) - 1);
            }
            if (Timer1Runs(in s) && (s.TCON & Mcs51Sfr.TconTF1) == 0)
            {
                cycles = Math.Min(cycles, CyclesToOverflow(s.TL1, s.TH1, mode1) - 1);
            }
            return cycles - (cycles % WaitLoopCycles);
        }

        /// <summary>
        /// Passes machine cycles the program spends waiting where it stands: the timers count, the serial
        /// port's divider turns, and the loop is counted as the instructions it is.
        /// </summary>
        /// <param name="cycles">
        /// The machine cycles: a whole number of loops, at most <see cref="WaitCycles"/>.
        /// </param>
        public void Wait(int cycles)
        {
            ref CpuStateMcs51 s = ref _regs.State;
            if (Timer0Runs(in s))
            {
                for (int i = 0; i < cycles; i++) IncrementTimer(ref s.TL0, ref s.TH0, s.TMOD & 3);
            }
            if (Timer1Runs(in s))
            {
                for (int i = 0; i < cycles; i++)
                {
                    if (IncrementTimer(ref s.TL1, ref s.TH1, (s.TMOD >> 4) & 3)) StepSerialPort(ref s, true, true);
                }
            }
            for (int left = cycles; left > 0; left -= WaitLoopCycles) AccountInstruction(WaitLoopCycles);
            s.TotalInstructionsExecuted = TotalInstructionsExecuted;
        }

        // The pins as they are now are those the last machine cycle sampled, so none of them sets an
        // interrupt flag or counts a timer on.
        private static bool PinsAreSteady(in CpuStateMcs51 s)
        {
            int pins3 = s.P3 & s.P3Input;
            return s.Int0Sample == ((pins3 & 0x04) != 0)
                && s.Int1Sample == ((pins3 & 0x08) != 0)
                && s.T0Sample == ((pins3 & 0x10) != 0)
                && s.T1Sample == ((pins3 & 0x20) != 0)
                && !s.T0CountPending
                && !s.T1CountPending;
        }

        // Nothing is being sent, received or about to be. In modes 1 and 3 timer 1 clocks the port; the
        // line (RXD) must be high, as it is between frames. Mode 0 begins a reception by itself (page
        // 3-17) and mode 2 has a clock of its own (page 3-20): with those the port is never idle here.
        private static bool SerialPortIsIdle(in CpuStateMcs51 s)
        {
            int mode = s.SCON >> 6;
            bool rxd = (s.P3 & s.P3Input & 0x01) != 0;
            return (mode == 1 || mode == 3) && !s.TxBusy && !s.RxBusy && s.RxdSample && rxd;
        }

        // Timer 0 counts machine cycles now (page 3-10): not transitions of its pin, and not stopped.
        private static bool Timer0Runs(in CpuStateMcs51 s)
        {
            return (s.TCON & Mcs51Sfr.TconTR0) != 0 && (s.TMOD & 0x04) == 0
                && ((s.TMOD & 0x08) == 0 || (s.P3 & s.P3Input & 0x04) != 0);
        }

        // The same for timer 1, which holds its count in mode 3 (page 3-11).
        private static bool Timer1Runs(in CpuStateMcs51 s)
        {
            return (s.TCON & Mcs51Sfr.TconTR1) != 0 && (s.TMOD & 0x40) == 0 && ((s.TMOD >> 4) & 3) != 3
                && ((s.TMOD & 0x80) == 0 || (s.P3 & s.P3Input & 0x08) != 0);
        }

        // Counts until a timer in mode 0, 1 or 2 rolls over to zero.
        private static int CyclesToOverflow(byte tl, byte th, int mode)
        {
            return mode switch
            {
                0 => 0x2000 - ((th << 5) | (tl & 0x1F)),
                1 => 0x10000 - ((th << 8) | tl),
                _ => 0x100 - tl,
            };
        }
    }
}
