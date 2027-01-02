//
// SPDX-License-Identifier: MIT
// Copyright (c) 1985-2026 Ronny Hansen
// RetroCore Labs — https://github.com/RetroCoreLabs
// RetroCore -- Emulating yesterday's technology with today's code
//

using NUnit.Framework;
using RetroCore.CPU.Z80;

namespace RetroCore.Machines.ZXSpectrum.Tests
{
    /// <summary>
    /// Every kind of instruction is held by the ULA in the T-states the table of the Sinclair Wiki gives, on the 48K
    /// and on the 128K.
    /// </summary>
    /// <remarks>
    /// <para>
    /// Source of every pattern: Sinclair Wiki, "Contended memory", section "Instruction breakdown", column "ULA",
    /// https://sinclair.wiki.zxnet.co.uk/wiki/Contended_memory. The row is quoted above each test. "pc:4" is a cycle
    /// of 4 T-states with the address of the instruction on the bus, held at its start when that address is in shared
    /// memory; "ir:1 x2" is two single T-states with I and R on the address bus, each held on its own; parts in square
    /// brackets are done only when the instruction jumps or repeats. The registers are those at the start of the
    /// instruction.
    /// </para>
    /// <para>
    /// Each test runs the instruction with the program and each register it uses in shared memory and outside it, in
    /// every combination, starting 1 T-state before the first wait of a picture line, at each of the 8 steps of the
    /// pattern, and across its end (<see cref="ContentionRig"/>).
    /// </para>
    /// </remarks>
    [TestFixture("48k")]
    [TestFixture("128k")]
    public class ZXSpectrumContentionPatternTests
    {
        private const int Code = ContentionRig.CodeShared;
        private const int Hl = ContentionRig.HlShared;
        private const int De = ContentionRig.DeShared;
        private const int Sp = ContentionRig.SpShared;
        private const int Index = ContentionRig.IndexShared;
        private const int I = ContentionRig.IShared;
        private const int PortHigh = ContentionRig.PortHighShared;
        private const int PortOdd = ContentionRig.PortOdd;

        private readonly string _model;

        /// <summary>
        /// Makes the tests for one model.
        /// </summary>
        /// <param name="model">
        /// "48k" or "128k".
        /// </param>
        public ZXSpectrumContentionPatternTests(string model)
        {
            _model = model;
        }

        // NOP: pc:4
        [Test]
        public void Nop()
        {
            ContentionRig rig = new ContentionRig(_model, Code);
            while (rig.Next())
            {
                rig.Code(0x00).At(rig.Pc, 4).AssertRuns("NOP");
            }
            rig.AssertAllRan();
        }

        // NOPD (an instruction of two opcode bytes, here NEG): pc:4,pc+1:4
        [Test]
        public void TwoOpcodeBytes()
        {
            ContentionRig rig = new ContentionRig(_model, Code);
            while (rig.Next())
            {
                rig.Code(0xED, 0x44).At(rig.Pc, 4).At(rig.Pc + 1, 4).AssertRuns("NEG");
            }
            rig.AssertAllRan();
        }

        // LD A,I: pc:4,pc+1:4,ir:1
        [Test]
        public void LdAI()
        {
            ContentionRig rig = new ContentionRig(_model, Code | I);
            while (rig.Next())
            {
                rig.Code(0xED, 0x57).Fetches(2).At(rig.Pc, 4).At(rig.Pc + 1, 4).Each(rig.Ir, 1).AssertRuns("LD A,I");
            }
            rig.AssertAllRan();
        }

        // INC/DEC dd: pc:4,ir:1 x2
        [TestCase(0x03, TestName = "IncBc")]
        [TestCase(0x1B, TestName = "DecDe")]
        [TestCase(0xF9, TestName = "LdSpHl")]
        public void IncDecPair(int opcode)
        {
            ContentionRig rig = new ContentionRig(_model, Code | I);
            while (rig.Next())
            {
                rig.Code((byte)opcode).Fetches(1).At(rig.Pc, 4).Each(rig.Ir, 2).AssertRuns("INC/DEC dd, LD SP,HL");
            }
            rig.AssertAllRan();
        }

        // ADD HL,dd: pc:4,ir:1 x7
        [Test]
        public void AddHl()
        {
            ContentionRig rig = new ContentionRig(_model, Code | I);
            while (rig.Next())
            {
                rig.Code(0x09).Fetches(1).At(rig.Pc, 4).Each(rig.Ir, 7).AssertRuns("ADD HL,BC");
            }
            rig.AssertAllRan();
        }

        // ADC HL,dd: pc:4,pc+1:4,ir:1 x7
        [TestCase(0x4A, TestName = "AdcHl")]
        [TestCase(0x52, TestName = "SbcHl")]
        public void AdcSbcHl(int opcode)
        {
            ContentionRig rig = new ContentionRig(_model, Code | I);
            while (rig.Next())
            {
                rig.Code(0xED, (byte)opcode).Fetches(2).At(rig.Pc, 4).At(rig.Pc + 1, 4).Each(rig.Ir, 7).AssertRuns("ADC/SBC HL,dd");
            }
            rig.AssertAllRan();
        }

        // ADD ii,dd is in the row of ADC HL,dd: pc:4,pc+1:4,ir:1 x7
        [Test]
        public void AddIx()
        {
            ContentionRig rig = new ContentionRig(_model, Code | I);
            while (rig.Next())
            {
                rig.Code(0xDD, 0x09).Fetches(2).At(rig.Pc, 4).At(rig.Pc + 1, 4).Each(rig.Ir, 7).AssertRuns("ADD IX,BC");
            }
            rig.AssertAllRan();
        }

        // LD r,n: pc:4,pc+1:3
        [Test]
        public void LdRN()
        {
            ContentionRig rig = new ContentionRig(_model, Code);
            while (rig.Next())
            {
                rig.Code(0x06, 0x12).At(rig.Pc, 4).At(rig.Pc + 1, 3).AssertRuns("LD B,n");
            }
            rig.AssertAllRan();
        }

        // LD r,(ss), LD (ss),r, alo A,(HL): pc:4,ss:3 / pc:4,hl:3
        [TestCase(0x7E, TestName = "LdAFromHl")]
        [TestCase(0x77, TestName = "LdHlFromA")]
        [TestCase(0x86, TestName = "AddAFromHl")]
        public void OneByteAtHl(int opcode)
        {
            ContentionRig rig = new ContentionRig(_model, Code | Hl);
            while (rig.Next())
            {
                rig.Code((byte)opcode).At(rig.Pc, 4).At(rig.Hl, 3).AssertRuns("LD r,(HL), LD (HL),r, ADD A,(HL)");
            }
            rig.AssertAllRan();
        }

        // LD r,(ii+n): pc:4,pc+1:4,pc+2:3,pc+2:1 x5,ii+n:3
        [TestCase(0x7E, TestName = "LdAFromIxD")]
        [TestCase(0x77, TestName = "LdIxDFromA")]
        [TestCase(0x86, TestName = "AddAFromIxD")]
        public void OneByteAtIxD(int opcode)
        {
            ContentionRig rig = new ContentionRig(_model, Code | Index);
            while (rig.Next())
            {
                rig.Code(0xDD, (byte)opcode, 0x05)
                    .At(rig.Pc, 4).At(rig.Pc + 1, 4).At(rig.Pc + 2, 3).Each(rig.Pc + 2, 5).At(rig.Ix + 5, 3)
                    .AssertRuns("LD r,(IX+d), LD (IX+d),r, ADD A,(IX+d)");
            }
            rig.AssertAllRan();
        }

        // BIT b,(HL): pc:4,pc+1:4,hl:3,hl:1
        [Test]
        public void BitHl()
        {
            ContentionRig rig = new ContentionRig(_model, Code | Hl);
            while (rig.Next())
            {
                rig.Code(0xCB, 0x46).At(rig.Pc, 4).At(rig.Pc + 1, 4).At(rig.Hl, 3).Each(rig.Hl, 1).AssertRuns("BIT 0,(HL)");
            }
            rig.AssertAllRan();
        }

        // BIT b,(ii+n): pc:4,pc+1:4,pc+2:3,pc+3:3,pc+3:1 x2,ii+n:3,ii+n:1
        [Test]
        public void BitIyD()
        {
            ContentionRig rig = new ContentionRig(_model, Code | Index);
            while (rig.Next())
            {
                int at = rig.Ix + 0x100 - 2;
                rig.Code(0xFD, 0xCB, 0xFE, 0x46)
                    .At(rig.Pc, 4).At(rig.Pc + 1, 4).At(rig.Pc + 2, 3).At(rig.Pc + 3, 3).Each(rig.Pc + 3, 2).At(at, 3).Each(at, 1)
                    .AssertRuns("BIT 0,(IY-2)");
            }
            rig.AssertAllRan();
        }

        // LD dd,nn, JP nn: pc:4,pc+1:3,pc+2:3
        [TestCase(0x01, TestName = "LdBcNn")]
        [TestCase(0xC3, TestName = "JpNn")]
        [TestCase(0xCA, TestName = "JpZNnNotTaken")]
        public void TwoOperandBytes(int opcode)
        {
            ContentionRig rig = new ContentionRig(_model, Code);
            while (rig.Next())
            {
                rig.Code((byte)opcode, 0x00, 0x90).At(rig.Pc, 4).At(rig.Pc + 1, 3).At(rig.Pc + 2, 3).AssertRuns("LD dd,nn, JP nn");
            }
            rig.AssertAllRan();
        }

        // LD (HL),n: pc:4,pc+1:3,hl:3
        [Test]
        public void LdHlN()
        {
            ContentionRig rig = new ContentionRig(_model, Code | Hl);
            while (rig.Next())
            {
                rig.Code(0x36, 0x12).At(rig.Pc, 4).At(rig.Pc + 1, 3).At(rig.Hl, 3).AssertRuns("LD (HL),n");
            }
            rig.AssertAllRan();
        }

        // LD (ii+n),n: pc:4,pc+1:4,pc+2:3,pc+3:3,pc+3:1 x2,ii+n:3
        [Test]
        public void LdIxDN()
        {
            ContentionRig rig = new ContentionRig(_model, Code | Index);
            while (rig.Next())
            {
                rig.Code(0xDD, 0x36, 0x05, 0x12)
                    .At(rig.Pc, 4).At(rig.Pc + 1, 4).At(rig.Pc + 2, 3).At(rig.Pc + 3, 3).Each(rig.Pc + 3, 2).At(rig.Ix + 5, 3)
                    .AssertRuns("LD (IX+5),n");
            }
            rig.AssertAllRan();
        }

        // LD A,(nn), LD (nn),A: pc:4,pc+1:3,pc+2:3,nn:3
        [TestCase(0x3A, TestName = "LdAFromNn")]
        [TestCase(0x32, TestName = "LdNnFromA")]
        public void OneByteAtNn(int opcode)
        {
            ContentionRig rig = new ContentionRig(_model, Code | Hl);
            while (rig.Next())
            {
                rig.Code((byte)opcode, (byte)rig.Nn, (byte)(rig.Nn >> 8))
                    .At(rig.Pc, 4).At(rig.Pc + 1, 3).At(rig.Pc + 2, 3).At(rig.Nn, 3)
                    .AssertRuns("LD A,(nn), LD (nn),A");
            }
            rig.AssertAllRan();
        }

        // LD HL,(nn), LD (nn),HL: pc:4,pc+1:3,pc+2:3,nn:3,nn+1:3
        [TestCase(0x2A, TestName = "LdHlFromNn")]
        [TestCase(0x22, TestName = "LdNnFromHl")]
        public void TwoBytesAtNn(int opcode)
        {
            ContentionRig rig = new ContentionRig(_model, Code | Hl);
            while (rig.Next())
            {
                rig.Code((byte)opcode, (byte)rig.Nn, (byte)(rig.Nn >> 8))
                    .At(rig.Pc, 4).At(rig.Pc + 1, 3).At(rig.Pc + 2, 3).At(rig.Nn, 3).At(rig.Nn + 1, 3)
                    .AssertRuns("LD HL,(nn), LD (nn),HL");
            }
            rig.AssertAllRan();
        }

        // LD dd,(nn), LD (nn),dd: pc:4,pc+1:4,pc+2:3,pc+3:3,nn:3,nn+1:3
        [TestCase(0x4B, TestName = "LdBcFromNn")]
        [TestCase(0x43, TestName = "LdNnFromBc")]
        public void TwoBytesAtNnWithPrefix(int opcode)
        {
            ContentionRig rig = new ContentionRig(_model, Code | Hl);
            while (rig.Next())
            {
                rig.Code(0xED, (byte)opcode, (byte)rig.Nn, (byte)(rig.Nn >> 8))
                    .At(rig.Pc, 4).At(rig.Pc + 1, 4).At(rig.Pc + 2, 3).At(rig.Pc + 3, 3).At(rig.Nn, 3).At(rig.Nn + 1, 3)
                    .AssertRuns("LD BC,(nn), LD (nn),BC");
            }
            rig.AssertAllRan();
        }

        // INC/DEC (HL): pc:4,hl:3,hl:1,hl(write):3
        [TestCase(0x34, TestName = "IncAtHl")]
        [TestCase(0x35, TestName = "DecAtHl")]
        public void IncDecAtHl(int opcode)
        {
            ContentionRig rig = new ContentionRig(_model, Code | Hl);
            while (rig.Next())
            {
                rig.Code((byte)opcode).At(rig.Pc, 4).At(rig.Hl, 3).Each(rig.Hl, 1).At(rig.Hl, 3).AssertRuns("INC/DEC (HL)");
            }
            rig.AssertAllRan();
        }

        // SET b,(HL), RES b,(HL), rotates and shifts of (HL): pc:4,pc+1:4,hl:3,hl:1,hl(write):3
        [TestCase(0xC6, TestName = "SetAtHl")]
        [TestCase(0x86, TestName = "ResAtHl")]
        [TestCase(0x06, TestName = "RlcAtHl")]
        public void ChangeAtHl(int opcode)
        {
            ContentionRig rig = new ContentionRig(_model, Code | Hl);
            while (rig.Next())
            {
                rig.Code(0xCB, (byte)opcode)
                    .At(rig.Pc, 4).At(rig.Pc + 1, 4).At(rig.Hl, 3).Each(rig.Hl, 1).At(rig.Hl, 3)
                    .AssertRuns("SET, RES, RLC (HL)");
            }
            rig.AssertAllRan();
        }

        // INC/DEC (ii+n): pc:4,pc+1:4,pc+2:3,pc+2:1 x5,ii+n:3,ii+n:1,ii+n(write):3
        [TestCase(0x34, TestName = "IncAtIxD")]
        [TestCase(0x35, TestName = "DecAtIxD")]
        public void IncDecAtIxD(int opcode)
        {
            ContentionRig rig = new ContentionRig(_model, Code | Index);
            while (rig.Next())
            {
                int at = rig.Ix + 5;
                rig.Code(0xDD, (byte)opcode, 0x05)
                    .At(rig.Pc, 4).At(rig.Pc + 1, 4).At(rig.Pc + 2, 3).Each(rig.Pc + 2, 5).At(at, 3).Each(at, 1).At(at, 3)
                    .AssertRuns("INC/DEC (IX+5)");
            }
            rig.AssertAllRan();
        }

        // SET b,(ii+n): pc:4,pc+1:4,pc+2:3,pc+3:3,pc+3:1 x2,ii+n:3,ii+n:1,ii+n(write):3
        [TestCase(0xC6, TestName = "SetAtIxD")]
        [TestCase(0x86, TestName = "ResAtIxD")]
        [TestCase(0x06, TestName = "RlcAtIxD")]
        public void ChangeAtIxD(int opcode)
        {
            ContentionRig rig = new ContentionRig(_model, Code | Index);
            while (rig.Next())
            {
                int at = rig.Ix + 5;
                rig.Code(0xDD, 0xCB, 0x05, (byte)opcode)
                    .At(rig.Pc, 4).At(rig.Pc + 1, 4).At(rig.Pc + 2, 3).At(rig.Pc + 3, 3).Each(rig.Pc + 3, 2).At(at, 3).Each(at, 1).At(at, 3)
                    .AssertRuns("SET, RES, RLC (IX+5)");
            }
            rig.AssertAllRan();
        }

        // POP dd, RET: pc:4,sp:3,sp+1:3
        [TestCase(0xC1, TestName = "PopBc")]
        [TestCase(0xC9, TestName = "Ret")]
        public void PopAndRet(int opcode)
        {
            ContentionRig rig = new ContentionRig(_model, Code | Sp);
            while (rig.Next())
            {
                rig.Code((byte)opcode).At(rig.Pc, 4).At(rig.Sp, 3).At(rig.Sp + 1, 3).AssertRuns("POP BC, RET");
            }
            rig.AssertAllRan();
        }

        // RETI, RETN, POP ii: pc:4,pc+1:4,sp:3,sp+1:3
        [TestCase(0xED, 0x4D, TestName = "Reti")]
        [TestCase(0xED, 0x45, TestName = "Retn")]
        [TestCase(0xDD, 0xE1, TestName = "PopIx")]
        public void PopWithPrefix(int prefix, int opcode)
        {
            ContentionRig rig = new ContentionRig(_model, Code | Sp);
            while (rig.Next())
            {
                rig.Code((byte)prefix, (byte)opcode)
                    .At(rig.Pc, 4).At(rig.Pc + 1, 4).At(rig.Sp, 3).At(rig.Sp + 1, 3)
                    .AssertRuns("RETI, RETN, POP IX");
            }
            rig.AssertAllRan();
        }

        // RET cc: pc:4,ir:1,[sp:3,sp+1:3]
        [TestCase(true, TestName = "RetCcTaken")]
        [TestCase(false, TestName = "RetCcNotTaken")]
        public void RetCc(bool taken)
        {
            ContentionRig rig = new ContentionRig(_model, Code | Sp | I);
            while (rig.Next())
            {
                // The flags are all 0, so NZ is true and Z is false.
                rig.Code((byte)(taken ? 0xC0 : 0xC8)).Fetches(1).At(rig.Pc, 4).Each(rig.Ir, 1);
                if (taken) rig.At(rig.Sp, 3).At(rig.Sp + 1, 3);
                rig.AssertRuns("RET cc");
            }
            rig.AssertAllRan();
        }

        // PUSH dd, RST n: pc:4,ir:1,sp-1:3,sp-2:3
        [TestCase(0xC5, TestName = "PushBc")]
        [TestCase(0xCF, TestName = "Rst8")]
        public void PushAndRst(int opcode)
        {
            ContentionRig rig = new ContentionRig(_model, Code | Sp | I);
            while (rig.Next())
            {
                rig.Code((byte)opcode).Fetches(1).At(rig.Pc, 4).Each(rig.Ir, 1).At(rig.Sp - 1, 3).At(rig.Sp - 2, 3).AssertRuns("PUSH BC, RST 8");
            }
            rig.AssertAllRan();
        }

        // CALL nn, CALL cc,nn: pc:4,pc+1:3,pc+2:3,[pc+2:1,sp-1:3,sp-2:3]
        [TestCase(0xCD, true, TestName = "Call")]
        [TestCase(0xC4, true, TestName = "CallCcTaken")]
        [TestCase(0xCC, false, TestName = "CallCcNotTaken")]
        public void Call(int opcode, bool taken)
        {
            ContentionRig rig = new ContentionRig(_model, Code | Sp);
            while (rig.Next())
            {
                rig.Code((byte)opcode, 0x00, 0x90).At(rig.Pc, 4).At(rig.Pc + 1, 3).At(rig.Pc + 2, 3);
                if (taken) rig.Each(rig.Pc + 2, 1).At(rig.Sp - 1, 3).At(rig.Sp - 2, 3);
                rig.AssertRuns("CALL");
            }
            rig.AssertAllRan();
        }

        // JR n, JR cc,n: pc:4,pc+1:3,[pc+1:1 x5]
        [TestCase(0x18, true, TestName = "Jr")]
        [TestCase(0x20, true, TestName = "JrCcTaken")]
        [TestCase(0x28, false, TestName = "JrCcNotTaken")]
        public void Jr(int opcode, bool taken)
        {
            ContentionRig rig = new ContentionRig(_model, Code);
            while (rig.Next())
            {
                rig.Code((byte)opcode, 0x10).At(rig.Pc, 4).At(rig.Pc + 1, 3);
                if (taken) rig.Each(rig.Pc + 1, 5);
                rig.AssertRuns("JR");
            }
            rig.AssertAllRan();
        }

        // DJNZ n: pc:4,ir:1,pc+1:3,[pc+1:1 x5]
        [TestCase(true, TestName = "DjnzTaken")]
        [TestCase(false, TestName = "DjnzNotTaken")]
        public void Djnz(bool taken)
        {
            ContentionRig rig = new ContentionRig(_model, Code | I);
            while (rig.Next())
            {
                rig.Registers.B = (byte)(taken ? 2 : 1);
                rig.Code(0x10, 0x10).Fetches(1).At(rig.Pc, 4).Each(rig.Ir, 1).At(rig.Pc + 1, 3);
                if (taken) rig.Each(rig.Pc + 1, 5);
                rig.AssertRuns("DJNZ");
            }
            rig.AssertAllRan();
        }

        // RLD, RRD: pc:4,pc+1:4,hl:3,hl:1 x4,hl(write):3
        [TestCase(0x6F, TestName = "Rld")]
        [TestCase(0x67, TestName = "Rrd")]
        public void RldRrd(int opcode)
        {
            ContentionRig rig = new ContentionRig(_model, Code | Hl);
            while (rig.Next())
            {
                rig.Code(0xED, (byte)opcode)
                    .At(rig.Pc, 4).At(rig.Pc + 1, 4).At(rig.Hl, 3).Each(rig.Hl, 4).At(rig.Hl, 3)
                    .AssertRuns("RLD, RRD");
            }
            rig.AssertAllRan();
        }

        // IN A,(n), OUT (n),A: pc:4,pc+1:3,I/O. The high byte of the port address is A.
        [TestCase(0xDB, TestName = "InAN")]
        [TestCase(0xD3, TestName = "OutNA")]
        public void PortN(int opcode)
        {
            ContentionRig rig = new ContentionRig(_model, Code | PortHigh | PortOdd);
            while (rig.Next())
            {
                rig.Code((byte)opcode, (byte)rig.Bc).At(rig.Pc, 4).At(rig.Pc + 1, 3).Port((rig.A << 8) | (rig.Bc & 0xFF)).AssertRuns("IN A,(n), OUT (n),A");
            }
            rig.AssertAllRan();
        }

        // IN r,(C), OUT (C),r: pc:4,pc+1:4,I/O
        [TestCase(0x78, TestName = "InAC")]
        [TestCase(0x79, TestName = "OutCA")]
        public void PortC(int opcode)
        {
            ContentionRig rig = new ContentionRig(_model, Code | PortHigh | PortOdd);
            while (rig.Next())
            {
                rig.Code(0xED, (byte)opcode).At(rig.Pc, 4).At(rig.Pc + 1, 4).Port(rig.Bc).AssertRuns("IN A,(C), OUT (C),A");
            }
            rig.AssertAllRan();
        }

        // EX (SP),HL: pc:4,sp:3,sp+1:3,sp+1:1,sp+1(write):3,sp(write):3,sp(write):1 x2
        [Test]
        public void ExSpHl()
        {
            ContentionRig rig = new ContentionRig(_model, Code | Sp);
            while (rig.Next())
            {
                rig.Code(0xE3)
                    .At(rig.Pc, 4).At(rig.Sp, 3).At(rig.Sp + 1, 3).Each(rig.Sp + 1, 1).At(rig.Sp + 1, 3).At(rig.Sp, 3).Each(rig.Sp, 2)
                    .AssertRuns("EX (SP),HL");
            }
            rig.AssertAllRan();
        }

        // EX (SP),ii has the prefix in front: "a DD or FD prefix ... just adds an initial pc:4" (note under the table)
        [Test]
        public void ExSpIx()
        {
            ContentionRig rig = new ContentionRig(_model, Code | Sp);
            while (rig.Next())
            {
                rig.Code(0xDD, 0xE3)
                    .At(rig.Pc, 4).At(rig.Pc + 1, 4).At(rig.Sp, 3).At(rig.Sp + 1, 3).Each(rig.Sp + 1, 1).At(rig.Sp + 1, 3).At(rig.Sp, 3).Each(rig.Sp, 2)
                    .AssertRuns("EX (SP),IX");
            }
            rig.AssertAllRan();
        }

        // LDI/LDIR (and LDD/LDDR): pc:4,pc+1:4,hl:3,de:3,de:1 x2,[de:1 x5]
        [TestCase(0xA0, false, TestName = "Ldi")]
        [TestCase(0xA8, false, TestName = "Ldd")]
        [TestCase(0xB0, true, TestName = "LdirRepeating")]
        [TestCase(0xB8, true, TestName = "LddrRepeating")]
        public void BlockLoad(int opcode, bool repeats)
        {
            ContentionRig rig = new ContentionRig(_model, Code | Hl | De);
            while (rig.Next())
            {
                rig.Registers.B = 0;
                rig.Registers.C = 2;
                rig.Code(0xED, (byte)opcode).At(rig.Pc, 4).At(rig.Pc + 1, 4).At(rig.Hl, 3).At(rig.De, 3).Each(rig.De, 2);
                if (repeats) rig.Each(rig.De, 5);
                rig.AssertRuns("LDI, LDD, LDIR, LDDR");
            }
            rig.AssertAllRan();
        }

        // CPI/CPIR (and CPD/CPDR): pc:4,pc+1:4,hl:3,hl:1 x5,[hl:1 x5]
        [TestCase(0xA1, false, TestName = "Cpi")]
        [TestCase(0xA9, false, TestName = "Cpd")]
        [TestCase(0xB1, true, TestName = "CpirRepeating")]
        [TestCase(0xB9, true, TestName = "CpdrRepeating")]
        public void BlockCompare(int opcode, bool repeats)
        {
            ContentionRig rig = new ContentionRig(_model, Code | Hl);
            while (rig.Next())
            {
                rig.Registers.B = 0;
                rig.Registers.C = 2;
                rig.Machine.Bus.WriteMemory((uint)rig.Hl, 0x00);   // not what A has, so the search goes on
                rig.Code(0xED, (byte)opcode).At(rig.Pc, 4).At(rig.Pc + 1, 4).At(rig.Hl, 3).Each(rig.Hl, 5);
                if (repeats) rig.Each(rig.Hl, 5);
                rig.AssertRuns("CPI, CPD, CPIR, CPDR");
            }
            rig.AssertAllRan();
        }

        // INI/INIR (and IND/INDR): pc:4,pc+1:4,ir:1,I/O,hl:3,[hl:1 x5]
        [TestCase(0xA2, false, TestName = "Ini")]
        [TestCase(0xAA, false, TestName = "Ind")]
        [TestCase(0xB2, true, TestName = "InirRepeating")]
        [TestCase(0xBA, true, TestName = "IndrRepeating")]
        public void BlockIn(int opcode, bool repeats)
        {
            ContentionRig rig = new ContentionRig(_model, Code | Hl | I | PortHigh | PortOdd);
            while (rig.Next())
            {
                rig.Code(0xED, (byte)opcode).Fetches(2).At(rig.Pc, 4).At(rig.Pc + 1, 4).Each(rig.Ir, 1).Port(rig.Bc).At(rig.Hl, 3);
                if (repeats) rig.Each(rig.Hl, 5);
                rig.AssertRuns("INI, IND, INIR, INDR");
            }
            rig.AssertAllRan();
        }

        // OUTI/OTIR (and OUTD/OTDR): pc:4,pc+1:4,ir:1,hl:3,I/O,[bc:1 x5]. B is counted down before it goes to the
        // address bus (Zilog, Z80 CPU User Manual UM008011-0816, page 309), so the port address has B - 1.
        [TestCase(0xA3, false, TestName = "Outi")]
        [TestCase(0xAB, false, TestName = "Outd")]
        [TestCase(0xB3, true, TestName = "OtirRepeating")]
        [TestCase(0xBB, true, TestName = "OtdrRepeating")]
        public void BlockOut(int opcode, bool repeats)
        {
            ContentionRig rig = new ContentionRig(_model, Code | Hl | I | PortHigh | PortOdd);
            while (rig.Next())
            {
                rig.Code(0xED, (byte)opcode).Fetches(2).At(rig.Pc, 4).At(rig.Pc + 1, 4).Each(rig.Ir, 1).At(rig.Hl, 3).Port(rig.Bc - 0x100);
                if (repeats) rig.Each(rig.Bc, 5);
                rig.AssertRuns("OUTI, OUTD, OTIR, OTDR");
            }
            rig.AssertAllRan();
        }
    }
}
