//
// SPDX-License-Identifier: MIT
// Copyright (c) 1985-2026 Ronny Hansen
// RetroCore Labs — https://github.com/RetroCoreLabs
// RetroCore -- Emulating yesterday's technology with today's code
//

using NUnit.Framework;
using RetroCore.Testing;

namespace RetroCore.Machines.Amiga.Tests
{
    /// <summary>
    /// The board of the Amiga 1200: what answers where, and at which rate. Where the Commodore documents give
    /// a fact the test names it; the rest is not in them.
    /// </summary>
    [TestFixture]
    public class Amiga1200BoardTests
    {
        // Crystal of 28.37516 MHz divided by 2.
        private const long ClocksPerSecond = 14_187_580;

        private const uint Slot = 0xE80000;
        private const uint CiaADirection = 0xBFE201;
        private const uint CiaBPortB = 0xBFD100;
        private const uint CiaBDirection = 0xBFD300;

        private static Amiga1200Machine Machine() => new Amiga1200Machine(TestRom.With(0x60FE));

        private static Amiga1200Machine WithMemoryAtZero(params string[] options)
        {
            Amiga1200Machine machine = Machine();
            machine.ConfigureFromArgs(options);
            machine.Bus.WriteMemory(CiaADirection, 0x03);
            return machine;
        }

        [Test]
        public void AfterReset_TheRomLiesAtZero_UntilTheFirstWriteToCiaA()
        {
            Amiga1200Machine machine = Machine();
            Assert.That(machine.Bus.ReadMemory32(4), Is.EqualTo(TestRom.Code));

            machine.Bus.WriteMemory(CiaBPortB, 0xFF);
            Assert.That(machine.Bus.ReadMemory32(4), Is.EqualTo(TestRom.Code), "a write to CIA-B changes nothing");

            // On an Amiga 500 this byte would keep the ROM there.
            machine.Bus.WriteMemory(0xBFE001, 0x03);
            machine.Bus.WriteMemory32(4, 0x12345678);
            Assert.That(machine.Bus.ReadMemory32(4), Is.EqualTo(0x12345678u));

            machine.Bus.WriteMemory(CiaADirection, 0x03);
            Assert.That(machine.Bus.ReadMemory32(4), Is.EqualTo(0x12345678u), "port A does not bring the ROM back");

            machine.Reset();
            Assert.That(machine.Bus.ReadMemory32(4), Is.EqualTo(TestRom.Code), "a reset does");
        }

        [Test]
        public void TheActivityWindow_SeesEveryAccess()
        {
            Amiga1200Machine machine = WithMemoryAtZero();
            BusSeesEveryAccessCheck.Run(machine, machine.Processor, 0x4000, 0x4000);
        }

        /// <summary>
        /// Data breakpoints in both forms, on chip memory and on a register of CIA-A.
        /// </summary>
        [Test]
        public void ADataBreakpoint_StopsInBothForms()
        {
            Amiga1200Machine machine = WithMemoryAtZero();
            DataBreakpointFormsCheck.Run(machine, machine.Processor, AccessLoop.For68000(0x4000, 0x5000, 0xBFE301));
        }

        [Test]
        public void ChipMemory_Is2Megabytes_WithNoRepeat()
        {
            Amiga1200Machine machine = WithMemoryAtZero();
            machine.Bus.WriteMemory32(0x000100, 0x11111111);
            machine.Bus.WriteMemory32(0x080100, 0x22222222);
            machine.Bus.WriteMemory32(0x100100, 0x44444444);
            machine.Bus.WriteMemory32(0x1FFFFC, 0x33333333);
            Assert.That(machine.Bus.ReadMemory32(0x000100), Is.EqualTo(0x11111111u));
            Assert.That(machine.Bus.ReadMemory32(0x080100), Is.EqualTo(0x22222222u));
            Assert.That(machine.Bus.ReadMemory32(0x1FFFFC), Is.EqualTo(0x33333333u));
        }

        [TestCase(1024, new[] { 0xE5 }, new[] { 0x200000u })]
        [TestCase(2048, new[] { 0xE6 }, new[] { 0x200000u })]
        [TestCase(4096, new[] { 0xE7 }, new[] { 0x400000u })]
        [TestCase(6144, new[] { 0xE7, 0xE6 }, new[] { 0x400000u, 0x200000u })]
        [TestCase(8192, new[] { 0xE0 }, new[] { 0x200000u })]
        public void FastMemory_ShowsItselfAsCards_AndWorksWhereItIsPut(int kilobytes, int[] types, uint[] places)
        {
            // Type byte: Zorro II, "add to the free memory", and the size code (Amiga Hardware Reference Manual,
            // appendix K).
            Amiga1200Machine machine = Machine();
            machine.ConfigureFromArgs(new[] { "--fastram=" + kilobytes });
            int bytes = 0;
            for (int card = 0; card < types.Length; card++)
            {
                int type = (machine.Bus.ReadMemory(Slot) & 0xF0) | (machine.Bus.ReadMemory(Slot + 2) >> 4);
                Assert.That(type, Is.EqualTo(types[card]), "card " + card);
                int size = (type & 7) == 0 ? 0x800000 : 0x8000 << (type & 7);
                Assert.That(machine.Bus.ReadMemory32(places[card]), Is.Zero, "not there yet");
                machine.Bus.WriteMemory(Slot + 0x4A, (byte)(places[card] >> 12));
                machine.Bus.WriteMemory(Slot + 0x48, (byte)(places[card] >> 16));

                uint last = places[card] + (uint)size - 4;
                machine.Bus.WriteMemory32(places[card], 0x12345678);
                machine.Bus.WriteMemory32(last, 0x9ABCDEF0);
                Assert.That(machine.Bus.ReadMemory32(places[card]), Is.EqualTo(0x12345678u));
                Assert.That(machine.Bus.ReadMemory32(last), Is.EqualTo(0x9ABCDEF0u));
                bytes += size;
            }
            Assert.That(bytes, Is.EqualTo(kilobytes * 1024));
            Assert.That(machine.Expansion.IsMappedAddress(Slot), Is.False, "no more cards");

            machine.ConfigureFromArgs(new[] { "--fastram=0" });
            Assert.That(machine.Bus.ReadMemory32(places[0]), Is.Zero, "the card is out");
        }

        [TestCase("512")]
        [TestCase("3072")]
        [TestCase("16384")]
        [TestCase("much")]
        public void FastMemory_OfAnotherSize_IsRefused(string size)
            => Assert.Throws<System.ArgumentException>(() => Machine().ConfigureFromArgs(new[] { "--fastram=" + size }));

        [Test]
        public void FastMemory_IsEmptyAfterPowerOff_AndKeptOverAReset()
        {
            Amiga1200Machine machine = Machine();
            machine.ConfigureFromArgs(new[] { "--fastram=2048" });
            PlaceAt200000(machine);
            machine.Bus.WriteMemory32(0x200000, 0x12345678);
            machine.Reset();
            PlaceAt200000(machine);
            Assert.That(machine.Bus.ReadMemory32(0x200000), Is.EqualTo(0x12345678u));
            // The bus clears only memory that has an address. After this reset the card has none, so the card must be
            // emptied by itself.
            machine.Reset();
            machine.ColdReset();
            PlaceAt200000(machine);
            Assert.That(machine.Bus.ReadMemory32(0x200000), Is.Zero);
        }

        [Test]
        public void ProgramInFastMemory_DoesNotWaitForTheChips()
        {
            // The same MOVEM.L as in LongsFromChipMemory_FollowEachOtherEvery8Clocks, with the program and the data in
            // fast memory. A 68020 takes 3 clocks for an access without waits (MC68020 User's Manual).
            Amiga1200Machine machine = WithMemoryAtZero();
            machine.ConfigureFromArgs(new[] { "--fastram=8192" });
            PlaceAt200000(machine);
            machine.Bus.WriteMemory16(0x201000, 0x4CD0);
            machine.Bus.WriteMemory16(0x201002, 0x7EFF);
            machine.Bus.WriteMemory16(0x201004, 0x4CD0);
            machine.Bus.WriteMemory16(0x201006, 0x0001);
            long all = ClocksAt(machine, 0x201000, 0x202000);
            long one = ClocksAt(machine, 0x201004, 0x202000);
            TestContext.Out.WriteLine("14 longs " + all + " clocks, 1 long " + one);
            Assert.That(all - one, Is.LessThanOrEqualTo(13 * 4));
        }

        [TestCase(4096)]
        [TestCase(8192)]
        public void ChipMemoryAbove2Megabytes_IsOneBlock_ThatTheBlitterReaches(int kilobytes)
        {
            Amiga1200Machine machine = WithMemoryAtZero("--chipram=" + kilobytes);
            uint last = ((uint)kilobytes * 1024) - 4;
            machine.Bus.WriteMemory32(0x000000, 0x11111111);
            machine.Bus.WriteMemory32(0x1FFFFC, 0x22222222);
            machine.Bus.WriteMemory32(0x200000, 0x33333333);
            machine.Bus.WriteMemory32(last, 0x44444444);
            Assert.That(machine.Bus.ReadMemory32(0x000000), Is.EqualTo(0x11111111u));
            Assert.That(machine.Bus.ReadMemory32(0x1FFFFC), Is.EqualTo(0x22222222u));
            Assert.That(machine.Bus.ReadMemory32(0x200000), Is.EqualTo(0x33333333u));
            Assert.That(machine.Bus.ReadMemory32(last), Is.EqualTo(0x44444444u));

            // One word of ones to the last word, with channel D alone (Hardware Reference Manual, chapter 6).
            machine.Bus.WriteMemory16(0xDFF096, 0x8240);
            machine.Bus.WriteMemory16(0xDFF040, 0x01FF);
            machine.Bus.WriteMemory16(0xDFF042, 0);
            machine.Bus.WriteMemory16(0xDFF054, (ushort)(last >> 16));
            machine.Bus.WriteMemory16(0xDFF056, (ushort)(last + 2));
            machine.Bus.WriteMemory16(0xDFF058, 0x0041);
            TestRom.RunClocks(machine, 1000);
            Assert.That(machine.Bus.ReadMemory32(last), Is.EqualTo(0x4444FFFFu));
            Assert.That(machine.Bus.ReadMemory32(0x1FFFFC), Is.EqualTo(0x22222222u), "not at the end of the first 2 MB");

            machine.ConfigureFromArgs(new[] { "--chipram=2048" });
            Assert.That(machine.Bus.ReadMemory32(0x200000), Is.Zero, "2 MB again");
        }

        [TestCase("--chipram=1024")]
        [TestCase("--chipram=16384")]
        [TestCase("--chipram=4096", "--fastram=1024")]
        [TestCase("--fastram=8192", "--chipram=8192")]
        public void ChipMemory_ThatCannotBe_IsRefused_AndNothingChanges(params string[] options)
        {
            Amiga1200Machine machine = WithMemoryAtZero();
            machine.Bus.WriteMemory32(0x1000, 0x12345678);
            Assert.Throws<System.ArgumentException>(() => machine.ConfigureFromArgs(options));
            Assert.That(machine.Bus.ReadMemory32(0x1000), Is.EqualTo(0x12345678u));
            Assert.That(machine.Expansion.IsMappedAddress(Slot), Is.False, "no card");
        }

        [Test]
        public void ChipMemoryAbove2Megabytes_WaitsForTheChipsLikeTheRest()
        {
            Amiga1200Machine machine = WithMemoryAtZero("--chipram=8192");
            long low = ClocksOfMovem(machine, 0x1000, 0x2000);
            long high = ClocksOfMovem(machine, 0x701000, 0x702000);
            Assert.That(high, Is.EqualTo(low).Within(8));
            Assert.That(high, Is.GreaterThan(13 * 7));
        }

        // The place of the last free piece, its size, and where the chain must end up: longer, or with one more piece.
        [TestCase(0x1FF000u, 0x1000u, 0x601000u)]
        [TestCase(0x100000u, 0x1000u, 0x001000u)]
        public void KickstartsList_GetsTheChipMemoryAbove2Megabytes_AtTheFirstLookForCards(uint piece, uint size, uint sizeAfter)
        {
            Amiga1200Machine machine = WithMemoryAtZero("--chipram=8192");
            const uint execBase = 0x1000;
            const uint entry = 0x400;
            const uint end = execBase + 326;
            machine.Bus.WriteMemory32(4, execBase);
            machine.Bus.WriteMemory32(execBase + 322, entry);
            machine.Bus.WriteMemory32(entry, end);
            machine.Bus.WriteMemory16(entry + 14, 0x0703);
            machine.Bus.WriteMemory32(entry + 16, 0x3000);
            machine.Bus.WriteMemory32(entry + 20, 0x420);
            machine.Bus.WriteMemory32(entry + 24, 0x200000);
            machine.Bus.WriteMemory32(entry + 28, 0x100 + size);
            machine.Bus.WriteMemory32(0x3000, piece);
            machine.Bus.WriteMemory32(0x3004, 0x100);
            machine.Bus.WriteMemory32(piece, 0);
            machine.Bus.WriteMemory32(piece + 4, size);

            machine.Bus.ReadMemory(Slot);

            Assert.That(machine.Bus.ReadMemory32(entry + 24), Is.EqualTo(0x800000u), "upper end");
            Assert.That(machine.Bus.ReadMemory32(entry + 28), Is.EqualTo(0x100 + size + 0x600000), "free bytes");
            Assert.That(machine.Bus.ReadMemory32(piece + 4), Is.EqualTo(sizeAfter));
            uint next = machine.Bus.ReadMemory32(piece);
            Assert.That(next, Is.EqualTo(sizeAfter == size ? 0x200000u : 0u));
            if (next != 0)
            {
                Assert.That(machine.Bus.ReadMemory32(next), Is.Zero);
                Assert.That(machine.Bus.ReadMemory32(next + 4), Is.EqualTo(0x600000u));
            }

            // Only once: a program's own list is left alone.
            machine.Bus.WriteMemory32(entry + 24, 0x200000);
            machine.Bus.ReadMemory(Slot);
            Assert.That(machine.Bus.ReadMemory32(entry + 24), Is.EqualTo(0x200000u));
        }

        private static long ClocksOfMovem(Amiga1200Machine machine, uint program, uint data)
        {
            machine.Bus.WriteMemory16(program, 0x4CD0);
            machine.Bus.WriteMemory16(program + 2, 0x7EFF);
            return ClocksAt(machine, program, data);
        }

        private static void PlaceAt200000(Amiga1200Machine machine)
        {
            machine.Bus.WriteMemory(Slot + 0x4A, 0);
            machine.Bus.WriteMemory(Slot + 0x48, 0x20);
        }

        [TestCase(0xF80004u)]
        [TestCase(0xE00004u)]
        [TestCase(0xA80004u)]
        [TestCase(0xB00004u)]
        public void TheRom_IsSeenInFourPlaces(uint address)
        {
            Assert.That(Machine().Bus.ReadMemory32(address), Is.EqualTo(TestRom.Code));
        }

        [Test]
        public void TheChipRegisters_AnswerOnlyFromDf0000()
        {
            Amiga1200Machine machine = Machine();
            machine.Bus.WriteMemory16(0xDFF180, 0x0123);
            machine.Bus.WriteMemory16(0xDFF09A, 0x8020);
            Assert.That(machine.Bus.ReadMemory16(0xDFF01C), Is.EqualTo(0x0020));
            Assert.That(machine.Bus.ReadMemory16(0xC0001C), Is.Not.EqualTo(0x0020));
            machine.Bus.WriteMemory16(0xC0009A, 0x8010);
            machine.Bus.WriteMemory16(0xDEF09A, 0x8010);
            Assert.That(machine.Bus.ReadMemory16(0xDFF01C), Is.EqualTo(0x0020));
        }

        [Test]
        public void TheCias_AnswerOnlyFromBf0000()
        {
            Amiga1200Machine machine = Machine();
            machine.Bus.WriteMemory(0xBFE301, 0xFF);
            machine.Bus.WriteMemory(0xBFE101, 0xA5);
            Assert.That(machine.Bus.ReadMemory(0xBFE101), Is.EqualTo(0xA5));
            Assert.That(machine.Bus.ReadMemory(0xBEE101), Is.Not.EqualTo(0xA5));
            machine.Bus.WriteMemory(0xA0E101, 0x5A);
            Assert.That(machine.Bus.ReadMemory(0xBFE101), Is.EqualTo(0xA5));
        }

        [Test]
        public void GayleTellsItsNumber_AndAliceAndLisaTellTheirs()
        {
            Amiga1200Machine machine = Machine();
            // One bit at a time in bit 7: $D1.
            int number = 0;
            machine.Bus.WriteMemory(0xDE1000, 0);
            for (int i = 0; i < 8; i++) number = (number << 1) | (machine.Bus.ReadMemory(0xDE1000) >> 7);
            Assert.That(number, Is.EqualTo(0xD1));
            Assert.That((machine.Bus.ReadMemory16(0xDFF004) >> 8) & 0x7F, Is.EqualTo(0x23), "Alice, PAL");
            Assert.That(machine.Bus.ReadMemory16(0xDFF07C) & 0xFF, Is.EqualTo(0xF8), "Lisa");
        }

        [TestCase(0xD80000)]
        [TestCase(0xD90000)]
        [TestCase(0xDC0000)]
        [TestCase(0xDD2000)]
        public void WhereGayleHasNothing_ItGivesZero(int address)
        {
            // MOVE.W (address).L,D0 in chip memory. The clock place at $DC0000 is empty on this model.
            Amiga1200Machine machine = WithMemoryAtZero();
            int[] program = { 0x3039, address >> 16, address & 0xFFFF, 0x4E75 };
            for (int i = 0; i < program.Length; i++) machine.Bus.WriteMemory16(0x1000 + (uint)(i * 2), (ushort)program[i]);
            machine.Processor.State.PC = 0x1000;
            machine.Processor.State.D0 = 0xFFFFFFFF;
            machine.Run(1);
            Assert.That(machine.Processor.State.D0, Is.EqualTo(0xFFFF0000u));
        }

        [Test]
        public void TheInsideDrive_GivesTheIdentityOfA35InchDrive()
        {
            // Turn the motor on and off, then select once for each bit. A low ready line on all 32 is the 3.5 inch
            // drive (Amiga Hardware Reference Manual, appendix E, "Identification Mode").
            Amiga1200Machine machine = WithMemoryAtZero();
            machine.Bus.WriteMemory(CiaBDirection, 0xFF);
            machine.Bus.WriteMemory(CiaBPortB, 0x7F);
            machine.Bus.WriteMemory(CiaBPortB, 0x77);
            machine.Bus.WriteMemory(CiaBPortB, 0xFF);
            machine.Bus.WriteMemory(CiaBPortB, 0xF7);
            machine.Bus.WriteMemory(CiaBPortB, 0xFF);
            TestRom.RunClocks(machine, 1000);
            for (int i = 0; i < 32; i++)
            {
                machine.Bus.WriteMemory(CiaBPortB, 0xF7);
                Assert.That(machine.Bus.ReadMemory(0xBFE001) & 0x20, Is.Zero, "bit " + i);
                machine.Bus.WriteMemory(CiaBPortB, 0xFF);
            }
        }

        [Test]
        public void VerticalBlank_Comes49Point9TimesASecond()
        {
            // 28,375,160 / 8 / 227 / 313 (Hardware Reference Manual, chapter 2).
            Amiga1200Machine machine = Machine();
            int blanks = 0;
            machine.Agnus.OnVerticalSync += () => blanks++;
            TestRom.RunClocks(machine, ClocksPerSecond * 10);
            Assert.That(blanks, Is.EqualTo(499));
        }

        [Test]
        public void TicksAndProcessorClocks_AreTheSame()
        {
            Amiga1200Machine machine = new Amiga1200Machine(TestRom.With(0x2039, 0x0000, 0x1000, 0x1039, 0x00BF, 0xE001, 0x60F2));
            long clocks = machine.Cpu.TotalCycles;
            long ticks = machine.DeviceScheduler!.CurrentTick;
            TestRom.RunClocks(machine, ClocksPerSecond);
            Assert.That(machine.DeviceScheduler.CurrentTick - ticks, Is.EqualTo(machine.Cpu.TotalCycles - clocks));
        }

        [Test]
        public void CiaTimer_CountsTheEClockOfThe68000()
        {
            // 709,379 a second, as on the Amiga 500; a timer loaded with 7092 runs out every 7093 of them.
            Amiga1200Machine machine = Machine();
            machine.Bus.WriteMemory(0xBFE401, 7092 & 0xFF);
            machine.Bus.WriteMemory(0xBFE501, 7092 >> 8);
            machine.Bus.WriteMemory(0xBFEE01, 0x11);
            int ends = 0;
            for (int i = 0; i < 1000; i++)
            {
                TestRom.RunClocks(machine, ClocksPerSecond / 1000);
                if ((machine.Bus.ReadMemory(0xBFED01) & 1) != 0) ends++;
            }
            Assert.That(ends, Is.EqualTo(100).Within(1));
        }

        [Test]
        public void LongsFromChipMemory_FollowEachOtherEvery8Clocks()
        {
            // MOVEM.L (A0),D0-D7/A1-A6 reads 14 longs; with nothing on the screen each takes two colour clocks.
            Amiga1200Machine machine = WithMemoryAtZero();
            machine.Bus.WriteMemory16(0x1000, 0x4CD0);
            machine.Bus.WriteMemory16(0x1002, 0x7EFF);
            machine.Bus.WriteMemory16(0x1004, 0x4CD0);
            machine.Bus.WriteMemory16(0x1006, 0x0001);
            long all = ClocksAt(machine, 0x1000);
            long one = ClocksAt(machine, 0x1004);
            Assert.That(all - one, Is.EqualTo(13 * 8).Within(8));
        }

        private static long ClocksAt(Amiga1200Machine machine, uint address, uint data = 0x2000)
        {
            machine.Processor.State.PC = address;
            machine.Processor.State.A0 = data;
            long before = machine.Cpu.TotalCycles;
            machine.Run(1);
            return machine.Cpu.TotalCycles - before;
        }
    }
}
