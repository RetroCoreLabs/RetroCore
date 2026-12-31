//
// SPDX-License-Identifier: MIT
// Copyright (c) 1985-2026 Ronny Hansen
// RetroCore Labs — https://github.com/RetroCoreLabs
// RetroCore -- Emulating yesterday's technology with today's code
//

using NUnit.Framework;
using RetroCore.Abstractions.Bus;
using RetroCore.Abstractions.Cpu;
using RetroCore.CPU.MC68K;
using RetroCore.Machines.Base;
using RetroCore.Testing;

namespace RetroCore.Machines.MacIIci.Tests
{
    /// <summary>
    /// With the MMU of the 68030 on, the debugger's windows show the memory the program sees, and a look changes
    /// nothing in the machine.
    /// </summary>
    /// <remarks>
    /// The page tables: 32 KB pages (TC.PS = 15), table A indexed by 8 bits and table B by 9, short descriptors.
    /// Logical page 0x80000 is physical page 0x90000; the rest of the first 16 MB is where its number says; the next
    /// 16 MB have no page. MC68030 User's Manual, section 9.
    /// </remarks>
    [TestFixture]
    public sealed class MacIIciDebuggerMmuTests
    {
        private const uint TableA = 0x10000;
        private const uint TableB = 0x12000;
        private const uint Logical = 0x80000;
        private const uint Physical = 0x90000;
        private const uint Unmapped = 0x0100_0000;
        private const uint PageSize = 0x8000;
        private const uint TableDescriptor = 2;
        private const uint PageDescriptor = 1;
        private const uint TranslationControl = 0x80F0_8900;

        private MacIIciMachine _machine = null!;
        private MC68KCpu _cpu = null!;

        /// <summary>
        /// Builds the tables, puts JSR $00084000 on the physical page and MOVEQ #1,D0 where the logical address
        /// would be without translation, and turns the MMU on.
        /// </summary>
        [SetUp]
        public void SetUp()
        {
            _machine = new MacIIciMachine();
            _cpu = _machine.Cpu68030;
            _machine.Bus.WriteMemory32(TableA, TableB | TableDescriptor);
            _machine.Bus.WriteMemory32(TableA + 4, 0);
            for (uint page = 0; page < 512; page++)
            {
                uint logical = page * PageSize;
                _machine.Bus.WriteMemory32(TableB + (page * 4), (logical == Logical ? Physical : logical) | PageDescriptor);
            }

            _machine.Bus.WriteMemory16(Physical, 0x4EB9);
            _machine.Bus.WriteMemory32(Physical + 2, Logical + 0x4000);
            _machine.Bus.WriteMemory16(Logical, 0x7001);
            ref CpuState state = ref _cpu.State;
            state.CRP = TableA;
            state.CRPLimit = 0x7FFF_0000 | TableDescriptor;
            state.TC = TranslationControl;
            state.MmuEnabled = 1;
            state.PC = Logical;
            state.SSP = 0x20000;
        }

        /// <summary>
        /// Lets the machine go.
        /// </summary>
        [TearDown]
        public void TearDown() => _machine.Dispose();

        /// <summary>
        /// The disassembly, the memory and watch windows and step over read the page the program runs on.
        /// </summary>
        [Test]
        public void TheWindows_ShowTheLogicalMemory()
        {
            Assert.That(_cpu.DebuggerDisassembler!.GetMnemonicOnly(Logical), Is.EqualTo("JSR").IgnoreCase, "disassembly");
            Assert.That(_cpu.ReadByteForDebugger(Logical), Is.EqualTo((byte)0x4E), "memory and watch window");
            Assert.That(_cpu.TryGetStepOverTarget(out uint after), Is.True, "step over sees the call");
            Assert.That(after, Is.EqualTo(Logical + 6));

            _cpu.ExecuteOneSafe();
            Assert.That(_cpu.State.PC, Is.EqualTo(Logical + 0x4000), "the program runs the same instruction");
        }

        /// <summary>
        /// The bus activity window sees each access of the program at its physical address.
        /// </summary>
        [Test]
        public void TheActivityWindow_SeesEveryAccess() => BusSeesEveryAccessCheck.Run(_machine, _cpu, Logical + 0x1000, Physical + 0x1000);

        /// <summary>
        /// A byte typed into the memory window goes to the page the program reads it from.
        /// </summary>
        [Test]
        public void AWriteOfTheDebugger_GoesToTheLogicalMemory()
        {
            _cpu.WriteByteForDebugger(Logical + 0x100, 0x5A);
            _cpu.WriteByteForDebugger(Unmapped, 0xA5);

            Assert.That(_machine.Bus.ReadMemory(Physical + 0x100), Is.EqualTo((byte)0x5A));
            Assert.That(_machine.Bus.ReadMemory(Logical + 0x100), Is.Not.EqualTo((byte)0x5A), "not to the physical address of the same number");
        }

        /// <summary>
        /// An address with no page shows ones and raises nothing.
        /// </summary>
        [Test]
        public void AnAddressWithNoPage_ShowsOnes()
        {
            Assert.That(_cpu.ReadByteForDebugger(Unmapped), Is.EqualTo((byte)0xFF));
            Assert.That(_cpu.DebuggerDisassembler!.DisassembleSingleInstruction(Unmapped), Is.EqualTo("ILLEGAL"), "$FFFF");
            Assert.That(_cpu.State.PC, Is.EqualTo(Logical));
        }

        /// <summary>
        /// The page tables are looked at, not read: nothing that watches the bus sees an access, the descriptors
        /// keep their U and M bits, and no translation is remembered.
        /// </summary>
        [Test]
        public void ALook_ReadsNoTableForReal_AndRemembersNothing()
        {
            Mc68030Pmmu pmmu = new Mc68030Pmmu(_cpu);
            uint descriptor = TableB + (Logical / PageSize * 4);
            int accesses = 0;
            MemoryAccessedHandler watcher = (address, space, value, isWrite, device, type) => accesses++;
            _machine.Bus.MemoryAccessed += watcher;

            bool mapped = pmmu.TranslateAtContext(Logical + 4, AccessKind.Write, 5, -1, out uint physical, out _, out _);
            int byThePmmu = accesses;
            _cpu.ReadByteForDebugger(Logical);
            _cpu.DebuggerDisassembler!.DisassembleSingleInstruction(Logical);
            bool translated = _cpu.TryTranslateLogicalToPhysical(Logical + 4, true, out uint same);

            _machine.Bus.MemoryAccessed -= watcher;
            Assert.That(mapped, Is.True);
            Assert.That(physical, Is.EqualTo(Physical + 4));
            Assert.That(translated, Is.True);
            Assert.That(same, Is.EqualTo(Physical + 4));
            Assert.That(byThePmmu, Is.Zero, "accesses of the PMMU's look");
            Assert.That(accesses, Is.Zero, "accesses of the debugger's windows");
            Assert.That(_machine.Bus.ReadMemory32(descriptor), Is.EqualTo(Physical | PageDescriptor), "U and M");
            Assert.That(_cpu.State.MmuTlbTag, Is.Null, "no translation is kept");
            Assert.That(_cpu.State.AtcValid, Is.Zero);
        }

        /// <summary>
        /// A data breakpoint on a plain address is on the logical address. The same number as a physical address is
        /// another place: here the logical page 0x90000, which shows the same memory.
        /// </summary>
        [Test]
        public void ADataBreakpoint_IsOnTheLogicalAddress()
        {
            LogicalDataBreakpointCheck.StopsAtTheProgramsAddress(_machine, _cpu, LogicalAccessProgram.For68000(Logical, Logical + 0x100), Physical + 0x102);

            // The next logical page shows VIA1: its register 6 is the latch of a timer.
            const uint Chip = Logical + PageSize, Via1 = 0x50F0_0000, TimerLatch = 6 * 0x200;
            _machine.Bus.WriteMemory32(TableB + (Chip / PageSize * 4), Via1 | PageDescriptor);
            DataBreakpointFormsCheck.Run(_machine, _cpu, AccessLoop.For68000(Logical, Logical + 0x100, Chip + TimerLatch, 0xFF),
                address => address < Chip ? address - Logical + Physical : address - Chip + Via1);
        }

        /// <summary>
        /// A breakpoint stops the machine at once, in front of the instruction, and its chips with it.
        /// </summary>
        [Test]
        public void ABreakpoint_StopsTheMachineAtOnce()
        {
            // NOP ; MOVEQ #$55,D0 ; NOP ; BRA back
            _machine.Bus.WriteMemory32(Physical, 0x4E71_7055);
            _machine.Bus.WriteMemory32(Physical + 4, 0x4E71_60F8);
            _cpu.State.InterruptMask = 7;
            BreakpointCheck.StopsStepsAndGoesOn(_machine, Logical + 4, Logical + 6, () => _cpu.State.D0);
        }

        /// <summary>
        /// A translation the CPU keeps goes on until it is flushed, also when the table in memory has changed: the
        /// windows show the page the CPU still uses.
        /// </summary>
        [Test]
        public void ATranslationTheCpuKeeps_IsTheOneShown()
        {
            // A read of data: the 68030 keeps the translations of data and of instructions apart.
            MemoryAccess.ReadWord(ref _cpu.State, Logical);
            _machine.Bus.WriteMemory32(TableB + (Logical / PageSize * 4), Logical | PageDescriptor);

            Assert.That(MemoryAccess.ReadWord(ref _cpu.State, Logical), Is.EqualTo((ushort)0x4EB9), "the program");
            Assert.That(_cpu.ReadByteForDebugger(Logical), Is.EqualTo((byte)0x4E), "the window");
        }

        [Test]
        public void ABreakpoint_StopsTheWholeMachine()
        {
            MachineBase machine = Ready();
            WholeMachineStopsCheck.Run(machine, machine.Cpu, AccessLoop.For68000(Logical, Logical + 0x100), address => address - Logical + Physical);
        }

        [Test]
        public void AfterABreakpoint_NothingIsLost()
            => WholeMachineStopsCheck.LosesNothing(() => Ready(), AccessLoop.For68000(Logical, Logical + 0x100), address => address - Logical + Physical);

        private MacIIciMachine Ready()
        {
            SetUp();
            return _machine;
        }
    }
}
