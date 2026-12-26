//
// SPDX-License-Identifier: MIT
// Copyright (c) 1985-2026 Ronny Hansen
// RetroCore Labs — https://github.com/RetroCoreLabs
// RetroCore -- Emulating yesterday's technology with today's code
//

using RetroCore.CPU.Base;
using NUnit.Framework;

namespace RetroCore.CPU.MCS51.Tests
{
    /// <summary>
    /// The 8051 (128 bytes of RAM, no upper RAM) and the cases this core refuses to guess:
    /// each must throw <see cref="Mcs51NotModeledException"/> rather than return some value.
    /// </summary>
    [TestFixture]
    public class Mcs51NotModeledTests : Mcs51TestFixture
    {
        /// <summary>
        /// The reserved opcode A5h throws.
        /// </summary>
        [Test]
        public void ReservedOpcode_Throws()
        {
            Load(0xA5);
            Mcs51NotModeledException ex = Assert.Throws<Mcs51NotModeledException>(() => Step())!;
            Assert.That(ex.Pc, Is.EqualTo(0x0000));
            Assert.That(ex.Message, Does.StartWith("not modeled yet"));
        }

        /// <summary>
        /// DIV AB with B = 0 throws: the manual leaves A and B undefined.
        /// </summary>
        [Test]
        public void DivideByZero_Throws()
        {
            Load(0x84);
            S.B = 0;
            Assert.Throws<Mcs51NotModeledException>(() => Step());
        }

        /// <summary>
        /// MOV A,ACC ("not a valid instruction", page 2-52) throws.
        /// </summary>
        [Test]
        public void MovAAcc_Throws()
        {
            Load(0xE5, 0xE0);
            Assert.Throws<Mcs51NotModeledException>(() => Step());
        }

        /// <summary>
        /// On the 8051, @Ri at 80h or above has no RAM ("not implemented in 8051", page 1-9).
        /// </summary>
        [Test]
        public void IndirectAboveRam_Throws()
        {
            Load(0xE6); // MOV A,@R0
            R(0) = 0x80;
            Assert.Throws<Mcs51NotModeledException>(() => Step());
        }

        /// <summary>
        /// A read of an SFR address that holds no register throws (page 3-5: "random data").
        /// </summary>
        [Test]
        public void UnoccupiedSfrRead_Throws()
        {
            Load(0xE5, 0xC0); // MOV A,0C0h
            Assert.Throws<Mcs51NotModeledException>(() => Step());
        }

        /// <summary>
        /// A write to an SFR address that holds no register does nothing (page 3-5).
        /// </summary>
        [Test]
        public void UnoccupiedSfrWrite_HasNoEffect()
        {
            Load(0x75, 0xC0, 0x55, 0x00);
            Steps(2);
            Assert.That(S.PC, Is.EqualTo(0x0004));
        }

        /// <summary>
        /// Idle on the HMOS 8051 has no effect: its PCON holds only SMOD (page 3-28).
        /// </summary>
        [Test]
        public void IdleOnHmos_Ignored()
        {
            Load(0x75, Mcs51Sfr.PCON, 0x81, 0x00);
            Steps(2);
            Assert.That(S.PC, Is.EqualTo(0x0004));
            Assert.That(S.PCON, Is.EqualTo(0x80));
        }
    }

    /// <summary>
    /// The 8052: 256 bytes of internal RAM, the upper 128 reached only indirectly; and timer 2,
    /// which is not modelled and must throw.
    /// </summary>
    [TestFixture]
    public class Mcs51Variant8052Tests : Mcs51TestFixture
    {
        /// <inheritdoc/>
        protected override Mcs51Variant Variant => Mcs51Variant.I8052;

        /// <summary>
        /// MOV @R0 at 90h writes upper RAM, and MOV 90h (direct) still means P1 (page 1-9).
        /// </summary>
        [Test]
        public void UpperRam_IndirectOnly()
        {
            Load(0x78, 0x90, 0x76, 0x5A, 0xE5, 0x90, 0xE6); // MOV R0,#90h; MOV @R0,#5Ah; MOV A,P1; MOV A,@R0
            Steps(3);
            Assert.That(S.Ram[0x90], Is.EqualTo(0x5A));
            Assert.That(Cpu.GetPortLatch(1), Is.EqualTo(0xFF));
            Assert.That(S.ACC, Is.EqualTo(0xFF));
            Step();
            Assert.That(S.ACC, Is.EqualTo(0x5A));
        }

        /// <summary>
        /// The stack may live in upper RAM on the 8052.
        /// </summary>
        [Test]
        public void Stack_InUpperRam()
        {
            Load(0x12, 0x01, 0x00); // LCALL 0100h
            S.SP = 0xC0;
            Step();
            Assert.That(S.Ram[0xC1], Is.EqualTo(0x03));
            Assert.That(S.Ram[0xC2], Is.EqualTo(0x00));
        }

        /// <summary>
        /// Timer 2's SFRs throw on the 8052: timer 2 is not modelled.
        /// </summary>
        [Test]
        public void Timer2_Throws()
        {
            Load(0x75, Mcs51Sfr.T2CON, 0x04);
            Assert.Throws<Mcs51NotModeledException>(() => Step());
        }

        /// <summary>
        /// The 8052 profile: 8 KB of ROM, 256 bytes of RAM, timer 2.
        /// </summary>
        [Test]
        public void Profile()
        {
            Assert.That(Cpu.Profile.InternalRamSize, Is.EqualTo(256));
            Assert.That(Cpu.Profile.InternalRomSize, Is.EqualTo(8192));
            Assert.That(Cpu.Profile.HasTimer2, Is.True);
            Assert.That(Cpu.Profile.HasPowerModes, Is.False);
        }
    }

    /// <summary>
    /// Idle and Power Down on the CHMOS 80C51 (page 3-28).
    /// </summary>
    [TestFixture]
    public class Mcs51PowerModeTests : Mcs51TestFixture
    {
        /// <inheritdoc/>
        protected override Mcs51Variant Variant => Mcs51Variant.I80C51;

        /// <summary>
        /// Setting IDL stops the CPU while the timer runs; the enabled timer interrupt clears IDL
        /// and is vectored to.
        /// </summary>
        [Test]
        public void Idle_EndsOnEnabledInterrupt()
        {
            Load(0x43, Mcs51Sfr.PCON, 0x01, 0x00); // ORL PCON,#01h
            S.TMOD = 0x01;
            S.TCON = Mcs51Sfr.TconTR0;
            S.TH0 = 0xFF;
            S.TL0 = 0xF0;
            S.IE = Mcs51Sfr.IeEA | Mcs51Sfr.IeET0;
            Step();
            Assert.That(S.stopMode, Is.EqualTo(StopMode.WAIT));
            ushort pc = S.PC;
            int guard = 0;
            while (S.stopMode != StopMode.NONE && guard < 100)
            {
                Assert.That(Step(), Is.EqualTo(1));
                Assert.That(S.PC, Is.EqualTo(pc));
                guard++;
            }
            Assert.That(S.PCON & Mcs51Sfr.PconIDL, Is.EqualTo(0));
            Step(); // the LCALL
            Assert.That(S.PC, Is.EqualTo(0x000B));
            Assert.That(S.Ram[S.SP - 1], Is.EqualTo((byte)pc));
        }

        /// <summary>
        /// Power Down stops everything, interrupts included; only a reset ends it.
        /// </summary>
        [Test]
        public void PowerDown_StaysDown()
        {
            Load(0x75, Mcs51Sfr.PCON, 0x02);
            S.TMOD = 0x01;
            S.TCON = Mcs51Sfr.TconTR0;
            Step();
            Assert.That(S.stopMode, Is.EqualTo(StopMode.HALT));
            byte tl0 = S.TL0;
            Steps(50);
            Assert.That(S.TL0, Is.EqualTo(tl0));
            Cpu.Reset();
            Assert.That(S.stopMode, Is.EqualTo(StopMode.NONE));
            Assert.That(S.PC, Is.EqualTo(0));
        }
    }
}
