//
// SPDX-License-Identifier: MIT
// Copyright (c) 1985-2026 Ronny Hansen
// RetroCore Labs — https://github.com/RetroCoreLabs
// RetroCore -- Emulating yesterday's technology with today's code
//

using System.Runtime.CompilerServices;

using RetroCore.Common;
using RetroCore.CPU.Base;

namespace RetroCore.CPU.ND500
{
    /// <summary>
    /// The end of an instruction, and what has to be remembered while it runs to know which traps it gives.
    /// </summary>
    /// <remarks>
    /// ND-05.009.4, chapter 6, and the microprograms CONT-STORE-10611 (ND-500) and MICRO-5800-B30 (ND-5000). The conditions that the hardware
    /// finds by itself are on drawing 5109: single instruction, branch, call and address trap for a fetch are made new at every instruction end;
    /// address trap for data and address zero go off at the first data request of a later instruction.
    /// </remarks>
    public partial class CpuND500
    {
        // BPT, DR, STO and STU: the instruction finds them before it has written anything and does not end when they are enabled (ND-500 011062B).
        private const ulong BeforeIgnorableMask =
            (ulong)(TrapCondition.BPT | TrapCondition.DR | TrapCondition.STO | TrapCondition.STU);

        // Made new at the end of every instruction, and only when enabled.
        private const uint TraceMask =
            (uint)(TrapCondition.SIT | TrapCondition.BT | TrapCondition.CT | TrapCondition.ATF);

        // True from the start of an instruction to its end, or to the trap that stops it.
        private bool _insideStep;

        // The address of a data request is looked at only while an instruction makes it, not when the ND-100 or a debugger reads memory.
        private bool _dataChecksOn;

        // What the instruction has done. A CALL and its entry instruction are one instruction here.
        private bool _jumped;
        private bool _fetchedInArea;
        private bool _dataRequested;

        // Address zero has two halves: a data request for address 0, and an instruction at address 0.
        private bool _dataAtZero;
        private bool _programAtZero;

        // The instruction that returns from a trap handler has no trace condition, so that a program that is stepped comes one further (ND-500 012024B).
        private bool _traceSkip;

        // The other status bits that the entry to the trap handler takes away in the status it saves.
        private uint _trapClearedStatus;

        // The domain before the trap was given to the mother.
        private bool _handlingDomainChanged;
        private uint _domainBeforeTrap;
        private uint _alternativeDomainBeforeTrap;

        /// <summary>
        /// The domain that ran when the CALL that waits for its entry instruction was done.
        /// </summary>
        internal uint PendingCallDomain { get; set; }

        /// <summary>
        /// L before the CALL that waits for its entry instruction.
        /// </summary>
        internal uint PendingCallOldL { get; set; }

        /// <summary>
        /// The address where a process goes on after a trap that is reported to the ND-100, or null when none is being reported.
        /// </summary>
        /// <remarks>
        /// The instruction itself for a trap that is handled before the instruction, the next one for a trap that is handled after it.
        /// </remarks>
        internal uint? ReportedRestartP { get; private set; }

        /// <summary>
        /// Called by the instructions that load P: the branch condition, bit 18, can come at the end of this one.
        /// </summary>
        internal void NoteJump()
        {
            _jumped = true;
        }

        /// <summary>
        /// Called by RETT, and by LREGBL when it ends a trap handler: this instruction has no trace condition.
        /// </summary>
        internal void SkipTraceOnce()
        {
            _traceSkip = true;
        }

        /// <summary>
        /// The other status bits that the entry to the trap handler takes away in the status it saves.
        /// </summary>
        internal uint TrapClearedStatus => _trapClearedStatus;

        /// <summary>
        /// Notes the CALL that waits for its entry instruction. <see cref="PendingCallReturnAddress"/> must have its value already, because a zero there takes the address of the CALL away.
        /// </summary>
        /// <param name="callAddress">
        /// The address of the CALL or CALLG.
        /// </param>
        /// <param name="oldL">
        /// L before it.
        /// </param>
        internal void CallStarted(uint callAddress, uint oldL)
        {
            PendingCallAnchor = callAddress;
            PendingCallDomain = regs.CED;
            PendingCallOldL = oldL;
        }

        /// <summary>
        /// Tells whether a CALL waits for its entry instruction in the same domain.
        /// </summary>
        /// <returns>
        /// True from a CALL to the end of its entry instruction. A trap then names the CALL, which is done again (ND-500 011075B, 011076B, 012425B; ND-5000 012643B to 012651B).
        /// </returns>
        internal bool InsideCall()
        {
            return PendingCallReturnAddress != 0 && PendingCallAnchor != 0 && PendingCallDomain == regs.CED;
        }

        /// <summary>
        /// The four trace conditions that are enabled, by the program or by its mother.
        /// </summary>
        private uint EnabledTraceConditions()
        {
            uint enabled = regs.OTE1 | regs.MTE1;
            if (regs.DitConfigured)
            {
                enabled |= ReadMemory32(regs.DITBASE + (uint)((byte)regs.CED * DIT_ENTRY_SIZE) + DIT_MTE1_OFFSET);
            }

            return enabled & TraceMask;
        }

        /// <summary>
        /// Tells whether an address lies in the area that LL and HL guard.
        /// </summary>
        /// <param name="address">
        /// The logical address.
        /// </param>
        /// <returns>
        /// True above LL up to and with HL. HL below LL guards everything from 0 to HL and everything above LL; equal registers guard nothing.
        /// </returns>
        /// <remarks>
        /// ND-05.009.4, 6.5.3: "unsigned greater than the LL register and less than or equal to the HL register", and for HL below LL
        /// "access from 0 to HL or greater than LL will be trapped; access to addresses from HL+1 to LL will not be trapped".
        /// Norsk Data's own test program DESMODUR, part TRAP-1, agrees with these edges. Until 2027-01-01 LL was counted in and HL out,
        /// from a reading of the comparators on drawing 5108 sheet 4 that was wrong.
        /// </remarks>
        private bool InGuardedArea(uint address)
        {
            uint low = regs.LL;
            uint high = regs.HL;
            if (low == high)
            {
                return false;
            }

            return low < high ? address > low && address <= high : address > low || address <= high;
        }

        /// <summary>
        /// Looks at the address of a data request before it is translated. A request is what the instruction asks for in one go: a 64-bit operand is two.
        /// </summary>
        /// <param name="address">
        /// The logical address.
        /// </param>
        /// <param name="isWrite">
        /// True for a store.
        /// </param>
        [MethodImpl(MethodImplOptions.AggressiveInlining)]
        internal void NoteDataAddress(uint address, bool isWrite)
        {
            if (_dataChecksOn)
            {
                LookAtDataAddress(address, isWrite);
            }
        }

        /// <summary>
        /// Stops looking at addresses while one request is carried out byte by byte.
        /// </summary>
        /// <returns>
        /// What <see cref="ResumeDataChecks"/> needs.
        /// </returns>
        internal bool SuspendDataChecks()
        {
            bool checks = _dataChecksOn;
            _dataChecksOn = false;
            return checks;
        }

        /// <summary>
        /// Goes on looking at addresses, unless the instruction was stopped in the meantime.
        /// </summary>
        /// <param name="checks">
        /// What <see cref="SuspendDataChecks"/> gave.
        /// </param>
        internal void ResumeDataChecks(bool checks)
        {
            _dataChecksOn = checks && !InstructionAborted;
        }

        private void LookAtDataAddress(uint address, bool isWrite)
        {
            StatusRegister st = regs.ST;
            if (!_dataRequested)
            {
                // "Set/reset for each instruction with memory access" (6.5.3.1): the first request takes away what an earlier instruction left.
                _dataRequested = true;
                _dataAtZero = false;
                st.ATR = false;
                st.ATW = false;
                if (!_programAtZero)
                {
                    st.AZ = false;
                }
            }

            if (address == 0)
            {
                _dataAtZero = true;
                st.AZ = true;
            }

            // "if both ATF and ATR/ATW traps are enabled ATF will be trapped, and ATR/ATW trap conditions are ignored": the bits do not even come on.
            if (InGuardedArea(address) && (EnabledTraceConditions() & (uint)TrapCondition.ATF) == 0)
            {
                if (isWrite)
                {
                    st.ATW = true;
                }
                else
                {
                    st.ATR = true;
                }
            }
        }

        /// <summary>
        /// Starts an instruction.
        /// </summary>
        /// <param name="waitsForEntry">
        /// True when it is the entry instruction of a CALL, which goes on with what the CALL has noted.
        /// </param>
        private void StartOfInstruction(bool waitsForEntry)
        {
            _insideStep = true;
            _dataChecksOn = true;
            _useAlternativeDomain = false;
            if (!waitsForEntry)
            {
                _jumped = false;
                _fetchedInArea = false;
                _dataRequested = false;
            }
        }

        /// <summary>
        /// Notes whether the instruction lies in the guarded area.
        /// </summary>
        /// <remarks>
        /// The ND-500 compares the address the instruction starts at and nothing else: "It is the starting address of the access that is
        /// checked against LL and HL" (ND-05.009.4, 6.5.3), and DESMODUR, part ERBE-ENTT at 41D9H, fails when later bytes count.
        /// The ND-5000 looks at every byte here; what the real one does has not been read.
        /// </remarks>
        /// <param name="address">
        /// Where the instruction starts.
        /// </param>
        /// <param name="length">
        /// Its length in bytes.
        /// </param>
        private void NoteFetch(uint address, uint length)
        {
            if (regs.LL == regs.HL)
            {
                return;
            }

            uint compared = Generation == Servicer.Nd500Generation.ND500 ? 1 : length;
            for (uint i = 0; i < compared; i++)
            {
                if (InGuardedArea(address + i))
                {
                    _fetchedInArea = true;
                    return;
                }
            }
        }

        /// <summary>
        /// What is looked at when an instruction has ended (ND-05.009.4, 6.5.3.1; drawing 5109, sheet 4).
        /// </summary>
        /// <param name="trappingP">
        /// The address the trap names: the instruction, or the CALL when this was its entry instruction.
        /// </param>
        /// <param name="instructionP">
        /// The address of the instruction.
        /// </param>
        /// <param name="entered">
        /// True when this instruction ended a CALL.
        /// </param>
        private void EndOfInstruction(uint trappingP, uint instructionP, bool entered)
        {
            // A trap from here on belongs to a finished instruction and takes no count back.
            ClearDescriptorCounts();
            StatusRegister st = regs.ST;

            // "A jump to address zero will also cause an AZ trap condition."
            if (instructionP == 0)
            {
                _programAtZero = true;
                st.AZ = true;
            }
            else if (_programAtZero)
            {
                _programAtZero = false;
                if (!_dataAtZero)
                {
                    st.AZ = false;
                }
            }

            // From a CALL to the end of its entry instruction is one instruction.
            if (PendingCallReturnAddress != 0)
            {
                return;
            }

            uint enabled = _traceSkip ? 0 : EnabledTraceConditions();
            _traceSkip = false;
            st.SIT = (enabled & (uint)TrapCondition.SIT) != 0;
            st.BT = _jumped && (enabled & (uint)TrapCondition.BT) != 0;
            st.CT = entered && (enabled & (uint)TrapCondition.CT) != 0;
            st.ATF = _fetchedInArea && (enabled & (uint)TrapCondition.ATF) != 0;

            // DT first: it cannot be ignored and is a higher number than the others that come after an instruction.
            CheckSoloTimeout(trappingP);
            if (InstructionAborted || _trapDelivered)
            {
                return;
            }

            // A monitor call waits for its answer: what is pending traps when the process is started again.
            if (StopMode == StopMode.WAIT)
            {
                return;
            }

            CheckPendingTraps(trappingP);
        }

        // True when a trap at the end of the instruction has gone to its handler or to the ND-100.
        private bool _trapDelivered;

        /// <summary>
        /// Takes DE, or an enabled BPT, DR, STO or STU, that is on in the status when an instruction is about to start: the status was loaded with it, or SOLO held it back.
        /// </summary>
        /// <returns>
        /// True when the step ends here, because the trap has been given to a handler or reported.
        /// </returns>
        private bool TakePendingBeforeTrap()
        {
            StatusRegister st = regs.ST;
            if (!(st.DE | st.BPT | st.DR | st.STO | st.STU) || PendingCallReturnAddress != 0)
            {
                return false;
            }

            // A handler has been chosen and its ENTT has not run yet. The machine looks at nothing between the two, and ENTT is what takes DE off.
            ProcessControlBlock handler = GetPCB((byte)regs.CAD);
            if (handler.InsideTrapHandler && handler.PendingTrapBit != 0)
            {
                return false;
            }

            ClearInstructionAborted();
            _currentInstructionAddress = regs.PC;
            _trapDelivered = false;
            if (st.DE)
            {
                RaiseTrap(TrapCondition.DE, regs.PC, 0, "disable process switch error, on when the instruction was to start");
                return _trapDelivered;
            }

            if (st.PSD)
            {
                return false;
            }

            ulong pending = st.ReadBits() & BeforeIgnorableMask & IgnorableTrapEnableMask();
            if (pending == 0)
            {
                return false;
            }

            regs.P1 = regs.PC;
            DeliverIgnorableTrap(HighestTrap(pending), regs.PC, 0, "on when the instruction was to start");
            return _trapDelivered;
        }

        /// <summary>
        /// The highest numbered trap of a set, which goes first (ND-500 011246B to 011266B, ND-5000 013152B to 013236B).
        /// </summary>
        private static ulong HighestTrap(ulong pending)
        {
            return 1ul << (63 - System.Numerics.BitOperations.LeadingZeroCount(pending));
        }

        /// <summary>
        /// Stops an instruction that has done nothing: it has replaced no status bit, and a CALL that waited for its entry instruction is to be done again.
        /// </summary>
        private void AbandonInstruction()
        {
            InstructionAborted = true;
            _dataChecksOn = false;
            RestoreReplacedStatus();
            TakeBackDescriptorCounts();
            if (InsideCall())
            {
                regs.L = PendingCallOldL;
                PendingCallReturnAddress = 0;
                PendingCallArgCount = 0;
            }
        }

        /// <summary>
        /// Finds the other status bits that the entry to the handler takes away in the status it saves.
        /// </summary>
        /// <param name="trapBit">
        /// The trap that is given to the handler.
        /// </param>
        /// <remarks>
        /// A trap handled before the instruction takes every other pending bit that is enabled. One handled after it takes only the enabled BPT, DR, STO and STU,
        /// and the others trap at the return (constant 34573775000B of MICRO-5800-B30; ND-500 011350B to 011362B, which besides takes PRT away in the second case).
        /// DE is never taken: the handler of the trap that came inside a SOLO region finds it on, and DE itself traps when that handler returns (ND-500 011354B,
        /// constant 17777777777B; both tables of TRAP-N-7 in Norsk Data's test program).
        /// </remarks>
        private void ChooseClearedStatus(ulong trapBit)
        {
            ulong enabled = IgnorableTrapEnableMask() | (ulong)TrapCondition.DT;
            ulong traps = (trapBit & AfterTrapMask) != 0
                ? BeforeIgnorableMask
                : IgnorableTrapMask | (ulong)TrapCondition.DT;
            _trapClearedStatus = (uint)(enabled & traps);
        }

        /// <summary>
        /// Gives an ignorable trap that is on and enabled to its handler.
        /// </summary>
        /// <param name="trapBit">
        /// The trap.
        /// </param>
        /// <param name="trappingP">
        /// The address it names.
        /// </param>
        /// <param name="dataAddress">
        /// The data address that belongs to it, or 0.
        /// </param>
        /// <param name="description">
        /// What happened, for the report.
        /// </param>
        private void DeliverIgnorableTrap(ulong trapBit, uint trappingP, uint dataAddress, string description)
        {
            _trapDelivered = true;
            TrapCondition trap = (TrapCondition)trapBit;

            // No handler table, or a trap inside a trap handler in a machine without a domain table: there is one frame, so the domain cannot take a
            // second trap, and the flag of the handler sends it to the ND-100 (ND-500 011606B).
            bool noTable = regs.THA == 0 && TrapSink != null;
            bool secondLevel = !regs.DitConfigured && GetPCB((byte)regs.CAD).InsideTrapHandler;

            // The ND-500 looks at the own enable of the program, and reports a trap that only its mother has enabled (011606B to 011622B).
            bool notOwn = TrapEnablesAreInProcessBlock && !IsTrapEnabled(trapBit);
            ChooseClearedStatus(trapBit);

            // An MTE-delegated trap is handled by the MOTHER domain, so switch
            // there BEFORE the handler vector is read: THA points into the
            // kernel u-area (segment 29), which a user domain has no data
            // capability for. Without the switch, dispatching PRT from user
            // domain 3 failed with "No data capability ... vaddr=0xE80007B0"
            // and then "No trap handler at THA[29]".
            // When no domain up the chain handles it, it is reported (ND-5000 013737B, 013741B).
            if (noTable || secondLevel || notOwn || !SwitchToTrapHandlerDomain(trapBit))
            {
                uint restartP = ComputeResumePC(trapBit, trappingP);
                regs.ST.ST1 &= ~(uint)trapBit;
                ReportTrap(trap, trappingP, restartP, dataAddress, description);
                return;
            }

            if (InvokeTrapHandler(trapBit, trappingP) == HandlerEntry.Missing)
            {
                ReportMissingHandler(trapBit, trappingP);
            }
        }

        /// <summary>
        /// Puts back the domain that was current before the trap was given to the mother.
        /// </summary>
        private void LeaveHandlingDomain()
        {
            if (_handlingDomainChanged)
            {
                regs.CED = _domainBeforeTrap;
                regs.CAD = _alternativeDomainBeforeTrap;
                TakeStateOfDomain();
                _handlingDomainChanged = false;
            }
        }

        /// <summary>
        /// Trap handler missing, number 37: the trap is enabled, but its place in the handler table is zero or does not point to an ENTT.
        /// </summary>
        /// <param name="trapBit">
        /// The trap that has no handler.
        /// </param>
        /// <param name="trappingP">
        /// The address it names.
        /// </param>
        /// <remarks>
        /// ND-05.009.4, 6.5.3.2; ND-500 011162B to 011167B, ND-5000 013421B. It is always reported, never handled by the program, and the program does not go on.
        /// </remarks>
        private void ReportMissingHandler(ulong trapBit, uint trappingP)
        {
            uint restartP = ComputeResumePC(trapBit, trappingP);
            LeaveHandlingDomain();
            regs.ST.THM = true;
            if (Logger.IsLogEnabled(Logger.LogLevel.CPU))
            {
                Logger.Log($"[ND-500] No trap handler for {(TrapCondition)trapBit} (THA=0x{regs.THA:X8}): trap handler missing",
                    Logger.LogLevel.CPU);
            }

            ReportTrap(TrapCondition.THM, trappingP, restartP, 0, $"no trap handler for {(TrapCondition)trapBit}");
        }
    }
}
