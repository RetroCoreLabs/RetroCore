//
// SPDX-License-Identifier: MIT
// Copyright (c) 1985-2026 Ronny Hansen
// RetroCore Labs — https://github.com/RetroCoreLabs
// RetroCore -- Emulating yesterday's technology with today's code
//

using System;
using NUnit.Framework;
using RetroCore.CPU.MC68K;

namespace RetroCore.Machines.Amiga.Tests
{
    /// <summary>
    /// The board of the Amiga 4000/030: what answers where, and at which rate. The facts are on the pages of
    /// amiga-internals for the machine, Fat Gary, RAMSEY and the battery clock.
    /// </summary>
    [TestFixture]
    public class Amiga4000BoardTests
    {
        private const uint FastMemory = 0x07000000;

        private const uint CiaADirection = 0xBFE201;
        private const uint CiaAPort = 0xBFE001;
        private const uint BusErrorVector = 8;
        private const uint Handler = 0x3000;

        private static Amiga4000Machine Machine(params string[] options)
        {
            Amiga4000Machine machine = new Amiga4000Machine(TestRom.With(0x60FE));
            machine.ConfigureFromArgs(options);
            return machine;
        }

        private static Amiga4000Machine WithMemoryAtZero(params string[] options)
        {
            Amiga4000Machine machine = Machine(options);
            machine.Bus.WriteMemory(CiaAPort, 0);
            machine.Bus.WriteMemory(CiaADirection, 0x03);
            return machine;
        }

        [Test]
        public void TheRomLiesAtZero_ForAsLongAsCiaASaysSo()
        {
            Amiga4000Machine machine = Machine();
            Assert.That(machine.Bus.ReadMemory32(4), Is.EqualTo(TestRom.Code));
            machine.Bus.WriteMemory(CiaADirection, 0x03);
            Assert.That(machine.Bus.ReadMemory32(4), Is.Zero, "the port gives 0");
            machine.Bus.WriteMemory(CiaAPort, 1);
            Assert.That(machine.Bus.ReadMemory32(4), Is.EqualTo(TestRom.Code), "and 1 brings the ROM back");
        }

        [TestCase(1024, 0x07F00000u)]
        [TestCase(2048, 0x07E00000u)]
        [TestCase(4096, 0x07C00000u)]
        [TestCase(8192, 0x07800000u)]
        [TestCase(16384, 0x07000000u)]
        public void FastMemory_GrowsDownFrom07Ffffff(int kilobytes, uint first)
        {
            Amiga4000Machine machine = Machine("--fastram=" + kilobytes);
            machine.Bus.WriteMemory32(first, 0x12345678);
            machine.Bus.WriteMemory32(0x07FFFFFC, 0x9ABCDEF0);
            machine.Bus.WriteMemory32(first - 4, 0x55555555);
            Assert.That(machine.Bus.ReadMemory32(first), Is.EqualTo(0x12345678u));
            Assert.That(machine.Bus.ReadMemory32(0x07FFFFFC), Is.EqualTo(0x9ABCDEF0u));
            Assert.That(machine.Bus.ReadMemory32(first - 4), Is.Zero);
            machine.ConfigureFromArgs(new[] { "--fastram=0" });
            Assert.That(machine.Bus.ReadMemory32(0x07FFFFFC), Is.Zero);
        }

        [Test]
        public void AsBuilt_ItHas16Megabytes_AndNoMmu()
        {
            Amiga4000Machine machine = Machine();
            machine.Bus.WriteMemory32(0x07000000, 0x12345678);
            Assert.That(machine.Bus.ReadMemory32(0x07000000), Is.EqualTo(0x12345678u));
            Assert.That(machine.Processor.HasMmu, Is.False);
            machine.ConfigureFromArgs(new[] { "--cpu=68030" });
            Assert.That(machine.Processor.HasMmu, Is.True);
        }

        // FMOVE.L #6,FP0 ; FMOVE.L FP0,D0 ; BRA.S itself. Without the chip the first one ends in the F-line exception.
        internal static readonly int[] s_sixThroughFloatingPoint = { 0xF23C, 0x4000, 0x0000, 0x0006, 0xF200, 0x6000, 0x60FE };

        [TestCase(0u)]
        [TestCase(6u, "--fpu=68882")]
        [TestCase(6u, "--fpu=68882", "--fastram=1024")]
        [TestCase(0u, "--fpu=68882", "--fpu=none")]
        public void The68882_IsThere_OnlyWhenAskedFor(uint expected, params string[] options)
        {
            Amiga4000Machine machine = new Amiga4000Machine(TestRom.With(s_sixThroughFloatingPoint));
            machine.ConfigureFromArgs(options);
            machine.Run(3);
            Assert.That(machine.Processor.State.D0, Is.EqualTo(expected));
        }

        [TestCase("--fpu=68881")]
        [TestCase("--fastram=512")]
        [TestCase("--fastram=6144")]
        [TestCase("--fastram=32768")]
        [TestCase("--cpu=68020")]
        [TestCase("--cpu=68030", "--fastram=3")]
        public void OptionsThatCannotBe_AreRefused_AndNothingChanges(params string[] options)
        {
            Amiga4000Machine machine = Machine();
            machine.Bus.WriteMemory32(0x07000000, 0x12345678);
            Assert.Throws<ArgumentException>(() => machine.ConfigureFromArgs(options));
            Assert.That(machine.Bus.ReadMemory32(0x07000000), Is.EqualTo(0x12345678u));
            Assert.That(machine.Processor.HasMmu, Is.False);
        }

        /// <summary>
        /// The processor card can hold a 68040 or a 68060. Both have the MMU and the floating point unit inside, so
        /// the socket for the 68882 does not count.
        /// </summary>
        [TestCase(CpuLevel.M68040, 25, "--cpu=68040")]
        [TestCase(CpuLevel.M68060, 50, "--cpu=68060")]
        [TestCase(CpuLevel.M68040, 25, "--cpu=68040", "--fpu=none")]
        [TestCase(CpuLevel.M68060, 50, "--cpu=68030", "--cpu=68060")]
        [TestCase(CpuLevel.M68040, 25, "--cpu=68060", "--cpu=68040")]
        public void A68040OrA68060_CanBeFitted(CpuLevel level, int megahertz, params string[] options)
        {
            Amiga4000Machine machine = new Amiga4000Machine(TestRom.With(s_sixThroughFloatingPoint));
            machine.ConfigureFromArgs(options);
            Assert.That(machine.Processor.State.CpuLevel, Is.EqualTo(level));
            Assert.That(machine.Processor.HasMmu, Is.True);
            Assert.That(machine.CpuClockHz, Is.EqualTo(megahertz * 1_000_000L));
        }

        /// <summary>
        /// The 68060 runs at 50 MHz while the chips and the memory of the board keep their speed: one access to the
        /// fast memory takes 200 ns (A3000+ System Specification, section 2.2.2: five clocks of 25 MHz), which is ten
        /// clocks of the 68060.
        /// </summary>
        [TestCase("--cpu=68040", 25_000_000, 3)]
        [TestCase("--cpu=68060", 50_000_000, 8)]
        public void AFasterProcessor_WaitsLongerForTheSameMemory_AndTheChipsKeepTheirTime(string option, long processorHz, int waits)
        {
            Amiga4000Machine machine = new Amiga4000Machine(TestRom.With(0x4EF9, 0x0700, 0x0000));   // JMP $07000000
            machine.ConfigureFromArgs(new[] { option });
            machine.Bus.WriteMemory16(FastMemory, 0x4E71);          // NOP
            machine.Bus.WriteMemory16(FastMemory + 2, 0x60FC);      // BRA back to it
            machine.Run(10);
            Assert.That(machine.Processor.State.PC, Is.GreaterThanOrEqualTo(FastMemory));

            long clocks = machine.Cpu.TotalCycles;
            long ticks = machine.DeviceScheduler!.CurrentTick;
            TestRom.RunClocks(machine, 1_000_000);
            double boardHz = machine.DeviceScheduler.CpuClockSpeed;
            Assert.That(machine.DeviceScheduler.CurrentTick - ticks, Is.EqualTo((machine.Cpu.TotalCycles - clocks) * boardHz / processorHz).Within(1));
            Assert.That(machine.Processor.State.AccessClock!.BeforeAccess(0, FastMemory, false), Is.EqualTo(waits));
        }

        /// <summary>
        /// A register must be read from the chip each time, and the chips write to their memory too. The other memory and
        /// the ROM may stay in the processor's caches.
        /// </summary>
        [TestCase(0x0000_1000u, true, false)]
        [TestCase(0x0020_0000u, true, true)]
        [TestCase(0x00BF_E000u, false, false)]
        [TestCase(0x00DF_F000u, false, false)]
        [TestCase(0x00E9_0000u, false, false)]
        [TestCase(0x00F8_0000u, true, true)]
        [TestCase(FastMemory, true, true)]
        public void TheBoardTellsWhatMayBeCached(uint address, bool instructions, bool data)
        {
            Amiga4000Machine machine = new Amiga4000Machine(TestRom.With(0x4E71));
            RetroCore.Abstractions.Scheduling.ICpuAccessClock clock = machine.Processor.State.AccessClock!;
            Assert.That(clock.MayCache(address, isInstruction: true), Is.EqualTo(instructions));
            Assert.That(clock.MayCache(address, isInstruction: false), Is.EqualTo(data));
        }

        /// <summary>
        /// The floating point unit inside the 68040 works from the first instruction, with or without a 68882.
        /// </summary>
        [TestCase("--cpu=68040")]
        [TestCase("--cpu=68040", "--fpu=none")]
        public void The68040_HasItsFloatingPointUnitOn(params string[] options)
        {
            Amiga4000Machine machine = new Amiga4000Machine(TestRom.With(s_sixThroughFloatingPoint));
            machine.ConfigureFromArgs(options);
            machine.Run(3);
            Assert.That(machine.Processor.State.D0, Is.EqualTo(6u), "the floating point unit inside the processor");
        }

        /// <summary>
        /// The 68060 starts with its floating point unit switched off (bit DFP of its configuration register), after
        /// power on and after each reset. Kickstart 3.1 builds a save frame of 4 bytes for a new task and the 68060
        /// always reads 12, so with the unit on Kickstart does not get to its first task.
        /// </summary>
        [Test]
        public void The68060_StartsWithItsFloatingPointUnitOff()
        {
            Amiga4000Machine machine = new Amiga4000Machine(TestRom.With(s_sixThroughFloatingPoint));
            machine.ConfigureFromArgs(new[] { "--cpu=68060" });
            Assert.That(machine.Processor.State.PCR & 2, Is.EqualTo(2u), "after fitting");
            machine.Processor.State.PCR = 0;
            machine.Reset();
            Assert.That(machine.Processor.State.PCR & 2, Is.EqualTo(2u), "after a reset");
            machine.Run(3);
            Assert.That(machine.Processor.State.D0, Is.Not.EqualTo(6u), "the floating point instruction did not run");
        }

        /// <summary>
        /// The RESET instruction switches the unit of the 68060 off again, as the reset line does: a system that
        /// switched it on and then starts Kickstart again (a restart from software) must not leave it on.
        /// </summary>
        [Test]
        public void The68060_HasItsFloatingPointUnitOffAgain_AfterTheResetInstruction()
        {
            // NOP, RESET, then a branch to itself.
            Amiga4000Machine machine = new Amiga4000Machine(TestRom.With(0x4E71, 0x4E70, 0x60FE));
            machine.ConfigureFromArgs(new[] { "--cpu=68060" });
            machine.Processor.SwitchFloatingPointUnit(true);
            machine.Run(1);
            Assert.That(machine.Processor.State.PCR & 2, Is.EqualTo(0u), "still on before the instruction");
            machine.Run(1);
            Assert.That(machine.Processor.State.PCR & 2, Is.EqualTo(2u), "off after the instruction");
        }

        /// <summary>
        /// The 68EC030 can be put back, and is then as it was: no MMU and no floating point.
        /// </summary>
        [Test]
        public void TheProcessorAsSold_CanBePutBack()
        {
            Amiga4000Machine machine = new Amiga4000Machine(TestRom.With(s_sixThroughFloatingPoint));
            machine.ConfigureFromArgs(new[] { "--cpu=68040" });
            machine.ConfigureFromArgs(new[] { "--cpu=68ec030" });
            Assert.That(machine.Processor.State.CpuLevel, Is.EqualTo(CpuLevel.M68030));
            Assert.That(machine.Processor.HasMmu, Is.False);
            machine.Run(3);
            Assert.That(machine.Processor.State.D0, Is.Zero);
        }

        [Test]
        public void FatGary_KeepsOneBitInEachRegister_AndColdStartTellsPowerOnFromReset()
        {
            Amiga4000Machine machine = Machine();
            Assert.That(machine.Bus.ReadMemory(0xDE0000), Is.EqualTo(0x7F), "TIMEOUT");
            Assert.That(machine.Bus.ReadMemory(0xDE0001), Is.EqualTo(0x7F), "TOENB");
            Assert.That(machine.Bus.ReadMemory(0xDE0002), Is.EqualTo(0xFF), "COLDSTART");
            machine.Bus.WriteMemory(0xDE0002, 0);
            machine.Bus.WriteMemory(0xDE0000, 0x80);
            machine.Reset();
            Assert.That(machine.Bus.ReadMemory(0xDE0002), Is.EqualTo(0x7F));
            Assert.That(machine.Bus.ReadMemory(0xDE7FFC), Is.EqualTo(0xFF), "TIMEOUT, at its last repeat");
            machine.ColdReset();
            Assert.That(machine.Bus.ReadMemory(0xDE0002), Is.EqualTo(0xFF));
            Assert.That(machine.Bus.ReadMemory(0xDE0000), Is.EqualTo(0x7F));
        }

        [Test]
        public void FatGary_TellsNumber0()
        {
            Amiga4000Machine machine = Machine();
            machine.Bus.WriteMemory(0xDE1002, 0);
            for (int i = 0; i < 8; i++) Assert.That(machine.Bus.ReadMemory(0xDE1002) & 0x80, Is.Zero);
        }

        [Test]
        public void Ramsey_KeepsItsControlByte_AndTellsVersion0F()
        {
            Amiga4000Machine machine = Machine();
            Assert.That(machine.Bus.ReadMemory(0xDE0003), Is.Zero);
            machine.Bus.WriteMemory(0xDE0003, 0xA5);
            machine.Bus.WriteMemory(0xDE0043, 0x11);
            machine.Reset();
            Assert.That(machine.Bus.ReadMemory(0xDE0003), Is.EqualTo(0xA5));
            Assert.That(machine.Bus.ReadMemory(0xDE0043), Is.EqualTo(0x0F));
            Assert.That(machine.Bus.ReadMemory(0xDE0083), Is.EqualTo(0xFF));
            machine.ColdReset();
            Assert.That(machine.Bus.ReadMemory(0xDE0003), Is.Zero);
        }

        // The last two are not in the list of places that can end in a bus error.
        [TestCase(0xD00000u, true)]
        [TestCase(0xDD0000u, true)]
        [TestCase(0x10000000u, true)]
        [TestCase(0x00300000u, false)]
        [TestCase(0x00F00000u, false)]
        public void AnEmptyAddress_Gives0_OrABusErrorWhenFatGaryIsToldSo(uint address, bool canFail)
        {
            Amiga4000Machine machine = WithMemoryAtZero();
            machine.Bus.WriteMemory32(BusErrorVector, Handler);
            Assert.That(ReadLong(machine, address), Is.EqualTo(0x1006u), "as after power on");
            Assert.That(machine.Processor.State.D0, Is.Zero);

            machine.Bus.WriteMemory(0xDE0001, 0x80);
            Assert.That(ReadLong(machine, address), Is.EqualTo(canFail ? Handler : 0x1006u));
        }

        [TestCase("68ec030", 0x1006u)]
        [TestCase("68030", Handler)]
        public void AWriteToAnEmptyAddress_EndsInABusError_OnlyWithAnMmu(string processor, uint next)
        {
            Amiga4000Machine machine = WithMemoryAtZero("--cpu=" + processor);
            machine.Bus.WriteMemory32(BusErrorVector, Handler);
            machine.Bus.WriteMemory(0xDE0001, 0x80);
            Assert.That(RunOne(machine, 0x23C0, 0x00D0, 0x0000), Is.EqualTo(next));
        }

        [TestCase(0xE00004u)]
        [TestCase(0xA80004u)]
        public void TheRom_IsNotSeenAgain(uint address) => Assert.That(Machine().Bus.ReadMemory32(address), Is.Zero);

        [TestCase(0xDFF000u)]
        [TestCase(0xC00000u)]
        [TestCase(0xCFF000u)]
        public void TheChipRegisters_AnswerFromC00000AndDf0000(uint first)
        {
            Amiga4000Machine machine = Machine();
            machine.Bus.WriteMemory16(first + 0x9A, 0x8020);
            Assert.That(machine.Bus.ReadMemory16(first + 0x1C), Is.EqualTo(0x0020));
        }

        [Test]
        public void TheBatteryClock_GivesTheTime_InTheLowerHalfOfItsAreaOnly()
        {
            Amiga4000Machine machine = Machine();
            machine.SetHostTime(() => new DateTime(2026, 12, 31, 21, 48, 39));
            machine.ColdReset();
            Assert.That(Digit(machine, 0xDC0000, 4) + (10 * Digit(machine, 0xDC0000, 5)), Is.EqualTo(21));
            Assert.That(Digit(machine, 0xDC0000, 0), Is.EqualTo(9));
            Assert.That(Digit(machine, 0xDC7FC0, 0), Is.EqualTo(9));
            Assert.That(Digit(machine, 0xDC8000, 0), Is.Zero);
            // One second of the machine.
            TestRom.RunClocks(machine, (long)machine.CpuClockHz);
            Assert.That(Digit(machine, 0xDC0000, 1), Is.EqualTo(4));
        }

        [Test]
        public void TheProcessorRunsAt25MHz_AndTheChipsKeepTheirRate()
        {
            Amiga4000Machine machine = Machine();
            Assert.That(machine.CpuClockHz, Is.EqualTo(25_000_000));
            int blanks = 0;
            machine.Agnus.OnVerticalSync += () => blanks++;
            TestRom.RunClocks(machine, 250_000_000);
            // 28,375,160 / 8 / 227 / 313 pictures a second.
            Assert.That(blanks, Is.EqualTo(499));
        }

        [Test]
        public void ALongFromTheFastMemory_Takes5Clocks()
        {
            // MOVEM.L (A0),D0-D7/A1-A6 reads 14 longs, MOVEM.L (A0),D0 reads one. The table of the 68030 has four
            // clocks for each, two of them the bus cycle (MC68030 User's Manual, section 11.6). The plain cycle of RAMSEY has five.
            Amiga4000Machine machine = Machine();
            machine.Bus.WriteMemory32(0x07001000, 0x4CD07EFF);
            machine.Bus.WriteMemory32(0x07001004, 0x4CD00001);
            Assert.That(ClocksAt(machine, 0x07001000) - ClocksAt(machine, 0x07001004), Is.EqualTo(13 * 7));
        }

        [Test]
        public void TheIdePort_AnswersAtItsPlace()
        {
            Amiga4000Machine machine = Machine();
            Assert.That(machine.Ide.IsMappedAddress(0xDD2020), Is.True);
            Assert.That(machine.Ide.IsEnabled, Is.True);
        }

        private static int Digit(Amiga4000Machine machine, uint area, uint register) => machine.Bus.ReadMemory(area + (register * 4) + 3) & 15;

        // MOVE.L address,D0. Gives the address of the next instruction.
        private static uint ReadLong(Amiga4000Machine machine, uint address) => RunOne(machine, 0x2039, (int)(address >> 16), (int)(address & 0xFFFF));

        private static uint RunOne(Amiga4000Machine machine, params int[] program)
        {
            for (int i = 0; i < program.Length; i++) machine.Bus.WriteMemory16(0x1000 + (uint)(i * 2), (ushort)program[i]);
            machine.Processor.State.CACR = 0;
            machine.Processor.State.PC = 0x1000;
            machine.Processor.State.D0 = 0xFFFFFFFF;
            machine.Run(1);
            return machine.Processor.State.PC;
        }

        private static long ClocksAt(Amiga4000Machine machine, uint address)
        {
            machine.Processor.State.PC = address;
            machine.Processor.State.A0 = 0x07002000;
            long before = machine.Cpu.TotalCycles;
            machine.Run(1);
            return machine.Cpu.TotalCycles - before;
        }
    }
}
