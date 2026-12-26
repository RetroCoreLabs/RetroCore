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
    /// The peremptory access error traps: instruction_access_error (tt 0x21) and data_access_error (tt 0x29).
    /// </summary>
    /// <remarks>
    /// SPARC V8 Table 7-1 and section 7.6 keep them apart from the blocking access exceptions
    /// (0x01, 0x09). They are reached two ways: a translator returning
    /// <see cref="TranslationFault.AccessError"/>, and a machine calling
    /// <see cref="SPARCCpu.SignalAccessErrorTrap"/> during an access. Fetch or data is decided by
    /// whether the CPU is fetching, never by the ASI.
    /// </remarks>
    [TestFixture]
    public class AccessErrorTrapTests
    {
        private const uint CodeBase = 0x1000;
        private const uint TrapBase = 0x8000;
        private const uint DataBase = 0x2000;
        private const uint ErrorPage = 0x4000;
        private const uint TrapInstructionAccessError = 0x21;   // V8 Table 7-1
        private const uint TrapDataAccessError = 0x29;          // V8 Table 7-1

        private const int G1 = 1;
        private const int O0 = 8;
        private const int L1 = 17, L2 = 18;
        private const int I0 = 24;

        private SystemBus.SystemBus _physical = null!;
        private SPARCCpu _cpu = null!;
        private ErrorTranslator _translator = null!;

        [SetUp]
        public void SetUp()
        {
            _physical = new SystemBus.MachineBuilder()
                .Memory().Space(0, "OBMEM").Ram(0x0000, 0xFFFF, "phys RAM")
                .Build();
            _cpu = new SPARCCpu(new TestBus(0x10000), CpuLevel.CY7C601);
            _translator = new ErrorTranslator();
            _cpu.State.Translator = _translator;
            _cpu.State.PhysicalBus = _physical;
            _cpu.State.PSR |= CpuState.PSR_ET | CpuState.PSR_S;
            _cpu.State.TBR = TrapBase;
            _cpu.State.PC = CodeBase;
            _cpu.State.NPC = CodeBase + 4;
        }

        [Test]
        public void LD_TranslatorAccessError_IsADataAccessError_AndWritesNoRegister()
        {
            _translator.DataErrorPage = ErrorPage;
            SetReg(G1, ErrorPage);
            SetReg(O0, 0x1111_1111);
            RunOne(EncodeMem(op3: 0x00, rd: O0, rs1: G1));

            AssertTrapped(TrapDataAccessError);
            Assert.That(Reg(I0), Is.EqualTo(0x1111_1111u), "the program's %o0 must be unchanged");
            Assert.That(Reg(L1), Is.EqualTo(CodeBase), "saved PC");
        }

        [Test]
        public void Fetch_TranslatorAccessError_IsAnInstructionAccessError()
        {
            _translator.FetchErrorPage = CodeBase & ~0xFFFu;
            _cpu.ExecuteOne();

            AssertTrapped(TrapInstructionAccessError);
            Assert.That(_cpu.State.HaltedFlag, Is.EqualTo(0));
            Assert.That(Reg(L1), Is.EqualTo(CodeBase));
            Assert.That(Reg(L2), Is.EqualTo(CodeBase + 4));
        }

        [Test]
        public void LDA_Asi9_SignalAccessErrorTrap_IsADataAccessError()
        {
            // A load alternate from an instruction ASI is still a data access.
            _cpu.State.AsiRead = (address, asi, sizeBytes) =>
            {
                _cpu.SignalAccessErrorTrap();
                return 0;
            };
            SetReg(G1, DataBase);
            RunOne(EncodeMemAsi(op3: 0x10, rd: O0, rs1: G1, asi: 0x09));

            AssertTrapped(TrapDataAccessError);
        }

        [Test]
        public void Fetch_UnmappedWithSignalAccessErrorTrap_IsAnInstructionAccessError()
        {
            const uint NoMemory = 0x20000;
            _physical.SetSpaceUnmappedAccessHandler(0, (physicalAddress, space, isRead) => _cpu.SignalAccessErrorTrap());
            _cpu.State.PC = NoMemory;
            _cpu.State.NPC = NoMemory + 4;
            _cpu.ExecuteOne();

            AssertTrapped(TrapInstructionAccessError);
            Assert.That(Reg(L1), Is.EqualTo(NoMemory));
        }

        [Test]
        public void LD_UnmappedWithSignalAccessErrorTrap_IsADataAccessError()
        {
            const uint NoMemory = 0x20000;
            _physical.SetSpaceUnmappedAccessHandler(0, (physicalAddress, space, isRead) => _cpu.SignalAccessErrorTrap());
            SetReg(G1, NoMemory);
            SetReg(O0, 0x2222_2222);
            RunOne(EncodeMem(op3: 0x00, rd: O0, rs1: G1));

            AssertTrapped(TrapDataAccessError);
            Assert.That(Reg(I0), Is.EqualTo(0x2222_2222u), "the program's %o0 must be unchanged");
        }

        // ── Helpers ─────────────────────────────────────────────────────

        /// <summary>
        /// Identity translator that answers one page with <see cref="TranslationFault.AccessError"/>.
        /// </summary>
        private sealed class ErrorTranslator : IAddressTranslator
        {
            public uint DataErrorPage = 0xFFFF_F000u;
            public uint FetchErrorPage = 0xFFFF_F000u;

#pragma warning disable CS0067 // this stub never raises virtual watchpoints
            public event MemoryAccessedHandler? VirtualMemoryAccessed;
#pragma warning restore CS0067

            public bool Translate(uint virtualAddr, AccessKind kind, int sideChannel,
                out uint physicalAddr, out int space, out TranslationFault fault)
            {
                uint page = kind == AccessKind.InstructionFetch ? FetchErrorPage : DataErrorPage;
                space = 0;
                if ((virtualAddr & ~0xFFFu) == page)
                {
                    physicalAddr = 0;
                    fault = TranslationFault.AccessError;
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

        private static uint EncodeMemAsi(int op3, int rd, int rs1, int asi)
            => (3u << 30) | ((uint)rd << 25) | ((uint)op3 << 19) | ((uint)rs1 << 14) | ((uint)asi << 5);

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
        }
    }
}
