//
// SPDX-License-Identifier: MIT AND BSD-3-Clause
// Copyright (c) 1985-2026 Ronny Hansen
// RetroCore Labs — https://github.com/RetroCoreLabs
// RetroCore -- Emulating yesterday's technology with today's code
//
// Ported, and changed since, from MAME:
//   https://github.com/mamedev/mame/blob/master/src/devices/cpu/pic16c5x/pic16c5x.cpp
//   license:BSD-3-Clause, copyright-holders:Tony La Porta
// The licence text is in THIRD-PARTY-NOTICES.txt of this package.
//

namespace RetroCore.CPU.PIC16C5x
{
    public partial class Pic16C5xCpu
    {
        /// <summary>
        /// The current watchdog-timer down-counter value (for diagnostics / tests).
        /// </summary>
        internal ushort WatchdogCounter => _regs.State.WDT;

        /// <summary>
        /// Advance TMR0 by <paramref name="counts"/> source ticks, honouring the TMR0
        /// increment-inhibit window after a TMR0 write and the shared prescaler when it
        /// is assigned to TMR0 (OPTION PSA = 0).
        /// </summary>
        /// <param name="counts">
        /// Source ticks this instruction: instruction cycles in timer mode, or T0CKI edges in counter mode.
        /// </param>
        internal void UpdateTimer(int counts)
        {
            ref CpuStatePic16C5x s = ref _regs.State;

            if (s.DelayTimer > 0) // increment inhibited for a couple of cycles after a TMR0 write
            {
                int dt = s.DelayTimer;
                s.DelayTimer -= s.InstCycles;
                counts -= dt;
            }

            if (s.DelayTimer > 0 || counts <= 0)
                return;

            if ((s.OPTION & OptionBits.PSA) == 0)
            {
                // Prescaler assigned to TMR0 — every (2 << PS) ticks bumps TMR0.
                s.Prescaler += (ushort)counts;
                int rate = 2 << (int)(s.OPTION & OptionBits.PS); // 2 .. 256
                if (s.Prescaler >= rate)
                {
                    s.TMR0 += (byte)(s.Prescaler / rate);
                    s.Prescaler %= (ushort)rate; // overflow prescaler
                }
            }
            else
            {
                // Prescaler assigned to the WDT — TMR0 increments 1:1 with the source.
                s.TMR0 += (byte)counts;
            }
        }

        /// <summary>
        /// Advance the watchdog timer by <paramref name="counts"/>; on overflow either
        /// tick the postscaler (when the prescaler is assigned to the WDT) or reset the
        /// device. Skipped during CLRWDT (opcode 4) and SLEEP (opcode 3). The WDT is
        /// only updated at all when the CONFIG WDTE bit is set.
        /// </summary>
        /// <param name="counts">
        /// Instruction cycles elapsed.
        /// </param>
        internal void UpdateWatchdog(int counts)
        {
            ref CpuStatePic16C5x s = ref _regs.State;

            // CLRWDT (opcode 0x004) and SLEEP (opcode 0x003) do not advance the WDT.
            if (s.Opcode == 3 || s.Opcode == 4)
                return;

            ushort oldWdt = s.WDT;
            s.WDT = (ushort)(s.WDT - counts);

            // 18,000-tick (0x464F) timeout window: re-fold an underflow back in range.
            if (s.WDT > 0x464F)
                s.WDT = (ushort)(0x464F - (0xFFFF - s.WDT));

            if (((oldWdt != 0) && (oldWdt < s.WDT)) || (s.WDT == 0))
            {
                if ((s.OPTION & OptionBits.PSA) != 0)
                {
                    // Prescaler assigned to the WDT (postscaler): timeout after the rate.
                    s.Prescaler++;
                    if (s.Prescaler >= (1 << (int)(s.OPTION & OptionBits.PS))) // 1 .. 128
                    {
                        s.Prescaler = 0;
                        s.STATUS &= ~StatusBits.TO;
                        WatchdogReset();
                    }
                }
                else
                {
                    s.STATUS &= ~StatusBits.TO;
                    WatchdogReset();
                }
            }
        }

        /// <summary>
        /// Watchdog-timeout reset: set the sticky reset flags and re-run the narrow
        /// register reset (preserving STATUS's already-set bits, W, FSR, TMR0, and RAM).
        /// </summary>
        internal void WatchdogReset()
        {
            _regs.State.STATUS |= StatusBits.TO | StatusBits.PD
                                | StatusBits.Z | StatusBits.DC | StatusBits.C;
            _regs.ResetCore();
            _regs.State.CONFIG = _tempConfig; // reset_regs: CONFIG = temp_config
        }

        /// <summary>
        /// Drive the RTCC / T0CKI external clock-input pin. In counter mode (OPTION
        /// T0CS = 1) a selected edge (per OPTION T0SE) increments the pending external
        /// edge count, which feeds TMR0 on the next instruction.
        /// </summary>
        /// <param name="state">
        /// New pin level (0 or non-zero).
        /// </param>
        public void SetT0CKI(int state)
        {
            ref CpuStatePic16C5x s = ref _regs.State;

            if ((s.OPTION & OptionBits.T0CS) != 0 && state != s.Rtcc)
            {
                bool t0se = (s.OPTION & OptionBits.T0SE) != 0;
                // T0SE=1 counts falling edges; T0SE=0 counts rising edges.
                if ((t0se && state == 0) || (!t0se && state != 0))
                    s.CountCycles++;
            }
            s.Rtcc = state;
        }
    }
}
