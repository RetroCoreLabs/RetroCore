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
    /// INIT, ENTR, LEAVE and ELEAV: order of the memory accesses, page tables, error returns and page faults.
    /// ND-06.014 chapter 3.4.2, ND-06.029.1 pages 109 - 110, microcode ND-110 001144 - 001233.
    /// </summary>
    [TestFixture]
    public sealed class ND100_StackMicrocodeTests
    {
        private const ushort OP_INIT = 0xC05C;  // 140134
        private const ushort OP_ENTR = 0xC05D;  // 140135
        private const ushort OP_LEAVE = 0xC05E; // 140136
        private const ushort OP_ELEAV = 0xC05F; // 140137

        private const int B = 0x2080;           // The frame starts at 20000 octal
        private const int LINK = 0x2000;
        private const int PREVB = 0x2001;
        private const int STP = 0x2002;
        private const int SMAX = 0x2003;
        private const int ERRCODE = 0x2005;

        // maximum size, flag, PTM, error return
        [TestCase(0x26, 0, false, false)]
        [TestCase(0x25, 0, false, true)]
        [TestCase(0x26, 1, false, true)]
        [TestCase(0x26, 0, true, true)]
        [TestCase(0x26, 1, true, false)]
        public void Init(int maximumSize, int flag, bool ptm, bool errorReturn)
        {
            ND100InstructionRig rig = new ND100InstructionRig(CpuND100.CpuType.ND110CX);
            int parameters = ND100InstructionRig.Code + 1;
            rig[parameters] = 0x20;             // Stack demand
            rig[parameters + 1] = 0x3000;       // Stack start
            rig[parameters + 2] = (ushort)maximumSize;
            rig[parameters + 3] = (ushort)flag;
            rig.R.B = B;
            rig.R.L = 0x1234;
            rig.R.STS.PTM = ptm;

            Assert.That(rig.Run(OP_INIT), Is.True);
            Assert.That(rig.AccessList, Is.EqualTo("r2002 w30000 r2001 w30001 r2003 w30003 w30002 r2004"), "microcode ND-110 001144 - 001161");
            Assert.That(rig[0x3000], Is.EqualTo(0x1235), "LINK, ND-06.029.1 page 110");
            Assert.That(rig[0x3001], Is.EqualTo(B), "PREVB, ND-06.029.1 page 110");
            Assert.That(rig[0x3002], Is.EqualTo(0x3026), "STP, ND-06.029.1 page 110");
            Assert.That(rig[0x3003], Is.EqualTo(0x3000 + maximumSize), "SMAX, ND-06.029.1 page 110");
            Assert.That(rig.R.B, Is.EqualTo(0x3080), "B is the new frame also on the error return, microcode ND-110 001171 (TSTAC)");
            Assert.That(rig.R.P, Is.EqualTo(parameters + (errorReturn ? 5 : 6)), "return address, ND-06.029.1 page 110");
        }

        // The top of the stack against the new STP, 030026 octal: both are addresses, without sign
        [TestCase(0x3000, 0x3026, false)]
        [TestCase(0x3000, 0x3025, true)]
        [TestCase(0x7FF0, 0x8016, false)]
        [TestCase(0x7FF0, 0x8015, true)]
        public void Entr(int stp, int smax, bool errorReturn)
        {
            ND100InstructionRig rig = new ND100InstructionRig(CpuND100.CpuType.ND110CX);
            rig[ND100InstructionRig.Code + 1] = 0x20;
            rig[STP] = (ushort)stp;
            rig[SMAX] = (ushort)smax;
            rig.R.B = B;
            rig.R.L = 0x1234;

            Assert.That(rig.Run(OP_ENTR), Is.True);
            Assert.That(rig[stp], Is.EqualTo(0x1235), "LINK, ND-06.029.1 page 109");
            Assert.That(rig[stp + 1], Is.EqualTo(B), "PREVB, ND-06.029.1 page 109");
            Assert.That(rig[stp + 2], Is.EqualTo(stp + 0x26), "STP, ND-06.029.1 page 109");
            Assert.That(rig[stp + 3], Is.EqualTo(smax), "SMAX, ND-06.029.1 page 109");
            Assert.That(rig.R.B, Is.EqualTo(stp + 0x80), "B is the new frame also on the error return, microcode ND-110 001171 (TSTAC)");
            Assert.That(rig.R.P, Is.EqualTo(ND100InstructionRig.Code + (errorReturn ? 2 : 3)), "return address, ND-06.029.1 page 109");
        }

        [Test]
        public void EntrReadsTheFrameInTheAlternativePageTableAndTheDemandInTheStandardOne()
        {
            ND100InstructionRig rig = new ND100InstructionRig(CpuND100.CpuType.ND110CX);
            rig.TurnPagingOn();
            const int Alternative = 64 * 1024;
            rig[ND100InstructionRig.Code + 1] = 0x20;
            rig[Alternative + STP] = 0x3000;
            rig[Alternative + SMAX] = 0x4000;
            rig.R.B = B;
            rig.R.STS.PTM = true;

            Assert.That(rig.Run(OP_ENTR), Is.True);
            Assert.That(rig.AccessList, Is.EqualTo("r220002 w230000 r2001 w230001 r220003 w230003 w230002"), "microcode ND-110 001162 - 001212");
        }

        [Test]
        public void LeaveReadsPrevbBeforeLink()
        {
            ND100InstructionRig rig = new ND100InstructionRig(CpuND100.CpuType.ND110CX);
            rig[LINK] = 0x0777;
            rig[PREVB] = 0x5080;
            rig.R.B = B;

            Assert.That(rig.Run(OP_LEAVE), Is.True);
            Assert.That(rig.AccessList, Is.EqualTo("r20001 r20000"), "microcode ND-110 001224 - 001233");
            Assert.That(rig.R.B, Is.EqualTo(0x5080), "B, ND-06.029.1 page 109");
            Assert.That(rig.R.P, Is.EqualTo(0x0777), "P, ND-06.029.1 page 109");
        }

        [TestCase(CpuND100.CpuType.ND100CX, "r20000 w20000 w20005 r20001 r20000")]
        [TestCase(CpuND100.CpuType.ND110CX, "r20000 w20000 w20005 r20001 r20000")]
        [TestCase(CpuND100.CpuType.ND120CX, "w20005 r20000 w20000 r20001 r20000")]
        public void Eleav(CpuND100.CpuType type, string accesses)
        {
            ND100InstructionRig rig = new ND100InstructionRig(type);
            rig[LINK] = 0x0777;
            rig[PREVB] = 0x5080;
            rig.R.B = B;
            rig.R.A = 0x4321;

            Assert.That(rig.Run(OP_ELEAV), Is.True);
            Assert.That(rig.AccessList, Is.EqualTo(accesses), "microcode ND-110 001213 - 001233, ND-120 001243");
            Assert.That(rig[ERRCODE], Is.EqualTo(0x4321), "ERRCODE, ND-06.029.1 page 109");
            Assert.That(rig[LINK], Is.EqualTo(0x0776), "LINK, microcode ND-110 001213");
            Assert.That(rig.R.P, Is.EqualTo(0x0776), "P, ND-06.029.1 page 109");
            Assert.That(rig.R.B, Is.EqualTo(0x5080), "B, ND-06.029.1 page 109");
        }

        [TestCase(CpuND100.CpuType.ND110CX, 0x0775)]
        [TestCase(CpuND100.CpuType.ND120CX, 0x0776)]
        public void EleavWithAPageFaultInTheFrame(CpuND100.CpuType type, int returnAddress)
        {
            // LINK is the last word but one of page 8, ERRCODE is in page 9
            const int Start = 0x23FE;
            ND100InstructionRig rig = new ND100InstructionRig(type);
            rig.TurnPagingOn();
            rig.SetPage(0, 9, false);
            rig[Start] = 0x0777;
            rig[Start + 1] = 0x5080;
            rig.R.B = Start + 0x80;

            Assert.That(rig.Run(OP_ELEAV), Is.False);
            rig.SetPage(0, 9, true);
            Assert.That(rig.Run(OP_ELEAV), Is.True);
            Assert.That(rig.R.P, Is.EqualTo(returnAddress), "ND-110 writes LINK before ERRCODE (001213), ND-120 after it (001243)");
        }

        [TestCase(OP_INIT)]
        [TestCase(OP_ENTR)]
        [TestCase(OP_LEAVE)]
        [TestCase(OP_ELEAV)]
        public void PageFaultLeavesTheRegisters(ushort opcode)
        {
            ND100InstructionRig rig = new ND100InstructionRig(CpuND100.CpuType.ND110CX);
            rig.TurnPagingOn();
            rig[ND100InstructionRig.Code + 2] = 0x2000; // Stack start for INIT
            rig.SetPage(0, 8, false);
            rig.R.B = B;

            Assert.That(rig.Run(opcode), Is.False);
            Assert.That(rig.R.B, Is.EqualTo(B), "B is loaded last, microcode ND-110 001171 and 001233");
            Assert.That(rig.R.P, Is.EqualTo(ND100InstructionRig.Code + 1), "P is loaded last, microcode ND-110 001171 and 001232");
        }
    }
}
