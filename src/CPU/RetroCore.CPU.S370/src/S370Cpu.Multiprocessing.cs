//
// SPDX-License-Identifier: MIT
// Copyright (c) 1985-2026 Ronny Hansen
// RetroCore Labs — https://github.com/RetroCoreLabs
// RetroCore -- Emulating yesterday's technology with today's code
//

using System.Globalization;
using System.Runtime.CompilerServices;
using RetroCore.CPU.Base;

namespace RetroCore.CPU.S370
{
    /// <summary>
    /// The multiprocessing feature as far as one CPU can have it: prefixing, the SIGNAL
    /// PROCESSOR orders this CPU answers, the emergency-signal and external-call external
    /// interruptions, the stop function and the two CPU resets (GA22-7000-4 chapter
    /// "Multiprocessing", pages 95-101; "Resets", pages 50-52; "Stopped and Operating States",
    /// pages 30-31; external interruptions, pages 86-87).
    /// </summary>
    /// <remarks>
    /// <para><b>Real and absolute addresses</b> (page 96). With the feature installed, every
    /// real address the CPU uses goes through <see cref="RealToAbsolute"/> before it reaches
    /// storage or the keys: real 0-4095 and the 4K block the prefix names change places. That
    /// covers operands, instruction fetch, the segment- and page-table fetches, the
    /// interruption PSW swaps and codes, and the block addresses of SSK, ISK and RRB. The
    /// manual's exceptions (store status, and a channel's I/O data, CCWs, IDAWs and extended
    /// logout) are absolute; this CPU does not do any of them itself. The debugger's
    /// <see cref="ReadByteForDebugger"/> also reads absolute storage.</para>
    /// <para><b>One CPU.</b> The configuration has one CPU, address <see cref="CpuAddress"/>.
    /// SIGNAL PROCESSOR to any other address answers "not operational", condition code 3 (page
    /// 98, item 2). Orders to this CPU itself are executed "as defined" (page 97).</para>
    /// </remarks>
    public sealed partial class S370Cpu
    {
        /// <summary>SIGP status bit 24: external call pending (GA22-7000-4 page 99).</summary>
        public const uint SigpStatusExternalCallPending = 0x00000080;

        /// <summary>SIGP status bit 25: stopped (page 99).</summary>
        public const uint SigpStatusStopped = 0x00000040;

        /// <summary>SIGP status bit 30: invalid order (page 100).</summary>
        public const uint SigpStatusInvalidOrder = 0x00000002;

        /// <summary>External-interruption code of an emergency signal (page 87).</summary>
        public const int ExternalCodeEmergencySignal = 0x1201;

        /// <summary>External-interruption code of an external call (page 87).</summary>
        public const int ExternalCodeExternalCall = 0x1202;

        /// <summary>Bytes in the block that prefixing moves (page 95).</summary>
        private const uint PrefixBlockSize = 4096;

        /// <summary>Control register 0 bit 17: emergency-signal submask (page 87), initial value zero.</summary>
        private const uint Cr0EmergencySignalMask = 0x00004000;

        /// <summary>Control register 0 bit 18: external-call submask (page 87), initial value zero.</summary>
        private const uint Cr0ExternalCallMask = 0x00002000;

        /// <summary>Processor-address field of an external interruption, locations 132-133 (page 85).</summary>
        private const uint ExternalProcessorAddress = 132;

        /// <summary>
        /// True when an emergency signal from this CPU is pending. The manual keeps one per
        /// configured CPU (page 87); with one CPU there is one.
        /// </summary>
        private ref bool _emergencySignalPending => ref _pending.EmergencySignal;

        /// <summary>True when an external call is pending (only one can be, page 87).</summary>
        private ref bool _externalCallPending => ref _pending.ExternalCall;

        /// <summary>The CPU address that sent the pending external call (stored at 132-133).</summary>
        private ushort _externalCallFrom;

        /// <summary>
        /// True when this CPU accepted a stop order: it enters the stopped state at the end of
        /// the current unit of operation, after the pending interruptions it is enabled for
        /// (pages 30-31).
        /// </summary>
        private ref bool _stopRequested => ref _pending.StopRequested;

        /// <summary>
        /// Why the pending stop was asked for, for the log line written when the CPU enters the
        /// stopped state: the stop key, a SIGNAL PROCESSOR order, or the end of an instruction
        /// step.
        /// </summary>
        private string _stopReason = "Stopped by a SIGNAL PROCESSOR stop order";

        /// <summary>
        /// The rate control is at INSTRUCTION STEP instead of PROCESS (GA22-7000-4 page 246).
        /// </summary>
        private ref bool _instructionStep => ref _pending.InstructionStep;

        /// <summary>Gets a value indicating whether an emergency-signal external interruption is pending.</summary>
        public bool EmergencySignalPending => _emergencySignalPending;

        /// <summary>Gets a value indicating whether an external-call external interruption is pending.</summary>
        public bool ExternalCallPending => _externalCallPending;

        /// <summary>
        /// Gets a value indicating whether the CPU is in the stopped state (GA22-7000-4 page
        /// 30): no instructions and no interruptions other than restart. It is entered by the
        /// stop function or a CPU reset and shown as <see cref="StopMode.STOP"/>; a restart
        /// (<see cref="Restart"/>) or the start function (<see cref="Start"/>) leaves it.
        /// </summary>
        public bool Stopped => StopMode == StopMode.STOP;

        /// <summary>
        /// Real address to absolute address (GA22-7000-4 page 96): bits 8-19 all zero become
        /// the prefix, bits 8-19 equal to the prefix become zero, anything else is unchanged;
        /// bits 20-31 never change. With prefix 0 real and absolute are the same, and that
        /// case costs one compare.
        /// </summary>
        /// <param name="real">The real address, 24 bits.</param>
        /// <returns>The absolute address.</returns>
        [MethodImpl(MethodImplOptions.AggressiveInlining)]
        public uint RealToAbsolute(uint real)
        {
            uint prefix = _regs.State.Prefix;
            if (prefix == 0) return real;
            uint block = real & 0x00FFF000u;
            if (block == 0) return real | prefix;
            if (block == prefix) return real & 0x00000FFFu;
            return real;
        }

        /// <summary>
        /// The start function (start key, or a start order from another CPU): the stopped state
        /// becomes the operating state (GA22-7000-4 page 31). No effect when the CPU is not in
        /// the stopped state.
        /// </summary>
        public void Start()
        {
            if (Stopped) ClearStopMode();
        }

        /// <summary>
        /// Gets or sets a value indicating whether the rate control is at INSTRUCTION STEP rather
        /// than PROCESS (GA22-7000-4 page 246, "Rate Control").
        /// </summary>
        /// <remarks>
        /// <para>Page 246: "When the start key is activated with the rate control in this setting,
        /// one instruction or, for interruptible instructions, one unit of operation is executed,
        /// and all pending, allowed interruptions are subsequently taken. The CPU then returns to
        /// the stopped state." In the wait state no instruction runs, but the pending allowed
        /// interruptions are taken before the CPU stops. Initial program loading ends with the
        /// loading of the new PSW (<see cref="LoadIplPsw"/>), and the interval timer is not
        /// updated while the control is at INSTRUCTION STEP.</para>
        /// <para>Page 30 lists the end of an instruction in this setting as one of the three ways
        /// the stop function starts, so the step ends through the same stop function as the stop
        /// key (<see cref="PressStopKey"/>).</para>
        /// <para>"If the setting of the rate control is changed while the CPU is in the operating
        /// state, the results are unpredictable" (page 246): this core simply takes the new
        /// setting from the next instruction.</para>
        /// </remarks>
        public bool InstructionStep
        {
            get => _instructionStep;
            set
            {
                bool counted = IntervalTimerCountsIn(StopMode);
                _instructionStep = value;
                bool counts = IntervalTimerCountsIn(StopMode);
                if (counted && !counts) FreezeIntervalTimer();
                else if (!counted && counts) ThawIntervalTimer();
            }
        }

        /// <summary>
        /// The instruction step in progress ends with the stop function (GA22-7000-4 page 30:
        /// "When the CPU has finished the execution of an instruction with the rate control set
        /// to instruction step").
        /// </summary>
        private void RequestStepStop()
        {
            _stopRequested = true;
            _stopReason = "Stopped at the end of an instruction step (rate control INSTRUCTION STEP)";
        }

        /// <summary>
        /// The operator pressed the stop key: the stop function (GA22-7000-4 page 247, "Stop
        /// Key", and pages 30-31, "Stopped and Operating States").
        /// </summary>
        /// <returns>
        /// False when the key has no effect because the CPU is already in the stopped state
        /// ("The stop key is effective only while the CPU is in the operating state", page
        /// 247); true when the stop function was started.
        /// </returns>
        /// <remarks>
        /// <para>Page 31: the transition to the stopped state "occurs at the end of the current
        /// unit of operation"; "All interruptions pending and not disallowed are taken while the
        /// CPU is still in the operating state. They cause the old PSW to be stored and the new
        /// PSW to be fetched before the stopped state is entered." This is the same stop function
        /// a SIGNAL PROCESSOR stop order starts, so it runs through the same path in
        /// <see cref="ExecuteOne"/>: the instruction in progress ends, the next steps take the
        /// pending interruptions the CPU is enabled for one at a time, then the CPU stops.</para>
        /// <para>Page 31: "When the CPU is in the wait state, the transition takes place
        /// immediately provided no interruptions are pending for which the CPU is enabled." A
        /// CPU parked in the core's wait stop (<see cref="StopMode.WAIT"/>: a wait nothing
        /// enabled can end) has no such interruption, so it enters the stopped state here and
        /// now. A CPU in a wait it can leave takes that step here too: it stops when nothing is
        /// pending, else it takes the interruption and stops at the next unit of operation.</para>
        /// </remarks>
        public bool PressStopKey()
        {
            if (Stopped) return false;
            _stopReason = "Stopped by the stop key";
            if (StopMode == StopMode.WAIT)
            {
                _stopRequested = false;
                EnterStopMode(StopMode.STOP, _stopReason, _regs.State.InstructionAddress);
                return true;
            }

            _stopRequested = true;

            // The wait state: the transition is immediate, not at some later run (page 31). No
            // instruction runs in this step: it takes one pending enabled interruption, or stops.
            if (_regs.State.WaitState) ExecuteOne();
            return true;
        }

        /// <summary>
        /// CPU reset (GA22-7000-4 page 51): the current processing is ended, pending program,
        /// supervisor-call and external interruption conditions are cleared, the TLB is cleared
        /// and the CPU enters the stopped state. Registers, the PSW, the
        /// prefix and storage are left as they are ("U/V" in the table on page 52).
        /// </summary>
        /// <remarks>
        /// Machine-check conditions are not modeled, so there are none to clear. A pending
        /// restart is not in the manual's list and is kept.
        /// </remarks>
        public void CpuReset()
        {
            _invalidPswPending = false;
            _externalPending = 0;
            _emergencySignalPending = false;
            _externalCallPending = false;
            _stopRequested = false;
            _storeStatusOnStop = false;
            _current = null;
            PurgeTlb();

            // The current instruction is ended: no program event of it is indicated (page 51,
            // action 1: "all program ... interruption conditions are cleared").
            _perRecording = false;
            EnterStopMode(StopMode.STOP, "CPU reset", _regs.State.InstructionAddress);
        }

        /// <summary>
        /// Initial CPU reset (GA22-7000-4 page 51): CPU reset, and the PSW and the prefix set to
        /// zero and the control registers to their initial values (the same values as power-on,
        /// see <see cref="S370ModelProfile.ApplyPowerOnReset"/>). General and floating-point
        /// registers are kept ("U/V", page 52).
        /// </summary>
        /// <remarks>
        /// The manual also zeroes the CPU timer and the clock comparator; the time-of-day clock
        /// is not changed (page 46). Control register 0 bit 2 becomes zero, which lets a clock
        /// held stopped by it start counting.
        /// </remarks>
        public void InitialCpuReset()
        {
            ref CpuStateS370 s = ref _regs.State;
            CpuStateS370 initial = default;
            _profile.ApplyPowerOnReset(ref initial);
            for (int n = 0; n < 16; n++)
            {
                _regs.SetControl(n, Unsafe.Add(ref initial.CR0, n));
            }

            _regs.Psw = 0;
            s.InstructionLengthCode = 0;
            s.InterruptionCode = 0;

            // Initial CPU reset sets the floating-point-control register to zero
            // (SA22-7832-13, initial CPU reset, item 4).
            s.FPC = 0;
            SetPrefixRegister(0);
            ClearTimingRegisters();
            ControlRegister0Changed();
            RecomputePer();
            CpuReset();
        }

        /// <summary>
        /// Load the prefix register and tell the channels, when they take part in prefixing.
        /// </summary>
        /// <param name="prefix">The new prefix, bits 8-19 only.</param>
        internal void SetPrefixRegister(uint prefix)
        {
            _regs.State.Prefix = prefix & 0x00FFF000u;
            PurgeTlb();
            if (Channels is IS370ChannelPrefixing p) p.PrefixChanged(_regs.State.Prefix);
        }

        /// <summary>
        /// SET PREFIX after the operand has been fetched (GA22-7000-4 page 109).
        /// </summary>
        /// <param name="operand">The operand word; bits 8-19 are the new prefix, the rest is ignored.</param>
        /// <remarks>
        /// <para><b>The 4K block must exist.</b> GA22-7000-4 lists no check of the new value.
        /// GA22-7000-6 page 10-10 says it is model dependent: a model that does not test it
        /// "hangs up" at the next use of prefixing, a model that does test it gives an
        /// addressing exception and suppresses the instruction when the whole 4K block is not
        /// available. This core tests the whole block without accessing it (so no reference
        /// bit is set, which -6 allows).</para>
        /// <para><b>Channels.</b> The channels apply the prefix to their own references to the
        /// CAW (72), the CSW (64) and the channel ID (168), page 96. Channels that do not take
        /// the prefix (<see cref="IS370ChannelPrefixing"/>) would use the wrong locations, so a
        /// nonzero prefix with such channels attached stops the CPU with "not modeled yet"
        /// before anything changes.</para>
        /// </remarks>
        internal void SetPrefixFromOperand(uint operand)
        {
            uint prefix = operand & 0x00FFF000u;
            if (!IsInStorage(prefix, PrefixBlockSize))
            {
                ProgramInterruption(S370ProgramInterruption.Addressing);
                return;
            }

            if (prefix != 0 && Channels != null && Channels is not IS370ChannelPrefixing)
            {
                StopFeatureNotModeled("SET PREFIX to " + prefix.ToString("X6", CultureInfo.InvariantCulture)
                    + " while the attached channels do not apply the prefix to the CAW, CSW and channel ID locations");
                return;
            }

            SetPrefixRegister(prefix);
        }

        /// <summary>
        /// The order of a SIGNAL PROCESSOR that addresses this CPU itself (GA22-7000-4 pages
        /// 97-100: "it can address the SIGNAL PROCESSOR instruction to itself. All orders are
        /// executed as defined").
        /// </summary>
        /// <param name="order">Order code, bits 24-31 of the second-operand address.</param>
        /// <param name="status">The status to store in R1 when the result is 1.</param>
        /// <returns>The condition code: 0 accepted, 1 status stored, or -1 when the CPU stopped
        /// with "not modeled yet" and the instruction must change nothing.</returns>
        /// <remarks>
        /// <para><b>Busy (CC 2) cannot happen here.</b> Busy means an earlier start, stop,
        /// restart, store-status or reset order to the CPU is still in progress (page 98, items
        /// 3 and 4). Every order this CPU accepts from itself is finished before it runs another
        /// instruction: a stop or reset stops it at the end of the SIGP, a restart is taken
        /// before the next instruction.</para>
        /// <para><b>Program reset and initial program reset</b> (page 97) reset the channels
        /// configured to this CPU through <see cref="IS370ChannelReset"/> and then the CPU
        /// (<see cref="ProgramReset"/>); attached channels without that interface stop the CPU
        /// with "not modeled yet" and nothing is reset. <b>Stop and store status</b> (page 98)
        /// stops at the end of the SIGP and then stores the status (<see cref="StoreStatus"/>).</para>
        /// </remarks>
        internal int SignalSelf(int order, out uint status)
        {
            status = 0;
            switch (order)
            {
                case 0x01:
                    // Sense: every existing condition (page 99). This CPU is running the SIGP,
                    // so it is not stopped; check stop, operator intervening and not ready do
                    // not exist in this core.
                    status = _externalCallPending ? SigpStatusExternalCallPending : 0;
                    return status == 0 ? 0 : 1;

                case 0x02:
                    // External call: only one can be pending; a second is refused with the
                    // external-call-pending status (pages 87 and 99).
                    if (_externalCallPending)
                    {
                        status = SigpStatusExternalCallPending;
                        return 1;
                    }

                    _externalCallPending = true;
                    _externalCallFrom = CpuAddress;
                    if (EnabledSignalCode() != 0) WakeFromWait();
                    return 0;

                case 0x03:
                    // Emergency signal: one pending per sending CPU; a repeat while one is
                    // pending is accepted and stays one condition (page 87).
                    _emergencySignalPending = true;
                    if (EnabledSignalCode() != 0) WakeFromWait();
                    return 0;

                case 0x04:
                    // Start: effective only in the stopped state (page 97); this CPU is running.
                    return 0;

                case 0x05:
                    // Stop: the stop function, at the end of the current unit of operation.
                    _stopRequested = true;
                    _stopReason = "Stopped by a SIGNAL PROCESSOR stop order";
                    return 0;

                case 0x06:
                    // Restart: the restart function (page 97).
                    _restartPending = true;
                    return 0;

                case 0x07:
                    // Initial program reset: initial CPU reset and I/O system reset in the
                    // channels configured to this CPU (pages 51 and 97). The SIGP completes first.
                    return ProgramReset(true, "SIGNAL PROCESSOR initial program reset to this CPU") ? 0 : -1;

                case 0x08:
                    // Program reset: CPU reset and I/O system reset (pages 51 and 97).
                    return ProgramReset(false, "SIGNAL PROCESSOR program reset to this CPU") ? 0 : -1;

                case 0x09:
                    // Stop and store status: the stop function at the end of the current unit of
                    // operation, followed by the store-status function (page 98). A CPU with the
                    // multiprocessing feature always has store status (page 50).
                    _stopRequested = true;
                    _stopReason = "Stopped by a SIGNAL PROCESSOR stop-and-store-status order";
                    _storeStatusOnStop = true;
                    return 0;

                case 0x0B:
                    // Initial CPU reset: not the channels (page 98). The SIGP completes first.
                    InitialCpuReset();
                    return 0;

                case 0x0C:
                    // CPU reset: not the channels (page 98). The PSW is kept, so the old
                    // condition code is replaced by 0 for the accepted order first.
                    CpuReset();
                    return 0;

                default:
                    // 00, 0D-FF unassigned; 0A IMPL is "unassigned and invalid" on a CPU without
                    // the initial-microprogram-load function (page 98), which this core is.
                    status = SigpStatusInvalidOrder;
                    return 1;
            }
        }

        /// <summary>
        /// The emergency-signal and external-call requests the PSW and control register 0
        /// enable: PSW bit 7 and submask bits 17 and 18 (GA22-7000-4 page 87).
        /// </summary>
        /// <returns>The code of the one that would be taken next, by priority; 0 when none.</returns>
        private int EnabledSignalCode()
        {
            ref CpuStateS370 s = ref _regs.State;
            if ((s.SystemMask & 0x01) == 0) return 0;
            if (_emergencySignalPending && (s.CR0 & Cr0EmergencySignalMask) != 0) return ExternalCodeEmergencySignal;
            if (_externalCallPending && (s.CR0 & Cr0ExternalCallMask) != 0) return ExternalCodeExternalCall;
            return 0;
        }

        /// <summary>
        /// Take an emergency-signal or external-call interruption when one is pending and enabled
        /// (GA22-7000-4 pages 85-87). They rank below the interval-timer / interrupt-key /
        /// external-signal set, which the caller has already tried, and emergency signal ranks
        /// above external call. The sending CPU's address goes to 132-133 in BC and EC mode
        /// (bit 6 of the code says so); in EC mode the code goes to 134-135, in BC mode into the
        /// old PSW. Old PSW 24, new PSW 88.
        /// </summary>
        /// <returns>True when an interruption was taken.</returns>
        private bool TakeSignalInterruption()
        {
            int code = EnabledSignalCode();
            if (code == 0) return false;
            ushort from;
            if (code == ExternalCodeEmergencySignal)
            {
                _emergencySignalPending = false;
                from = CpuAddress;
            }
            else
            {
                _externalCallPending = false;
                from = _externalCallFrom;
            }

            ref CpuStateS370 s = ref _regs.State;
            s.InstructionLengthCode = 0;
            s.InterruptionCode = code;
            if (s.PswBit12 && _regs.ExtendedControlInstalled)
            {
                _bus.WriteMemory32(RealToAbsolute(ExternalProcessorAddress), ((uint)from << 16) | (uint)code);
            }
            else
            {
                _bus.WriteMemory16(RealToAbsolute(ExternalProcessorAddress), from);
            }

            SwapPsw(ExternalOldPsw, ExternalNewPsw, 0, "external");
            return true;
        }
    }
}
