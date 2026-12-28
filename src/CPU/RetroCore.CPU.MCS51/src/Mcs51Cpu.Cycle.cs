//
// SPDX-License-Identifier: MIT
// Copyright (c) 1985-2026 Ronny Hansen
// RetroCore Labs — https://github.com/RetroCoreLabs
// RetroCore -- Emulating yesterday's technology with today's code
//

using System.Numerics;
using System.Runtime.CompilerServices;
using RetroCore.CPU.Base;

namespace RetroCore.CPU.MCS51
{
    /// <summary>
    /// What happens every machine cycle besides the instruction: the pin samples, timers 0 and 1,
    /// the external interrupt flags, the serial port; and the interrupt system that looks at
    /// the flags at the end of each instruction.
    /// </summary>
    public partial class Mcs51Cpu
    {
        /// <summary>
        /// Run the hardware LCALL of the interrupt the last polling cycle chose: two machine
        /// cycles, PC pushed (low byte first), PC loaded with the vector (page 3-25).
        /// </summary>
        /// <param name="s">
        /// The hot state.
        /// </param>
        /// <returns>
        /// Machine cycles used: 2.
        /// </returns>
        /// <remarks>
        /// The flag that asked for the interrupt is cleared only for timer 0, timer 1, and an
        /// external interrupt that is edge-triggered; "It never clears the Serial Port or Timer 2
        /// flags", and a level-triggered external interrupt flag follows its pin (page 3-25). PSW
        /// is not saved. The call is counted as one retired instruction.
        /// </remarks>
        private int RunInterruptCall(ref CpuStateMcs51 s)
        {
            ushort vector = s.PendingVector;
            byte level = s.PendingLevel;
            s.PendingVector = 0;

            switch (vector)
            {
                case 0x0003:
                    if ((s.TCON & Mcs51Sfr.TconIT0) != 0) s.TCON = (byte)(s.TCON & ~Mcs51Sfr.TconIE0);
                    break;
                case 0x000B:
                    s.TCON = (byte)(s.TCON & ~Mcs51Sfr.TconTF0);
                    break;
                case 0x0013:
                    if ((s.TCON & Mcs51Sfr.TconIT1) != 0) s.TCON = (byte)(s.TCON & ~Mcs51Sfr.TconIE1);
                    break;
                case 0x001B:
                    s.TCON = (byte)(s.TCON & ~Mcs51Sfr.TconTF1);
                    break;
            }

            StepMachineCycle(ref s);
            SampleInterruptRequests(ref s);
            StepMachineCycle(ref s);
            s.InterruptBlockedByInstruction = false;

            ushort returnPc = s.PC;
            Push((byte)returnPc);
            Push((byte)(returnPc >> 8));
            s.InterruptInProgress |= level != 0 ? (byte)2 : (byte)1;
            s.PC = vector;
            NotifyCall(returnPc, vector, returnPc);

            // A request of higher priority that arrived in time is vectored to straight away,
            // "without any instruction of the lower priority routine having been executed" (page 3-25).
            PollInterrupts(ref s);

            s.Cycles = 2;
            AccountInstruction(2);
            s.TotalInstructionsExecuted = TotalInstructionsExecuted;
            return 2;
        }

        /// <summary>
        /// One machine cycle of Idle or Power Down (CHMOS parts, page 3-28).
        /// </summary>
        /// <param name="s">
        /// The hot state.
        /// </param>
        /// <returns>
        /// 1. In Power Down the oscillator is stopped and nothing runs, but the call still reports
        /// one cycle of time so a scheduler driving the core moves on.
        /// </returns>
        /// <remarks>
        /// In Idle the clock is gated off from the CPU but not from the interrupt, timer and serial
        /// blocks; "Activation of any enabled interrupt will cause PCON.0 to be cleared by
        /// hardware, terminating the Idle mode". Power Down ends only with a reset. Idle cycles are
        /// not counted as retired instructions.
        /// </remarks>
        private int RunPowerSavingCycle(ref CpuStateMcs51 s)
        {
            if (s.stopMode == StopMode.HALT) return 1;

            SampleInterruptRequests(ref s);
            StepMachineCycle(ref s);
            s.InterruptBlockedByInstruction = false;
            PollInterrupts(ref s);
            if (s.PendingVector != 0)
            {
                s.PCON = (byte)(s.PCON & ~Mcs51Sfr.PconIDL);
                s.stopMode = StopMode.NONE;
            }
            s.Cycles = 1;
            return 1;
        }

        /// <summary>
        /// Take the S5P2 sample the next polling cycle reads: the five interrupt request flags,
        /// masked by IE and EA, and IP as it is now (page 3-24).
        /// </summary>
        /// <param name="s">
        /// The hot state.
        /// </param>
        [MethodImpl(MethodImplOptions.AggressiveInlining)]
        private static void SampleInterruptRequests(ref CpuStateMcs51 s)
        {
            s.PolledRequests = InterruptRequests(in s);
            s.PolledPriority = s.IP;
        }

        // The interrupt request flags that IE lets through, as they are now: IE0, TF0, IE1, TF1, RI or TI
        // in bits 0 to 4.
        [MethodImpl(MethodImplOptions.AggressiveInlining)]
        private static byte InterruptRequests(in CpuStateMcs51 s)
        {
            int tcon = s.TCON;
            int flags = ((tcon >> 1) & 1)            // IE0 (TCON.1) -> bit 0
                | ((tcon >> 4) & 2)                  // TF0 (TCON.5) -> bit 1
                | ((tcon >> 1) & 4)                  // IE1 (TCON.3) -> bit 2
                | ((tcon >> 4) & 8)                  // TF1 (TCON.7) -> bit 3
                | ((s.SCON & (Mcs51Sfr.SconRI | Mcs51Sfr.SconTI)) != 0 ? 0x10 : 0); // RI or TI -> bit 4
            return (s.IE & Mcs51Sfr.IeEA) != 0 ? (byte)(flags & s.IE & 0x1F) : (byte)0;
        }

        /// <summary>
        /// The polling cycle at the end of an instruction: choose the interrupt whose hardware
        /// LCALL runs next, if any.
        /// </summary>
        /// <param name="s">
        /// The hot state.
        /// </param>
        /// <remarks>
        /// Page 3-24: the LCALL is blocked when an interrupt of equal or higher priority level is
        /// in progress, or when the instruction was RETI or wrote IE or IP. "Every polling cycle is
        /// new": a request that is blocked is not remembered. Two levels; within a level the order
        /// is IE0, TF0, IE1, TF1, RI or TI (page 3-24).
        /// </remarks>
        [MethodImpl(MethodImplOptions.AggressiveInlining)]
        private static void PollInterrupts(ref CpuStateMcs51 s)
        {
            int requests = s.PolledRequests;
            if (requests == 0 || s.InterruptBlockedByInstruction) return;

            int high = requests & s.PolledPriority & 0x1F;
            int chosen;
            byte level;
            if (high != 0)
            {
                if ((s.InterruptInProgress & 2) != 0) return;
                chosen = BitOperations.TrailingZeroCount(high);
                level = 1;
            }
            else
            {
                if (s.InterruptInProgress != 0) return;
                chosen = BitOperations.TrailingZeroCount(requests);
                level = 0;
            }
            s.PendingVector = (ushort)(0x0003 + (chosen << 3));
            s.PendingLevel = level;
        }

        /// <summary>
        /// One machine cycle of the blocks that run beside the CPU: pin samples, external
        /// interrupt flags, timers 0 and 1, the serial port.
        /// </summary>
        /// <param name="s">
        /// The hot state.
        /// </param>
        private void StepMachineCycle(ref CpuStateMcs51 s)
        {
            int pins3 = s.P3 & s.P3Input;
            bool int0 = (pins3 & 0x04) != 0;
            bool int1 = (pins3 & 0x08) != 0;
            bool t0 = (pins3 & 0x10) != 0;
            bool t1 = (pins3 & 0x20) != 0;
            bool rxd = (pins3 & 0x01) != 0;

            // External interrupts (page 3-25). Edge-triggered (ITx = 1): a high sample followed
            // by a low sample sets IEx. Level-triggered: "The INT0 and INT1 levels are inverted
            // and latched into the interrupt flags IE0 and IE1 at S5P2 of every machine cycle."
            byte tcon = s.TCON;
            if ((tcon & Mcs51Sfr.TconIT0) != 0)
            {
                if (s.Int0Sample && !int0) tcon |= Mcs51Sfr.TconIE0;
            }
            else
            {
                tcon = int0 ? (byte)(tcon & ~Mcs51Sfr.TconIE0) : (byte)(tcon | Mcs51Sfr.TconIE0);
            }
            if ((tcon & Mcs51Sfr.TconIT1) != 0)
            {
                if (s.Int1Sample && !int1) tcon |= Mcs51Sfr.TconIE1;
            }
            else
            {
                tcon = int1 ? (byte)(tcon & ~Mcs51Sfr.TconIE1) : (byte)(tcon | Mcs51Sfr.TconIE1);
            }
            s.Int0Sample = int0;
            s.Int1Sample = int1;

            // Counter inputs (page 3-10): a 1-to-0 transition between two samples counts, and the
            // count "appears in the register during S3P1 of the cycle following the one in which
            // the transition was detected". The count detected last cycle is applied now.
            bool t0Count = s.T0CountPending;
            bool t1Count = s.T1CountPending;
            s.T0CountPending = s.T0Sample && !t0;
            s.T1CountPending = s.T1Sample && !t1;
            s.T0Sample = t0;
            s.T1Sample = t1;

            int tmod = s.TMOD;
            int mode0 = tmod & 3;
            int mode1 = (tmod >> 4) & 3;

            // Timer 0 (pages 3-10 and 3-11). Runs when TR0 = 1 and either GATE = 0 or INT0 = 1;
            // C/T selects machine cycles or T0 transitions.
            bool run0 = (tcon & Mcs51Sfr.TconTR0) != 0 && ((tmod & 0x08) == 0 || int0);
            bool tick0 = (tmod & 0x04) != 0 ? t0Count : true;
            if (mode0 == 3)
            {
                // Mode 3: TL0 is an 8-bit timer/counter on timer 0's controls and TF0. TH0 is an
                // 8-bit timer counting machine cycles, run by TR1, setting TF1 (page 3-11).
                if (run0 && tick0)
                {
                    s.TL0++;
                    if (s.TL0 == 0) tcon |= Mcs51Sfr.TconTF0;
                }
                if ((tcon & Mcs51Sfr.TconTR1) != 0)
                {
                    s.TH0++;
                    if (s.TH0 == 0) tcon |= Mcs51Sfr.TconTF1;
                }
            }
            else if (run0 && tick0 && IncrementTimer(ref s.TL0, ref s.TH0, mode0))
            {
                tcon |= Mcs51Sfr.TconTF0;
            }

            // Timer 1. In its own mode 3 it "simply holds its count". While timer 0 is in mode 3,
            // TH0 has taken TR1 and TF1, and timer 1 "can be turned on and off by switching it
            // out of and into its own Mode 3"; it still feeds the serial port (page 3-11).
            bool timer1Overflow = false;
            if (mode1 != 3)
            {
                bool run1 = mode0 == 3
                    || ((tcon & Mcs51Sfr.TconTR1) != 0 && ((tmod & 0x80) == 0 || int1));
                bool tick1 = (tmod & 0x40) != 0 ? t1Count : true;
                if (run1 && tick1 && IncrementTimer(ref s.TL1, ref s.TH1, mode1))
                {
                    timer1Overflow = true;
                    if (mode0 != 3) tcon |= Mcs51Sfr.TconTF1;
                }
            }
            s.TCON = tcon;

            StepSerialPort(ref s, timer1Overflow, rxd);
        }

        /// <summary>
        /// Count one on timer 0 or timer 1 in mode 0, 1 or 2.
        /// </summary>
        /// <param name="tl">
        /// The low byte.
        /// </param>
        /// <param name="th">
        /// The high byte.
        /// </param>
        /// <param name="mode">
        /// The mode: 0 13-bit (TH and the low 5 bits of TL), 1 16-bit, 2 8-bit auto-reload of TL
        /// from TH (pages 3-10 and 3-11).
        /// </param>
        /// <returns>
        /// True when the count rolled over to zero (the overflow that sets TFx).
        /// </returns>
        [MethodImpl(MethodImplOptions.AggressiveInlining)]
        private static bool IncrementTimer(ref byte tl, ref byte th, int mode)
        {
            switch (mode)
            {
                case 0:
                {
                    // "The 13-Bit register consists of all 8 bits of TH1 and the lower 5 bits
                    // of TL1. The upper 3 bits of TL1 are indeterminate and should be ignored."
                    // They are left as the program wrote them (see Nuget/BUGS.md).
                    int low5 = (tl + 1) & 0x1F;
                    tl = (byte)((tl & 0xE0) | low5);
                    if (low5 != 0) return false;
                    th++;
                    return th == 0;
                }
                case 1:
                    tl++;
                    if (tl != 0) return false;
                    th++;
                    return th == 0;
                default:
                    // Mode 2: "Overflow from TL1 not only sets TF1, but also reloads TL1 with the
                    // contents of TH1 ... The reload leaves TH1 unchanged."
                    tl++;
                    if (tl != 0) return false;
                    tl = th;
                    return true;
            }
        }
    }
}
