//
// SPDX-License-Identifier: MIT
// Copyright (c) 1985-2026 Ronny Hansen
// RetroCore Labs — https://github.com/RetroCoreLabs
// RetroCore -- Emulating yesterday's technology with today's code
//

using NUnit.Framework;
using RetroCore.CPU.ND100;

namespace RetroCore.Machines.ND100.Tests
{
    /// <summary>
    /// BFILL. ND-06.014 chapter 3.2.1.7, ND-06.029.1 page 93, microcode ND-110 001303 - 001336, ND-100 002725 - 002760.
    /// </summary>
    [TestFixture]
    public sealed class ND100_ByteFillTests
    {
        private const ushort OP_BFILL = 0xC058; // 140130

        [TestCase(CpuND100.CpuType.ND100CX, 0x0000, 4, 0x2002, 0x0000, "w20000 w20001")]
        [TestCase(CpuND100.CpuType.ND100CX, 0x8000, 4, 0x2002, 0x8000, "r20000 w20000 w20001 r20002 w20002")]
        [TestCase(CpuND100.CpuType.ND110CX, 0x8000, 4, 0x2002, 0x0000, "r20000 w20000 w20001 r20002 w20002")]
        [TestCase(CpuND100.CpuType.ND120CX, 0x0000, 1, 0x2000, 0x0000, "r20000 w20000")]
        [TestCase(CpuND100.CpuType.ND110CX, 0x8000, 1, 0x2001, 0x0000, "r20000 w20000")]
        [TestCase(CpuND100.CpuType.ND110CX, 0x3000, 0, 0x2000, 0x3000, "")]
        public void FieldRegistersAndMemoryAccesses(CpuND100.CpuType type, int bits, int length, int endX, int endT, string accesses)
        {
            ND100InstructionRig rig = new ND100InstructionRig(type);
            for (int i = 0; i < 4; i++) rig[0x2000 + i] = 0x1122;
            rig.R.A = 0xFF41;
            rig.R.X = 0x2000;
            rig.R.T = (ushort)(bits | length);

            Assert.That(rig.Run(OP_BFILL), Is.True);
            Assert.That(rig.AccessList, Is.EqualTo(accesses), "microcode ND-110 001303 - 001336");
            Assert.That(rig.R.X, Is.EqualTo(endX), "X, microcode ND-110 001312");
            Assert.That(rig.R.T, Is.EqualTo(endT), "T, microcode ND-110 001312 - 001314, ND-100 002732 - 002734");
            Assert.That(rig.R.A, Is.EqualTo(0xFF41), "A is not changed, ND-06.029.1 page 93");
            Assert.That(rig.R.P, Is.EqualTo(ND100InstructionRig.Code + 2), "skip return, microcode ND-110 001316");

            int first = bits >> 15;
            for (int i = 0; i < 8; i++)
            {
                int value = (rig[0x2000 + (i >> 1)] >> ((i & 1) == 0 ? 8 : 0)) & 0xFF;
                bool filled = i >= first && i < first + length;
                Assert.That(value, Is.EqualTo(filled ? 0x41 : (i & 1) == 0 ? 0x11 : 0x22), "byte " + i + ", ND-06.029.1 page 93");
            }
        }

        [Test]
        public void InterruptAfterEachWord()
        {
            ND100InstructionRig rig = new ND100InstructionRig(CpuND100.CpuType.ND110CX);
            rig.R.A = 0x41;
            rig.R.X = 0x2000;
            rig.R.T = 0x8000 | 5;
            rig.SetInterruptWaiting(true);

            rig.Run(OP_BFILL);
            Assert.That(rig.R.P, Is.EqualTo(ND100InstructionRig.Code), "P is back at the instruction, microcode ND-110 001330 (BFILQ)");
            Assert.That(rig.R.X, Is.EqualTo(0x2002), "X after one byte and one word, microcode ND-110 001331");
            Assert.That(rig.R.T, Is.EqualTo(2), "two bytes are left, microcode ND-110 001335");

            rig.SetInterruptWaiting(false);
            rig.Run(OP_BFILL);
            Assert.That(rig.R.P, Is.EqualTo(ND100InstructionRig.Code + 2));
            Assert.That(rig[0x2002], Is.EqualTo(0x4141));
        }

        [TestCase(CpuND100.CpuType.ND110CX, 0x23FF, 0x8003, 0x23FF, 0x8003)]
        [TestCase(CpuND100.CpuType.ND100CX, 0x23FF, 0x8003, 0x2400, 0x8003)]
        [TestCase(CpuND100.CpuType.ND110CX, 0x23FE, 0x0003, 0x23FE, 0x0003)]
        [TestCase(CpuND100.CpuType.ND100CX, 0x23FE, 0x0003, 0x23FF, 0x8000)]
        public void PageFaultAtASingleByte(CpuND100.CpuType type, int x, int t, int faultX, int faultT)
        {
            ND100InstructionRig rig = new ND100InstructionRig(type);
            rig.TurnPagingOn();
            // The page of the single byte is away. For the last byte the field is moved up one word, so it is in the next page.
            bool last = (t & 0x8000) == 0;
            int move = last ? 1 : 0;
            rig.SetPage(0, last ? 9 : 8, false);
            rig.R.A = 0x41;
            rig.R.X = (ushort)(x + move);
            rig.R.T = (ushort)t;

            Assert.That(rig.Run(OP_BFILL), Is.False);
            Assert.That(rig.R.X, Is.EqualTo(faultX + move), "X, microcode ND-110 001301 and 001310, ND-100 002720 and 002731");
            Assert.That(rig.R.T, Is.EqualTo(faultT), "T, microcode ND-110 001301 and 001310, ND-100 002720 and 002731");
        }
    }
}
