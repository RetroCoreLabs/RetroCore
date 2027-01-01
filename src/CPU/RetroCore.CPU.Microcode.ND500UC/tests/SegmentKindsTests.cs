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
    /// The kinds of entry in the table of physical segments, on the data side: what a read through each gives, and the faults.
    /// </summary>
    /// <remarks>
    /// The walk is the microprogram's, 012074B to 012140B. The capability of the data segment gives the number of the physical segment; its entry in the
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
        private const uint Segment = 0x08000000;            // data segment 1
        private const uint SecondIndexPage = 1;
        private const uint CapabilityPage = 2;
        private const uint PhysicalSegment = 3;
        private const uint FirstIndexPage = 4;
        private const uint Moved = 8;
        private const uint IllegalInstruction = 0x21;       // 41B
        private const uint PageFault = 0x26;                // 46B

        // Runs a program that reads a word at the address into R1 and then has an instruction code that does not exist. Gives what the ND-100 gets: the
        // trap, P, the address, the physical segment and the status word, and R1. The word at the address is 12345678H.
        private static (uint Number, uint P, uint Address, uint PhysicalSegment, uint Status, uint Read) Run(uint segmentEntry, uint address, uint firstIndexEntry = SecondIndexPage, uint secondIndexEntry = Moved)
        {
            CpuND500UC cpu = new CpuND500UC(TestImage.LoadStore());
            cpu.Reset();
            Nd3022Model card = new Nd3022Model();
            cpu.IoSink = card;
            Assert.That(cpu.RunUntil(IdleLow, IdleHigh, 200), Is.True, "the microprogram did not reach IDLE");
            cpu.Run(10);
            ArrayMicroMemory memory = new ArrayMicroMemory(64 * 1024);
            cpu.Memory = memory;

            memory.Write(1 * 2, 2, CapabilityPage);
            memory.Write(PhysicalSegment * 2, 2, segmentEntry);
            memory.Write(CapabilityPage * 2048 + 66, 2, 0x8000 | PhysicalSegment);
            memory.Write(FirstIndexPage * 2048 + ((address >> 21) & 63) * 2, 2, firstIndexEntry);
            memory.Write(SecondIndexPage * 2048 + ((address >> 11) & 1023) * 2, 2, secondIndexEntry);
            memory.Write(Moved * 2048 + (address & 2047), 4, 0x12345678);

            memory.Write(Context, 4, Program);
            memory.Write(Context + 18 * 4, 4, (MmsChannel.ProccPon << 16) | 1);
            byte[] program = [0x0C, 0xC4, (byte)(address >> 24), (byte)(address >> 16), (byte)(address >> 8), (byte)address, 0x00];
            program.CopyTo(memory.Bytes, (int)Program);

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
    }
}
