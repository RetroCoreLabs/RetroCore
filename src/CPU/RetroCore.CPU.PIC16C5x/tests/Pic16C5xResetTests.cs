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
    /// Power-on reset state and the GI-vs-CMOS STATUS-write divergence. After reset the
    /// PIC sets PC to the top of program memory, OPTION to all-ones (0x3F), every TRIS
    /// to input (0xFF), and the STATUS PD and TO flags, with the PA page bits cleared.
    /// </summary>
    [TestFixture]
    public class Pic16C5xResetTests
    {
        private static Pic16C5xCpu NewCpu(Pic16C5xVariant variant)
        {
            Pic16C5xCpu cpu = new Pic16C5xCpu(new Pic16C5xTestFixture.NullBus(), variant);
            cpu.Reset();
            return cpu;
        }

        [Test]
        public void Pic1654S_Reset_State()
        {
            Pic16C5xCpu cpu = NewCpu(Pic16C5xVariant.Pic1654S);
            Assert.That(cpu.Registers.PC, Is.EqualTo(0x1FFu));       // reset vector = top of 512-word ROM
            Assert.That(cpu.Registers.OPTION, Is.EqualTo((byte)0x3F));
            Assert.That(cpu.Registers.TRISA, Is.EqualTo((byte)0xFF));
            Assert.That(cpu.Registers.TRISB, Is.EqualTo((byte)0xFF));
            Assert.That(cpu.Registers.PD, Is.True);                  // power-down clear (= not asleep)
            Assert.That(cpu.Registers.TO, Is.True);                  // no watchdog timeout
            // STATUS = PD|TO only (0x18); PA page bits cleared, C/DC/Z clear.
            Assert.That(cpu.Registers.FLAGS, Is.EqualTo(0x18u));
        }

        [Test]
        public void Pic16C56_Reset_VectorIsTopOf1024()
        {
            Pic16C5xCpu cpu = NewCpu(Pic16C5xVariant.Pic16C56);
            Assert.That(cpu.Registers.PC, Is.EqualTo(0x3FFu)); // 10-bit ROM → top = 0x3FF
        }

        [Test]
        public void GiPart_WritingStatus_ForcesHighBitsToOne()
        {
            // On a GI part the STATUS upper 5 bits read back as 1 after a write.
            Pic16C5xCpu cpu = NewCpu(Pic16C5xVariant.Pic1654S);
            cpu.StoreRegfile(0x03, 0x00); // write STATUS = 0
            Assert.That(cpu.Registers.FLAGS, Is.EqualTo(0xF8u)); // ~0x07
        }

        [Test]
        public void CmosPart_WritingStatus_PreservesToAndPd()
        {
            // On a CMOS part TO/PD are device-controlled: a STATUS write cannot change
            // them, but the rest of the byte is taken from the written value.
            Pic16C5xCpu cpu = NewCpu(Pic16C5xVariant.Pic16C54);
            // After reset STATUS = 0x18 (TO|PD). Write 0x00 → TO/PD preserved, rest cleared.
            cpu.StoreRegfile(0x03, 0x00);
            Assert.That(cpu.Registers.FLAGS, Is.EqualTo(0x18u));
        }
    }
}
