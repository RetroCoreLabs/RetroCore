//
// SPDX-License-Identifier: MIT
// Copyright (c) 1985-2026 Ronny Hansen
// RetroCore Labs — https://github.com/RetroCoreLabs
// RetroCore -- Emulating yesterday's technology with today's code
//

using NUnit.Framework;

namespace RetroCore.CPU.PIC16C5x.Tests
{
    /// <summary>
    /// Bit-set / bit-clear instruction tests (BCF / BSF). Neither affects the STATUS
    /// flags directly; both always store back to the file register (no destination
    /// select on the bit ops). Setting/clearing a bit of the STATUS register itself is
    /// allowed and changes the corresponding flag.
    /// </summary>
    [TestFixture]
    public class Pic16C5xBitOpTests : Pic16C5xTestFixture
    {
        [Test]
        public void BCF_ClearsTheSelectedBit()
        {
            Poke(GP, 0xFF);
            LoadProg(EncBit(BCF, b: 3, GP)); // clear bit 3
            int cyc = Step();
            Assert.That(Peek(GP), Is.EqualTo((byte)0xF7));
            Assert.That(cyc, Is.EqualTo(1));
            Assert.That(PC, Is.EqualTo(1u));
        }

        [Test]
        public void BSF_SetsTheSelectedBit()
        {
            Poke(GP, 0x00);
            LoadProg(EncBit(BSF, b: 5, GP)); // set bit 5
            Step();
            Assert.That(Peek(GP), Is.EqualTo((byte)0x20));
        }

        [Test]
        public void BSF_OnStatus_SetsCarryFlag()
        {
            // STATUS lives at file address 3; bit 0 is the carry flag. Setting it via BSF
            // directly raises C (bit ops are permitted to modify the flag bits).
            cpu.Registers.CF = false;
            LoadProg(EncBit(BSF, b: 0, 0x03));
            Step();
            Assert.That(cpu.Registers.CF, Is.True);
        }

        [Test]
        public void BCF_OnStatus_ClearsZeroFlag()
        {
            cpu.Registers.ZF = true; // STATUS bit 2
            LoadProg(EncBit(BCF, b: 2, 0x03));
            Step();
            Assert.That(cpu.Registers.ZF, Is.False);
        }
    }
}
