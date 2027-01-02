//
// SPDX-License-Identifier: MIT
// Copyright (c) 1985-2026 Ronny Hansen
// RetroCore Labs — https://github.com/RetroCoreLabs
// RetroCore -- Emulating yesterday's technology with today's code
//

using System;
using NUnit.Framework;

namespace RetroCore.CPU.Microcode.ND500UC.Tests
{
    /// <summary>
    /// The kinds of entry in the table of physical segments, for a data segment and for a program segment: what a read or a run through each gives, and the faults.
    /// </summary>
    /// <remarks>
    /// The walk is the microprogram's, 012074B to 012140B for data and 012212B to 012265B for instructions. The capability of the segment gives the number of the physical segment; its entry in the
    /// table has a page number in bits 0 to 13 and a kind in bits 14 and 15 (012116B to 012122B):
    ///  - kind 0: the segment is that one page.
    ///  - kind 1: the page is an index of pages, with bits 11 to 20 of the address as the place in it (012224B to 012233B).
    ///  - kind 2: the page is an index of such indexes, with bits 21 to 26 of the address as the place in it (012214B to 012223B).
    /// A fault is told to the ND-100 as trap 46B. The low byte of the status word of the message is the cause, which the microprogram puts below the trap
    /// information moved up by 8 bits (011041B, 011042B, 012375B to 012401B). The upper byte is not looked at here.
    /// </remarks>
    [TestFixture]
    [Parallelizable(ParallelScope.Children)]
    public sealed class SegmentKindsTests
    {
        private const int IdleLow = 0x120C;                 // 011014B
        private const int IdleHigh = 0x1211;                // 011021B
        private const uint Message = 0x40;
        private const ushort X5Cpu = 2;
        private const uint Context = (X5Cpu + 1) * 0x100;
        private const uint Program = 0x600;
        private const uint Code = 0x6000;
        private const uint Segment = 0x08000000;            // data segment 1
        private const uint SecondIndexPage = 1;
        private const uint CapabilityPage = 2;
        private const uint PhysicalSegment = 3;
        private const uint FirstIndexPage = 4;
        private const uint ProcessIndexPage = 5;
        private const uint Moved = 8;
        private const uint IllegalInstruction = 0x21;       // 41B
        private const uint PageFault = 0x26;                // 46B

        // Runs a program that reads a word at the address into R1 and then has an instruction code that does not exist. Gives what the ND-100 gets: the
        // trap, P, the address, the physical segment and the status word, and R1. The word at the address is 12345678H.
        private static (uint Number, uint P, uint Address, uint PhysicalSegment, uint Status, uint Read) Run(uint segmentEntry, uint address, uint firstIndexEntry = SecondIndexPage, uint secondIndexEntry = Moved, bool program = false, uint processEntry = CapabilityPage, uint domain = 0, uint processIndexEntry = CapabilityPage)
        {
            CpuND500UC cpu = new CpuND500UC(TestImage.LoadStore());
            cpu.Reset();
            Nd3022Model card = new Nd3022Model();
            cpu.IoSink = card;
            Assert.That(cpu.RunUntil(IdleLow, IdleHigh, 200), Is.True, "the microprogram did not reach IDLE");
            cpu.Run(10);
            ArrayMicroMemory memory = new ArrayMicroMemory(64 * 1024);
            cpu.Memory = memory;

            memory.Write(1 * 2, 2, processEntry);
            memory.Write(ProcessIndexPage * 2048 + ((domain >> 3) & 31) * 2, 2, processIndexEntry);
            uint capabilities = CapabilityPage * 2048 + (domain & 7) * 256;
            memory.Write(Context + 23 * 4, 4, domain);
            memory.Write(Context + 24 * 4, 4, domain);
            memory.Write(PhysicalSegment * 2, 2, segmentEntry);
            memory.Write(capabilities + (program ? 2u : 66u), 2, (program ? 0u : 0x8000u) | PhysicalSegment);
            memory.Write(FirstIndexPage * 2048 + ((address >> 21) & 63) * 2, 2, firstIndexEntry);
            memory.Write(SecondIndexPage * 2048 + ((address >> 11) & 1023) * 2, 2, secondIndexEntry);
            if (program)
            {
                // The segment is a program segment, and the program is at the address: NOOP and an instruction code that does not exist. The capability
                // of program segment 1 is at 2 in the capability page (012246B to 012250B), and bits 24 to 31 of word 18 of the process block are the
                // paging bits of the instruction side (011514B, 011515B).
                memory.Write(Moved * 2048 + (address & 2047), 2, 0x0300);
                memory.Write(Context, 4, address);
                memory.Write(Context + 18 * 4, 4, (MmsChannel.ProccPon << 24) | (MmsChannel.ProccPon << 16) | 1);
            }
            else
            {
                memory.Write(Moved * 2048 + (address & 2047), 4, 0x12345678);
                memory.Write(Context, 4, Program);
                memory.Write(Context + 18 * 4, 4, (MmsChannel.ProccPon << 16) | 1);
                byte[] read = [0x0C, 0xC4, (byte)(address >> 24), (byte)(address >> 16), (byte)(address >> 8), (byte)address, 0x00];
                read.CopyTo(memory.Bytes, (int)Program);
            }

            ushort[] m = card.Nd100Memory;
            m[Message] = 0xFFFF;
            m[Message + 1] = 0xFFFF;
            m[Message + 2] = 1;
            m[Message + 4] = X5Cpu;
            m[Message + 6] = 0x13;                          // 23B, start
            card.Activate(Message);
            cpu.Regs.S2 = 1u << 5;
            for (int left = 20; cpu.State.Mpc != 0xF78; left--)
            {
                Assert.That(left, Is.Positive, "the message was not taken");
                cpu.Tick();
            }

            Assert.That(cpu.RunUntil(IdleLow, IdleHigh, 60000), Is.True, $"stands at {Convert.ToString(cpu.State.Mpc, 8)}B");
            return (m[Message + 14], ((uint)m[Message + 12] << 16) | m[Message + 13], ((uint)m[Message + 15] << 16) | m[Message + 16], m[Message + 17], m[Message + 18], cpu.Regs.X[0]);
        }

        /// <summary>
        /// A read through each kind of segment entry: one page, one level of index and two levels of index.
        /// </summary>
        /// <param name="segmentEntry">
        /// The entry of the segment in the table of physical segments.
        /// </param>
        /// <param name="address">
        /// The address that the program reads.
        /// </param>
        [TestCase(Moved, Segment + 0x104, Description = "one page")]
        [TestCase(0x4000 | SecondIndexPage, Segment + 0x1004, Description = "one level of index")]
        [TestCase(0x8000 | FirstIndexPage, Segment + 0x1004, Description = "two levels of index, first entry 0")]
        [TestCase(0x8000 | FirstIndexPage, Segment + 0x401004, Description = "two levels of index, first entry 2")]
        public void ReadsThroughTheEntry(uint segmentEntry, uint address)
        {
            (uint Number, uint P, uint Address, uint PhysicalSegment, uint Status, uint Read) end = Run(segmentEntry, address);
            Assert.That((end.Number, end.P, end.Read.ToString("X")), Is.EqualTo((IllegalInstruction, Program + 6, "12345678")));
        }

        /// <summary>
        /// The faults of each kind of segment entry: the ND-100 gets a page fault (46B) at the instruction, with the address, the physical segment and the
        /// cause.
        /// </summary>
        /// <param name="segmentEntry">
        /// The entry of the segment in the table of physical segments.
        /// </param>
        /// <param name="address">
        /// The address that the program reads.
        /// </param>
        /// <param name="firstIndexEntry">
        /// The entry of the address in the first index.
        /// </param>
        /// <param name="secondIndexEntry">
        /// The entry of the address in the second index.
        /// </param>
        /// <param name="cause">
        /// The cause in the low byte of the status word of the message.
        /// </param>
        [TestCase(0u, Segment + 0x1004, SecondIndexPage, Moved, 0u, Description = "no page number in the segment entry (012117B, 012375B)")]
        [TestCase(0x8000 | FirstIndexPage, Segment + 0x401004, 0u, Moved, 1u, Description = "two levels: no second index (012223B, 012367B, 012376B)")]
        [TestCase(0x8000 | FirstIndexPage, Segment + 0x401004, SecondIndexPage, 0u, 2u, Description = "two levels: no page (012233B, 012372B, 012377B)")]
        [TestCase(0x4000 | SecondIndexPage, Segment + 0x1004, SecondIndexPage, 0u, 2u, Description = "one level: no page")]
        [TestCase(Moved, Segment + 0x904, SecondIndexPage, Moved, 4u, Description = "one page: the address is past the page (012124B, 012400B)")]
        [TestCase(0x4000 | SecondIndexPage, Segment + 0x201004, SecondIndexPage, Moved, 5u, Description = "one level: the address is past the index (012127B, 012401B)")]
        public void FaultOfTheEntry(uint segmentEntry, uint address, uint firstIndexEntry, uint secondIndexEntry, uint cause)
        {
            (uint Number, uint P, uint Address, uint PhysicalSegment, uint Status, uint Read) end = Run(segmentEntry, address, firstIndexEntry, secondIndexEntry);
            Assert.That((end.Number, end.P, end.Address.ToString("X"), end.PhysicalSegment, end.Status & 0xFF), Is.EqualTo((PageFault, Program, address.ToString("X"), PhysicalSegment, cause)));
        }

        /// <summary>
        /// A segment entry with both kind bits on is no kind: the process stops with trap 51B at the instruction (012122B, 012123B, 012404B, 011170B).
        /// </summary>
        [Test]
        public void EntryWithBothKindBits()
        {
            (uint Number, uint P, uint Address, uint PhysicalSegment, uint Status, uint Read) end = Run(0xC000 | FirstIndexPage, Segment + 0x1004);
            Assert.That((end.Number, end.P), Is.EqualTo((0x29u, Program)));
        }

        /// <summary>
        /// The same kinds of entry for a program segment: the program is at the address and runs there.
        /// </summary>
        /// <param name="segmentEntry">
        /// The entry of the segment in the table of physical segments.
        /// </param>
        /// <param name="address">
        /// The address of the program.
        /// </param>
        [TestCase(Moved, Segment + 0x104, Description = "one page (012242B to 012244B)")]
        [TestCase(0x4000 | SecondIndexPage, Segment + 0x1004, Description = "one level of index (012236B to 012241B)")]
        [TestCase(0x8000 | FirstIndexPage, Segment + 0x1004, Description = "two levels of index, first entry 0 (012234B, 012235B)")]
        [TestCase(0x8000 | FirstIndexPage, Segment + 0x401004, Description = "two levels of index, first entry 2")]
        public void RunsThroughTheEntry(uint segmentEntry, uint address)
        {
            (uint Number, uint P, uint Address, uint PhysicalSegment, uint Status, uint Read) end = Run(segmentEntry, address, program: true);
            Assert.That((end.Number, end.P.ToString("X")), Is.EqualTo((IllegalInstruction, (address + 1).ToString("X"))));
        }

        /// <summary>
        /// The faults of each kind of entry for a program segment: a page fault (46B) at the address, with the cause of the data side and bit 6 on
        /// (012406B to 012412B).
        /// </summary>
        /// <param name="segmentEntry">
        /// The entry of the segment in the table of physical segments.
        /// </param>
        /// <param name="address">
        /// The address of the program.
        /// </param>
        /// <param name="firstIndexEntry">
        /// The entry of the address in the first index.
        /// </param>
        /// <param name="secondIndexEntry">
        /// The entry of the address in the second index.
        /// </param>
        /// <param name="cause">
        /// The cause in the low byte of the status word of the message.
        /// </param>
        [TestCase(0u, Segment + 0x1004, SecondIndexPage, Moved, 0x40u, Description = "no page number in the segment entry (012261B, 012406B)")]
        [TestCase(0x8000 | FirstIndexPage, Segment + 0x401004, 0u, Moved, 0x41u, Description = "two levels: no second index (012367B, 012370B, 012407B)")]
        [TestCase(0x8000 | FirstIndexPage, Segment + 0x401004, SecondIndexPage, 0u, 0x42u, Description = "two levels: no page (012372B, 012373B, 012410B)")]
        [TestCase(0x4000 | SecondIndexPage, Segment + 0x1004, SecondIndexPage, 0u, 0x42u, Description = "one level: no page")]
        [TestCase(Moved, Segment + 0x904, SecondIndexPage, Moved, 0x44u, Description = "one page: the address is past the page (012242B, 012243B, 012411B)")]
        [TestCase(0x4000 | SecondIndexPage, Segment + 0x201004, SecondIndexPage, Moved, 0x45u, Description = "one level: the address is past the index (012236B, 012237B, 012412B)")]
        public void FaultOfTheProgramEntry(uint segmentEntry, uint address, uint firstIndexEntry, uint secondIndexEntry, uint cause)
        {
            (uint Number, uint P, uint Address, uint PhysicalSegment, uint Status, uint Read) end = Run(segmentEntry, address, firstIndexEntry, secondIndexEntry, true);
            Assert.That((end.Number, end.P.ToString("X"), end.Address.ToString("X"), end.PhysicalSegment, end.Status & 0xFF),
                Is.EqualTo((PageFault, address.ToString("X"), address.ToString("X"), PhysicalSegment, cause)));
        }

        /// <summary>
        /// A program segment entry with both kind bits on: the process stops with trap 51B at the address (012264B, 012265B, 012414B, 011211B).
        /// </summary>
        [Test]
        public void ProgramEntryWithBothKindBits()
        {
            (uint Number, uint P, uint Address, uint PhysicalSegment, uint Status, uint Read) end = Run(0xC000 | FirstIndexPage, Segment + 0x1004, program: true);
            Assert.That((end.Number, end.P), Is.EqualTo((0x29u, Segment + 0x1004)));
        }

        /// <summary>
        /// Where the capabilities of a process and a domain are: the process has an entry in the table of physical segments, and a domain has 256 bytes.
        /// </summary>
        /// <remarks>
        /// The microprogram, 012025B to 012045B. With no kind bit in the entry of the process, its page has the capabilities of domains 0 to 7. With a kind
        /// bit, the page is an index of such pages, with the domain number without its three lowest bits as the place in it.
        /// </remarks>
        /// <param name="processEntry">
        /// The entry of the process in the table of physical segments.
        /// </param>
        /// <param name="domain">
        /// The domain of the process.
        /// </param>
        [TestCase(CapabilityPage, 0u, Description = "one page, domain 0")]
        [TestCase(CapabilityPage, 1u, Description = "one page, domain 1")]
        [TestCase(CapabilityPage, 7u, Description = "one page, domain 7")]
        [TestCase(0x4000 | ProcessIndexPage, 0u, Description = "an index, domain 0")]
        [TestCase(0x4000 | ProcessIndexPage, 9u, Description = "an index, domain 9")]
        [TestCase(0x8000 | ProcessIndexPage, 0xFFu, Description = "an index with the other kind bit, domain 255")]
        public void CapabilitiesOfADomain(uint processEntry, uint domain)
        {
            (uint Number, uint P, uint Address, uint PhysicalSegment, uint Status, uint Read) end = Run(0x4000 | SecondIndexPage, Segment + 0x1004, processEntry: processEntry, domain: domain);
            Assert.That((end.Number, end.P, end.Read.ToString("X")), Is.EqualTo((IllegalInstruction, Program + 6, "12345678")));
        }

        /// <summary>
        /// The faults on the way to the capabilities: a page fault (46B) at the instruction. The message has the domain number moved up by 8 bits as the
        /// address, the number of the process's entry as the physical segment, and the cause with bit 7 on (012042B to 012056B).
        /// </summary>
        /// <param name="processEntry">
        /// The entry of the process in the table of physical segments.
        /// </param>
        /// <param name="domain">
        /// The domain of the process.
        /// </param>
        /// <param name="processIndexEntry">
        /// The entry of the domain in the index.
        /// </param>
        /// <param name="cause">
        /// The cause in the low byte of the status word of the message.
        /// </param>
        [TestCase(0u, 0u, CapabilityPage, 0x80u, Description = "the entry of the process is 0 (012030B, 012051B)")]
        [TestCase(0x4000 | ProcessIndexPage, 9u, 0u, 0x81u, Description = "an index: no page for the domain (012040B, 012052B)")]
        [TestCase(CapabilityPage, 8u, CapabilityPage, 0x84u, Description = "one page: the domain is past 7 (012046B, 012047B)")]
        [TestCase(0x4000 | ProcessIndexPage, 0x2000u, CapabilityPage, 0x85u, Description = "an index: the domain is past 8191 (012041B, 012042B)")]
        public void FaultOnTheWayToTheCapabilities(uint processEntry, uint domain, uint processIndexEntry, uint cause)
        {
            (uint Number, uint P, uint Address, uint PhysicalSegment, uint Status, uint Read) end = Run(0x4000 | SecondIndexPage, Segment + 0x1004, processEntry: processEntry, domain: domain,
                processIndexEntry: processIndexEntry);
            Assert.That((end.Number, end.P, end.Address, end.PhysicalSegment, end.Status & 0xFF), Is.EqualTo((PageFault, Program, domain << 8, 1u, cause)));
        }

        // Starts a process with a data segment of 1024 pages behind one index and with the sequential part of the translation buffer switched on (bit 6
        // of the paging bits, 011507B to 011511B). The program is at Code, outside the paged memory. Gives the trap that the ND-100 gets and P.
        private static (uint Number, uint P) RunWithManyPages(CpuND500UC cpu, ArrayMicroMemory memory, int budget)
        {
            Nd3022Model card = new Nd3022Model();
            cpu.Reset();
            cpu.IoSink = card;
            Assert.That(cpu.RunUntil(IdleLow, IdleHigh, 200), Is.True, "the microprogram did not reach IDLE");
            cpu.Run(10);
            cpu.Memory = memory;
            memory.Write(1 * 2, 2, CapabilityPage);
            memory.Write(PhysicalSegment * 2, 2, 0x4000 | SecondIndexPage);
            memory.Write(CapabilityPage * 2048 + 66, 2, 0x8000 | PhysicalSegment);
            memory.Write(Context, 4, Code);
            memory.Write(Context + 18 * 4, 4, ((MmsChannel.ProccPon | MmsChannel.ProccFas2) << 16) | 1);
            ushort[] m = card.Nd100Memory;
            m[Message] = 0xFFFF;
            m[Message + 1] = 0xFFFF;
            m[Message + 2] = 1;
            m[Message + 4] = X5Cpu;
            m[Message + 6] = 0x13;                          // 23B, start
            card.Activate(Message);
            cpu.Regs.S2 = 1u << 5;
            for (int left = 20; cpu.State.Mpc != 0xF78; left--)
            {
                Assert.That(left, Is.Positive, "the message was not taken");
                cpu.Tick();
            }

            Assert.That(cpu.RunUntil(IdleLow, IdleHigh, budget), Is.True, $"stands at {Convert.ToString(cpu.State.Mpc, 8)}B");
            return (m[Message + 14], ((uint)m[Message + 12] << 16) | m[Message + 13]);
        }

        /// <summary>
        /// 1024 instructions, each adds a word of another page: four pages for each place of the translation buffer. A page that finds its place taken
        /// takes it over, because the instruction before it has ended (012164B, 012166B, 012167B, 012154B). The sum is right.
        /// </summary>
        [Test]
        public void ManyPages_OneInstructionEach()
        {
            CpuND500UC cpu = new CpuND500UC(TestImage.LoadStore());
            ArrayMicroMemory memory = new ArrayMicroMemory(64 * 1024);
            uint sum = 0;
            for (uint page = 0; page < 1024; page++)
            {
                memory.Write(SecondIndexPage * 2048 + page * 2, 2, 16 + (page & 15));
                uint at = Segment + page * 2048 + 8;
                byte[] add = [0x54, 0xC4, (byte)(at >> 24), (byte)(at >> 16), (byte)(at >> 8), (byte)at];
                add.CopyTo(memory.Bytes, (int)(Code + page * 6));
                sum += 0x01010101 * (1 + (page & 15));
            }

            for (uint page = 0; page < 16; page++)
            {
                memory.Write((16 + page) * 2048 + 8, 4, 0x01010101 * (1 + page));
            }

            (uint Number, uint P) end = RunWithManyPages(cpu, memory, 2000000);
            Assert.That((end.Number, end.P, cpu.Regs.X[0].ToString("X")), Is.EqualTo((IllegalInstruction, Code + 1024 * 6, sum.ToString("X"))));
            Assert.That((cpu.ExecCount[0x1476], cpu.ExecCount[0x1478]), Is.EqualTo((768, 0)), "012166B takes the place over, 012170B is not used");
        }

        /// <summary>
        /// One W BMOVE from 300 pages to 300 other pages. Inside one instruction a page that finds its place taken is added to the sequential part
        /// (012170B to 012175B). When 256 are there the microprogram empties the whole buffer and goes on (012172B, 012173B, 012176B to 012206B). All
        /// words arrive.
        /// </summary>
        [Test]
        public void ManyPages_InOneInstruction()
        {
            CpuND500UC cpu = new CpuND500UC(TestImage.LoadStore());
            ArrayMicroMemory memory = new ArrayMicroMemory(64 * 1024);
            // Pages 0 to 511 of the segment are the memory pages 16 to 23 again and again, pages 512 to 1023 are 24 to 31.
            for (uint page = 0; page < 1024; page++)
            {
                memory.Write(SecondIndexPage * 2048 + page * 2, 2, (page < 512 ? 16u : 24u) + (page & 7));
            }

            for (uint at = 16 * 2048; at < 24 * 2048; at += 4)
            {
                memory.Write(at, 4, at * 2654435761u);
            }

            // W BMOVE 08000000H, 08100000H, 300 pages of words; then an instruction code that does not exist.
            byte[] move = [0xFE, 0x79, 0xC4, 0x08, 0x00, 0x00, 0x00, 0xC4, 0x08, 0x10, 0x00, 0x00, 0xCF, 0x00, 0x02, 0x58, 0x00, 0x00];
            move.CopyTo(memory.Bytes, (int)Code);
            (uint Number, uint P) end = RunWithManyPages(cpu, memory, 40000000);
            Assert.That((end.Number, end.P), Is.EqualTo((IllegalInstruction, Code + 17)));
            Assert.That(memory.Bytes.AsSpan(24 * 2048, 8 * 2048).SequenceEqual(memory.Bytes.AsSpan(16 * 2048, 8 * 2048)), Is.True, "the words that were moved");
            Assert.That((cpu.ExecCount[0x1478], cpu.ExecCount[0x147E]), Is.EqualTo((256, 1)), "012170B adds to the sequential part, 012176B empties the buffer");
        }

        /// <summary>
        /// 300 instructions that each compare two words whose pages have the same place in the translation buffer. The first page takes the place over and
        /// the second is added to the sequential part. That part holds 256 pages but never gets full here: taking a place over sets its count back to 0
        /// (012156B, 012157B), so it only has to hold the pages of one instruction.
        /// </summary>
        [Test]
        public void ManyPages_TwoOnOnePlaceEach()
        {
            CpuND500UC cpu = new CpuND500UC(TestImage.LoadStore());
            ArrayMicroMemory memory = new ArrayMicroMemory(64 * 1024);
            for (uint page = 0; page < 1024; page++)
            {
                memory.Write(SecondIndexPage * 2048 + page * 2, 2, 16 + (page & 7));
            }

            // Address bits 11, 14, 17 and 18 together do not change the place (012154B, the hash of NEC-01 3.17.8.13).
            uint at = Code;
            uint first = 0;
            for (int i = 0; i < 300; i++, first++)
            {
                while ((first ^ 0xC9) < first)
                {
                    first++;
                }

                byte[] compare = [0x2E, 0xC4, 0, 0, 0, 0, 0xC4, 0, 0, 0, 0];
                compare.CopyTo(memory.Bytes, (int)at);
                memory.Write(at + 2, 4, Segment + first * 2048 + 8);
                memory.Write(at + 7, 4, Segment + (first ^ 0xC9) * 2048 + 8);
                at += 11;
            }

            (uint Number, uint P) end = RunWithManyPages(cpu, memory, 4000000);
            Assert.That((end.Number, end.P), Is.EqualTo((IllegalInstruction, at)));
            Assert.That((cpu.ExecCount[0x1478], cpu.ExecCount[0x147E]), Is.EqualTo((300, 0)), "012170B adds to the sequential part, 012176B is for a full one");
        }
    }
}
