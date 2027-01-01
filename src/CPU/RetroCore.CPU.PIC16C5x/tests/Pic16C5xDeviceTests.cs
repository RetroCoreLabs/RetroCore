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
    /// What each of the eight devices has, and its state after a reset.
    /// </summary>
    /// <remarks>
    /// CMOS parts: Microchip DS30453D (2002), Table 1-1 (page 6) and Tables 5-1 to 5-3 (pages 19 and 20).
    /// PIC1654S: Microchip DS33013A (1990), pages 4-35 to 4-50. PIC1650A: General Instrument "Microelectronics
    /// Data Catalog" (1980), page 2-6. PIC1655A: General Instrument "PIC Series Microcomputer Data Manual" (1983),
    /// pages 34 and 79.
    /// </remarks>
    [TestFixture]
    public class Pic16C5xDeviceTests
    {
        private static Pic16C5xCpu Make(Pic16C5xVariant variant) => new Pic16C5xCpu(new Pic16C5xTestFixture.NullBus(), variant);

        [TestCase(Pic16C5xVariant.Pic16C54, 512, 25, 2, 4, false)]
        [TestCase(Pic16C5xVariant.Pic16C55, 512, 24, 3, 4, false)]
        [TestCase(Pic16C5xVariant.Pic16C56, 1024, 25, 2, 4, false)]
        [TestCase(Pic16C5xVariant.Pic16C57, 2048, 72, 3, 4, false)]
        [TestCase(Pic16C5xVariant.Pic16C58, 2048, 73, 2, 4, false)]
        [TestCase(Pic16C5xVariant.Pic1650, 512, 23, 4, 4, true)]
        [TestCase(Pic16C5xVariant.Pic1654S, 512, 25, 2, 8, true)]
        [TestCase(Pic16C5xVariant.Pic1655, 512, 24, 3, 4, true)]
        public void Sizes(Pic16C5xVariant variant, int words, int ramBytes, int ports, int clocks, bool nmos)
        {
            Pic16C5xCpu cpu = Make(variant);
            Assert.That(cpu.ProgramWordCount, Is.EqualTo(words));
            Assert.That(cpu.Profile.RamBytes, Is.EqualTo(ramBytes));
            Assert.That(cpu.Profile.PortCount, Is.EqualTo(ports));
            Assert.That(cpu.ClockDivider, Is.EqualTo(clocks));
            Assert.That(cpu.Profile.IsNmos, Is.EqualTo(nmos));

            // Count the bytes that keep a value of their own, through FSR as a program would.
            bool[] own = new bool[128];
            int count = 0;
            for (int fsr = 0; fsr < 128; fsr++)
            {
                cpu.WriteFile(4, (byte)fsr);
                int file = cpu.FindFile(0);
                if (file < cpu.Profile.RamStart || own[file]) continue;
                own[file] = true;
                count++;
                cpu.WriteFile(file, (byte)(file ^ 0xA5));
            }
            Assert.That(count, Is.EqualTo(ramBytes));
            for (int file = 0; file < own.Length; file++)
            {
                if (own[file]) Assert.That(cpu.ReadFile(file), Is.EqualTo((byte)(file ^ 0xA5)));
            }
        }

        [TestCase(Pic16C5xVariant.Pic16C54, 0x1FF, 0x18)]
        [TestCase(Pic16C5xVariant.Pic16C55, 0x1FF, 0x18)]
        [TestCase(Pic16C5xVariant.Pic16C56, 0x3FF, 0x18)]
        [TestCase(Pic16C5xVariant.Pic16C57, 0x7FF, 0x18)]
        [TestCase(Pic16C5xVariant.Pic16C58, 0x7FF, 0x18)]
        [TestCase(Pic16C5xVariant.Pic1650, 0x1FF, 0xF8)]
        [TestCase(Pic16C5xVariant.Pic1654S, 0x1FF, 0xF8)]
        [TestCase(Pic16C5xVariant.Pic1655, 0x1FF, 0xF8)]
        public void Reset_StartsAtTheTopOfTheProgram(Pic16C5xVariant variant, int vector, int status)
        {
            Pic16C5xCpu cpu = Make(variant);
            cpu.WriteFile(3, 0xE7);
            cpu.Registers.PC = 5;
            cpu.Registers.State.Prescaler = 9;
            cpu.Registers.State.WatchdogCycles = 9;
            cpu.Reset();

            Assert.That(cpu.Registers.PC, Is.EqualTo((uint)vector));
            // What a program reads. Bits 3 to 7 are ones on the NMOS parts (DS33013A, page 4-38).
            Assert.That(cpu.ReadFile(3), Is.EqualTo((byte)status));
            Assert.That(cpu.Registers.OPTION, Is.EqualTo((byte)0x3F));
            Assert.That(cpu.Registers.TRISA, Is.EqualTo((byte)0xFF));
            Assert.That(cpu.Registers.TRISB, Is.EqualTo((byte)0xFF));
            Assert.That(cpu.Registers.State.TrisC, Is.EqualTo((byte)0xFF));
            Assert.That(cpu.Registers.State.Prescaler, Is.Zero);
            Assert.That(cpu.Registers.State.WatchdogCycles, Is.Zero);
        }

        [TestCase(Pic16C5xVariant.Pic1650)]
        [TestCase(Pic16C5xVariant.Pic1654S)]
        [TestCase(Pic16C5xVariant.Pic1655)]
        public void NmosReset_SetsTheLatches_AndRaisesNoPortWrite(Pic16C5xVariant variant)
        {
            // MCLR will "latch all I/O registers high" (DS33013A, page 4-37).
            Pic16C5xCpu cpu = Make(variant);
            int writes = 0;
            cpu.WriteFile(6, 0);
            cpu.OnPortWrite += (port, value, direction) => writes++;
            cpu.Reset();
            Assert.That(cpu.Registers.PORTA, Is.EqualTo((byte)0xFF));
            Assert.That(cpu.Registers.PORTB, Is.EqualTo((byte)0xFF));
            Assert.That(writes, Is.Zero);
        }

        [TestCase(Pic16C5xVariant.Pic16C54, 0x0F)]
        [TestCase(Pic16C5xVariant.Pic16C55, 0x0F)]
        [TestCase(Pic16C5xVariant.Pic16C56, 0x0F)]
        [TestCase(Pic16C5xVariant.Pic16C57, 0x0F)]
        [TestCase(Pic16C5xVariant.Pic16C58, 0x0F)]
        [TestCase(Pic16C5xVariant.Pic1650, 0xFF)]
        [TestCase(Pic16C5xVariant.Pic1654S, 0x0F)]
        [TestCase(Pic16C5xVariant.Pic1655, 0x0F)]
        public void PortA_HasFourPins_OnAllButThePic1650(Pic16C5xVariant variant, int read)
        {
            Pic16C5xCpu cpu = Make(variant);
            cpu.OnPortRead = port => 0xFF;
            Assert.That(cpu.ReadFile(5), Is.EqualTo((byte)read));
        }

        [Test]
        public void Pic1650_HasPortDAtFile8()
        {
            Pic16C5xCpu cpu = Make(Pic16C5xVariant.Pic1650);
            Pic16C5xPort written = Pic16C5xPort.PortA;
            cpu.OnPortWrite += (port, value, direction) => written = port;
            cpu.WriteFile(8, 0x3C);
            Assert.That(written, Is.EqualTo(Pic16C5xPort.PortD));
            cpu.OnPortRead = port => port == Pic16C5xPort.PortD ? (byte)0xF0 : (byte)0xFF;
            Assert.That(cpu.ReadFile(8), Is.EqualTo((byte)0x30));
        }

        [Test]
        public void Pic1655_PortAIsInput_PortBIsOutput_PortCIsBoth()
        {
            Pic16C5xCpu cpu = Make(Pic16C5xVariant.Pic1655);
            int writes = 0;
            cpu.OnPortWrite += (port, value, direction) => writes++;
            cpu.OnPortRead = port => 0x55;
            cpu.WriteFile(5, 0x00);
            Assert.That(writes, Is.Zero, "port A has no outputs");
            Assert.That(cpu.ReadFile(5), Is.EqualTo((byte)0x05));
            cpu.WriteFile(6, 0xC3);
            Assert.That(writes, Is.EqualTo(1));
            cpu.WriteFile(7, 0xF0);
            Assert.That(writes, Is.EqualTo(2));
            Assert.That(cpu.ReadFile(7), Is.EqualTo((byte)0x50));
        }

        [TestCase(Pic16C5xVariant.Pic1650)]
        [TestCase(Pic16C5xVariant.Pic1654S)]
        [TestCase(Pic16C5xVariant.Pic1655)]
        public void Nmos_CountsFallingEdges_AndLosesTheOneThatComesWithAWrite(Pic16C5xVariant variant)
        {
            // DS33013A, page 4-38.
            Pic16C5xCpu cpu = Make(variant);
            cpu.LoadProgram(new ushort[] { 0x021, 0x000 });
            cpu.Registers.PC = 0;
            cpu.Registers.W = 0x40;
            cpu.SetT0CKI(1);
            cpu.SetT0CKI(0);
            cpu.ExecuteOne();
            Assert.That(cpu.Registers.TMR0, Is.EqualTo((byte)0x40));
            cpu.SetT0CKI(1);
            cpu.SetT0CKI(0);
            cpu.ExecuteOne();
            Assert.That(cpu.Registers.TMR0, Is.EqualTo((byte)0x41));
        }

        [Test]
        public void InstructionSet_Has33Instructions_AndEveryWordGoesToAtMostOne()
        {
            Pic16C5xCpu cpu = Make(Pic16C5xVariant.Pic16C54);
            Assert.That(cpu.Instructionset.InstructionCount, Is.EqualTo(33));
            int without = 0;
            for (int word = 0; word < 4096; word++)
            {
                if (cpu.Instructionset.Lookup((ushort)word) == null) without++;
            }
            // 001h, 008h to 01Fh and 041h to 05Fh (DS30453D, Table 10-2, page 50).
            Assert.That(without, Is.EqualTo(1 + 24 + 31));
        }
    }
}
