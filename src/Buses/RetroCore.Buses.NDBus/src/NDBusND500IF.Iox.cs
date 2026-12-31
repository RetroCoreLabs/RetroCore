//
// SPDX-License-Identifier: MIT
// Copyright (c) 1985-2026 Ronny Hansen
// RetroCore Labs — https://github.com/RetroCoreLabs
// RetroCore -- Emulating yesterday's technology with today's code
//

#define DEBUG_DETAIL

using System;
using RetroCore.SystemBus.Memory; using RetroCore.Abstractions.Chips; using RetroCore.Buses.NDBus.Memory; using RetroCore.CPU.ND500.SharedMemory;
using RetroCore.CPU.ND500;
using RetroCore.CPU.ND500.Servicer;
using RetroCore.Buses.NDBus.SharedMemory;
using RetroCore.Common; using RetroCore.CPU.ND100.Lib;

namespace RetroCore.Buses.NDBus
{
    // What the ND-100 reads and writes with IOX.
    public partial class NDBusND500IF
    {
        // ── 3022-side DATAX register (carried to the 5015 on the DBU pairs) ──
        private ushort csDataX;          // last DATAX value (LLOW5 write)

        /// <inheritdoc/>
        public override ushort Read(int address) => ReadRegister(address, peek: false);

        /// <inheritdoc/>
        public override ushort Peek(int address) => ReadRegister(address, peek: true);

        /// <summary>
        /// The one place where a register number is turned into a word, for a read and for a look.
        /// </summary>
        /// <param name="address">
        /// The register number.
        /// </param>
        /// <param name="peek">
        /// True for a look: nothing in the card changes and nothing is logged.
        /// </param>
        /// <returns>
        /// The word.
        /// </returns>
        private ushort ReadRegister(int address, bool peek)
        {
            Register r = (Register)address;
            ushort value = 0;

            // Check test mode


            switch (r)
            {
                case Register.ReadMarX2:
                    // Read MAR (requires 2 reads for 24-bit value)
                    // First read: low 16 bits, second read: high 8 bits
                    if (mar_read_ff)
                    {
                        // second read, high 8 bit of 24 bit
                        value = (ushort)((mar >> 16) & 0xFF);
                    }
                    else
                    {
                        // First read, lower 16 of 24 bit
                        value = (ushort)(mar & 0xFFFF);
                    }
                    if (!peek) mar_read_ff = !mar_read_ff;

                    break;

                case Register.ReadStatusRegister:
                    // Build status register
                    /*
					WriteStatus(0);
					if (isBusy) statusRegister |= (ushort)StatusRegisterBits.ND500Busy;
					if (isFinished) statusRegister |= (ushort)StatusRegisterBits.ND500Finished;
					if (isLocked) statusRegister |= (ushort)StatusRegisterBits.InterfaceLocked;
					*/
                    value = (ushort)statusRegister;
                    break;

                case Register.ReadControlRegister:
                    if (!isLocked || isTestMode)
                        value = (ushort)controlRegister;
                    break;

                case Register.MasterClear:
                    if (!isLocked && isTestMode)
                    {
                        // In test mode: Read DATA (low 16 bits)
                        value = (ushort)(dataRegister & 0xFFFF);
                    }
                    else if (!isTestMode && !peek)
                    {
                        // MCLR5 strobe fires on IOX READ too - trace-proven 2026-07-16
                        // ("Read from MasterClear" in the 5MCLE sequence; carve: AAT 6; IOXT).
                        if (nd500Cpu != null)
                        {
                            nd500Cpu.Reset();
                        }
                        SetInterruptBit(false);
                        Reset();
                        // MCLR5 = "restart microcode CS 0": rerun the real init
                        // path to IDLE on an attached microword engine.
                        MicrowordMicroStart();
                    }
                    break;

                case Register.ReadTagIn:
                    if (!isTestMode)
                    {
                        value = tagInRegister;
                    }
                    else if (!isLocked)
                    {
                        // Test mode: Read UPPER-LIM (HL register)
                        value = (ushort)(ReadCpuRegister(IND500Cpu.ND500Register.HL) & 0xFFFF);
                    }
                    break;

                case Register.ReadLowerLimit:
                    if (!isLocked && isTestMode)
                    {
                        // Test mode: Read LOWER-LIM (LL register)
                        value = (ushort)(ReadCpuRegister(IND500Cpu.ND500Register.LL) & 0xFFFF);
                    }
                    break;

                case Register.SetLock:
                    // SLOC5/UNLC5 are STROBES: the live trace (2026-07-16) proves
                    // SINTRAN's WRTAG/WRDAT helpers execute UNLC5 as an IOX READ
                    // ("Read from ReleaseLock value 1" in the control-store load loop).
                    // Returning state WITHOUT strobing left the interface locked
                    // through the whole CS load -> every LCON5 write was ignored
                    // (locked+not-test) -> load/verify failed -> ECSLOAD forever
                    // ("Loading Control Store" hang). The strobe must fire on read
                    // AND write. Return value: prior lock state (diagnostic).
                    value = isLocked ? (ushort)1 : (ushort)0;
                    if (!peek) SetStatusBits(StatusRegisterBits.InterfaceLocked);
                    break;

                case Register.ReleaseLock:
                    value = isLocked ? (ushort)1 : (ushort)0;
                    if (!peek) ClearStatusBits(StatusRegisterBits.InterfaceLocked);
                    break;
            }

#if DEBUG_DETAIL
            if (!peek) Log($"Read from {r} value {Numeric.Num2Str(value)}");
#endif
            return value;
        }

        public override void Write(int address, ushort value)
        {
            Register r = (Register)address;

#if DEBUG_DETAIL
            Log($"Write to {r} value {Numeric.Num2Str(value)}");
#endif

            // Bug B trace (opt-in): every IOX write, with the pre-write mode/lock context.
            // STATUS shown via the [Flags] enum ToString so the bits are human-readable (Ronny's ask).
            Trace3022($"W {r}(offs{address})=0x{value:X4} [lock={(isLocked ? 1 : 0)} test={(isTestMode ? 1 : 0)} STATUS=0x{(ushort)statusRegister:X4} ({statusRegister})]");

            switch (r)
            {
                case Register.LoadMarX2:
                    // Write MAR (requires 2 writes for 24-bit value), MS PART FIRST
                    // per the carve (section 3.2 "Load MAR - 2 writes, MS first" and
                    // the ACT50 sequence: step 1 A:=5MBBANK, step 2 A:=message address).
                    // The read side (RMAR5) is LS first - the two directions differ.
                    if (mar_write_ff)
                    {
                        // Second write: low 16 bits
                        mar = (mar & 0xFFFF0000) | value;
                    }
                    else
                    {
                        // First write: high 8 bits (bank; only bits 0-7 of a 24-bit address)
                        mar = (mar & 0x0000FFFF) | ((uint)(value & 0xFF) << 16);
                    }
                    // Trace the MAR build: which half this write landed in (the ff phase
                    // BEFORE the toggle) and the resulting 24-bit mar. A desynced ff phase
                    // would swap bank/addr and mis-point the servicer (Bug B suspect).
                    Trace3022($"  MARBUILD half={(mar_write_ff ? "LS" : "MS")} wrote=0x{value:X4} -> mar=0x{mar:X6}");
                    mar_write_ff = !mar_write_ff;
                    break;

                case Register.LoadStatusRegister:
                    if (!isLocked && isTestMode)
                    {
                        // LSTA5: bits 0, 5, 9 and 15 are NOT writable (TST26 / carve
                        // section 4). Bit 0 mirrors CONTROL bit 0, bit 5 is the lock,
                        // bit 9 is the micro-clock state, bit 15 mirrors CONTROL bit 15.
                        const ushort LSTA5_WRITABLE = unchecked((ushort)~0x8221); // ~(bit15|bit9|bit5|bit0)
                        lock (_statusLock) // atomic masked RMW (R2-1)
                        {
                            statusRegister = (StatusRegisterBits)(
                                ((ushort)statusRegister & 0x8221) | (value & LSTA5_WRITABLE));
                        }
                        UpdateLevel12Output(); // re-evaluate the line (LSTA5 can't touch bit 0, but harmless)
                    }
                    break;

                case Register.LoadControlRegister:
                    if (!isLocked || isTestMode)
                    {
                        controlRegister = (ControlWordBits)value;

                        // STATUS bit 0 = "interrupt enabled" and bit 15 mirror CONTROL
                        // bits 0/15 (carve section 4 STATUS bit map, grade MANUAL).
                        // This is what lets UpdateLevel12Output see the int-enable
                        // the driver wrote with LCON5 (ACT50 writes CONTROL=5).
                        if ((value & 0x0001) != 0)
                            SetStatusBits(StatusRegisterBits.InterruptEnabled);
                        else
                            ClearStatusBits(StatusRegisterBits.InterruptEnabled);
                        if ((value & 0x8000) != 0)
                            SetStatusBits((StatusRegisterBits)0x8000);
                        else
                            ClearStatusBits((StatusRegisterBits)0x8000);

                        // R2-8: ANY LCON5 bit-0 change re-evaluates the level-12 line so a held
                        // (un-IDENTed) request re-asserts on re-enable and drops on disable -
                        // hold-until-IDENT. Runs on every LCON5 write, not just the activate.
                        UpdateLevel12Output();

                        // Handle programmed clear
                        if ((controlRegister & ControlWordBits.ND500ProgrammedClear) != 0)
                        {
                            if (nd500Cpu != null)
                            {
                                nd500Cpu.Reset();
                            }
                            // Programmed clear restarts a microword engine the
                            // same way MCLR5 does (CS 0 -> init path -> IDLE).
                            MicrowordMicroStart();
                        }

                        // Handle activate operation
                        if ((controlRegister & ControlWordBits.ActivateND500Operation) != 0)
                        {
                            // Per hardware docs: "Bit 2 - Activate ND-500 operation (and lock the communication)"
                            // Lock the interface while ND-500 is running
                            SetStatusBits(StatusRegisterBits.InterfaceLocked);

                            // Clear finished. BUSY is NOT set here: SINTRAN's WRTAG
                            // helper wraps EVERY TAG strobe in LCON5:=44B, and setting
                            // busy on each left it stuck (live trace 2026-07-16 second
                            // run: idle RSTA5 polls returned $204 = 5CLOST+BUSY; the
                            // gate doc demands idle STATUS 0). Busy is managed by the
                            // message engine (set + cleared around real work).
                            ClearStatusBits(StatusRegisterBits.ND500Finished);

                            // R2-9: re-evaluate the line ONLY - a new activate clears Finished
                            // but must NOT clear a pending, unacknowledged level-12 request.
                            UpdateLevel12Output();

                            Trace3022($"  ACTIVATE mar=0x{mar:X6} (word)={(mar & 0xFFFFFF)} ctrl=0x{value:X4}");
                            ExecuteND500Operation();
                        }
                    }
                    break;

                case Register.MasterClear:
                    if (!isTestMode)
                    {
                        // Master clear strobe - available in BOTH not-test decodes
                        // (locked AND unlocked; four-mode table, carve 3.2). BYTE-PROVEN:
                        // the FUNCS 5MCLE body (035B MASTER-CLEAR, @153304B) issues
                        // "AAT 6; IOXT" with NO SLOC5 before it - requiring the lock here
                        // made SINTRAN's master clear a silent no-op and left 5CLOST
                        // stuck, hanging every command in "Loading Control Store".
                        if (nd500Cpu != null)
                        {
                            nd500Cpu.Reset();
                        }
                        SetInterruptBit(false);
                        Reset();
                        // MCLR5 = "restart microcode CS 0": rerun the real init
                        // path to IDLE on an attached microword engine.
                        MicrowordMicroStart();
                    }
                    else if (!isLocked)
                    {
                        // Test mode: Load DATA (low 16 bits)
                        dataRegister = (dataRegister & 0xFFFF0000) | value;
                    }
                    break;

                case Register.Terminate:
                    if (microwordAdapter != null && !isTestMode)
                    {
                        // Only the terminate line to the ND-500 (3022 sheet 6, 15H). The lock, busy and finished stay: the
                        // microprogram unlocks (sheet 3, 18A), and SINTRAN waits for it (XTER500). If it does not come,
                        // SINTRAN gives a master clear.
                        microwordAdapter.OnTerminate();
                    }
                    else if (isLocked && !isTestMode)
                    {
                        // Terminate operation: always release the lock + activate bit.
                        bool completionPending = isFinished; // captured BEFORE we touch status
                        ClearStatusBits(StatusRegisterBits.InterfaceLocked);
                        controlRegister &= ~ControlWordBits.ActivateND500Operation;
                        ClearStatusBits(StatusRegisterBits.ND500Busy);

                        // TERM5 must only RE-AFFIRM an existing completion, never MANUFACTURE one.
                        // For a real ND500 MESSAGE, SetOperationComplete has already set
                        // ND500Finished before TERM5, so TERM5 re-affirms it and raises its OWN
                        // (second) level-12 pulse (S1 finding: two interrupts per message).
                        // But for a BARE unlock with NO pending completion (SINTRAN's XTER500 /
                        // XACT500 driving the ND-500 during the CONTROL-STORE LOAD), the interface
                        // is locked-but-not-finished; synthesizing ND500Finished here left the
                        // finished bit STUCK through the CS-load and hung SINTRAN in an infinite
                        // LCON5/TERM5/LSTA5 retry (root-caused 2026-07-19 via the carve + 3022
                        // RegisterTrace). The CS-LOAD-TRACE doc's healthy STATUS timeline is
                        // $004/$024/$200/$0 - it NEVER shows $0008. So only re-affirm/latch when a
                        // completion was already pending.
                        if (completionPending)
                        {
                            SetStatusBits(StatusRegisterBits.ND500Finished);
                            LatchLevel12Request();
                        }
                    }
                    else if (!isLocked && isTestMode)
                    {
                        // Test mode: Load DATA (high 16 bits)
                        dataRegister = (dataRegister & 0x0000FFFF) | ((uint)value << 16);
                    }
                    break;

                case Register.WriteTagOut:
                    if (!isTestMode)
                    {
                        // LTAG5 (offset 11): the ND-100 writes a TAG-IN strobe code that
                        // lands on the 5015 (carve 10.1). NOT the TAG-OUT direction -
                        // TAG-OUT is driven by the ND-500 microcode (see OnND500WritesTag).
                        ProcessTagIn(value);
                    }
                    else if (!isLocked)
                    {
                        // Test mode: Load UPPER-LIM (HL register)
                        WriteCpuRegister(IND500Cpu.ND500Register.HL, value);
                    }
                    break;

                case Register.WriteDataX:
                    // The DATAX value feeds the 5015 (DICLK1/DIEN route it to the CDB) -
                    // capture it for the control-store engine in every mode (trace-proven:
                    // the loader writes DATAX in the WRTAG lock/unlock cycle).
                    csDataX = value;
                    if (isLocked && !isTestMode)
                    {
                        // Write DATAX (extended data)
                        dataRegister = (dataRegister & 0x0000FFFF) | ((uint)value << 16);
                    }
                    else if (!isLocked && isTestMode)
                    {
                        // Test mode: Load LOWER-LIM (LL register)
                        WriteCpuRegister(IND500Cpu.ND500Register.LL, value);
                    }
                    break;

                case Register.WriteData:
                    // CLKD5 = "clock DATA" STROBE: when the 5015 DATA-OUT is enabled
                    // (DUEN/EDUTEN), this clocks the enabled data - the control-store
                    // read-back part - into the 3022 DATA register, where the loader's
                    // test-mode DATA read (offset 6) picks it up for the verify
                    // compare (trace-proven sequence: CSCNT(read) -> DUEN -> EDUTEN ->
                    // CLKD5 -> LCON5:=28 -> read DATA). The written value is a don't-care.
                    if (controlII.TryClockDataOut(out ushort dataOutValue))
                    {
                        dataRegister = (dataRegister & 0xFFFF0000) | dataOutValue;
                    }
                    else if (isLocked)
                    {
                        // Write DATA (low 16 bits) - used for DMA data transfers
                        dataRegister = (dataRegister & 0xFFFF0000) | value;
                    }
                    break;

                case Register.SetLock:
                    // SLOC5 (014 oct): set the interface lock (STATUS bit 5).
                    // SINTRAN enable sequence step 4 (carve 5.3): LCON5=10, LSTA5=0,
                    // LCON5=1, SLOC5. Value on the bus is unused - it is a strobe.
                    SetStatusBits(StatusRegisterBits.InterfaceLocked);
                    break;

                case Register.ReleaseLock:
                    // UNLC5 (016 oct): release the interface lock (STATUS bit 5).
                    // 5MCST step 1 (carve 9.1): UNLC5, LCON5=40, RETG5=2.
                    ClearStatusBits(StatusRegisterBits.InterfaceLocked);
                    break;
                case Register.ReturnGate:
                {
                    // RETG5 - Return Gate / Microclock Control
                    // Used by SINTRAN 5MCST (Micro Stop) routine during boot and forced termination
                    //
                    // Bit 1 (0x02) = Microclock Stop command
                    // This halts the ND-500 microcode execution and sets 5CLOST status bit

                    if ((value & (ushort)ReturnGateBits.MicroclockStop) != 0)
                    {
                        // Microclock STOP command
                        // Sets status bits that SINTRAN will observe on next poll.
                        // No explicit CPU halt call needed - SINTRAN doesn't wait for confirmation.
                        // In real hardware, this physically stops the microclock.
                        // The ND-500 CPU emulator should check ND500MicroClockStopped during execution.
                        SetStatusBits(StatusRegisterBits.ND500MicroClockStopped);  // Set 5CLOST (bit 9)
                        ClearStatusBits(StatusRegisterBits.ND500Busy);              // Clear busy
                        ClearStatusBits(StatusRegisterBits.InterfaceLocked);        // Unlock interface

                        Trace3022($"  RETG5 STOP (0x{value:X2}) -> 5CLOST SET");
#if DEBUG_DETAIL
                        Log($"RETG5: Microclock STOP command (0x{value:X2}) - 5CLOST set");
#endif
                    }
                    else
                    {
                        // RETG5 with the STOP bit CLEAR = restart the micro clock.
                        // BYTE-PROVEN: the FUNCS MPSTA body (025B MICRO-START, @153006B-
                        // 153011B) ends with "SAA 0; AAT 17; IOXT" - RETG5 := 0 is what
                        // brings the CPU back after LOAD-CONTROL-STORE. Ignoring this
                        // write left 5CLOST stuck and every MON-60 command returned
                        // ECSLOAD ("Loading Control Store" ... "Error in loading Control
                        // Store" on the live machine).
                        ClearStatusBits(StatusRegisterBits.ND500MicroClockStopped); // Clear 5CLOST

                        // MICRO-START is when a freshly loaded control store takes effect -
                        // derive the 3RMICV reply from it (ND500 Task #16 counterpart).
                        DeriveMicroVersionFromControlStore();

                        // A microword engine restarts from CS 0 at micro-start
                        // (whether RETG5 resumes or restarts is not doc-settled;
                        // CS 0 is the only defined entry - see the adapter docs).
                        MicrowordMicroStart();

                        Trace3022($"  RETG5 RESTART/MICRO-START (0x{value:X2}) -> 5CLOST CLEARED");
#if DEBUG_DETAIL
                        Log($"RETG5: Microclock RESTART (0x{value:X2}) - 5CLOST cleared");
#endif
                    }
                }
                break;
            }


        }
    }
}
