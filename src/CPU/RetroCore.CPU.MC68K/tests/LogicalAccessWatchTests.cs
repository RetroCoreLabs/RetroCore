//
// SPDX-License-Identifier: MIT
// Copyright (c) 1985-2026 Ronny Hansen
// RetroCore Labs — https://github.com/RetroCoreLabs
// RetroCore -- Emulating yesterday's technology with today's code
//

using System.Collections.Generic;
using NUnit.Framework;
using RetroCore.Abstractions;
using RetroCore.Abstractions.Bus;
using RetroCore.Abstractions.Memory;
using RetroCore.Abstractions.Scheduling;
using RetroCore.Machines.Generic68K;
using RetroCore.SystemBus;
using RetroCore.Testing;

namespace RetroCore.CPU.MC68K.Tests
{
    /// <summary>
    /// The CPU tells a debugger of the program's data accesses by logical address, and does everything else as it
    /// does without the debugger.
    /// </summary>
    [TestFixture]
    public sealed class LogicalAccessWatchTests
    {
        private const uint Program = 0x1000;

        private readonly List<(uint Address, byte Value, bool Write)> _seen = new List<(uint, byte, bool)>();

        private void Note(uint address, int space, byte value, bool isWrite, string deviceName, MemoryAccessType accessType)
            => _seen.Add((address, value, isWrite));

        [SetUp]
        public void SetUp() => _seen.Clear();

        private static MC68KCpu CpuOn(ISystemBus bus, CpuLevel level, params ushort[] words)
        {
            MC68KCpu cpu = new MC68KCpu(bus, level);
            for (int i = 0; i < words.Length; i++) bus.WriteMemory16(Program + (uint)(i * 2), words[i]);
            cpu.State.SupervisorFlag = 1;
            cpu.State.InterruptMask = 7;
            cpu.State.SSP = 0x7000;
            cpu.State.PC = Program;
            return cpu;
        }

        // The same RAM as a plain bus and as the physical bus behind a translator.
        private static SystemBus.SystemBus Ram()
        {
            byte[] bytes = new byte[0x8000];
            return new MachineBuilder()
                .WithCpuType(CpuArchitecture.MC68000)
                .Memory()
                    .Ram(0, 0x7FFF, bytes, "RAM")
                    .Space(0, "RAM")
                    .Ram(0, 0x7FFF, bytes, "RAM")
                .Build();
        }

        /// <summary>
        /// A machine without address translation: the program's address is the bus address.
        /// </summary>
        [Test]
        public void OnAPlainBus_ADataBreakpointStops()
        {
            Generic68KMachine machine = new Generic68KMachine();
            LogicalDataBreakpointCheck.StopsAtTheProgramsAddress(machine, machine.MC68K, LogicalAccessProgram.For68000(0x1000, 0x2000));
            DataBreakpointFormsCheck.Run(machine, machine.MC68K, AccessLoop.For68000(0x1000, 0x2000));
        }

        /// <summary>
        /// Through a translator, a long over two pages is told by its logical addresses and stored in both pages.
        /// </summary>
        [Test]
        public void ThroughATranslator_EachByteIsToldByItsLogicalAddress()
        {
            SystemBus.SystemBus ram = Ram();
            MC68KCpu cpu = CpuOn(ram, CpuLevel.M68020, 0x2080);   // MOVE.L D0,(A0)
            cpu.State.PhysicalBus = ram;
            cpu.State.Translator = new TwoPageTranslator();
            cpu.State.A0 = 0x37FD;
            cpu.State.D0 = 0x11223344;
            cpu.WatchLogicalAccesses(Note);

            cpu.ExecuteOneSafe();

            Assert.That(_seen, Is.EqualTo(new List<(uint, byte, bool)>
            {
                (0x37FD, 0x11, true), (0x37FE, 0x22, true), (0x37FF, 0x33, true), (0x3800, 0x44, true),
            }));
            Assert.That(ram.ReadMemory(0x67FF), Is.EqualTo((byte)0x33), "the first page");
            Assert.That(ram.ReadMemory(0x1000), Is.EqualTo((byte)0x44), "the second page");
        }

        /// <summary>
        /// The debugger's own looks are not the program's, and see the machine's memory as before.
        /// </summary>
        [Test]
        public void TheDebuggersLooks_AreNotTold()
        {
            SystemBus.SystemBus ram = Ram();
            MC68KCpu cpu = CpuOn(ram, CpuLevel.M68000);
            cpu.State.PhysicalBus = ram;
            cpu.State.Translator = new TwoPageTranslator();
            ram.WriteMemory16(0x6000, 0x7001);
            cpu.WatchLogicalAccesses(Note);

            Assert.That(cpu.ReadByteForDebugger(0x3000), Is.EqualTo((byte)0x70));
            Assert.That(cpu.DebuggerDisassembler!.GetMnemonicOnly(0x3000), Is.EqualTo("MOVEQ").IgnoreCase);
            cpu.WriteByteForDebugger(0x3001, 0x02);

            Assert.That(ram.ReadMemory(0x6001), Is.EqualTo((byte)0x02));
            Assert.That(_seen, Is.Empty);
        }

        /// <summary>
        /// The CPU goes back to the machine's translator, or to none, at the next instruction after the watch ends.
        /// </summary>
        /// <param name="translated">
        /// True with a translator.
        /// </param>
        [TestCase(false)]
        [TestCase(true)]
        public void AfterTheWatch_TheCpuIsAsItWas(bool translated)
        {
            SystemBus.SystemBus ram = Ram();
            MC68KCpu cpu = CpuOn(ram, CpuLevel.M68000, 0x2010, 0x4EF9, 0x0000, 0x1000);   // MOVE.L (A0),D0 ; JMP $1000
            cpu.State.PhysicalBus = ram;
            TwoPageTranslator? own = translated ? new TwoPageTranslator() : null;
            cpu.State.Translator = own;
            cpu.State.A0 = 0x2000;
            cpu.WatchLogicalAccesses(Note);
            for (int i = 0; i < 4; i++) cpu.ExecuteOneSafe();
            Assert.That(_seen, Has.Count.EqualTo(8), "two longs read; the program's own words are not told");

            cpu.WatchLogicalAccesses(null);
            for (int i = 0; i < 4; i++) cpu.ExecuteOneSafe();

            Assert.That(_seen, Has.Count.EqualTo(8));
            Assert.That(cpu.State.Translator, Is.SameAs(own));
            Assert.That(cpu.State.PC, Is.EqualTo(Program));
        }

        /// <summary>
        /// The watch can end between any two instructions, also in front of one whose fetch is a word and a long.
        /// </summary>
        [Test]
        public void TheWatchCanEndInFrontOfALongFetch()
        {
            MC68KCpu cpu = CpuOn(Ram(), CpuLevel.M68000, 0x4EF9, 0x0000, 0x1000);
            for (int i = 0; i < 4; i++)
            {
                cpu.WatchLogicalAccesses(Note);
                cpu.ExecuteOneSafe();
                cpu.WatchLogicalAccesses(null);
                cpu.ExecuteOneSafe();
                Assert.That(cpu.State.PC, Is.EqualTo(Program));
                Assert.That(cpu.State.Translator, Is.Null);
            }
        }

        /// <summary>
        /// A bus error is the same with the watch, and an access that did not happen is not told.
        /// </summary>
        [Test]
        public void AnAddressWithNoPage_IsStillABusError()
        {
            SystemBus.SystemBus ram = Ram();
            const uint Handler = 0x2000;
            MC68KCpu cpu = CpuOn(ram, CpuLevel.M68030, 0x2010);   // MOVE.L (A0),D0
            ram.WriteMemory32((uint)TrapVector.BusError * 4, Handler);
            // 32 KB pages, table A of 8 bits (MC68030 User's Manual, section 9): only the first page is there.
            const uint Table = 0x4000;
            ram.WriteMemory32(Table, 1);
            cpu.State.CRP = Table;
            cpu.State.CRPLimit = 0x7FFF_0002;
            cpu.State.TC = 0x80F0_8900;
            cpu.State.MmuEnabled = 1;
            cpu.State.A0 = 0x0100_0000;
            cpu.WatchLogicalAccesses(Note);

            cpu.ExecuteOneSafe();

            Assert.That(cpu.State.PC, Is.EqualTo(Handler));
            Assert.That(_seen, Has.None.Matches<(uint Address, byte Value, bool Write)>(access => access.Address >= 0x0100_0000));
            Assert.That(_seen, Is.Not.Empty, "the stack and the vector are data");
        }

        /// <summary>
        /// Where each access has its place in time, it is at the same clock with the watch.
        /// </summary>
        [Test]
        public void TheAccessClock_IsToldTheSame()
        {
            if (!MC68KCpu.CountsCycles) Assert.Ignore("Needs the build that counts cycles (-p:FastMode=false).");
            List<(int, uint, bool)> without = Clocks(null);
            List<(int, uint, bool)> with = Clocks(Note);

            Assert.That(with, Is.EqualTo(without));
            Assert.That(with, Has.Count.GreaterThan(8));
            Assert.That(_seen, Has.Count.EqualTo(9), "the long written, the long read and the byte read");
        }

        private static List<(int, uint, bool)> Clocks(MemoryAccessedHandler? watcher)
        {
            // MOVE.L D0,(A0) ; MOVE.L $2000,D1 ; MOVE.B (A0),D2
            MC68KCpu cpu = CpuOn(Ram(), CpuLevel.M68000, 0x2080, 0x2239, 0x0000, 0x2000, 0x1410);
            ClockNotes clock = new ClockNotes();
            cpu.AttachAccessClock(clock);
            cpu.State.A0 = 0x2000;
            if (watcher != null) cpu.WatchLogicalAccesses(watcher);
            for (int i = 0; i < 3; i++) cpu.ExecuteOneSafe();
            return clock.Accesses;
        }

        private sealed class ClockNotes : ICpuAccessClock
        {
            public readonly List<(int, uint, bool)> Accesses = new List<(int, uint, bool)>();

            public int BeforeAccess(int cycles, uint address, bool isWrite)
            {
                Accesses.Add((cycles, address, isWrite));
                return 0;
            }

            public void AfterInstruction(int cycles) => Accesses.Add((cycles, 0, false));
        }
    }
}
