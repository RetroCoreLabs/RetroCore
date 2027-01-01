//
// SPDX-License-Identifier: MIT
// Copyright (c) 1985-2026 Ronny Hansen
// RetroCore Labs — https://github.com/RetroCoreLabs
// RetroCore -- Emulating yesterday's technology with today's code
//

using NUnit.Framework;

namespace RetroCore.Machines.C128.Tests
{
    /// <summary>
    /// The two bytes $0000 and $0001: the 8502's own port for the 8502, plain RAM for the Z80.
    /// </summary>
    /// <remarks>
    /// Commodore 128 Programmer's Reference Guide, p. 569: "the 8502 also features a zero page port".
    /// The port is inside that chip. That the Z80 finds RAM there follows from this, and from CP/M,
    /// which keeps the jump to its warm start at $0000 (C3, low byte, high byte). The guide does not
    /// say it in so many words.
    /// </remarks>
    [TestFixture]
    public class C128ProcessorPortTests
    {
        private const uint ConfigurationRegister = 0xFF00;
        private const uint ModeRegister = 0xD505;
        private const uint Page0Low = 0xD507;
        private const uint Page0High = 0xD508;

        private const uint RamConfigurationRegister = 0xD506;

        // RAM configuration register: no memory shared between the RAM blocks, or the lowest 1 KB
        // (then block 0 is seen there from both).
        private const byte NothingShared = 0x00;
        private const byte BottomShared = 0x04;

        // Configuration register: RAM everywhere, I/O off, in RAM block 0 or 1. In block 0 the Z80 sees
        // its BIOS ROM at $0000-$0FFF.
        private const byte RamBlock0 = 0x3F;
        private const byte RamBlock1 = 0x7F;

        // Values the 8502 leaves in its port: all but bit 4 are outputs, so they read back as written.
        private const byte PortDirection = 0x2F;
        private const byte PortData = 0x25;

        private const ushort Program = 0x3000;

        // LD HL,$F0C3 / LD ($0000),HL / LD A,($0000) / LD B,A / LD A,($0001) / LD C,A
        private static readonly byte[] StoreAndLoad =
        {
            0x21, 0xC3, 0xF0, 0x22, 0x00, 0x00, 0x3A, 0x00, 0x00, 0x47, 0x3A, 0x01, 0x00, 0x4F,
        };

        private const int StoreAndLoadInstructions = 6;

        /// <summary>
        /// The Z80 reads back at $0000/$0001 what it wrote, in the RAM block the MMU gives it: block 1,
        /// or block 0 when the bottom of memory is shared between the two.
        /// </summary>
        /// <param name="ramConfiguration">Value of the MMU's RAM configuration register.</param>
        /// <param name="block">The RAM block the two bytes must be in.</param>
        [TestCase(NothingShared, 1)]
        [TestCase(BottomShared, 0)]
        public void Z80_FindsRamAtTheAddressesOfThePort(byte ramConfiguration, int block)
        {
            C128Machine c128 = NewMachine();
            c128.Poke(RamConfigurationRegister, ramConfiguration);
            GiveToZ80(c128, RamBlock1);

            RunStoreAndLoad(c128);

            Assert.That(c128.Z80.Registers.B, Is.EqualTo(0xC3), "$0000 as the Z80 reads it");
            Assert.That(c128.Z80.Registers.C, Is.EqualTo(0xF0), "$0001 as the Z80 reads it");
            LookAtTheOtherSharing(c128, ramConfiguration);
            Assert.That(c128.Peek(0x0000), Is.EqualTo(0x00), $"only block {block} is written at $0000");
            Assert.That(c128.Peek(0x0001), Is.EqualTo(0x00), $"only block {block} is written at $0001");
        }

        /// <summary>
        /// With page zero moved, the Z80's $0000/$0001 move with the rest of the page: the port is not
        /// in its way, so nothing makes these two bytes different from $0002.
        /// </summary>
        [Test]
        public void Z80_PageZeroMoved_TheTwoBytesMoveWithIt()
        {
            C128Machine c128 = NewMachine();
            c128.Poke(Page0High, 0x01);
            c128.Poke(Page0Low, 0x40);
            GiveToZ80(c128, RamBlock1);

            RunStoreAndLoad(c128);
            c128.Poke(0x0002, 0x99);

            Assert.That(c128.Z80.Registers.B, Is.EqualTo(0xC3), "$0000 as the Z80 reads it");
            Assert.That(c128.Peek(0x4002), Is.EqualTo(0x00), "the two pages change places: $4000 is the true page zero");

            // Page zero goes back to its own place, and $4000 is $4000 again.
            c128.Poke(ConfigurationRegister, 0x3E);
            c128.Poke(Page0High, 0x00);
            c128.Poke(Page0Low, 0x00);
            c128.Poke(ConfigurationRegister, RamBlock1);
            Assert.That(c128.Peek(0x4002), Is.EqualTo(0x99), "page zero lay at $4000 of block 1");
            Assert.That(c128.Peek(0x4000), Is.EqualTo(0xC3), "$0000 moved with it");
            Assert.That(c128.Peek(0x4001), Is.EqualTo(0xF0), "$0001 moved with it");
        }

        /// <summary>
        /// What the Z80 writes does not reach the port, and the 8502 finds its port as it left it, at
        /// every change of processor. The debugger and the memory view (PeekMemory) see what the running
        /// processor sees.
        /// </summary>
        [Test]
        public void Port_KeepsItsValues_WhileTheZ80UsesTheRam()
        {
            C128Machine c128 = NewMachine();
            for (int round = 0; round < 3; round++)
            {
                GiveToZ80(c128, RamBlock1);
                RunStoreAndLoad(c128);
                Assert.That(DebuggerView(c128, 0x0000), Is.EqualTo(0xC3), "the debugger shows the Z80's $0000");
                Assert.That(DebuggerView(c128, 0x0001), Is.EqualTo(0xF0), "the debugger shows the Z80's $0001");

                GiveTo8502(c128);
                Assert.That(DebuggerView(c128, 0x0000), Is.EqualTo(PortDirection), "the debugger shows the port");
                Assert.That(c128.Peek(0x0000), Is.EqualTo(PortDirection), "the 8502's direction register");
                Assert.That(c128.Peek(0x0001) & PortDirection, Is.EqualTo(PortData), "the 8502's port outputs");
            }
        }

        /// <summary>
        /// The Z80 fetches a jump at $0000 whole: what every CP/M program does when it ends with a jump
        /// to $0000.
        /// </summary>
        [Test]
        public void Z80_JumpAtZero_GoesWhereTheProgramPutIt()
        {
            C128Machine c128 = NewMachine();
            GiveToZ80(c128, RamBlock1);
            c128.Poke(0x0000, 0xC3);
            c128.Poke(0x0001, 0x03);
            c128.Poke(0x0002, 0xF0);
            c128.Z80.Registers.State.PC = 0x0000;

            c128.Run(1);

            Assert.That(c128.Z80.Registers.State.PC, Is.EqualTo(0xF003));
        }

        /// <summary>
        /// With the Z80's BIOS ROM at $0000-$0FFF the Z80 reads the ROM at the two addresses, and its
        /// writes go to the RAM below, as at every other address under that ROM.
        /// </summary>
        [Test]
        public void Z80_BiosRomVisible_ReadsTheRom_WritesTheRamBelow()
        {
            byte[] bios = new byte[0x1000];
            bios[0] = 0x3E;
            bios[1] = 0x5A;
            bios[2] = 0x77;
            C128Machine c128 = NewMachine(bios);
            GiveToZ80(c128, RamBlock0);
            Assert.That(c128.Peek(0x0002), Is.EqualTo(0x77), "the BIOS ROM is visible");

            RunStoreAndLoad(c128);
            c128.Poke(0x0002, 0x99);

            Assert.That(c128.Z80.Registers.B, Is.EqualTo(0x3E), "$0000 is the ROM's");
            Assert.That(c128.Z80.Registers.C, Is.EqualTo(0x5A), "$0001 is the ROM's");

            // The ROM is not in the Z80's view of block 1. With the bottom of memory shared, that view
            // shows the RAM of block 0 there: the RAM that lies under the ROM.
            c128.Poke(ConfigurationRegister, 0x3E);
            c128.Poke(RamConfigurationRegister, BottomShared);
            c128.Poke(ConfigurationRegister, RamBlock1);
            Assert.That(c128.Peek(0x0002), Is.EqualTo(0x99), "the write at $0002 went below the ROM");
            Assert.That(c128.Peek(0x0000), Is.EqualTo(0xC3), "and so did the one at $0000");
            Assert.That(c128.Peek(0x0001), Is.EqualTo(0xF0), "and the one at $0001");
        }

        // Shows the Z80 the other of the two RAM blocks at $0000, by changing what is shared.
        private static void LookAtTheOtherSharing(C128Machine c128, byte ramConfiguration)
        {
            c128.Poke(ConfigurationRegister, 0x3E);
            c128.Poke(RamConfigurationRegister, ramConfiguration == NothingShared ? BottomShared : NothingShared);
            c128.Poke(ConfigurationRegister, RamBlock1);
        }

        private static byte DebuggerView(C128Machine c128, uint address)
            => ((SystemBus.SystemBus)c128.Bus).PeekMemory(address);

        private static C128Machine NewMachine(byte[]? z80Bios = null)
        {
            C128Machine c128 = z80Bios == null
                ? new C128Machine()
                : new C128Machine(null, null, null, null, null, z80Bios);
            c128.Poke(0x0000, PortDirection);
            c128.Poke(0x0001, PortData);
            return c128;
        }

        private static void GiveToZ80(C128Machine c128, byte configuration)
        {
            c128.Poke(ConfigurationRegister, 0x3E);
            c128.Poke(ModeRegister, 0x00);
            Assert.That(c128.IsZ80Active, Is.True, "the Z80 runs");
            c128.Poke(ConfigurationRegister, configuration);
        }

        private static void GiveTo8502(C128Machine c128)
        {
            c128.Poke(ConfigurationRegister, 0x3E);
            c128.Poke(ModeRegister, 0x01);
            Assert.That(c128.IsZ80Active, Is.False, "the 8502 runs");
        }

        private static void RunStoreAndLoad(C128Machine c128)
        {
            for (int i = 0; i < StoreAndLoad.Length; i++)
            {
                c128.Poke((uint)(Program + i), StoreAndLoad[i]);
            }

            c128.Z80.Registers.State.PC = Program;
            c128.Run(StoreAndLoadInstructions);
            Assert.That(c128.Z80.Registers.State.PC, Is.EqualTo(Program + StoreAndLoad.Length), "the program ran to its end");
        }
    }
}
