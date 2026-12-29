//
// SPDX-License-Identifier: MIT
// Copyright (c) 1985-2026 Ronny Hansen
// RetroCore Labs — https://github.com/RetroCoreLabs
// RetroCore -- Emulating yesterday's technology with today's code
//

using NUnit.Framework;
using RetroCore.Abstractions.Input;
using RetroCore.Abstractions.Memory;
using RetroCore.CPU.Base;

namespace RetroCore.Machines.C128.Tests
{
    /// <summary>
    /// A debugger's look at the C128's memory shows what the processor would read and changes nothing.
    /// </summary>
    [TestFixture]
    public sealed class C128DebuggerLookTests
    {
        /// <summary>
        /// The interrupt flags of a CIA stay set until the processor reads them.
        /// </summary>
        [Test]
        public void ALookAtTheInterruptFlags_LeavesThemSet()
        {
            using C128Machine c128 = AtTheBasicPrompt();
            const uint timerA = 0xDD04, flags = 0xDD0D, control = 0xDD0E;
            const byte timerAFlag = 0x01, startOneShotLoad = 0x19;
            c128.Peek(flags);
            c128.Poke(timerA, 0x20);
            c128.Poke(timerA + 1, 0x00);
            c128.Poke(control, startOneShotLoad);
            c128.Run(100);

            Assert.That(Look(c128, flags) & timerAFlag, Is.EqualTo(timerAFlag), "the first look");
            Assert.That(Look(c128, flags) & timerAFlag, Is.EqualTo(timerAFlag), "the second look");
            Assert.That(c128.Peek(flags) & timerAFlag, Is.EqualTo(timerAFlag), "the processor's read");
            Assert.That(Look(c128, flags) & timerAFlag, Is.Zero, "after the processor's read");
        }

        /// <summary>
        /// The same for the disassembly window while the Z80 runs: with I/O in its memory map, a listing over the
        /// CIA's registers decodes them as if they were code.
        /// </summary>
        [Test]
        public void ADisassemblyOfTheZ80OverTheInterruptFlags_LeavesThemSet()
        {
            using C128Machine c128 = AtTheBasicPrompt();
            const uint mode = 0xD505, timerA = 0xDD04, flags = 0xDD0D, control = 0xDD0E;
            const byte timerAFlag = 0x01, startOneShotLoad = 0x19;
            c128.Peek(flags);
            c128.Poke(timerA, 0x20);
            c128.Poke(timerA + 1, 0x00);
            c128.Poke(control, startOneShotLoad);
            c128.Run(100);
            c128.Poke(mode, 0x00);
            Assert.That(c128.IsZ80Active, Is.True, "the Z80 runs");

            DisassemblyWindow.Build(c128.Z80, flags, 2, 4, 0);

            Assert.That(c128.Peek(flags) & timerAFlag, Is.EqualTo(timerAFlag), "the processor's read after the listing");
        }

        /// <summary>
        /// A look at the VDC's data register does not move its address on, and a look at the key rows is not a
        /// scan: a scan moves the queue of typed keys on.
        /// </summary>
        [Test]
        public void ALookAtTheVideoAndTheKeys_MovesNothing()
        {
            using C128Machine c128 = AtTheBasicPrompt();
            const byte updateAddressLow = 19, data = 31;
            const uint select = 0xD600, value = 0xD601, keyRows = 0xDC01;
            c128.Poke(select, updateAddressLow);
            byte before = c128.Peek(value);
            c128.Poke(select, data);
            int scans = 0;
            c128.Keyboard.OnColumnScanned += () => scans++;

            Look(c128, value);
            Look(c128, keyRows);

            c128.Poke(select, updateAddressLow);
            Assert.That(c128.Peek(value), Is.EqualTo(before), "the VDC's address");
            Assert.That(scans, Is.Zero, "scans of the keys");
        }

        /// <summary>
        /// The VIC's register of sprites that touched is cleared by a read of the processor, not by a look.
        /// </summary>
        [Test]
        public void ALookAtTheSpritesThatTouched_LeavesThem()
        {
            using C128Machine c128 = AtTheBasicPrompt();
            const uint program = 0x1300, sprites = 0xD000, enabled = 0xD015, touched = 0xD01E;
            const uint shapes = 0x0E00, pointers = 0x07F8;
            const byte both = 0x03;
            // SEI; JMP * : the KERNAL's interrupt handler would write the sprite registers.
            byte[] stand = { 0x78, 0x4C, 0x01, 0x13 };
            for (uint i = 0; i < stand.Length; i++)
            {
                c128.Poke(program + i, stand[i]);
            }

            c128.Cpu.Registers.State.PC = (ushort)program;
            c128.Run(10);
            for (uint i = 0; i < 63; i++)
            {
                c128.Poke(shapes + i, 0xFF);
            }

            for (uint i = 0; i < 2; i++)
            {
                c128.Poke(pointers + i, (byte)(shapes / 64));
                c128.Poke(sprites + (i * 2), 100);
                c128.Poke(sprites + (i * 2) + 1, 100);
            }

            c128.Poke(enabled, both);
            c128.Run(20_000);
            c128.Poke(enabled, 0);
            c128.Run(20_000);

            Assert.That(Look(c128, touched) & both, Is.EqualTo(both), "the first look");
            c128.Run(10);
            Assert.That(Look(c128, touched) & both, Is.EqualTo(both), "the second look");
            Assert.That(c128.Peek(touched) & both, Is.EqualTo(both), "the processor's read");
            c128.Run(10);
            Assert.That(Look(c128, touched) & both, Is.Zero, "after the processor's read");
        }

        /// <summary>
        /// A look shows the keys that are down, of the C64's block and of the C128's own.
        /// </summary>
        [Test]
        public void ALookAtTheKeyRows_ShowsTheKeysThatAreDown()
        {
            using C128Machine c128 = AtTheBasicPrompt();
            const uint keyColumns = 0xDC00, keyRows = 0xDC01, ownColumns = 0xD02F;
            c128.Poke(keyColumns, 0xFD);
            c128.Poke(ownColumns, 0xFF);
            c128.Keyboard.KeyDown(HostKey.A);
            Assert.That(Look(c128, keyRows), Is.EqualTo((byte)0xFB), "A is column 1, row 2");
            c128.Keyboard.KeyUp(HostKey.A);

            c128.Poke(keyColumns, 0xFF);
            c128.Poke(ownColumns, 0xFD);
            c128.Keyboard.ExtendedKeyDown(HostKey.F9);
            Assert.That(Look(c128, keyRows), Is.EqualTo(c128.Peek(keyRows)).And.Not.EqualTo((byte)0xFF), "a key of the C128's own");
        }

        /// <summary>
        /// The registers of the MMU, colour RAM, ROM and RAM show the same to a look and to a read.
        /// </summary>
        /// <param name="address">
        /// The address.
        /// </param>
        [TestCase(0xD500u)]
        [TestCase(0xD505u)]
        [TestCase(0xD50Bu)]
        [TestCase(0xFF00u)]
        [TestCase(0xFF04u)]
        [TestCase(0xD019u)]
        [TestCase(0xD01Au)]
        [TestCase(0xD020u)]
        [TestCase(0xD030u)]
        [TestCase(0xD02Fu)]
        [TestCase(0xD800u)]
        [TestCase(0xE000u)]
        [TestCase(0x0400u)]
        public void ALook_ShowsWhatAReadShows(uint address)
        {
            using C128Machine c128 = AtTheBasicPrompt();

            Assert.That(Look(c128, address), Is.EqualTo(c128.Peek(address)));
        }

        private static byte Look(C128Machine c128, uint address) => c128.Bus.ReadMemory(address, ReadFlags.Debugger);

        private static C128Machine AtTheBasicPrompt()
        {
            C128Machine c128 = C128TestSupport.BuildBootMachine();
            c128.Cpu.TurboMode = true;
            c128.Run(2_000_000);
            return c128;
        }
    }
}
