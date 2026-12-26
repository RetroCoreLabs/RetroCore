//
// SPDX-License-Identifier: MIT
// Copyright (c) 1985-2026 Ronny Hansen
// RetroCore Labs — https://github.com/RetroCoreLabs
// RetroCore -- Emulating yesterday's technology with today's code
//

using RetroCore.Abstractions.Bus;
using RetroCore.Abstractions.Cpu;
using NUnit.Framework;

namespace RetroCore.CPU.SPARC.Tests
{
    /// <summary>
    /// Access traps (instruction_access_exception, data_access_exception) must be
    /// precise: the trapping instruction changes no program-visible state and
    /// nothing after it runs. SPARC V8 manual §7.1-7.2, pp. 69-71 ("The SPARC
    /// default trap model predicates that all traps must be precise").
    /// </summary>
    /// <remarks>
    /// Every test runs a whole instruction through <see cref="SPARCCpu.ExecuteOne"/>
    /// with a translator that faults on chosen virtual addresses, then looks at the
    /// state a real trap handler would see. Register numbering: after the trap the
    /// window has moved down by one, so the trapping program's %o registers are the
    /// trap window's %i registers (r24..r31), and the saved PC / nPC are the trap
    /// window's %l1 / %l2 (r17 / r18) — V8 §7.5, p. 77.
    /// </remarks>
    [TestFixture]
    public class PreciseAccessTrapTests
    {
        private const uint CodeBase = 0x1000;
        private const uint TrapBase = 0x8000;      // TBR trap base address
        private const uint DataBase = 0x2000;      // a page that translates
        private const uint FaultPage = 0x4000;     // a page that faults on data access
        private const uint TrapDataAccess = 0x09;  // data_access_exception, V8 Table 7-1
        private const uint TrapInstructionAccess = 0x01; // instruction_access_exception

        private const int G1 = 1;
        private const int O0 = 8, O2 = 10, O3 = 11;
        private const int L1 = 17, L2 = 18;
        private const int I0 = 24, I2 = 26, I3 = 27;

        private SystemBus.SystemBus _physical = null!;
        private SPARCCpu _cpu = null!;
        private FaultingTranslator _translator = null!;

        /// <summary>
        /// Identity translator that refuses chosen address ranges.
        /// </summary>
        private sealed class FaultingTranslator : IAddressTranslator
        {
            public uint DataFaultLo = 1, DataFaultHi = 0;    // empty range by default
            public uint FetchFaultLo = 1, FetchFaultHi = 0;

#pragma warning disable CS0067 // this stub never raises virtual watchpoints
            public event MemoryAccessedHandler? VirtualMemoryAccessed;
#pragma warning restore CS0067

            public bool Translate(uint virtualAddr, AccessKind kind, int sideChannel,
                out uint physicalAddr, out int space, out TranslationFault fault)
            {
                bool isFetch = kind == AccessKind.InstructionFetch;
                uint lo = isFetch ? FetchFaultLo : DataFaultLo;
                uint hi = isFetch ? FetchFaultHi : DataFaultHi;
                if (virtualAddr >= lo && virtualAddr <= hi)
                {
                    physicalAddr = 0;
                    space = 0;
                    fault = TranslationFault.PageFault;
                    return false;
                }
                physicalAddr = virtualAddr;
                space = 0;
                fault = TranslationFault.None;
                return true;
            }

            public bool TranslateAtContext(uint virtualAddr, AccessKind kind, int sideChannel, int contextOverride,
                out uint physicalAddr, out int space, out TranslationFault fault)
                => Translate(virtualAddr, kind, sideChannel, out physicalAddr, out space, out fault);

            public bool TestAddress(uint virtualAddr, AccessKind kind, int sideChannel,
                out uint physicalAddr, out int space, out TranslationFault fault)
                => Translate(virtualAddr, kind, sideChannel, out physicalAddr, out space, out fault);

            public void Flush(FlushScope scope, int context, uint virtualAddr) { }

            public void Reset() { }
        }

        [SetUp]
        public void SetUp()
        {
            _physical = new SystemBus.MachineBuilder()
                .Memory().Space(0, "OBMEM").Ram(0x0000, 0xFFFF, "phys RAM")
                .Build();
            _cpu = new SPARCCpu(new TestBus(0x10000), CpuLevel.CY7C601);
            _translator = new FaultingTranslator { DataFaultLo = FaultPage, DataFaultHi = FaultPage + 0xFFF };
            _cpu.State.Translator = _translator;
            _cpu.State.PhysicalBus = _physical;
            _cpu.State.PSR |= CpuState.PSR_ET | CpuState.PSR_S;
            _cpu.State.TBR = TrapBase;
            _cpu.State.PC = CodeBase;
            _cpu.State.NPC = CodeBase + 4;
        }

        // ── Loads ───────────────────────────────────────────────────────

        [Test]
        public void LD_Faulting_IntoL1_KeepsTheSavedTrapPc()
        {
            // The old code wrote the 0 sentinel into rd AFTER the trap had moved
            // the window, so "ld [..], %l1" overwrote the saved PC with 0.
            SetReg(G1, FaultPage);
            RunOne(EncodeMem(op3: 0x00, rd: L1, rs1: G1));

            AssertTrapped(TrapDataAccess);
            Assert.That(Reg(L1), Is.EqualTo(CodeBase), "trap window %l1 must hold the PC of the faulting LD");
            Assert.That(Reg(L2), Is.EqualTo(CodeBase + 4), "trap window %l2 must hold its nPC");
        }

        [Test]
        public void LD_Faulting_IntoI0_LeavesTheCallersOutRegistersAlone()
        {
            // rd = %i0 written in the trap window lands on the faulting program's %o0.
            SetReg(G1, FaultPage);
            SetReg(O0, 0x1111_1111);
            RunOne(EncodeMem(op3: 0x00, rd: I0, rs1: G1));

            AssertTrapped(TrapDataAccess);
            Assert.That(Reg(I0), Is.EqualTo(0x1111_1111u), "the program's %o0 (trap window %i0) must be unchanged");
        }

        [Test]
        public void LDD_SecondWordFaulting_WritesNeitherRegister()
        {
            // Only the second word faults (as a bus timeout on ea+4 would).
            _translator.DataFaultLo = DataBase + 4;
            _translator.DataFaultHi = DataBase + 7;
            _physical.WritePhysical32(DataBase, 0, 0xAAAA_AAAA);
            SetReg(G1, DataBase);
            SetReg(O2, 0x2222_2222);
            SetReg(O3, 0x3333_3333);
            RunOne(EncodeMem(op3: 0x03, rd: O2, rs1: G1));

            AssertTrapped(TrapDataAccess);
            Assert.That(Reg(I2), Is.EqualTo(0x2222_2222u), "%o2 must not take the first word");
            Assert.That(Reg(I3), Is.EqualTo(0x3333_3333u), "%o3 must be unchanged");
        }

        // ── Atomics ─────────────────────────────────────────────────────

        [Test]
        public void LDSTUB_Faulting_EntersOneTrap_AndDoesNotHalt()
        {
            // The old code went on to the store after the faulting read; the store
            // faulted too and trapped with ET = 0, which is error_mode (halt).
            SetReg(G1, FaultPage);
            SetReg(O0, 0x4444_4444);
            RunOne(EncodeMem(op3: 0x0D, rd: O0, rs1: G1));

            AssertTrapped(TrapDataAccess);
            Assert.That(_cpu.State.HaltedFlag, Is.EqualTo(0), "one fault must enter one trap, not error_mode");
            Assert.That(Reg(I0), Is.EqualTo(0x4444_4444u), "the program's %o0 must be unchanged");
        }

        [Test]
        public void SWAP_Faulting_LeavesRegisterAndMemoryAlone()
        {
            SetReg(G1, FaultPage);
            SetReg(O0, 0x5555_5555);
            RunOne(EncodeMem(op3: 0x0F, rd: O0, rs1: G1));

            AssertTrapped(TrapDataAccess);
            Assert.That(_cpu.State.HaltedFlag, Is.EqualTo(0), "one fault must enter one trap, not error_mode");
            Assert.That(Reg(I0), Is.EqualTo(0x5555_5555u), "the program's %o0 must be unchanged");
        }

        [Test]
        public void SWAP_StoreHalfFaulting_DoesNotWriteTheRegister()
        {
            // Read succeeds, write faults (a read-only page): rd must keep its value.
            _translator.DataFaultLo = 1;
            _translator.DataFaultHi = 0;
            FaultingTranslatorWritesOnly writeOnly = new FaultingTranslatorWritesOnly(FaultPage);
            _cpu.State.Translator = writeOnly;
            _physical.WritePhysical32(FaultPage, 0, 0x6666_6666);
            SetReg(G1, FaultPage);
            SetReg(O0, 0x7777_7777);
            RunOne(EncodeMem(op3: 0x0F, rd: O0, rs1: G1));

            AssertTrapped(TrapDataAccess);
            Assert.That(Reg(I0), Is.EqualTo(0x7777_7777u), "the program's %o0 must not take the memory word");
            Assert.That(_physical.ReadPhysical32(FaultPage, 0), Is.EqualTo(0x6666_6666u), "memory must be unchanged");
        }

        // ── Stores ──────────────────────────────────────────────────────

        [Test]
        public void STD_SecondWordFaulting_DoesNotWriteTheSecondWord()
        {
            _translator.DataFaultLo = DataBase + 4;
            _translator.DataFaultHi = DataBase + 7;
            _physical.WritePhysical32(DataBase + 4, 0, 0xBBBB_BBBB);
            SetReg(G1, DataBase);
            SetReg(O2, 0x1234_5678);
            SetReg(O3, 0x9ABC_DEF0);
            RunOne(EncodeMem(op3: 0x07, rd: O2, rs1: G1));

            AssertTrapped(TrapDataAccess);
            Assert.That(_cpu.State.HaltedFlag, Is.EqualTo(0));
            Assert.That(_physical.ReadPhysical32(DataBase + 4, 0), Is.EqualTo(0xBBBB_BBBBu), "faulting half must not be written");
        }

        // ── Instruction fetch ───────────────────────────────────────────

        [Test]
        public void Fetch_Faulting_TrapsWithInstructionAccess_AndExecutesNothing()
        {
            // The old code went on to execute the 0 sentinel as an instruction
            // (UNIMP -> illegal_instruction with ET = 0 -> error_mode).
            _translator.FetchFaultLo = CodeBase;
            _translator.FetchFaultHi = CodeBase + 0xFFF;
            _cpu.ExecuteOne();

            AssertTrapped(TrapInstructionAccess);
            Assert.That(_cpu.State.HaltedFlag, Is.EqualTo(0), "the sentinel word must not be executed");
            Assert.That(Reg(L1), Is.EqualTo(CodeBase), "trap window %l1 must hold the PC that could not be fetched");
            Assert.That(Reg(L2), Is.EqualTo(CodeBase + 4));
        }

        [Test]
        public void LD_NotFaulting_StillLoads_AndAdvances()
        {
            _physical.WritePhysical32(DataBase, 0, 0xCAFE_F00D);
            SetReg(G1, DataBase);
            RunOne(EncodeMem(op3: 0x00, rd: O0, rs1: G1));

            Assert.That(Reg(O0), Is.EqualTo(0xCAFE_F00Du));
            Assert.That(_cpu.State.PC, Is.EqualTo(CodeBase + 4));
            Assert.That(_cpu.State.PSR & CpuState.PSR_ET, Is.Not.EqualTo(0u), "no trap");
        }

        // ── Helpers ─────────────────────────────────────────────────────

        /// <summary>
        /// Translator that lets reads through and refuses writes to one page.
        /// </summary>
        private sealed class FaultingTranslatorWritesOnly : IAddressTranslator
        {
            private readonly uint _page;

#pragma warning disable CS0067 // this stub never raises virtual watchpoints
            public event MemoryAccessedHandler? VirtualMemoryAccessed;
#pragma warning restore CS0067

            public FaultingTranslatorWritesOnly(uint page) { _page = page; }

            public bool Translate(uint virtualAddr, AccessKind kind, int sideChannel,
                out uint physicalAddr, out int space, out TranslationFault fault)
            {
                space = 0;
                if (kind == AccessKind.Write && (virtualAddr & ~0xFFFu) == _page)
                {
                    physicalAddr = 0;
                    fault = TranslationFault.WriteToReadOnly;
                    return false;
                }
                physicalAddr = virtualAddr;
                fault = TranslationFault.None;
                return true;
            }

            public bool TranslateAtContext(uint virtualAddr, AccessKind kind, int sideChannel, int contextOverride,
                out uint physicalAddr, out int space, out TranslationFault fault)
                => Translate(virtualAddr, kind, sideChannel, out physicalAddr, out space, out fault);

            public bool TestAddress(uint virtualAddr, AccessKind kind, int sideChannel,
                out uint physicalAddr, out int space, out TranslationFault fault)
                => Translate(virtualAddr, kind, sideChannel, out physicalAddr, out space, out fault);

            public void Flush(FlushScope scope, int context, uint virtualAddr) { }

            public void Reset() { }
        }

        // ── Bus errors reported by the machine (SignalAccessError) ──────

        [Test]
        public void LDA_Asi9_BusError_IsADataAccessException()
        {
            // A load alternate from the supervisor instruction space is still a data
            // access: V8 Appendix B.1 lists data_access_exception for every load. The old
            // code chose the trap type from the ASI, so this entered tt 0x01.
            _cpu.State.AsiRead = (address, asi, sizeBytes) =>
            {
                _cpu.SignalAccessError();
                return 0;
            };
            SetReg(G1, DataBase);
            RunOne(EncodeMemAsi(op3: 0x10, rd: O0, rs1: G1, asi: 0x09));

            AssertTrapped(TrapDataAccess);
        }

        [Test]
        public void STA_Asi8_BusError_IsADataAccessException()
        {
            // V8 Appendix B.4 lists data_access_exception for every store.
            _cpu.State.AsiWrite = (address, asi, sizeBytes, value) => _cpu.SignalAccessError();
            SetReg(G1, DataBase);
            RunOne(EncodeMemAsi(op3: 0x14, rd: O0, rs1: G1, asi: 0x08));

            AssertTrapped(TrapDataAccess);
        }

        [Test]
        public void Fetch_BusError_IsAnInstructionAccessException()
        {
            // The fetch reaches a physical address nobody answers; the bus reports it the
            // way a machine's unmapped-access handler does.
            const uint NoMemory = 0x20000;
            _physical.SetSpaceUnmappedAccessHandler(0, (physicalAddress, space, isRead) => _cpu.SignalAccessError());
            _cpu.State.PC = NoMemory;
            _cpu.State.NPC = NoMemory + 4;
            _cpu.ExecuteOne();

            AssertTrapped(TrapInstructionAccess);
            Assert.That(Reg(L1), Is.EqualTo(NoMemory), "trap window %l1 must hold the PC of the failed fetch");
        }

        /// <summary>
        /// Format 3 alternate-space instruction, i = 0, rs2 = g0: <c>op3 [rs1 + g0] asi, rd</c>.
        /// </summary>
        private static uint EncodeMemAsi(int op3, int rd, int rs1, int asi)
            => (3u << 30) | ((uint)rd << 25) | ((uint)op3 << 19) | ((uint)rs1 << 14) | ((uint)asi << 5);

        /// <summary>
        /// Format 3 memory instruction, i = 1, simm13 = 0: <c>op3 [rs1 + 0], rd</c>.
        /// </summary>
        private static uint EncodeMem(int op3, int rd, int rs1)
            => (3u << 30) | ((uint)rd << 25) | ((uint)op3 << 19) | ((uint)rs1 << 14) | (1u << 13);

        private void RunOne(uint instruction)
        {
            _physical.WritePhysical32(CodeBase, 0, instruction);
            _cpu.ExecuteOne();
        }

        private void SetReg(int reg, uint value) => RegisterAccess.WriteReg(ref _cpu.State, reg, value);

        private uint Reg(int reg) => RegisterAccess.ReadReg(ref _cpu.State, reg);

        private void AssertTrapped(uint expectedTt)
        {
            Assert.That(_cpu.State.PSR & CpuState.PSR_ET, Is.EqualTo(0u), "a trap must have been entered (ET = 0)");
            Assert.That((_cpu.State.TBR >> 4) & 0xFF, Is.EqualTo(expectedTt), "TBR.tt");
            Assert.That(_cpu.State.PC, Is.EqualTo(TrapBase | (expectedTt << 4)), "PC must be at the trap table entry");
            Assert.That(_cpu.State.NPC, Is.EqualTo((TrapBase | (expectedTt << 4)) + 4));
        }
    }
}
