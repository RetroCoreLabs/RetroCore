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
    /// Arithmetic and its flags. Where the manual gives a worked example, the test is that
    /// example, with its page.
    /// </summary>
    [TestFixture]
    public class Mcs51ArithmeticTests : Mcs51TestFixture
    {
        /// <summary>
        /// Page 2-29: A = C3h, R0 = AAh, ADD A,R0 gives 6Dh, AC = 0, CY = 1, OV = 1.
        /// </summary>
        [Test]
        public void Add_ManualExample()
        {
            Load(0x28);
            S.ACC = 0xC3;
            R(0) = 0xAA;
            Assert.That(Step(), Is.EqualTo(1));
            Assert.That(S.ACC, Is.EqualTo(0x6D));
            Assert.That(Flag(Mcs51Sfr.PswAC), Is.False);
            Assert.That(Flag(Mcs51Sfr.PswCY), Is.True);
            Assert.That(Flag(Mcs51Sfr.PswOV), Is.True);
        }

        /// <summary>
        /// Page 2-30: A = C3h, R0 = AAh, CY = 1, ADDC A,R0 gives 6Eh, AC = 0, CY = 1, OV = 1.
        /// </summary>
        [Test]
        public void Addc_ManualExample()
        {
            Load(0x38);
            S.ACC = 0xC3;
            R(0) = 0xAA;
            S.PSW = Mcs51Sfr.PswCY;
            Step();
            Assert.That(S.ACC, Is.EqualTo(0x6E));
            Assert.That(Flag(Mcs51Sfr.PswAC), Is.False);
            Assert.That(Flag(Mcs51Sfr.PswCY), Is.True);
            Assert.That(Flag(Mcs51Sfr.PswOV), Is.True);
        }

        /// <summary>
        /// A carry out of bit 3 sets AC; two positives giving a negative set OV, no CY.
        /// </summary>
        [Test]
        public void Add_AuxiliaryCarryAndSignedOverflow()
        {
            Load(0x24, 0x09); // ADD A,#09h
            S.ACC = 0x78;
            Step();
            Assert.That(S.ACC, Is.EqualTo(0x81));
            Assert.That(Flag(Mcs51Sfr.PswAC), Is.True);
            Assert.That(Flag(Mcs51Sfr.PswOV), Is.True);
            Assert.That(Flag(Mcs51Sfr.PswCY), Is.False);
        }

        /// <summary>
        /// Page 2-70: A = C9h, R2 = 54h, CY = 1, SUBB A,R2 gives 74h with CY and AC clear and OV set.
        /// </summary>
        [Test]
        public void Subb_ManualExample()
        {
            Load(0x9A);
            S.ACC = 0xC9;
            R(2) = 0x54;
            S.PSW = Mcs51Sfr.PswCY;
            Step();
            Assert.That(S.ACC, Is.EqualTo(0x74));
            Assert.That(Flag(Mcs51Sfr.PswCY), Is.False);
            Assert.That(Flag(Mcs51Sfr.PswAC), Is.False);
            Assert.That(Flag(Mcs51Sfr.PswOV), Is.True);
        }

        /// <summary>
        /// A borrow out of bit 7 sets CY and a borrow out of bit 3 sets AC.
        /// </summary>
        [Test]
        public void Subb_BorrowSetsCarryAndAuxiliaryCarry()
        {
            Load(0x94, 0x01); // SUBB A,#01h
            S.ACC = 0x00;
            Step();
            Assert.That(S.ACC, Is.EqualTo(0xFF));
            Assert.That(Flag(Mcs51Sfr.PswCY), Is.True);
            Assert.That(Flag(Mcs51Sfr.PswAC), Is.True);
            Assert.That(Flag(Mcs51Sfr.PswOV), Is.False);
        }

        /// <summary>
        /// Page 2-39: A = 56h, R3 = 67h, CY = 1; ADDC A,R3 then DA A gives 24h with CY set.
        /// </summary>
        [Test]
        public void DecimalAdjust_ManualExample()
        {
            Load(0x3B, 0xD4);
            S.ACC = 0x56;
            R(3) = 0x67;
            S.PSW = Mcs51Sfr.PswCY;
            Step();
            Assert.That(S.ACC, Is.EqualTo(0xBE));
            Assert.That(Flag(Mcs51Sfr.PswCY), Is.False);
            Assert.That(Flag(Mcs51Sfr.PswAC), Is.False);
            Step();
            Assert.That(S.ACC, Is.EqualTo(0x24));
            Assert.That(Flag(Mcs51Sfr.PswCY), Is.True);
        }

        /// <summary>
        /// DA A never clears CY, and leaves OV alone.
        /// </summary>
        [Test]
        public void DecimalAdjust_NeverClearsCarry_LeavesOverflow()
        {
            Load(0xD4);
            S.ACC = 0x01;
            S.PSW = Mcs51Sfr.PswCY | Mcs51Sfr.PswOV;
            Step();
            Assert.That(S.ACC, Is.EqualTo(0x61)); // CY set: add 60h
            Assert.That(Flag(Mcs51Sfr.PswCY), Is.True);
            Assert.That(Flag(Mcs51Sfr.PswOV), Is.True);
        }

        /// <summary>
        /// Page 2-60: A = 80, B = 160, MUL AB gives B = 32h, A = 0, OV = 1, CY = 0; 4 cycles.
        /// </summary>
        [Test]
        public void Mul_ManualExample()
        {
            Load(0xA4);
            S.ACC = 80;
            S.B = 160;
            S.PSW = Mcs51Sfr.PswCY;
            Assert.That(Step(), Is.EqualTo(4));
            Assert.That(S.B, Is.EqualTo(0x32));
            Assert.That(S.ACC, Is.EqualTo(0x00));
            Assert.That(Flag(Mcs51Sfr.PswOV), Is.True);
            Assert.That(Flag(Mcs51Sfr.PswCY), Is.False);
        }

        /// <summary>
        /// A product that fits in 8 bits clears OV.
        /// </summary>
        [Test]
        public void Mul_SmallProductClearsOverflow()
        {
            Load(0xA4);
            S.ACC = 15;
            S.B = 17;
            S.PSW = Mcs51Sfr.PswOV;
            Step();
            Assert.That(S.ACC, Is.EqualTo(255));
            Assert.That(S.B, Is.EqualTo(0));
            Assert.That(Flag(Mcs51Sfr.PswOV), Is.False);
        }

        /// <summary>
        /// Page 2-42: A = 251, B = 18, DIV AB gives A = 13, B = 17, CY = OV = 0; 4 cycles.
        /// </summary>
        [Test]
        public void Div_ManualExample()
        {
            Load(0x84);
            S.ACC = 251;
            S.B = 18;
            S.PSW = Mcs51Sfr.PswCY | Mcs51Sfr.PswOV;
            Assert.That(Step(), Is.EqualTo(4));
            Assert.That(S.ACC, Is.EqualTo(13));
            Assert.That(S.B, Is.EqualTo(17));
            Assert.That(Flag(Mcs51Sfr.PswCY), Is.False);
            Assert.That(Flag(Mcs51Sfr.PswOV), Is.False);
        }

        /// <summary>
        /// Page 2-45: DPTR = 12FEh, three INC DPTR give 1301h.
        /// </summary>
        [Test]
        public void IncDptr_ManualExample()
        {
            Load(0xA3, 0xA3, 0xA3);
            S.DPH = 0x12;
            S.DPL = 0xFE;
            Assert.That(Step(), Is.EqualTo(2));
            Steps(2);
            Assert.That(S.DPH, Is.EqualTo(0x13));
            Assert.That(S.DPL, Is.EqualTo(0x01));
        }

        /// <summary>
        /// INC and DEC change no flag and wrap at 8 bits.
        /// </summary>
        [Test]
        public void IncDec_WrapAndLeaveFlags()
        {
            Load(0x04, 0x15, 0x40, 0x06, 0x1F); // INC A; DEC 40h; INC @R0; DEC R7
            S.ACC = 0xFF;
            S.Ram[0x40] = 0x00;
            R(0) = 0x41;
            S.Ram[0x41] = 0x7F;
            R(7) = 0x00;
            S.PSW = 0;
            Steps(4);
            Assert.That(S.ACC, Is.EqualTo(0x00));
            Assert.That(S.Ram[0x40], Is.EqualTo(0xFF));
            Assert.That(S.Ram[0x41], Is.EqualTo(0x80));
            Assert.That(R(7), Is.EqualTo(0xFF));
            Assert.That(S.PSW, Is.EqualTo(0));
        }

        /// <summary>
        /// The parity flag follows the accumulator: set for an odd number of ones (page 2-11).
        /// </summary>
        [Test]
        public void Parity_FollowsAccumulator()
        {
            Load(0x74, 0x07, 0x74, 0x03); // MOV A,#07h; MOV A,#03h
            Step();
            Assert.That(Cpu.ReadDirect(Mcs51Sfr.PSW) & Mcs51Sfr.PswP, Is.EqualTo(1));
            Assert.That(Cpu.Registers.P, Is.True);
            Step();
            Assert.That(Cpu.ReadDirect(Mcs51Sfr.PSW) & Mcs51Sfr.PswP, Is.EqualTo(0));
        }

        /// <summary>
        /// A write to PSW cannot change P: it is computed from A.
        /// </summary>
        [Test]
        public void Parity_WriteToPswIgnored()
        {
            Load(0x75, Mcs51Sfr.PSW, 0x01); // MOV PSW,#01h
            S.ACC = 0x00;
            Step();
            Assert.That(Cpu.ReadDirect(Mcs51Sfr.PSW), Is.EqualTo(0x00));
        }
    }
}
