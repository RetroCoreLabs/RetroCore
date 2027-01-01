//
// SPDX-License-Identifier: MIT
// Copyright (c) 1985-2026 Ronny Hansen
// RetroCore Labs — https://github.com/RetroCoreLabs
// RetroCore -- Emulating yesterday's technology with today's code
//

using RetroCore.CPU.Microcode.ND500UC.PrefetchBoard;
using static RetroCore.CPU.Microcode.ND500UC.BusSelect;

namespace RetroCore.CPU.Microcode.ND500UC
{
    /// <summary>
    /// The trap board: takes the trap entry when a status bit asks for it, and keeps the status of the running program
    /// (the ST and K commands of the microword).
    /// </summary>
    internal sealed class TrapBoard
    {
        private const uint S1FloatingUnderflow = 1u << 13;
        private const uint S1FloatingOverflow = 1u << 14;

        private readonly CpuND500UC _cpu;
        private readonly Registers _regs;
        private readonly PrefetchControl _prefetch;

        internal TrapBoard(CpuND500UC cpu)
        {
            _cpu = cpu;
            _regs = cpu.Regs;
            _prefetch = cpu.Prefetch;
        }

        /// <summary>
        /// The bits of status register 2 that trap in the word where they come, without a sample point: index scaling error, illegal
        /// instruction code, illegal operand specifier, instruction sequence error, the two failures and the processor fault (5109 sheet 5,
        /// gate 26H, NMI).
        /// </summary>
        private const uint TrapsAtOnce = (uint)(S2TrapStatus.IndexScalingError | S2TrapStatus.IllegalInstructionCode
            | S2TrapStatus.IllegalOperandSpecifier | S2TrapStatus.InstructionSequenceError | S2TrapStatus.InstructionFailure
            | S2TrapStatus.DataFailure | S2TrapStatus.ProcessorFault);

        /// <summary>
        /// The outside requests: input/output, activate, terminate, message and power fail. They are lines, read through status register 2
        /// (5109 sheet 6, 5C), so neither D,S2 nor D,TRAPCLR changes them. Together they are XTRQ, the condition COND,TRAP. The course book
        /// calls bits 4 and 7 "Not used" (NEC-01, 3.17.3); the drawing has the lines, and nothing here drives them.
        /// </summary>
        internal const uint OutsideRequests = (uint)(S2TrapStatus.MicrocodePrivateBit4 | S2TrapStatus.ActivateFromNd100
            | S2TrapStatus.TerminateFromNd100 | S2TrapStatus.NotUsedBit7 | S2TrapStatus.PowerFail);

        /// <summary>
        /// The bits of status register 2 that D,TRAPCLR clears: the two failures (5109 sheet 5, 15G and 10H). The error bits have
        /// their clear input tied off (sheet 4, 28H; sheet 6, 18H), and the microprogram takes them away with D,S2 (011352B, 011367B).
        /// </summary>
        private const uint ClearedByTrapClear = (uint)(S2TrapStatus.InstructionFailure | S2TrapStatus.DataFailure);

        /// <summary>
        /// Bits 9 to 29 of status register 1: each traps when the same bit of the trap enable register is on
        /// (5109 sheet 5, gates 28E to 30D; NEC-01, 3.17.2).
        /// </summary>
        private const uint EnabledByTe = 0x3FFFFE00;

        /// <summary>
        /// Bits 30 and 31, the time-out and the error of a disabled process switch. They have no enable bit (5109 sheet 5, gate 27E).
        /// </summary>
        private const uint SwitchFaults = 0xC0000000;

        /// <summary>
        /// A trap condition of status register 1 is on and enabled, or there is an outside request, at a sample point.
        /// <para>While a program has the process switch disabled (SOLO) they are held back, until the time-out or the error comes
        /// (5109 sheet 6, gate 17F, TDIS; "ignorable trap conditions are ignored in SOLO-TUTTI sequences", ND-05.009.4, 6.5.4).</para>
        /// </summary>
        private bool TrapAtSample()
        {
            if (!_regs.LastWordSampled)
            {
                return false;
            }

            uint status = _regs.S1;
            if (_regs.RequestWasForNext)
            {
                // The prefetch asked for the operand of the next instruction in that word, and the bits belong to it (ATDLY into 25F: ATRVAL
                // and DAZVAL, 5109 sheet 4). They trap after that instruction.
                status &= ~(uint)S1Status.AddressTrapRead;
                if (!_regs.ProgramAtZero)
                {
                    status &= ~(uint)S1Status.AddressZeroAccess;
                }
            }

            if ((status & ((_regs.Te & EnabledByTe) | SwitchFaults)) == 0 && (_regs.S2 & OutsideRequests) == 0)
            {
                return false;
            }

            return !HeldBack;
        }

        private bool HeldBack => (_regs.S1 & (uint)S1Status.ProcessSwitchDisable) != 0 && (_regs.S1 & SwitchFaults) == 0;

        /// <summary>
        /// Looks at the trap conditions before a microword and goes to the trap entry when one of them forces it.
        /// </summary>
        /// <returns>True when the trap entry is the next word.</returns>
        internal bool Sample()
        {
            // The trap gate (23G, 5019 sheet 5) clocks the flip-flop of the trap (16H), and that flip-flop takes nothing while the latch LTRAP
            // (14H) is on. So a condition that is on already does not trap again, and what comes while a trap is latched is lost. A data failure
            // is one more input of that gate; only the ND-500/2 has a way for it straight to the latch (SETDF, 5109 sheet 5). The trap switches
            // nothing off: the trap system stays on, and D,TRAPCLR takes the latch away.
            uint now = _regs.TrapOnOff != 0 ? _regs.S2 & TrapsAtOnce : 0;
            uint before = _regs.TrapGateBefore;
            _regs.TrapGateBefore = now;
            bool gate = now != 0 ? before == 0 : _regs.TrapOnOff != 0 && TrapAtSample();
            if (!_regs.TrapLatched && gate)
            {
                LatchTrapInformation(now);
                _prefetch.Board.Trapped();
                _regs.TrapLatched = true;
                _regs.TrapForces++;
                _cpu.State.Mpc = CpuND500UC.TrapForcedEntry;
                _cpu.State.JmpmapStalled = false;
                return true;
            }

            return false;
        }

        /// <summary>
        /// D,TSBIND (TFCK): sets the TSB flag. The strobe goes to the preset input of the flip-flop (18H, 5019 sheet 6), so the value on the bus
        /// does not count. The microprogram does it in one place (012155B).
        /// </summary>
        internal void SetTsbFlag()
        {
            _regs.TsbFlag = true;
        }

        /// <summary>
        /// The clock of the TSB flag at the end of a word with PRF,EOP. The flag goes off, but not when a request met a data fault (DFLT): then the
        /// instruction is started again.
        /// </summary>
        internal void ClockTsbFlag()
        {
            if ((_regs.S2 & (uint)S2TrapStatus.DataFailure) == 0)
            {
                _regs.TsbFlag = false;
            }
        }

        /// <summary>
        /// The conditions of status register 2 that are on from the start of the word they stop, so that the prefetch stops before it clocks P.
        /// </summary>
        /// <remarks>
        /// They have one register (28H, 5109 sheet 4), which is clocked when a word is loaded or by D,S2. The trap (SYTR) gives WARN and
        /// EPSTOP, and that stops the oscillator of the prefetch (5104 sheet 5). The trap routine shows that P has not moved: it takes P for these
        /// three as it is, and looks at PEOP only for an index scaling error, which comes later in the word (011071B to 011076B).
        /// 003013B and 003023B set one of them in the word before the PRF,EOP in 000266B.
        /// </remarks>
        private const uint StopsPrefetchAtOnce = (uint)(S2TrapStatus.IllegalInstructionCode | S2TrapStatus.IllegalOperandSpecifier
            | S2TrapStatus.InstructionSequenceError);

        /// <summary>
        /// Fills the trap information register (22G, 5109 sheet 6), and gives P the clock it still gets in the word that is stopped.
        /// </summary>
        /// <param name="now">The conditions of status register 2 that trap in the word where they come.</param>
        private void LatchTrapInformation(uint now)
        {
            // While the word of a JMPMAP waits for an instruction there is no next word. Else it is the one the sequencer has the address of.
            ref readonly Microword stopped = ref _cpu.Cache.Words[_cpu.State.Mpc];
            bool stoppedAtEop = !_cpu.State.JmpmapStalled && stopped.Prf == Control2.PrfEop;

            if (stoppedAtEop)
            {
                ClockTsbFlag();                             // MIRCLK, which a trap does not stop
            }

            // An illegal operand gets to status register 2 one word later than the other conditions (14C and 28H, 5109 sheet 4): the word that is
            // not run here is W, and the stopped one would be the word after it. That word is not known here, so PEOP is left out; the trap routine
            // does not read it for an illegal operand (011071B).
            bool illegalOperand = _prefetch.Board.TrapsNextWord && (now & (uint)S2TrapStatus.IllegalOperandSpecifier) != 0;
            _regs.TrappedAtEop = illegalOperand ? stoppedAtEop : _regs.LastWordHadEop;
            stoppedAtEop &= !illegalOperand;

            _regs.TrapInf = Collect(_regs.TrappedAtEop, stoppedAtEop);

            // Inside an instruction P does not move, and the microprogram starts it again at P (011377B). But a stopped word with PRF,EOP
            // still clocks P, unless the trap is one that can be switched off or a data fault on a write (PCINH: gate 12G, 5109 sheet 5),
            // or the prefetch was stopped from the start of the word. While a program page is missing the prefetch has no next instruction to take:
            // the bytes it waits for belong to this one or are the next one. The routine for that fault starts again at P (011377B) and never at saved P.
            // The flip-flop that stops it (16H, AFTER, 5019 sheet 5) takes TOFF at the edge of the sampled condition. With the process switch disabled, TOFF lets go by the same error bit
            // that this condition has just set, so it is still held at that edge. The drawing leaves the two a race; Norsk Data's test program (DESMODUR, TRAP-N-7) expects that P is clocked.
            bool heldAtTheEdge = now != 0 && (_regs.S1 & (uint)S1Status.ProcessSwitchDisable) != 0;
            bool clockStops = (TrapAtSample() && !heldAtTheEdge) || (now & (StopsPrefetchAtOnce | (uint)S2TrapStatus.InstructionFailure)) != 0
                || ((now & (uint)S2TrapStatus.DataFailure) != 0 && _regs.LastRequestWasWrite);
            if (stoppedAtEop && !clockStops)
            {
                _prefetch.ClockStoppedEndOfOperation(stopped.SpareBit != 0);
            }
        }

        /// <summary>
        /// What a word reads from the trap information register (26B, 5019 sheet 6). The gate 12H clocks it in each microword, but not while a trap is latched.
        /// </summary>
        /// <param name="wordHasEop">
        /// The word that reads has PRF,EOP.
        /// </param>
        /// <returns>
        /// The value from the trap, or without a trap that of the word before and this one.
        /// </returns>
        internal TrapInformation Information(bool wordHasEop)
        {
            return _regs.TrapLatched ? _regs.TrapInf : Collect(_regs.LastWordHadEop, wordHasEop);
        }

        private TrapInformation Collect(bool endOfOperation, bool nextHasEop)
        {
            TrapInformation bits = TrapInformation.None;
            if (endOfOperation)
            {
                bits |= TrapInformation.EndOfOperation;
            }

            if (_regs.LastRequestWasWrite)
            {
                bits |= TrapInformation.Write;
            }

            if (!_regs.TraceIgnored)
            {
                bits |= TrapInformation.TraceCounts;
            }

            if (_regs.LastRequestWasAlternative)
            {
                bits |= TrapInformation.Alternative;
            }

            if (nextHasEop)
            {
                bits |= TrapInformation.StoppedAtEndOfOperation;
            }

            if (_prefetch.Board.LoopEnded)
            {
                bits |= TrapInformation.Loop;
            }

            if ((_regs.S2 & OutsideRequests) == 0)
            {
                bits |= TrapInformation.NoOutsideRequest;
            }

            if (_regs.RequestWasForNext)
            {
                bits |= TrapInformation.AddressTrapIsNext;
            }

            return bits;
        }

        /// <summary>
        /// The bits of status register 1 in the register of the trace traps (27F, 5109 sheet 4).
        /// </summary>
        private const uint TraceRegister = (uint)(S1Status.SingleInstructionTrap | S1Status.BranchTrap | S1Status.CallTrap
            | S1Status.AddressTrapFetch);

        /// <summary>
        /// The bits of status register 1 that have a register of their own on the trap board, written with D,XST1 (NEC-01, 3.17.2): 27F and 26F
        /// on 5109 sheet 4, and 20E on sheet 6. D,S1 does not reach them.
        /// </summary>
        private const uint HardwareStatus1 = TraceRegister | (uint)(S1Status.AddressTrapRead | S1Status.AddressTrapWrite
            | S1Status.AddressZeroAccess) | SwitchFaults;

        /// <summary>
        /// D,S1 (ASTSW): writes the bits that D,XST1 does not.
        /// </summary>
        /// <param name="value">
        /// The value on the bus.
        /// </param>
        internal void WriteStatus1(uint value)
        {
            if ((value & (uint)S1Status.ProcessSwitchDisable) == 0)
            {
                EndSwitchCount();
            }

            _regs.S1 = (_regs.S1 & HardwareStatus1) | (value & ~HardwareStatus1);
        }

        /// <summary>
        /// D,XST1 (XASTSW): writes bits 17-19, 21-24 and 30-31.
        /// </summary>
        /// <param name="value">
        /// The value on the bus.
        /// </param>
        internal void WriteHardwareStatus1(uint value)
        {
            if (_regs.TraceIgnored)
            {
                value &= ~TraceRegister;                    // 27G is off, and the clock turns it on again
                _regs.TraceIgnored = false;
            }

            bool before = EnabledAddressBit;
            _regs.S1 = (_regs.S1 & ~HardwareStatus1) | (value & HardwareStatus1);
            _regs.DataAtZero = (value & (uint)S1Status.AddressZeroAccess) != 0;
            ShowAddressZero();
            LatchAddressTrap(before);
        }

        /// <summary>
        /// D,TE (TECLK): writes the trap enable register.
        /// </summary>
        /// <param name="value">
        /// The value on the bus.
        /// </param>
        internal void WriteEnable(uint value)
        {
            bool before = EnabledAddressBit;
            _regs.Te = value;
            LatchAddressTrap(before);
        }

        /// <summary>
        /// D,TRAPONOFF (TONOFF): switches the trap system on or off. While it is off TCL holds the address trap flip-flops cleared (11D, 5109
        /// sheet 5, and 22F on sheet 4).
        /// </summary>
        /// <param name="value">
        /// The value on the bus.
        /// </param>
        internal void WriteOnOff(uint value)
        {
            _regs.TrapOnOff = value;
            if (value == 0)
            {
                ClearAddressWait();
            }
        }

        /// <summary>
        /// Bits 22 to 24 of status register 1: read or write in the watched area, and address zero.
        /// </summary>
        private const uint DataAddressBits = (uint)(S1Status.AddressTrapRead | S1Status.AddressTrapWrite | S1Status.AddressZeroAccess);

        // The gate 26E (5109 sheet 4), without the index scaling error: that one stops the requests of the prefetch by itself (SCE).
        private bool EnabledAddressBit => (_regs.S1 & _regs.Te & DataAddressBits) != 0;

        // 15H takes the edge of 26E, when the trap system is on and no program has the process switch disabled (TOFF).
        private void LatchAddressTrap(bool before)
        {
            if (!before && EnabledAddressBit && _regs.TrapOnOff != 0 && !HeldBack)
            {
                _regs.EnabledAddressTrapMet = true;
            }
        }

        // The address zero bit has a half for data and a half for the program (26G, 5109 sheet 4).
        private void ShowAddressZero()
        {
            if (_regs.DataAtZero || _regs.ProgramAtZero)
            {
                _regs.S1 |= (uint)S1Status.AddressZeroAccess;
            }
            else
            {
                _regs.S1 &= ~(uint)S1Status.AddressZeroAccess;
            }
        }

        /// <summary>
        /// The wait XADWT (20F, 5109 sheet 4): an instruction that met an enabled address trap has ended, and the prefetch gets no data for
        /// the next one (9H and 9C, sheet 2). Requests of the microprogram go on.
        /// </summary>
        internal bool PrefetchDataWaits => _regs.EnabledAddressTrapMet && _regs.AddressBitsAreOld;

        /// <summary>
        /// The clock of 16G (5109 sheet 4), in each microword: the word has PRF,EOP. The wait XADWT keeps it on.
        /// </summary>
        /// <param name="endsOperation">
        /// The word has PRF,EOP.
        /// </param>
        internal void ClockEndOfOperation(bool endsOperation)
        {
            _regs.AddressBitsAreOld = endsOperation || PrefetchDataWaits;
        }

        /// <summary>
        /// ADWCLR, or a clear of the trap system (TAOCLR, 5109 sheet 4): takes the wait away, and what 13F holds of the program.
        /// </summary>
        internal void ClearAddressWait()
        {
            _regs.EnabledAddressTrapMet = false;
            _regs.FetchedInArea = false;
            _regs.FetchedAtZero = false;
        }

        // The limit comparators and the choice between inside and outside (5108 sheet 4; 24F, 5109 sheet 4). Both have the same tie for "equal", and the tie is in the backplane. LL is not in the
        // area and HL is: ND-05.009.4, 6.5.3, and the addresses that Norsk Data's test program DESMODUR expects a trap for (TRAP-1). The course book (NEC-01, 3.17.6) has it the other way round.
        private bool IsWatched(uint address)
        {
            bool overLow = _regs.Ll < address;
            bool upToHigh = address <= _regs.Hl;
            return _regs.WatchesOutsideLimits ? overLow || upToHigh : overLow && upToHigh;
        }

        /// <summary>
        /// The address traps for data (25G, 26G and 26F, 5109 sheet 4). Only the first address of an access counts.
        /// </summary>
        /// <param name="address">
        /// The logical address of a request.
        /// </param>
        /// <param name="write">
        /// The request is a write.
        /// </param>
        internal void CheckDataAddress(uint address, bool write)
        {
            bool before = EnabledAddressBit;
            if (_regs.AddressBitsAreOld)
            {
                // ACLR: the first request after the end of an instruction. The wait keeps the flip-flop on.
                _regs.S1 &= ~(uint)(S1Status.AddressTrapRead | S1Status.AddressTrapWrite);
                _regs.DataAtZero = false;
                ShowAddressZero();
                _regs.AddressBitsAreOld = _regs.EnabledAddressTrapMet;
                before = false;
            }

            if (address == 0)
            {
                _regs.DataAtZero = true;
                _regs.S1 |= (uint)S1Status.AddressZeroAccess;
            }

            // There is one comparator. While the fetch trap is enabled it looks at the program (LISEL, 29G, sheet 5).
            if ((_regs.Te & (uint)S1Status.AddressTrapFetch) == 0 && IsWatched(_regs.Dmm.WholeAddress(address)))
            {
                _regs.S1 |= (uint)(write ? S1Status.AddressTrapWrite : S1Status.AddressTrapRead);
            }

            LatchAddressTrap(before);
        }

        /// <summary>
        /// The address traps for the program (the two halves of 7F, 5019 sheet 4). They wait there until the instruction ends. The address of the instruction counts, not those of its
        /// operands: Norsk Data's test program (DESMODUR, ERBE-ENTT) has an instruction that begins at the low limit, which is outside the area, with the rest of it inside, and no trap.
        /// </summary>
        /// <param name="address">
        /// The address of the instruction.
        /// </param>
        internal void InstructionBegins(uint address)
        {
            if (address == 0)
            {
                _regs.FetchedAtZero = true;
            }

            if ((_regs.Te & (uint)S1Status.AddressTrapFetch) != 0 && IsWatched(_regs.Imm.WholeAddress(address)))
            {
                _regs.FetchedInArea = true;
            }
        }

        /// <summary>
        /// The time-out of the disabled process switch. The gate 11H (5019 sheet 6) has the last bit of the counter, on from cycle 128 to 255, and
        /// the disable bit. The time-out (29G) is set when that gate goes off. In a long sequence that is cycle 256. The gate also goes off
        /// when the disable bit or the counter is cleared from cycle 128 on, and that sets the time-out as well. The ND-500/2 has the same circuit
        /// (20D and 20E, 5109 sheet 6).
        /// </summary>
        private void EndSwitchCount()
        {
            if ((_regs.S1 & (uint)S1Status.ProcessSwitchDisable) != 0 && _regs.SwitchOffCycles >= 128)
            {
                _regs.S1 |= (uint)S1Status.DisableProcessSwitchTimeout;
            }
        }

        /// <summary>
        /// A microcycle that began with the process switch disabled. After 256 of them comes the time-out (10H and 29G, 5019 sheet 6).
        /// </summary>
        /// <remarks>
        /// The clock of the counter is the gate 11H: the disable bit AND the clock of the microwords. The edge that ends the word with the D,S1 finds the bit still off. Norsk Data's test program
        /// expects the time-out in the 255th NOOP after SOLO (DESMODUR, TRAP-N-1), and that is the 256th word that begins after 002665B.
        /// </remarks>
        internal void CountDisabledSwitch()
        {
            if (_regs.SwitchOffCycles == byte.MaxValue)
            {
                EndSwitchCount();
            }

            _regs.SwitchOffCycles++;
        }

        /// <summary>
        /// A condition that traps at once while the process switch is disabled gives the error (28G into 29G, 5019 sheet 6).
        /// </summary>
        internal void CheckDisabledSwitch()
        {
            if ((_regs.S2 & TrapsAtOnce) != 0)
            {
                _regs.S1 |= (uint)S1Status.DisableProcessSwitchError;
            }
        }

        /// <summary>
        /// SBCLR: clears the register of the trace traps, and lets the next clock bring nothing into it (IGNTR into 27G). In the last word of RETT
        /// that is the PRF,EOP of the word itself; else each RETT would be followed by a single instruction trap before the program had
        /// run an instruction, or, with the clear after the clock, every second instruction would go untraced.
        /// </summary>
        internal void ClearTraceBits()
        {
            _regs.S1 &= ~TraceRegister;
            _regs.TraceIgnored = true;
        }

        /// <summary>
        /// The clock of the trace bits at the end of an instruction (LCK into 27F, 5109 sheet 4). Each bit is only set when it is enabled. The
        /// microprogram has set the call bit itself, in the entry point instruction (002413B, 002445B, 002452B), and it stays for this clock.
        /// While a trap is latched there is no clock (gate 12C).
        /// </summary>
        /// <param name="fetchedInArea">
        /// A byte of the instruction came from the watched area (FLIM).
        /// </param>
        /// <param name="fetchedAtZero">
        /// A byte of the instruction came from address zero.
        /// </param>
        internal void ClockTraceBits(bool fetchedInArea, bool fetchedAtZero)
        {
            if (_regs.TrapLatched)
            {
                return;
            }

            if (fetchedAtZero != _regs.ProgramAtZero)
            {
                _regs.ProgramAtZero = fetchedAtZero;
                ShowAddressZero();
            }

            uint now = (uint)S1Status.SingleInstructionTrap | (_regs.S1 & (uint)S1Status.CallTrap);
            if (_prefetch.EndedWithJump)
            {
                now |= (uint)S1Status.BranchTrap;
            }

            if (fetchedInArea)
            {
                now |= (uint)S1Status.AddressTrapFetch;
            }

            now = _regs.TraceIgnored ? 0 : now & _regs.Te;
            _regs.TraceIgnored = false;
            _regs.S1 = (_regs.S1 & ~TraceRegister) | now;
        }

        /// <summary>
        /// D,TRAPCLR (TRQCLR): takes the latch of the trap away and clears the two failures, a fault of the prefetch that waits (IFLT), the
        /// wait of an address trap, address zero of the program, and the counter of the disabled process switch.
        /// </summary>
        internal void Clear()
        {
            ClearAddressWait();
            _regs.ProgramAtZero = false;
            ShowAddressZero();
            EndSwitchCount();
            _regs.SwitchOffCycles = 0;
            _regs.TrapLatched = false;
            _regs.RequestWasForNext = false;
            _regs.S2 &= ~ClearedByTrapClear;
            _regs.ProgramPageMissing = false;
        }

        /// <summary>
        /// A program page that the prefetch did not find comes into status register 2 with a PRF,PCONT or a PRF,EOP (5109 sheet 4).
        /// The words between PRF,START and that command run as usual: 002346B clears AM#37 there.
        /// </summary>
        /// <param name="w">The word that runs.</param>
        internal void LatchProgramPageMissing(ref readonly Microword w)
        {
            if (_regs.TrapOnOff == 0)
            {
                // The trap system is off: TCL holds IFLT cleared (gate 11D, 5109 sheet 5).
                _regs.ProgramPageMissing = false;
            }

            if (_regs.ProgramPageMissing && w.Prf is (Control2.PrfPcont or Control2.PrfEop))
            {
                _regs.S2 |= (uint)S2TrapStatus.InstructionFailure;
                _regs.ProgramPageMissing = false;
            }
        }

        /// <summary>
        /// The status commands: ST,SAVA, ST,SAVAC and ST,SAVF, and the K flag.
        /// </summary>
        /// <param name="w">
        /// The word that runs.
        /// </param>
        /// <param name="typ">
        /// The data type of the word, after ORT.
        /// </param>
        /// <param name="preAluMZro">
        /// The zero flag before this word.
        /// </param>
        /// <param name="address">
        /// The address of the word.
        /// </param>
        internal void SaveStatus(ref readonly Microword w, int typ, bool preAluMZro, int address)
        {
            // ----- Main-status save (REAL since milestone 3a). ST,SAVA moves the
            // ALU micro flags into the S1 data-status bits Z=5/C=6/S=7/O=9
            // (ND-05.009.4 §6.5.1) and clears the rest of the data-status group
            // ("all data status bits not mentioned are reset").
            //
            // ── THE GROUP CLEAR IS NO LONGER INFERRED (2026-09-28). It used
            // to say "INFERRED that the SAVA hardware does the group clear; flag if
            // contradicted". Settled by elimination, from a census of ALL 369 words that
            // write D,S1 in CONT-STORE-10611 - not a sample:
            //     ALU,OR 140   ALU,ANDCB 134   ALU,AND 37   ALU,ADIR 12   ANDCA 2   BDIR 1
            // and the B operand is a one-hot BM#n in every OR/ANDCB case. So every microcode
            // touch of S1 is a SINGLE-BIT set or clear (plus twelve whole-value ADIR restores
            // on the context path). NOTHING ands S1 against a composite data-status mask.
            // The macro-level rule is documented and must hold, and the microcode demonstrably
            // does not implement it - so the SAVA strobe does. Same argument shape as the
            // UNLOCK finding in 3D.2, reaching the opposite, affirmative conclusion.
            // The STCTL bits OVERLAY the composite selection (Appendix A rows
            // 704-707): STCTL=0 -> ST,SAVA, 1 -> ST,SAVAC "SAVE COMPARE STATUS",
            // 2 -> ST,SAVF (float), 3 -> ST,SAVB (BCD). The 3c oracle pinned
            // SAVAC: the COMP/TEST entries 000023B/000034B/001130B (printed
            // "K,ONE ... ST,SAVA" by the disassembler - the K,ONE token IS the
            // SAVAC overlay, not a K write) save the TRUE-COMPARISON sign
            // S := MSgn XOR MOvfl (signed order stays right across overflow -
            // same rule the ND5000 B30 ST,SAVC adjudication fixed 2026-07-27),
            // C := MCry (the no-borrow carry), Z := MZro, and O + the rest of
            // the data-status group reset (COMP's manual row lists Z, S, C
            // only). Matches the functional Comp (S = signBit ^ overflow). -----
            if (w.StSava != 0)
            {
                _regs.StatusSaves++;
                switch (w.StCtl)
                {
                    case 0:                     // ST,SAVA - raw ALU status
                    {
                        uint s1 = _regs.S1 & ~Registers.S1DataStatusMask;
                        if (_cpu.State.MZro)
                        {
                            s1 |= Registers.S1Zero;
                        }
                        if (_cpu.State.MCry)
                        {
                            s1 |= Registers.S1Carry;
                        }
                        if (_cpu.State.MSgn)
                        {
                            s1 |= Registers.S1Sign;
                        }
                        if (_cpu.State.MOvfl)
                        {
                            s1 |= Registers.S1Overflow;
                        }
                        _regs.S1 = s1;
                        break;
                    }
                    case 1:                     // ST,SAVAC - compare status
                    {
                        uint s1 = _regs.S1 & ~Registers.S1DataStatusMask;
                        if (_cpu.State.MZro)
                        {
                            s1 |= Registers.S1Zero;
                        }
                        if (_cpu.State.MCry)
                        {
                            s1 |= Registers.S1Carry;
                        }
                        if (_cpu.State.MSgn ^ _cpu.State.MOvfl)
                        {
                            s1 |= Registers.S1Sign;
                        }
                        _regs.S1 = s1;           // O stays reset (not mentioned)
                        break;
                    }
                    case 2:                     // ST,SAVF - floating status (milestone 7)
                    {
                        // "SAVE FLOATING STATUS" (Appendix A row 707; the
                        // disassembler prints the overlay as "K,ZRO + ST,SAVA").
                        // Trap board 5109 sheet 3: SF (21G, 22E) is on for ST,SAVF
                        // with TYP,F. Only then do zero (24B), sign (23B), FU and FO
                        // (24A) come from the arithmetic unit, and O is held off (23C).
                        // With a whole number zero and sign are those of the ALU, O is
                        // the overflow of the unit, and FU and FO stay off.
                        // C is off for both (22C).
                        uint s1 = _regs.S1 & ~Registers.S1DataStatusMask;
                        bool floating = typ == 1;
                        if (floating ? _regs.Fpu.FZ : _cpu.State.MZro)
                        {
                            s1 |= Registers.S1Zero;
                        }
                        if (floating ? _regs.Fpu.FS : _cpu.State.MSgn)
                        {
                            s1 |= Registers.S1Sign;
                        }
                        if (_regs.Fpu.FO)
                        {
                            s1 |= floating ? S1FloatingOverflow : Registers.S1Overflow;
                        }
                        if (floating && _regs.Fpu.FU)
                        {
                            s1 |= S1FloatingUnderflow;
                        }
                        _regs.S1 = s1;           // C := 0 always
                        break;
                    }
                    default:                    // ST,SAVB - BCD status
                    {
                        // Trap board 5019 sheet 3: zero (4E), sign (7A) and BCD overflow (21D) come from the decimal unit. C (9C) and O (8D) are off. "Invalid
                        // operation" comes only from a write to the status register (8F), and the microprogram does that (007453B).
                        uint s1 = _regs.S1 & ~Registers.S1DataStatusMask;
                        if (_regs.Decimal.Zero)
                        {
                            s1 |= Registers.S1Zero;
                        }

                        if (_regs.Decimal.Negative)
                        {
                            s1 |= Registers.S1Sign;
                        }

                        if (_regs.Decimal.Overflow)
                        {
                            s1 |= (uint)S1Status.BcdOverflow;
                        }

                        _regs.S1 = s1;
                        break;
                    }
                }
            }
            else if (w.StCtl != 0)
            {
                // K lives in S1 bit 8 (milestone 7, PINNED - see Registers.S1K):
                // the STCTL latch write and the microcode's own ALU BM#10 -> S1
                // writes (000334/000335 etc.) are two ports onto the SAME bit,
                // and the context save/restore tables round-trip it via the S1
                // slot for free.
                switch (w.StCtl)
                {
                    case 1:                     // K,ONE (SETK entry 000454)
                        _regs.S1 |= Registers.S1K;
                        break;
                    case 2:                     // K,ZRO (CLRK entry 000455)
                        _regs.S1 &= ~Registers.S1K;
                        break;
                    default:                    // K,1IFZ - K := micro zero
                        // ── Milestone 11: K,1IFZ tests the PREVIOUS word's Z -
                        // the same one-word-delayed stage as plain C,SEQ (guide
                        // §9.2). Pinned by the SMOVE dest-full exit: 005123B
                        // `C,SEQ JMP F,NEXT K,1IFZ 5226` carries no ALU spec of
                        // its own, and K must become 1 exactly when the PREVIOUS
                        // word 005122B's `AM#31 - X#1` was zero (destination
                        // full -> K=1, ND-05.009.4 §14.2 terminating conditions;
                        // the golden dest-full vectors carry st bit 8). With
                        // same-word flags the bare word's default ALU (fn 0 =
                        // A-1) garbles Z. INFERRED timing - if a path ever needs
                        // same-word Z (the BCD block 001022B+ pairs K,1IFZ WITH
                        // a real AND extract), re-adjudicate. ──
                        //
                        // 2026-12-30: PROVEN on the trap board drawing, 5109 sheets 3 and 6.
                        // SETKIFZ sets K when the zero flag, latched when this word was
                        // loaded, is on. It never clears K: only CLRK does. The manual agrees,
                        // "descriptor addressing may set but never clear the K flag"
                        // (ND-05.009.4, 6.5.1). SETKIFZ also resets descriptor range.
                        if (preAluMZro)
                        {
                            _regs.S1 |= Registers.S1K;
                        }

                        _regs.S1 &= ~Registers.S1DescriptorRange;
                        break;
                }
            }
        }
    }
}
