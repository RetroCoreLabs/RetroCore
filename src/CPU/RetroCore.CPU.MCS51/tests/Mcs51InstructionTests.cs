//
// SPDX-License-Identifier: MIT
// Copyright (c) 1985-2026 Ronny Hansen
// RetroCore Labs — https://github.com/RetroCoreLabs
// RetroCore -- Emulating yesterday's technology with today's code
//

using NUnit.Framework;

namespace RetroCore.CPU.MCS51.Tests
{
    /// <summary>
    /// Logic, data transfer, bits and branches.
    /// </summary>
    [TestFixture]
    public class Mcs51InstructionTests : Mcs51TestFixture
    {
        /// <summary>
        /// Page 2-66: A = C5h, CY = 0, RLC A gives 8Ah with CY set.
        /// </summary>
        [Test]
        public void Rlc_ManualExample()
        {
            Load(0x33);
            S.ACC = 0xC5;
            Step();
            Assert.That(S.ACC, Is.EqualTo(0x8A));
            Assert.That(Flag(Mcs51Sfr.PswCY), Is.True);
        }

        /// <summary>
        /// RR, RL and RRC rotate as the manual draws them.
        /// </summary>
        [Test]
        public void Rotates()
        {
            Load(0x03, 0x23, 0x13); // RR A; RL A; RRC A
            S.ACC = 0x01;
            Step();
            Assert.That(S.ACC, Is.EqualTo(0x80));
            Step();
            Assert.That(S.ACC, Is.EqualTo(0x01));
            Step();
            Assert.That(S.ACC, Is.EqualTo(0x00));
            Assert.That(Flag(Mcs51Sfr.PswCY), Is.True);
        }

        /// <summary>
        /// Page 2-71: A = C5h, SWAP A gives 5Ch.
        /// </summary>
        [Test]
        public void Swap_ManualExample()
        {
            Load(0xC4);
            S.ACC = 0xC5;
            Step();
            Assert.That(S.ACC, Is.EqualTo(0x5C));
        }

        /// <summary>
        /// ANL, ORL, XRL on A and on a direct byte.
        /// </summary>
        [Test]
        public void Logic_AccumulatorAndDirect()
        {
            Load(0x54, 0x0F, 0x44, 0x30, 0x64, 0xFF, 0x62, 0x40, 0x43, 0x41, 0x81, 0x53, 0x41, 0xF0);
            S.ACC = 0xA5;
            S.Ram[0x40] = 0x0F;
            S.Ram[0x41] = 0x10;
            Step(); // ANL A,#0Fh
            Assert.That(S.ACC, Is.EqualTo(0x05));
            Step(); // ORL A,#30h
            Assert.That(S.ACC, Is.EqualTo(0x35));
            Step(); // XRL A,#FFh
            Assert.That(S.ACC, Is.EqualTo(0xCA));
            Step(); // XRL 40h,A
            Assert.That(S.Ram[0x40], Is.EqualTo(0xC5));
            Assert.That(Step(), Is.EqualTo(2)); // ORL 41h,#81h
            Assert.That(S.Ram[0x41], Is.EqualTo(0x91));
            Step(); // ANL 41h,#F0h
            Assert.That(S.Ram[0x41], Is.EqualTo(0x90));
        }

        /// <summary>
        /// CLR A and CPL A.
        /// </summary>
        [Test]
        public void ClearAndComplementA()
        {
            Load(0xF4, 0xE4);
            S.ACC = 0x5A;
            Step();
            Assert.That(S.ACC, Is.EqualTo(0xA5));
            Step();
            Assert.That(S.ACC, Is.EqualTo(0x00));
        }

        /// <summary>
        /// The register bank select bits pick which RAM bytes R0-R7 are (page 2-11).
        /// </summary>
        [Test]
        public void RegisterBanks_FollowPswRs()
        {
            Load(0x78, 0x11, 0xD2, 0xD3, 0x78, 0x22, 0xD2, 0xD4, 0x78, 0x33); // MOV R0,#11h; SETB RS0; MOV R0,#22h; SETB RS1; MOV R0,#33h
            Steps(5);
            Assert.That(S.Ram[0x00], Is.EqualTo(0x11));
            Assert.That(S.Ram[0x08], Is.EqualTo(0x22));
            Assert.That(S.Ram[0x18], Is.EqualTo(0x33));
        }

        /// <summary>
        /// MOV direct,direct takes the source address first (page 2-54).
        /// </summary>
        [Test]
        public void MovDirectDirect_SourceByteFirst()
        {
            Load(0x85, 0x40, 0x50); // MOV 50h,40h
            S.Ram[0x40] = 0x99;
            Assert.That(Step(), Is.EqualTo(2));
            Assert.That(S.Ram[0x50], Is.EqualTo(0x99));
        }

        /// <summary>
        /// The MOV forms between A, Rn, @Ri, direct and #data.
        /// </summary>
        [Test]
        public void Mov_Forms()
        {
            Load(
                0x74, 0x12,       // MOV A,#12h
                0xFA,             // MOV R2,A
                0x79, 0x40,       // MOV R1,#40h
                0xF7,             // MOV @R1,A
                0x76, 0x34,       // MOV @R0,#34h (R0 = 0 -> RAM 00h is R0 itself)
                0xA7, 0x40,       // MOV @R1,40h
                0xAB, 0x40,       // MOV R3,40h
                0x8B, 0x41,       // MOV 41h,R3
                0x86, 0x42,       // MOV 42h,@R0
                0xE9);            // MOV A,R1
            Steps(10);
            Assert.That(R(2), Is.EqualTo(0x12));
            Assert.That(S.Ram[0x40], Is.EqualTo(0x12));
            Assert.That(S.Ram[0x00], Is.EqualTo(0x34));
            Assert.That(R(3), Is.EqualTo(0x12));
            Assert.That(S.Ram[0x41], Is.EqualTo(0x12));
            // MOV @R0,#34h wrote RAM 00h, which is R0 itself, so the last @R0 read RAM 34h (zero).
            Assert.That(R(0), Is.EqualTo(0x34));
            Assert.That(S.Ram[0x42], Is.EqualTo(0x00));
            Assert.That(S.ACC, Is.EqualTo(0x40));
        }

        /// <summary>
        /// XCH and XCHD.
        /// </summary>
        [Test]
        public void Exchange()
        {
            Load(0xC5, 0x40, 0xD6); // XCH A,40h; XCHD A,@R0
            S.ACC = 0x3F;
            S.Ram[0x40] = 0x75;
            R(0) = 0x20;
            S.Ram[0x20] = 0x75;
            Step();
            Assert.That(S.ACC, Is.EqualTo(0x75));
            Assert.That(S.Ram[0x40], Is.EqualTo(0x3F));
            S.ACC = 0x36;
            Step();
            Assert.That(S.ACC, Is.EqualTo(0x35));
            Assert.That(S.Ram[0x20], Is.EqualTo(0x76));
        }

        /// <summary>
        /// Page 2-64: SP = 09h, DPTR = 0123h; PUSH DPL, PUSH DPH leave SP = 0Bh and 23h, 01h in
        /// RAM 0Ah, 0Bh.
        /// </summary>
        [Test]
        public void Push_ManualExample()
        {
            Load(0xC0, Mcs51Sfr.DPL, 0xC0, Mcs51Sfr.DPH);
            S.SP = 0x09;
            S.DPH = 0x01;
            S.DPL = 0x23;
            Assert.That(Step(), Is.EqualTo(2));
            Step();
            Assert.That(S.SP, Is.EqualTo(0x0B));
            Assert.That(S.Ram[0x0A], Is.EqualTo(0x23));
            Assert.That(S.Ram[0x0B], Is.EqualTo(0x01));
        }

        /// <summary>
        /// Page 2-64: SP = 32h, RAM 30h-32h = 20h, 23h, 01h; POP DPH, POP DPL leave SP = 30h and
        /// DPTR = 0123h.
        /// </summary>
        [Test]
        public void Pop_ManualExample()
        {
            Load(0xD0, Mcs51Sfr.DPH, 0xD0, Mcs51Sfr.DPL);
            S.SP = 0x32;
            S.Ram[0x30] = 0x20;
            S.Ram[0x31] = 0x23;
            S.Ram[0x32] = 0x01;
            Steps(2);
            Assert.That(S.SP, Is.EqualTo(0x30));
            Assert.That(S.DPH, Is.EqualTo(0x01));
            Assert.That(S.DPL, Is.EqualTo(0x23));
        }

        /// <summary>
        /// MOVC A,@A+PC adds the PC of the next instruction; MOVC A,@A+DPTR adds DPTR.
        /// </summary>
        [Test]
        public void Movc_BothBases()
        {
            Load(0x83, 0x93); // MOVC A,@A+PC; MOVC A,@A+DPTR
            Code[0x0003] = 0x5A; // PC after first = 1, + A (2) = 3
            S.ACC = 2;
            Step();
            Assert.That(S.ACC, Is.EqualTo(0x5A));
            S.DPH = 0x12;
            S.DPL = 0x00;
            Code[0x125A] = 0x77;
            Step();
            Assert.That(S.ACC, Is.EqualTo(0x77));
        }

        /// <summary>
        /// MOVX through DPTR and through @Ri with P2 as the high address byte.
        /// </summary>
        [Test]
        public void Movx_DptrAndRi()
        {
            Load(0xF0, 0xE3, 0xF2); // MOVX @DPTR,A; MOVX A,@R1; MOVX @R0,A
            S.DPH = 0x40;
            S.DPL = 0x10;
            S.ACC = 0xAB;
            Assert.That(Step(), Is.EqualTo(2));
            Assert.That(Xdata[0x4010], Is.EqualTo(0xAB));

            Cpu.WriteDirect(Mcs51Sfr.P2, 0x40);
            R(1) = 0x10;
            S.ACC = 0;
            Step();
            Assert.That(S.ACC, Is.EqualTo(0xAB));

            R(0) = 0x11;
            Step();
            Assert.That(Xdata[0x4011], Is.EqualTo(0xAB));
        }

        /// <summary>
        /// The Boolean operations on C and on bits.
        /// </summary>
        [Test]
        public void BitOperations()
        {
            Load(
                0xD2, 0x00,       // SETB 20h.0
                0xA2, 0x00,       // MOV C,20h.0
                0xB0, 0x00,       // ANL C,/20h.0  -> C = 0
                0x72, 0x00,       // ORL C,20h.0   -> C = 1
                0x92, 0x0F,       // MOV 21h.7,C
                0xB2, 0x00,       // CPL 20h.0
                0xC2, 0x0F,       // CLR 21h.7
                0xB3);            // CPL C -> 0
            Steps(2);
            Assert.That(Flag(Mcs51Sfr.PswCY), Is.True);
            Assert.That(Step(), Is.EqualTo(2));
            Assert.That(Flag(Mcs51Sfr.PswCY), Is.False);
            Step();
            Assert.That(Flag(Mcs51Sfr.PswCY), Is.True);
            Step();
            Assert.That(S.Ram[0x21], Is.EqualTo(0x80));
            Step();
            Assert.That(S.Ram[0x20], Is.EqualTo(0x00));
            Step();
            Assert.That(S.Ram[0x21], Is.EqualTo(0x00));
            Step();
            Assert.That(Flag(Mcs51Sfr.PswCY), Is.False);
        }

        /// <summary>
        /// Bits 80h and up are the SFR bits: SETB ACC.7 sets A bit 7.
        /// </summary>
        [Test]
        public void BitOperations_OnSfrBits()
        {
            Load(0xD2, 0xE7, 0xD2, 0xD7); // SETB ACC.7; SETB CY
            Steps(2);
            Assert.That(S.ACC, Is.EqualTo(0x80));
            Assert.That(Flag(Mcs51Sfr.PswCY), Is.True);
        }

        /// <summary>
        /// SJMP, JZ, JNZ, JC, JNC with forward and backward offsets.
        /// </summary>
        [Test]
        public void RelativeJumps()
        {
            LoadAt(0x0100, 0x80, 0xFE); // SJMP $ (offset -2)
            S.PC = 0x0100;
            Assert.That(Step(), Is.EqualTo(2));
            Assert.That(S.PC, Is.EqualTo(0x0100));

            LoadAt(0x0200, 0x60, 0x10, 0x70, 0x20); // JZ +10h; JNZ +20h
            S.PC = 0x0200;
            S.ACC = 0;
            Step();
            Assert.That(S.PC, Is.EqualTo(0x0212));
            S.PC = 0x0202;
            Step();
            Assert.That(S.PC, Is.EqualTo(0x0204)); // A = 0: not taken

            LoadAt(0x0300, 0x40, 0x05, 0x50, 0x05); // JC; JNC
            S.PC = 0x0300;
            S.PSW = Mcs51Sfr.PswCY;
            Step();
            Assert.That(S.PC, Is.EqualTo(0x0307));
        }

        /// <summary>
        /// JB, JNB and JBC; JBC clears the bit when it jumps.
        /// </summary>
        [Test]
        public void BitJumps()
        {
            Load(0x20, 0x00, 0x10, 0x30, 0x00, 0x10, 0x10, 0x00, 0x10); // JB 20h.0; JNB 20h.0; JBC 20h.0
            S.Ram[0x20] = 0x01;
            Step();
            Assert.That(S.PC, Is.EqualTo(0x0013));
            S.PC = 0x0003;
            Step();
            Assert.That(S.PC, Is.EqualTo(0x0006));
            Assert.That(Step(), Is.EqualTo(2));
            Assert.That(S.PC, Is.EqualTo(0x0019));
            Assert.That(S.Ram[0x20], Is.EqualTo(0x00));
        }

        /// <summary>
        /// Page 2-35: A = 34h, R7 = 56h; CJNE R7,#60h sets CY (56h less than 60h) and jumps.
        /// </summary>
        [Test]
        public void Cjne_ManualExample()
        {
            Load(0xBF, 0x60, 0x10);
            S.ACC = 0x34;
            R(7) = 0x56;
            Assert.That(Step(), Is.EqualTo(2));
            Assert.That(Flag(Mcs51Sfr.PswCY), Is.True);
            Assert.That(S.PC, Is.EqualTo(0x0013));
        }

        /// <summary>
        /// CJNE of equal values clears CY and does not jump; all four forms compare.
        /// </summary>
        [Test]
        public void Cjne_Forms()
        {
            Load(0xB4, 0x10, 0x40, 0xB5, 0x30, 0x40, 0xB6, 0x05, 0x40);
            S.ACC = 0x10;
            S.PSW = Mcs51Sfr.PswCY;
            Step();
            Assert.That(S.PC, Is.EqualTo(0x0003));
            Assert.That(Flag(Mcs51Sfr.PswCY), Is.False);

            S.Ram[0x30] = 0x05; // A (10h) is not less than 05h
            Step();
            Assert.That(S.PC, Is.EqualTo(0x0046));
            Assert.That(Flag(Mcs51Sfr.PswCY), Is.False);

            S.PC = 0x0006;
            R(0) = 0x31;
            S.Ram[0x31] = 0x04; // 04h less than 05h
            Step();
            Assert.That(S.PC, Is.EqualTo(0x0049));
            Assert.That(Flag(Mcs51Sfr.PswCY), Is.True);
        }

        /// <summary>
        /// DJNZ on a register and on a direct byte.
        /// </summary>
        [Test]
        public void Djnz()
        {
            LoadAt(0x0100, 0xDA, 0xFE); // DJNZ R2,$
            S.PC = 0x0100;
            R(2) = 3;
            Assert.That(Step(), Is.EqualTo(2));
            Assert.That(S.PC, Is.EqualTo(0x0100));
            Steps(2);
            Assert.That(R(2), Is.EqualTo(0));
            Assert.That(S.PC, Is.EqualTo(0x0102));

            LoadAt(0x0200, 0xD5, 0x40, 0x10);
            S.PC = 0x0200;
            S.Ram[0x40] = 1;
            Step();
            Assert.That(S.Ram[0x40], Is.EqualTo(0));
            Assert.That(S.PC, Is.EqualTo(0x0203));
        }

        /// <summary>
        /// LJMP, AJMP (uses the high five bits of the PC after it), JMP @A+DPTR.
        /// </summary>
        [Test]
        public void AbsoluteJumps()
        {
            Load(0x02, 0x12, 0x34); // LJMP 1234h
            Step();
            Assert.That(S.PC, Is.EqualTo(0x1234));

            LoadAt(0x17FE, 0xE1, 0x56); // AJMP: PC after = 1800h, page bits 7 (E1h) -> 1800h | 0700h | 56h
            S.PC = 0x17FE;
            Step();
            Assert.That(S.PC, Is.EqualTo(0x1F56));

            LoadAt(0x2000, 0x73);
            S.PC = 0x2000;
            S.DPH = 0x30;
            S.DPL = 0xF0;
            S.ACC = 0x20;
            Step();
            Assert.That(S.PC, Is.EqualTo(0x3110));
        }

        /// <summary>
        /// LCALL pushes the return address low byte first; RET pops it back (pages 2-51, 2-65).
        /// </summary>
        [Test]
        public void CallAndReturn()
        {
            Load(0x12, 0x01, 0x00); // LCALL 0100h
            LoadAt(0x0102, 0x22); // RET
            S.SP = 0x07;
            Assert.That(Step(), Is.EqualTo(2));
            Assert.That(S.PC, Is.EqualTo(0x0100));
            Assert.That(S.SP, Is.EqualTo(0x09));
            Assert.That(S.Ram[0x08], Is.EqualTo(0x03));
            Assert.That(S.Ram[0x09], Is.EqualTo(0x00));

            S.PC = 0x0102;
            Assert.That(Step(), Is.EqualTo(2));
            Assert.That(S.PC, Is.EqualTo(0x0003));
            Assert.That(S.SP, Is.EqualTo(0x07));
        }

        /// <summary>
        /// ACALL forms its target like AJMP and pushes the PC after it.
        /// </summary>
        [Test]
        public void Acall_TargetAndPush()
        {
            LoadAt(0x0800, 0x51, 0x20); // ACALL: page bits 2 -> 0800h | 0200h | 20h
            S.PC = 0x0800;
            S.SP = 0x30;
            Step();
            Assert.That(S.PC, Is.EqualTo(0x0A20));
            Assert.That(S.Ram[0x31], Is.EqualTo(0x02));
            Assert.That(S.Ram[0x32], Is.EqualTo(0x08));
        }
    }
}
