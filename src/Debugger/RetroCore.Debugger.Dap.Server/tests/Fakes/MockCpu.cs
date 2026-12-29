//
// SPDX-License-Identifier: MIT
// Copyright (c) 1985-2026 Ronny Hansen
// RetroCore Labs — https://github.com/RetroCoreLabs
// RetroCore -- Emulating yesterday's technology with today's code
//

using RetroCore.Abstractions;
using RetroCore.CPU.Base;
using RetroCore.Debugger.Abstractions;

namespace RetroCore.Debugger.Dap.Server.Tests.Fakes
{
    /// <summary>
    /// Programmable test CPU. Exposes protected <see cref="CpuBase"/> helpers
    /// publicly and owns a populated <see cref="MockRegisters"/> bank
    /// so handler tests can trigger stops, reads, and introspection flows.
    /// </summary>
    public sealed class MockCpu : CpuBase
    {
        private DisassemblerBase? _disassembler;

        // When set, the address a breakpoint names differs from PC, as on a segmented CPU
        // (the x86: PC is the 16-bit IP, a breakpoint names the linear address of CS:IP).
        private uint? _breakpointAddress;

        /// <summary>Strongly-typed accessor for the register bank.</summary>
        public new MockRegisters CpuRegisters { get; }

        /// <summary>Construct a CPU against <paramref name="bus"/> with a fresh register bank.</summary>
        public MockCpu(ISystemBus bus) : base(bus)
        {
            CpuRegisters = new MockRegisters();
            base.CpuRegisters = CpuRegisters;
        }

        /// <summary>Optional disassembler so trace-ring opCodeName population can be exercised.</summary>
        public override DisassemblerBase? DebuggerDisassembler => _disassembler;

        /// <summary>
        /// The address of the current instruction as a breakpoint names it: the value set by
        /// <see cref="SetBreakpointAddress"/>, or PC when none is set.
        /// </summary>
        public override uint BreakpointAddress => _breakpointAddress ?? base.BreakpointAddress;

        /// <summary>
        /// False makes it a CPU that cannot report the program's data accesses.
        /// </summary>
        public bool ReportsLogicalAccesses { get; set; } = true;

        /// <inheritdoc/>
        public override bool WatchLogicalAccesses(RetroCore.Abstractions.Bus.MemoryAccessedHandler? handler) => ReportsLogicalAccesses;

        /// <summary>
        /// When set, the byte every instruction read of the debugger gives, as on a CPU that translates fetches in
        /// another way than loads.
        /// </summary>
        public byte? CodeByte { get; set; }

        /// <inheritdoc/>
        public override byte ReadCodeByteForDebugger(uint address) => CodeByte ?? base.ReadCodeByteForDebugger(address);

        /// <summary>
        /// True makes it a CPU that tells when an instruction reads or writes register A.
        /// </summary>
        public bool ReportsUseOfA { get; set; }

        /// <inheritdoc/>
        public override uint RegisterUseBit(string registerName)
            => ReportsUseOfA && string.Equals(registerName, "A", System.StringComparison.OrdinalIgnoreCase) ? 1u : 0u;

        /// <summary>Test helper — install a disassembler used to populate trace-ring mnemonics.</summary>
        public void SetDisassembler(DisassemblerBase? disassembler) => _disassembler = disassembler;

        /// <summary>Test helper — drive a single instruction through the trace pipeline (both stages).</summary>
        public void PulseTrace(uint pc, uint opCode)
        {
            CpuTraceEvent evt = new CpuTraceEvent(pc, opCode, instructionSize: 1, flags: InstructionFlags.None, cpu: this);
            TraceInstruction(in evt, CpuTraceStage.BeforeExecution);
            TraceInstruction(in evt, CpuTraceStage.AfterExecution);
        }

        /// <summary>
        /// Test helper — make the CPU act like a segmented one, whose breakpoint address is not PC.
        /// </summary>
        /// <param name="address">
        /// The address <see cref="BreakpointAddress"/> returns from now on.
        /// </param>
        public void SetBreakpointAddress(uint address) => _breakpointAddress = address;

        /// <summary>Test helper — trigger a stop-mode transition.</summary>
        public void TriggerStop(StopMode mode, string reason, uint faultingPc = 0)
            => EnterStopMode(mode, reason, faultingPc);

        /// <summary>Test helper — clear stop mode (as if the user hit Continue).</summary>
        public void TriggerResume() => ClearStopMode();

        /// <summary>Test helper — bump retired-instruction / cycle counters.</summary>
        public void TriggerAccount(int cycles) => AccountInstruction(cycles);
    }
}
