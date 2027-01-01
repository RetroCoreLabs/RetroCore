//
// SPDX-License-Identifier: MIT
// Copyright (c) 1985-2026 Ronny Hansen
// RetroCore Labs — https://github.com/RetroCoreLabs
// RetroCore -- Emulating yesterday's technology with today's code
//

using System;
using NUnit.Framework;
using RetroCore.CPU.ND100;

namespace RetroCore.Machines.ND100.Tests
{
    /// <summary>
    /// MOVB and MOVBF. ND-06.014 chapter 3.2.1.7, ND-06.029.1 page 93, microcode ND-110 001354 - 001731.
    /// </summary>
    [TestFixture]
    public sealed class ND100_ByteMoveTests
    {
        private const ushort OP_MOVB = 0xC059;  // 140131
        private const ushort OP_MOVBF = 0xC05A; // 140132
        private const int Right = 0x8000;
        private const int Alternative = 0x4000;
        private const int Started = 0x2000;
        private const int Mark = 0x1000;
        private const int Source = 0x2000;      // 20000 octal

        private static byte GetByte(ND100InstructionRig rig, int address)
        {
            ushort word = rig[address >> 1];
            return (byte)((address & 1) == 0 ? word >> 8 : word);
        }

        private static void Fill(ND100InstructionRig rig, int first, int words)
        {
            for (int i = 0; i < words; i++) rig[first + i] = (ushort)((i * 0x3B1D) + 0x1357);
        }

        /// <summary>
        /// Every start in the word, every distance and many lengths, against a move through a buffer.
        /// </summary>
        [Test]
        public void Movb_EveryAlignmentAndOverlap([Values(CpuND100.CpuType.ND100CX, CpuND100.CpuType.ND110CX)] CpuND100.CpuType type, [Values] bool interrupts)
        {
            ND100InstructionRig rig = new ND100InstructionRig(type);
            byte[] expected = new byte[512];
            int[] lengths = { 0, 1, 2, 3, 4, 5, 6, 7, 17, 18, 63, 64, 65, 66, 67, 81, 82, 83, 98, 99 };
            for (int start = 0; start < 4; start++)
            {
                for (int distance = -9; distance <= 9; distance++)
                {
                    // That one ends in another way, see Movb_OntoItselfFromARightByteWithAnInterrupt
                    if (interrupts && start == 3 && distance == 0) continue;

                    for (int n = 0; n < lengths.Length; n++)
                    {
                        int length = lengths[n];
                        int source = (Source * 2) + 100 + (start & 1);
                        int destination = (Source * 2) + 100 + (start >> 1) + (distance * 2);
                        Fill(rig, Source, 256);
                        for (int i = 0; i < expected.Length; i++) expected[i] = GetByte(rig, (Source * 2) + i);
                        Array.Copy(expected, source - (Source * 2), expected, destination - (Source * 2), length);

                        rig.R.A = (ushort)(source >> 1);
                        rig.R.D = (ushort)(((source & 1) << 15) | length);
                        rig.R.X = (ushort)(destination >> 1);
                        rig.R.T = (ushort)(((destination & 1) << 15) | length);
                        do
                        {
                            if (interrupts) rig.SetInterruptWaiting(true);
                            rig.Run(OP_MOVB);
                        }
                        while (rig.R.P == ND100InstructionRig.Code);

                        string which = $"start {start} distance {distance} length {length}: ";
                        int wrong = -1;
                        for (int i = 0; i < expected.Length && wrong < 0; i++)
                            if (GetByte(rig, (Source * 2) + i) != expected[i]) wrong = i;
                        Assert.That(wrong, Is.EqualTo(-1), which + "overlap does no harm, ND-06.029.1 page 93");
                        Assert.That(rig.R.A, Is.EqualTo((source + length) >> 1), which + "A, microcode ND-110 001614 (MBXSR)");
                        Assert.That(rig.R.D, Is.EqualTo(((source + length) & 1) << 15), which + "D, microcode ND-110 001602 (MOVBX)");
                        Assert.That(rig.R.X, Is.EqualTo((destination + length) >> 1), which + "X, microcode ND-110 001235 (MBXS1)");
                        Assert.That(rig.R.T, Is.EqualTo((((destination + length) & 1) << 15) | length), which + "T, microcode ND-110 001602 (MOVBX)");
                        Assert.That(rig.R.P, Is.EqualTo(ND100InstructionRig.Code + 2), which + "skip return, ND-06.029.1 page 93");
                    }
                }
            }
        }

        /// <summary>
        /// A field that starts in a right byte is moved onto itself. The move starts forward, as no test for overlap is
        /// made (001425). After an interrupt the source starts in a left byte, the test is made (001515), and the rest goes
        /// backwards. The end of a backward move adds the whole length to A and X, which are already part of the way.
        /// </summary>
        [Test]
        public void Movb_OntoItselfFromARightByteWithAnInterrupt()
        {
            ND100InstructionRig rig = new ND100InstructionRig(CpuND100.CpuType.ND110CX);
            Fill(rig, Source, 4);
            rig.R.A = Source;
            rig.R.D = Right | 4;
            rig.R.X = Source;
            rig.R.T = Right | 4;
            rig.SetInterruptWaiting(true);
            rig.Run(OP_MOVB);
            Assert.That(rig.R.A, Is.EqualTo(Source + 2), "one byte and one word, microcode ND-110 001562 (IRQFW)");
            Assert.That(rig.R.D, Is.EqualTo(1), "one byte is left, microcode ND-110 001562 (IRQFW)");

            rig.Run(OP_MOVB);
            Assert.That(rig.R.A, Is.EqualTo(Source + 4), "A and the whole length, microcode ND-110 001606 (MBXBW)");
            Assert.That(rig.R.X, Is.EqualTo(Source + 4), "X and the whole length, microcode ND-110 001606 (MBXBW)");
            Assert.That(rig.R.P, Is.EqualTo(ND100InstructionRig.Code + 2), "skip return, ND-06.029.1 page 93");
        }

        // Page check, then the move. The ND-100 has no write in the page check (003033 - 003042).
        [TestCase(CpuND100.CpuType.ND110CX, 0, 0x2100, 0, 4, "r20001 r20401 w20401 r20001 r20401 w20401 r20000 r20400 w20400 r20000 w20400 r20001 w20401")]
        [TestCase(CpuND100.CpuType.ND100CX, 0, 0x2100, 0, 4, "r20001 r20401 r20001 r20401 r20000 r20400 r20000 w20400 r20001 w20401")]
        [TestCase(CpuND100.CpuType.ND100CX, 0, 0x2100, Right, 4, "r20001 r20402 r20001 r20401 r20000 r20400 r20000 r20400 w20400 r20001 w20401 r20402 w20402")]
        [TestCase(CpuND100.CpuType.ND100CX, Right, 0x2100, 0, 3, "r20001 r20401 r20000 r20400 r20000 r20400 r20000 r20001 w20400 r20401 w20401")]
        [TestCase(CpuND100.CpuType.ND100CX, 0, 0x2001, 0, 4, "r20001 r20002 r20001 r20002 r20000 r20001 r20001 w20002 r20000 w20001")]
        [TestCase(CpuND100.CpuType.ND100CX, 0, 0x2100, 0, 0, "")]
        public void Movb_OrderOfTheMemoryAccesses(CpuND100.CpuType type, int sourceBits, int x, int destinationBits, int length, string accesses)
        {
            ND100InstructionRig rig = new ND100InstructionRig(type);
            rig.R.A = Source;
            rig.R.D = (ushort)(sourceBits | length);
            rig.R.X = (ushort)x;
            rig.R.T = (ushort)(destinationBits | length);
            rig.Run(OP_MOVB);
            Assert.That(rig.AccessList, Is.EqualTo(accesses), "microcode ND-110 001410 - 001671, ND-100 003033 and up");
        }

        [Test]
        public void Movb_ThirtyTwoWordsGoInBlocksOfEight()
        {
            ND100InstructionRig rig = new ND100InstructionRig(CpuND100.CpuType.ND100CX);
            rig.R.A = Source;
            rig.R.D = 64;
            rig.R.X = 0x2100;
            rig.R.T = 64;
            rig.Run(OP_MOVB);

            // Six accesses of the page check, three blocks of 8 + 8, then 8 words one by one
            Assert.That(rig.Accesses, Has.Count.EqualTo(6 + 64), "microcode ND-110 001675 (FWFST)");
            for (int i = 0; i < 64; i++)
            {
                bool isBlock = i < 48;
                bool isWrite = isBlock ? (i & 8) != 0 : (i & 1) != 0;
                int word = isBlock ? ((i >> 4) * 8) + (i & 7) : 24 + ((i - 48) >> 1);
                string access = (isWrite ? "w" : "r") + Convert.ToString((isWrite ? 0x2100 : Source) + word, 8);
                Assert.That(rig.Accesses[6 + i], Is.EqualTo(access), "access " + i + ", microcode ND-110 001705 - 001717 (FWL02)");
            }
        }

        [TestCase(OP_MOVB, 5, 9, 0, 5)]
        [TestCase(OP_MOVB, 9, 5, 0, 5)]
        [TestCase(OP_MOVBF, 5, 9, 0, 4)]
        [TestCase(OP_MOVBF, 9, 5, 4, 0)]
        public void TheShortestFieldDecides(ushort opcode, int sourceLength, int destinationLength, int endSource, int endDestination)
        {
            ND100InstructionRig rig = new ND100InstructionRig(CpuND100.CpuType.ND110CX);
            Fill(rig, Source, 8);
            rig.R.A = Source;
            rig.R.D = (ushort)sourceLength;
            rig.R.X = 0x2100;
            rig.R.T = (ushort)destinationLength;
            rig.Run(opcode);

            Assert.That(rig.R.D & 0xFFF, Is.EqualTo(endSource), "length in D, ND-06.029.1 page 93, microcode ND-110 001602 (MOVBX)");
            Assert.That(rig.R.T & 0xFFF, Is.EqualTo(endDestination), "length in T, ND-06.029.1 page 93, microcode ND-110 001602 (MOVBX)");
            Assert.That(rig.R.A, Is.EqualTo(Source + 2), "A, microcode ND-110 001614");
            Assert.That(rig.R.X, Is.EqualTo(0x2102), "X, microcode ND-110 001235");
            Assert.That(rig[0x2102], Is.EqualTo(rig[Source + 2] & 0xFF00), "five bytes are moved, ND-06.029.1 page 93");
            Assert.That(rig.R.P, Is.EqualTo(ND100InstructionRig.Code + 2), "skip return, ND-06.029.1 page 93");
        }

        // The start of the source (0 or 1), the distance in bytes from the first word of the source, eight bytes: is it an error
        [TestCase(0, -1, false)]
        [TestCase(0, 0, true)]
        [TestCase(0, 1, true)]
        [TestCase(0, 7, true)]
        [TestCase(0, 8, false)]
        [TestCase(1, 0, false)]
        [TestCase(1, 1, false)]
        [TestCase(1, 2, true)]
        [TestCase(1, 8, true)]
        [TestCase(1, 9, false)]
        public void Movbf_Overlap(int start, int destinationStart, bool error)
        {
            ND100InstructionRig rig = new ND100InstructionRig(CpuND100.CpuType.ND110CX);
            Fill(rig, Source - 8, 32);
            ushort before = rig[Source + 1];
            int destination = (Source * 2) + destinationStart;
            ushort d = (ushort)((start << 15) | 8);
            ushort t = (ushort)(((destination & 1) << 15) | 8);
            rig.R.A = Source;
            rig.R.D = d;
            rig.R.X = (ushort)(destination >> 1);
            rig.R.T = t;
            rig.Run(OP_MOVBF);

            Assert.That(rig.R.P, Is.EqualTo(ND100InstructionRig.Code + (error ? 1 : 2)), "return, microcode ND-110 001425, 001515 and 001574 (MBERR)");
            if (!error) return;

            Assert.That(rig.R.A, Is.EqualTo(Source), "A is not changed, microcode ND-110 001574");
            Assert.That(rig.R.D, Is.EqualTo(d), "D is not changed, microcode ND-110 001574");
            Assert.That(rig.R.X, Is.EqualTo(destination >> 1), "X is not changed, microcode ND-110 001574");
            Assert.That(rig.R.T, Is.EqualTo(t), "T is not changed, microcode ND-110 001574");
            Assert.That(rig[Source + 1], Is.EqualTo(before), "no byte is moved, microcode ND-110 001574");
        }

        [TestCase(0, 0, "r20001 r20401 r20001 r20401 r20000 r20400 r20000 w20400 r20001 w20401")]
        [TestCase(Alternative, 0, "r220001 r20401 r220001 r20401 r220000 r20400 r220000 w20400 r220001 w20401")]
        [TestCase(0, Alternative, "r20001 r220401 r20001 r220401 r20000 r220400 r20000 w220400 r20001 w220401")]
        [TestCase(Alternative, Alternative, "r220001 r220401 r220001 r220401 r220000 r220400 r220000 w220400 r220001 w220401")]
        public void PageTableOfEachField(int sourceBits, int destinationBits, string accesses)
        {
            ND100InstructionRig rig = new ND100InstructionRig(CpuND100.CpuType.ND100CX);
            rig.TurnPagingOn();
            rig.R.STS.PTM = true;
            rig.R.A = Source;
            rig.R.D = (ushort)(sourceBits | 4);
            rig.R.X = 0x2100;
            rig.R.T = (ushort)(destinationBits | 4);
            Assert.That(rig.Run(OP_MOVB), Is.True);
            Assert.That(rig.AccessList, Is.EqualTo(accesses), "bit 14 of D and T, ND-06.014 chapter 3.2.1.7, microcode ND-110 001243 - 001254");
        }

        [Test]
        public void FieldsInDifferentPageTablesDoNotOverlap()
        {
            ND100InstructionRig rig = new ND100InstructionRig(CpuND100.CpuType.ND110CX);
            rig.R.A = Source;
            rig.R.D = 8;
            rig.R.X = Source + 1;
            rig.R.T = Alternative | 8;
            rig.Run(OP_MOVBF);
            Assert.That(rig.R.P, Is.EqualTo(ND100InstructionRig.Code + 2), "no overlap test, microcode ND-110 001534 (TOLAP)");
        }

        [TestCase(OP_MOVB, Source, 0x23FE, Started)]
        [TestCase(OP_MOVB, 0x23FE, Source, Started)]
        [TestCase(OP_MOVBF, Source, 0x23FE, Started | Mark)]
        public void PageFaultComesBeforeTheFirstByte(ushort opcode, int source, int destination, int marks)
        {
            // Eight bytes from the last two words of page 8 on, page 9 is away
            ND100InstructionRig rig = new ND100InstructionRig(CpuND100.CpuType.ND110CX);
            rig.TurnPagingOn();
            rig.SetPage(0, 9, false);
            Fill(rig, source, 4);
            rig[destination] = 0x5555;
            rig.R.A = (ushort)source;
            rig.R.D = 8;
            rig.R.X = (ushort)destination;
            rig.R.T = 8;

            Assert.That(rig.Run(opcode), Is.False);
            Assert.That(rig[destination], Is.EqualTo(0x5555), "nothing is moved, microcode ND-110 001410 - 001421");
            Assert.That(rig.R.A, Is.EqualTo(source), "A, microcode ND-110 001410 - 001421");
            Assert.That(rig.R.D, Is.EqualTo(8), "D, microcode ND-110 001410 - 001421");
            Assert.That(rig.R.X, Is.EqualTo(destination), "X, microcode ND-110 001410 - 001421");
            Assert.That(rig.R.T, Is.EqualTo(marks | 8), "bits 12 and 13 of T, microcode ND-110 001360 - 001405");

            rig.SetPage(0, 9, true);
            Assert.That(rig.Run(opcode), Is.True);
            Assert.That(rig[destination], Is.EqualTo(rig[source]), "the restarted instruction moves the field");
            Assert.That(rig.R.P, Is.EqualTo(ND100InstructionRig.Code + 2), "skip return, ND-06.029.1 page 93");
        }

        // The registers after the first interrupt
        [TestCase(OP_MOVB, 0x2100, 10, 1, 8, Started | 10, TestName = "Interrupt_ForwardAfterOneWord")]
        [TestCase(OP_MOVBF, 0x2100, 10, 1, 8, Started | Mark | 8, TestName = "Interrupt_ForwardOnlyAfterOneWord")]
        [TestCase(OP_MOVB, 0x2100, 100, 9, 82, Started | 100, TestName = "Interrupt_BlockAndOneWord")]
        [TestCase(OP_MOVB, Source + 1, 10, 0, Mark | 8, Started | 10, TestName = "Interrupt_BackwardAfterOneWord")]
        public void Interrupt(ushort opcode, int destination, int length, int words, int endD, int endT)
        {
            ND100InstructionRig rig = new ND100InstructionRig(CpuND100.CpuType.ND110CX);
            rig.R.A = Source;
            rig.R.D = (ushort)length;
            rig.R.X = (ushort)destination;
            rig.R.T = (ushort)length;
            rig.SetInterruptWaiting(true);
            rig.Run(opcode);

            Assert.That(rig.R.P, Is.EqualTo(ND100InstructionRig.Code), "P is back at the instruction, microcode ND-110 001562 and 001570");
            Assert.That(rig.R.A, Is.EqualTo(Source + words), "A, microcode ND-110 001562 (IRQFW) and 001570 (IRQBW)");
            Assert.That(rig.R.X, Is.EqualTo(destination + words), "X, microcode ND-110 001562 (IRQFW) and 001570 (IRQBW)");
            Assert.That(rig.R.D, Is.EqualTo(endD), "D, microcode ND-110 001562 (IRQFW) and 001570 (IRQBW)");
            Assert.That(rig.R.T, Is.EqualTo(endT), "T, microcode ND-110 001562 (IRQFW) and 001570 (IRQBW)");
        }
    }
}
